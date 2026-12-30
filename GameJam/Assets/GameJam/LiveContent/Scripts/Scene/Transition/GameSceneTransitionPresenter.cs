using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.Logging;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.AssetManagement;
using GameJam.Runtime;
using UnityEngine;
using UnityStarter.UI;

namespace GameJam.Scene
{
    /// <summary>
    /// SceneFlow transition presenter over persistent UI overlay prefabs (Simple fade and GridWipe).
    /// No transition scenes and no navigation-framework transition handles are involved.
    /// Overlays live under a root hosted in the persistent scene and are instantiated once at startup, so
    /// showing a cover never stalls on a scene load and never relies on load timeouts to avoid hanging.
    ///
    /// Sorting policy: Simple and GridWipe are mutually exclusive styles of the same cover layer and share
    /// GameBootstrapConfig.TransitionSortingOrder (default 9000): above UIFramework's root Canvas (sortingOrder 0,
    /// all windows including FullScreenMovie inherit it via overrideSorting=false) and below debug consoles
    /// (IngameDebugConsole 10000, DebugSheetCanvas 10001) so diagnostic tools stay reachable during a loading stall.
    ///
    /// Input policy: ShowAsync acquires IInputPlayer.BlockInputScope; HideAsync/RecoverAsync/cancellation always
    /// dispose that scope and restore visual transparency in a finally block. Reveal animation failures are logged
    /// and swallowed rather than failing an otherwise healthy scene switch.
    /// </summary>
    public sealed class GameSceneTransitionPresenter : ISceneTransitionPresenter, IDisposable
    {
        private static readonly LogChannel Log = LogChannel.Create("GameJam.Transition");

        private readonly GameRuntime _runtime;
        private readonly Func<string, SceneTransitionStyle> _styleResolver;
        private readonly GameBootstrapConfig _config;
        private GameAssetScope _scope;
        private GameObject _overlayRoot;
        private SimpleTransitionDirectorBehaviour _simpleBehaviour;
        private GridWipeTransitionBehaviour _gridWipeBehaviour;
        private GameObject _simpleInstance;
        private GameObject _gridWipeInstance;

        private SceneTransitionStyle _activeStyle = SceneTransitionStyle.None;
        private bool _coverShown;
        private IDisposable _inputBlock;
        private bool _disposed;

        public GameSceneTransitionPresenter(GameRuntime runtime, Func<string, SceneTransitionStyle> styleResolver)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            _styleResolver = styleResolver ?? throw new ArgumentNullException(nameof(styleResolver));
            _config = runtime.BootstrapConfig;
        }

        public async UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            if (_scope != null) return;
            _scope = new GameAssetScope(_runtime.AssetPackage, "Transition", "Transition.Prefab", "SceneTransition");

            _overlayRoot = new GameObject("[SceneTransitions]");
            if (!_runtime.Environment.RootHost.TryRegister(_overlayRoot))
            {
                throw new InvalidOperationException("Transition overlay root could not be registered in SceneRootHost.");
            }

            _simpleInstance = await _scope.InstantiateAsync(_config.SimpleTransitionPrefab, _overlayRoot.transform, false, cancellationToken);
            _gridWipeInstance = await _scope.InstantiateAsync(_config.GridWipeTransitionPrefab, _overlayRoot.transform, false, cancellationToken);

            _simpleBehaviour = _simpleInstance != null ? _simpleInstance.GetComponentInChildren<SimpleTransitionDirectorBehaviour>(true) : null;
            _gridWipeBehaviour = _gridWipeInstance != null ? _gridWipeInstance.GetComponentInChildren<GridWipeTransitionBehaviour>(true) : null;

            if (_simpleBehaviour == null || _gridWipeBehaviour == null)
                throw new InvalidOperationException("Transition prefabs are missing SimpleTransitionDirectorBehaviour or GridWipeTransitionBehaviour.");

            ConfigureOverlayInstance(_simpleInstance, "Transition_Simple");
            ConfigureOverlayInstance(_gridWipeInstance, "GridWipeTransition");

            ForceClearCoverVisuals();
        }

        private void ConfigureOverlayInstance(GameObject instance, string cleanName)
        {
            if (instance == null) throw new InvalidOperationException($"Transition overlay instance '{cleanName}' failed to instantiate.");
            instance.name = cleanName;

            Canvas canvas = instance.GetComponentInChildren<Canvas>(true);
            if (canvas == null) throw new InvalidOperationException($"Transition overlay prefab '{cleanName}' has no Canvas in its hierarchy.");
            canvas.sortingOrder = _config.TransitionSortingOrder;
        }

        public async UniTask ShowAsync(string targetSceneID, CancellationToken cancellationToken)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameSceneTransitionPresenter));
            cancellationToken.ThrowIfCancellationRequested();

            _activeStyle = NormalizeStyle(_styleResolver(targetSceneID));
            if (_activeStyle == SceneTransitionStyle.None)
            {
                // Coverless transitions still clean up any stale state from a previous interrupted attempt.
                ForceClearCoverVisuals();
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            ResetVisualsForShow();

            if (_activeStyle == SceneTransitionStyle.Simple)
            {
                _simpleInstance.SetActive(true);
                _simpleBehaviour.InitTransitionData(_config.SimpleEnterDuration, _config.SimpleExitDuration);
                _simpleBehaviour.SetPorgressGroupVisibility(false);
                _simpleBehaviour.SetSpinnerVisibility(false);
            }
            else
            {
                _gridWipeInstance.SetActive(true);
                _gridWipeBehaviour.InitTransitionData(CreateGridWipeData());
            }

            // Mark cover active and lock input BEFORE awaiting the cover animation so cancellation/failure paths clean up.
            _coverShown = true;
            AcquireInputBlock();

            try
            {
                if (_activeStyle == SceneTransitionStyle.Simple)
                    await _simpleBehaviour.StartTransition(cancellationToken);
                else
                    await _gridWipeBehaviour.StartTransition(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Reset immediately to transparent; SceneFlow will also call HideAsync, which becomes a cheap no-op.
                ForceClearCoverVisuals();
                throw;
            }
            catch
            {
                ForceClearCoverVisuals();
                throw;
            }
        }

        public void ReportProgress(in SceneTransitionProgress progress)
        {
            if (_disposed || !_coverShown) return;
            float value = Mathf.Clamp01(progress.NormalizedProgress);

            if (_activeStyle == SceneTransitionStyle.Simple && _simpleBehaviour != null)
            {
                if (value > 0.001f && value < 1f) _simpleBehaviour.SetPorgressGroupVisibility(true);
                if (value >= 0.999f) _simpleBehaviour.SetPorgressGroupVisibility(false);
                if (_simpleBehaviour.ProgressSlider != null) _simpleBehaviour.ProgressSlider.value = value;
                if (_simpleBehaviour.ProgressText != null) _simpleBehaviour.ProgressText.text = value.ToString("P0");
            }
            else if (_activeStyle == SceneTransitionStyle.GridWipe && _gridWipeBehaviour != null)
            {
                ELoadingState state = value >= 0.999f ? ELoadingState.Loaded : ELoadingState.Loading;
                _gridWipeBehaviour.Report(new LoadingProgressData(state, value, string.Empty));
            }
        }

        /// <summary>Frame count when the last cover reveal (HideAsync) began; 0 until the first cover reveal.</summary>
        public int LastRevealStartFrame { get; private set; }

        public async UniTask HideAsync(CancellationToken cancellationToken)
        {
            await HideCoverInternalAsync();
        }

        public async UniTask RecoverAsync(SceneFailureCode failureCode, CancellationToken cancellationToken)
        {
            await HideCoverInternalAsync();
            if (failureCode != SceneFailureCode.None)
                Log.Error($"Scene transition recovered after failure: {failureCode}");
        }

        private async UniTask HideCoverInternalAsync()
        {
            if (!_coverShown)
            {
                ForceClearCoverVisuals();
                return;
            }

            LastRevealStartFrame = Time.frameCount;

            try
            {
                if (_activeStyle == SceneTransitionStyle.Simple && _simpleBehaviour != null)
                {
                    _simpleBehaviour.SetPorgressGroupVisibility(false);
                    _simpleBehaviour.SetSpinnerVisibility(false);
                    await _simpleBehaviour.EndTransition(CancellationToken.None);
                }
                else if (_activeStyle == SceneTransitionStyle.GridWipe && _gridWipeBehaviour != null)
                {
                    await _gridWipeBehaviour.EndTransition(CancellationToken.None);
                }
            }
            catch (Exception exception)
            {
                // Reveal is presentation-only. Never fail a successful scene transition because an animation glitched.
                Log.Warning($"Transition reveal animation failed; forcing clean cover state: {exception.Message}");
            }
            finally
            {
                ForceClearCoverVisuals();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ForceClearCoverVisuals();

            // Scope dispose releases instantiate handles (and their GameObjects) cleanly before destroying parent host.
            if (_scope != null)
            {
                _scope.Dispose();
                _scope = null;
            }

            if (_overlayRoot != null)
            {
                _runtime.Environment.RootHost.TryUnregister(_overlayRoot);
                if (_overlayRoot != null) UnityEngine.Object.Destroy(_overlayRoot);
                _overlayRoot = null;
            }

            _simpleInstance = null;
            _gridWipeInstance = null;
            _simpleBehaviour = null;
            _gridWipeBehaviour = null;
        }

        private void ForceClearCoverVisuals()
        {
            _coverShown = false;
            _activeStyle = SceneTransitionStyle.None;
            ReleaseInputBlock();

            if (_simpleBehaviour != null)
            {
                try
                {
                    _simpleBehaviour.InitTransitionData(0f, 0f);
                    _simpleBehaviour.SetPorgressGroupVisibility(false);
                    _simpleBehaviour.SetSpinnerVisibility(false);
                    if (_simpleBehaviour.CanvasGroup != null)
                    {
                        _simpleBehaviour.CanvasGroup.alpha = 0f;
                        _simpleBehaviour.CanvasGroup.interactable = false;
                        _simpleBehaviour.CanvasGroup.blocksRaycasts = false;
                    }
                }
                catch { }
            }

            if (_gridWipeBehaviour != null)
            {
                try
                {
                    var effect = _gridWipeBehaviour.GetComponentInChildren<UGUIGridWipeEffect>(true);
                    if (effect != null) effect.Progress = 1f;
                }
                catch { }
            }

            if (_simpleInstance != null) _simpleInstance.SetActive(false);
            if (_gridWipeInstance != null) _gridWipeInstance.SetActive(false);
        }

        private void ResetVisualsForShow()
        {
            if (_simpleBehaviour != null && _simpleBehaviour.CanvasGroup != null)
            {
                _simpleBehaviour.CanvasGroup.interactable = false;
                _simpleBehaviour.CanvasGroup.blocksRaycasts = true;
                _simpleBehaviour.CanvasGroup.alpha = 0f;
            }
        }

        private void AcquireInputBlock()
        {
            ReleaseInputBlock();
            IInputPlayer player = _runtime.Input != null ? _runtime.Input.GetInputPlayer(0) : null;
            _inputBlock = player != null ? player.BlockInputScope() : null;
        }

        private void ReleaseInputBlock()
        {
            if (_inputBlock == null) return;
            try { _inputBlock.Dispose(); }
            catch (Exception exception) { Log.Warning($"Input block scope release failed: {exception.Message}"); }
            _inputBlock = null;
        }

        private GridWipeTransitionData CreateGridWipeData()
        {
            return new GridWipeTransitionData(
                enterDuration: _config.GridWipeEnterDuration,
                exitDuration: _config.GridWipeExitDuration,
                loadingDelay: _config.GridWipeLoadingDelay,
                enterPattern: GridWipePattern.LeftToRight,
                exitPattern: GridWipePattern.Random,
                enterAnim: GridWipeTileAnim.Shrink,
                exitAnim: GridWipeTileAnim.ShrinkAndFade);
        }

        private static SceneTransitionStyle NormalizeStyle(SceneTransitionStyle style)
        {
            return style == SceneTransitionStyle.Default ? SceneTransitionStyle.Simple : style;
        }
    }
}
