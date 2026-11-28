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
    public class UIWindowDialogue : UIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowDialogue]";
        private const int StopTimeoutMs = 1500;
        private const int CleanupDrainMs = 300;

        [SerializeField] private DialogueRunner dialogueRunner;

        // 对话结束自动关窗：窗口不关，YarnSpinnerInputAdapter 的输入上下文会一直压在栈顶，
        // 玩法侧整张 PlayerActions map 不启用，表现为"角色不会动了"且没有任何报错。
        [SerializeField] private bool closeOnDialogueComplete = true;

        IUIService uiService => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;

        // Cached singleton references
        private InputManager _inputManager;
        private IAssetModule _assetModule;
        private InputManager InputManagerInstance => _inputManager ??= Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;
        private IAssetModule AssetModuleInstance => _assetModule ??= Singleton<AddressablesModule>.Instance;

        // State
        private bool _isDialogueActive;
        private readonly SemaphoreSlim _dialogueSemaphore = new(1, 1);

        // Asset management
        private YarnProject _loadedProject;
        private IAssetHandle<YarnProject> _loadedProjectHandle;
        private string _loadedProjectPath;
        private bool _autoUnloadOnComplete;

        // Callbacks
        private Action _onDialogueCompletedCallback;

        /// <summary>
        /// Whether a dialogue is currently playing.
        /// </summary>
        public bool IsDialogueActive => _isDialogueActive;

        /// <summary>
        /// Whether a dialogue is loaded and ready to start.
        /// </summary>
        public bool IsDialogueLoaded => _loadedProject != null;

        /// <summary>
        /// The path of the currently loaded YarnProject.
        /// </summary>
        public string LoadedProjectPath => _loadedProjectPath;

        #region Lifecycle

        // YarnSpinner 3.3 起 DialogueRunner 不再暴露 onDialogueComplete / onNodeComplete 事件：
        // 对话结束由 RunDialogue 返回时表达，节点级回调改由 DialoguePresenterBase 承担。
        // 这里不再需要 Awake 订阅，OnDestroy 也就不需要反注册。

        protected override void OnDestroy()
        {
            CancelCurrentDialogue();
            UnloadDialogue(); // Ensure assets are released on destroy
            _dialogueSemaphore.Dispose();
            base.OnDestroy();
        }

        protected override void OnOpened()
        {
            base.OnOpened();
            InputManagerInstance.GetInputPlayer(0)?.UnblockInput();
        }

        #endregion

        #region Public API

        /// <summary>
        /// Loads a YarnProject file without starting any dialogue.
        /// </summary>
        /// <param name="yarnProjectFile">Asset path to load</param>
        /// <param name="onLoaded">Callback when load completes (optional)</param>
        /// <returns>True if loaded successfully</returns>
        public async UniTask<bool> LoadDialogueAsync(
            string yarnProjectFile,
            Action<bool> onLoaded = null)
        {
            // Unload previous project if different
            if (_loadedProjectPath != yarnProjectFile)
            {
                UnloadDialogue();
            }
            else if (_loadedProject != null)
            {
                // Already loaded the same project
                onLoaded?.Invoke(true);
                return true;
            }

            try
            {
                var pkg = AssetModuleInstance.GetPackage(GameJam.AOT.AssetPackageName.DefaultPackage);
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

        /// <summary>
        /// Starts a dialogue from the loaded YarnProject.
        /// </summary>
        /// <param name="dialogueName">Dialogue node/title to start (required)</param>
        /// <param name="yarnProjectFile">Asset path (only used if no project is loaded)</param>
        /// <param name="onCompleted">Callback when dialogue ends</param>
        /// <param name="autoUnloadOnComplete">Auto unload assets when dialogue completes</param>
        /// <returns>True if the dialogue ran to completion without an unexpected failure</returns>
        /// <remarks>
        /// 内部等待 <c>DialogueRunner.RunDialogue</c>，因此本方法在整段对话结束后才返回；
        /// 调用方通常用 <c>Forget()</c> 发起，不要用它做"已开始播放"的信号。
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

            // Use loaded project if available
            YarnProject project = _loadedProject;

            // If not loaded, load now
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

        /// <summary>
        /// Unloads the currently loaded YarnProject and releases resources.
        /// </summary>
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
        /// 幂等停止对话；窗口已销毁 / 对话未启动 / 已结束均安全返回。
        /// </summary>
        public async UniTask StopDialogueAsync(CancellationToken cancellationToken = default)
        {
            if (this == null || dialogueRunner == null)
            {
                return;
            }

            try
            {
                // 摘掉回调：Stop() 会让 RunDialogue 返回并走到 HandleDialogueCompleted，
                // 不清空会反向关闭本窗口造成重入。
                _onDialogueCompletedCallback = null;

                // Stop() 等待的 completion 由 DialogueRunner.HandleDialogueComplete 置位，
                // 而对话未运行时它会提前 return 不置位；必须先把这两种状态挡在外面，否则永久挂起。
                if (!_isDialogueActive || !dialogueRunner.IsDialogueRunning)
                {
                    CleanupDialogueState();
                    return;
                }

                // 有界等待兜底：即使 completion 因竞态未触发，也不让场景退出卡死。
                bool timedOut = await AwaitRunnerStopAsync()
                    .TimeoutWithoutException(TimeSpan.FromMilliseconds(StopTimeoutMs), DelayType.Realtime)
                    .AttachExternalCancellation(cancellationToken);

                if (timedOut)
                {
                    // TimeoutWithoutException 把超时、取消与包内异常统一折叠为 true。
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} 停止对话未在预期时间内完成（超时 / 取消 / 包内异常），跳过等待继续清理。");
                }

                // RunOptionsAsync 的取消清理在下一帧执行，Stop() 不等它；留出有界时间，
                // 避免窗口被 Destroy 后仍访问 OptionItem。
                await UniTask.Delay(CleanupDrainMs, DelayType.Realtime, cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // 场景退出取消：不阻断 OnFinalize。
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
        /// 只复位本地状态；真正的取消由 <see cref="StopDialogueAsync"/> 与 DialogueRunner 的
        /// CancelDialogue() 负责。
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
                    // RunDialogue 会一直等到整段对话结束（StopDialogueAsync 的取消也会让它返回），
                    // 这替代了 3.3 被移除的 onDialogueComplete 事件。
                    await dialogueRunner.RunDialogue(dialogueName);
                }
                catch (OperationCanceledException)
                {
                    // 停止对话或场景退出触发的取消是正常路径，收尾统一交给 HandleDialogueCompleted 判断。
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
        /// 对话正常结束后的收尾。取消导致 <see cref="DialogueRunner.RunDialogue"/> 提前返回时
        /// <see cref="_isDialogueActive"/> 已被 <see cref="StopDialogueAsync"/> 或
        /// <see cref="OnDestroy"/> 复位，这里直接跳过，避免重复回调与重复关窗。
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
                // 回调抛异常不能吃掉后续的清理与关窗：旧实现依赖 UnityEvent 吞异常，现在由这里兜住。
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

            // Auto unload if requested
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
            // 已经在关闭流程里（调用方自己关了）就不再发起第二次，否则 UIService 会报 joined close。
            if (State == UIWindowState.Closing || State == UIWindowState.Closed) return;

            uiService?.CloseAsync(UIWindowName.Dialogue).Forget();
        }

        #endregion
    }
}
