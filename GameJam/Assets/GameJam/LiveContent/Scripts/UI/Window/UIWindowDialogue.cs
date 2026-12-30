using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AssetManagement;
using GameJam.HotUpdate;
using UnityEngine;
using Yarn.Unity;

namespace GameJam.UI
{
    /// <summary>
    /// Dialogue window with separate Load/Start workflow and automatic resource management.
    /// </summary>
    public class UIWindowDialogue : UIWindow, IGameWindowInitializer
    {
        private const string DEBUG_FLAG = "[UIWindowDialogue]";
        private const int StopTimeoutMs = 1500;
        private const int CleanupDrainMs = 300;

        [SerializeField] private DialogueRunner dialogueRunner;

        // Closing on complete is mandatory: a lingering window keeps YarnSpinnerInputAdapter's input context
        // on top of the stack, so the gameplay PlayerActions map stays disabled and the player silently
        // stops responding.
        [SerializeField] private bool closeOnDialogueComplete = true;

        public GameJam.Runtime.IGameContext GameContext { get; private set; }

        public void Initialize(GameJam.Runtime.IGameContext context, WindowOpenInfo openInfo)
        {
            GameContext = context;
        }

        IUIService uiService => GameContext != null ? GameContext.UIService : null;

        private bool _isDialogueActive;
        private readonly SemaphoreSlim _dialogueSemaphore = new(1, 1);

        private YarnProject _loadedProject;
        private IAssetHandle<YarnProject> _loadedProjectHandle;
        private string _loadedProjectPath;
        private bool _autoUnloadOnComplete;

        private Action _onDialogueCompletedCallback;

        public bool IsDialogueActive => _isDialogueActive;

        public bool IsDialogueLoaded => _loadedProject != null;

        public string LoadedProjectPath => _loadedProjectPath;

        #region Lifecycle

        // YarnSpinner 3.3 removed DialogueRunner.onDialogueComplete/onNodeComplete: completion is implied by
        // RunDialogue returning and node callbacks moved to DialoguePresenterBase, so there is nothing to
        // subscribe here or unsubscribe in OnDestroy.
        protected override void OnDestroy()
        {
            CancelCurrentDialogue();
            UnloadDialogue(); // Ensure assets are released on destroy
            _dialogueSemaphore.Dispose();
            GameContext = null;
            base.OnDestroy();
        }

        protected override void OnOpened()
        {
            base.OnOpened();
            // Input blocking is owned by window input contexts and SceneFlow transition presenter scopes.
            // Never call UnblockInput here: it would release a block owned by another component.
        }

        #endregion

        #region Public API

        public async UniTask<bool> LoadDialogueAsync(
            string yarnProjectFile,
            Action<bool> onLoaded = null)
        {
            if (_loadedProjectPath != yarnProjectFile)
            {
                UnloadDialogue();
            }
            else if (_loadedProject != null)
            {
                onLoaded?.Invoke(true);
                return true;
            }

            try
            {
                var pkg = GameContext != null ? GameContext.AssetPackage : null;
                if (pkg == null)
                {
                    onLoaded?.Invoke(false);
                    return false;
                }
                var cancellationToken = this.GetCancellationTokenOnDestroy();
                IAssetHandle<YarnProject> handle = null;
                try
                {
                    handle = pkg.LoadAssetAsync<YarnProject>(
                        yarnProjectFile,
                        GameJamAssetRuntimeLabels.Buckets.Dialogue.YarnProject,
                        GameJamAssetRuntimeLabels.Tags.DialogueYarnProject,
                        GameJamAssetRuntimeLabels.Owners.UIWindowDialogue,
                        cancellationToken);
                    await handle.Task.AttachExternalCancellation(cancellationToken);

                    if (handle.Asset == null)
                    {
                        GameJamLog.Channel.Warning($"{DEBUG_FLAG} Failed to load YarnProject: {handle.Error}");
                        handle.Dispose();
                        onLoaded?.Invoke(false);
                        return false;
                    }

                    _loadedProject = handle.Asset;
                    _loadedProjectHandle = handle;
                    _loadedProjectPath = yarnProjectFile;
                    dialogueRunner.SetProject(_loadedProject);
                }
                catch
                {
                    handle?.Dispose();
                    throw;
                }

                GameJamLog.Channel.Info($"{DEBUG_FLAG} YarnProject loaded: '{yarnProjectFile}'");
                onLoaded?.Invoke(true);
                return true;
            }
            catch (Exception ex)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Load failed: {ex.Message}");
                onLoaded?.Invoke(false);
                return false;
            }
        }

        /// <remarks>
        /// Awaits DialogueRunner.RunDialogue internally, so it returns only after the dialogue ends;
        /// callers normally fire-and-forget it and must not read it as "playback started".
        /// </remarks>
        public async UniTask<bool> StartDialogueAsync(
            string dialogueName,
            string yarnProjectFile = null,
            Action onCompleted = null,
            bool autoUnloadOnComplete = false)
        {
            if (string.IsNullOrEmpty(dialogueName))
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} dialogueName is required.");
                return false;
            }

            YarnProject project = _loadedProject;

            if (project == null)
            {
                if (string.IsNullOrEmpty(yarnProjectFile))
                {
                    GameJamLog.Channel.Error($"{DEBUG_FLAG} No project loaded. Call LoadDialogueAsync first or provide yarnProjectFile.");
                    return false;
                }

                bool loaded = await LoadDialogueAsync(yarnProjectFile);
                if (!loaded) return false;
                project = _loadedProject;
            }

            _autoUnloadOnComplete = autoUnloadOnComplete;
            return await StartDialogueInternalAsync(project, dialogueName, onCompleted);
        }

        public void UnloadDialogue()
        {
            if (_loadedProjectHandle != null)
            {
                try
                {
                    _loadedProjectHandle.Dispose();
                    GameJamLog.Channel.Info($"{DEBUG_FLAG} YarnProject unloaded: '{_loadedProjectPath}'");
                }
                catch (Exception ex)
                {
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} Unload warning: {ex.Message}");
                }
            }

            _loadedProject = null;
            _loadedProjectHandle = null;
            _loadedProjectPath = null;
        }

        /// <summary>
        /// Idempotent: returns safely when the window is destroyed, the dialogue never started, or already ended.
        /// </summary>
        public async UniTask StopDialogueAsync(CancellationToken cancellationToken = default)
        {
            if (this == null || dialogueRunner == null)
            {
                return;
            }

            try
            {
                // Drop the callback first: Stop() returns into HandleDialogueCompleted, which would close this
                // window again and re-enter.
                _onDialogueCompletedCallback = null;

                // Stop() waits on a completion flag set by DialogueRunner.HandleDialogueComplete, which returns
                // early without setting it when no dialogue is running. Both states must be excluded up front or
                // the await never completes.
                if (!_isDialogueActive || !dialogueRunner.IsDialogueRunning)
                {
                    CleanupDialogueState();
                    return;
                }

                // Bounded wait backstop: scene exit must not hang even if completion never fires.
                bool timedOut = await AwaitRunnerStopAsync()
                    .TimeoutWithoutException(TimeSpan.FromMilliseconds(StopTimeoutMs), DelayType.Realtime)
                    .AttachExternalCancellation(cancellationToken);

                if (timedOut)
                {
                    // TimeoutWithoutException folds timeout, cancellation and package exceptions into true.
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} 停止对话未在预期时间内完成（超时 / 取消 / 包内异常），跳过等待继续清理。");
                }

                // RunOptionsAsync tears down on the next frame and Stop() does not wait for it, so leave a bounded
                // window before the window object is destroyed under it.
                await UniTask.Delay(CleanupDrainMs, DelayType.Realtime, cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Scene-exit cancellation must not block OnFinalize.
            }
            catch (Exception ex)
            {
                GameJamLog.Channel.Warning($"{DEBUG_FLAG} 停止对话异常，继续清理：{ex.Message}");
            }
            finally
            {
                CleanupDialogueState();
            }
        }

        private async UniTask AwaitRunnerStopAsync()
        {
            await dialogueRunner.Stop();
        }

        /// <summary>
        /// Resets local state only; real cancellation is owned by StopDialogueAsync and
        /// DialogueRunner.CancelDialogue().
        /// </summary>
        public void CancelCurrentDialogue()
        {
            CleanupDialogueState();
        }

        #endregion

        #region Private

        private async UniTask<bool> StartDialogueInternalAsync(
            YarnProject project,
            string dialogueName,
            Action onCompleted)
        {
            await _dialogueSemaphore.WaitAsync();
            try
            {
                if (_isDialogueActive)
                {
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} Dialogue already active");
                    return false;
                }

                _isDialogueActive = true;
                _onDialogueCompletedCallback = onCompleted;

                dialogueRunner.SetProject(project);

                try
                {
                    // RunDialogue blocks until the dialogue ends (cancellation from StopDialogueAsync also returns), which
                    // replaces the onDialogueComplete event removed in 3.3.
                    await dialogueRunner.RunDialogue(dialogueName);
                }
                catch (OperationCanceledException)
                {
                    // Cancellation from StopDialogueAsync or scene exit is a normal path; HandleDialogueCompleted decides
                    // the outcome.
                }

                HandleDialogueCompleted();
                return true;
            }
            catch (Exception ex)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Start failed: {ex.Message}");
                CleanupDialogueState();
                return false;
            }
            finally
            {
                _dialogueSemaphore.Release();
            }
        }

        private void CleanupDialogueState()
        {
            _isDialogueActive = false;
            _onDialogueCompletedCallback = null;
        }

        /// <summary>
        /// Cleanup after a normal end. When cancellation makes RunDialogue return early, _isDialogueActive was
        /// already reset by StopDialogueAsync or OnDestroy, so this skips to avoid duplicate callbacks and a
        /// second window close.
        /// </summary>
        private void HandleDialogueCompleted()
        {
            if (!_isDialogueActive)
            {
                return;
            }

            Action completed = _onDialogueCompletedCallback;
            if (completed != null)
            {
                // A throwing callback must not swallow the remaining cleanup and window close.
                try
                {
                    completed();
                }
                catch (Exception ex)
                {
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} onCompleted callback threw: {ex.Message}");
                }
            }

            CleanupDialogueState();

            if (_autoUnloadOnComplete)
            {
                UnloadDialogue();
                _autoUnloadOnComplete = false;
            }

            GameJamLog.Channel.Info($"{DEBUG_FLAG} Dialogue completed");

            if (closeOnDialogueComplete)
            {
                CloseSelf();
            }
        }

        private void CloseSelf()
        {
            // Already inside a close started by the caller: a second request makes UIService report a joined close.
            if (State == UIWindowState.Closing || State == UIWindowState.Closed) return;

            uiService?.CloseAsync(UIWindowName.Dialogue).Forget();
        }

        #endregion
    }
}
