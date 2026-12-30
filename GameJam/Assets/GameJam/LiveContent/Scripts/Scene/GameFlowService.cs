using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.Logging;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.Runtime;
using UnityEngine.SceneManagement;

namespace GameJam.Scene
{
    /// <summary>
    /// Default <see cref="IGameFlow"/>. Delegates state transitions exclusively to SceneFlow and layers only
    /// project policies on top: per-call transition style overrides, pending notification clearing, and
    /// returning to a safe interactive Title scene after a mid-commit failure lands on the bare persistent scene.
    /// </summary>
    public sealed class GameFlowService : IGameFlow
    {
        private static readonly LogChannel Log = LogChannel.Create("GameJam.Flow");

        private readonly GameRuntime _runtime;
        private readonly SceneFlow _sceneFlow;
        private readonly GameBootstrapConfig _config;
        private readonly Dictionary<string, SceneTransitionStyle> _pendingStyleOverrides =
            new Dictionary<string, SceneTransitionStyle>(StringComparer.Ordinal);

        private bool _shuttingDown;
        private bool _bootstrapReleaseRequested;

        public GameFlowService(GameRuntime runtime)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            _sceneFlow = runtime.Environment.SceneFlow ?? throw new InvalidOperationException("SceneFlow is not constructed.");
            _config = runtime.BootstrapConfig;
        }

        public bool IsTransitioning => _sceneFlow.IsTransitioning;
        public string CurrentSceneID => _sceneFlow.CurrentStreamingSceneID;
        public bool IsShuttingDown => _shuttingDown;
        public SceneTransitionResult LastResult => _sceneFlow.LastResult;

        public event Action<SceneTransitionResult> TransitionFailed;

        public async UniTask<SceneTransitionResult> SwitchToAsync(
            string sceneID,
            SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default,
            CancellationToken cancellationToken = default)
        {
            return await SwitchInternalAsync(sceneID, transitionStyle, allowFallbackToTitle: true, cancellationToken);
        }

        public async UniTask<bool> StartGameAsync(SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, CancellationToken cancellationToken = default)
        {
            SceneTransitionResult result = await SwitchToAsync(_config.GameplaySceneID, transitionStyle, cancellationToken);
            return result.Status == SceneTransitionStatus.Succeeded;
        }

        public async UniTask<bool> ReturnToTitleAsync(SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, CancellationToken cancellationToken = default)
        {
            SceneTransitionResult result = await SwitchToAsync(_config.TitleSceneID, transitionStyle, cancellationToken);
            return result.Status == SceneTransitionStatus.Succeeded;
        }

        public UniTask RequestQuitAsync(CancellationToken cancellationToken = default)
        {
            if (_shuttingDown) return UniTask.CompletedTask;
            return _runtime.Environment.RequestQuitAsync(cancellationToken);
        }

        internal void MarkShuttingDown()
        {
            _shuttingDown = true;
            _pendingStyleOverrides.Clear();
        }

        internal SceneTransitionStyle ResolveTransitionStyle(string targetSceneID)
        {
            if (!string.IsNullOrWhiteSpace(targetSceneID)
                && _pendingStyleOverrides.TryGetValue(targetSceneID, out SceneTransitionStyle pending)
                && pending != SceneTransitionStyle.Default)
            {
                return pending;
            }

            if (_runtime.SceneCatalog.TryGet(targetSceneID, out GameSceneRoute route)
                && route.TransitionStyle != SceneTransitionStyle.Default)
            {
                return route.TransitionStyle;
            }

            return SceneTransitionStyle.Simple;
        }

        private void EnsureActiveSceneNotPersistent(ref global::UnityEngine.SceneManagement.Scene handoffScene)
        {
            if (!_runtime.Environment.PersistentScene.HasPersistentScene) return;

            global::UnityEngine.SceneManagement.Scene persistent = _runtime.Environment.PersistentScene.PersistentScene;
            global::UnityEngine.SceneManagement.Scene active = SceneManager.GetActiveScene();
            if (active != persistent) return;

            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                global::UnityEngine.SceneManagement.Scene candidate = SceneManager.GetSceneAt(i);
                if (candidate.isLoaded && candidate != persistent
                    && SceneManager.SetActiveScene(candidate))
                    return;
            }

            // No streaming scene is loaded (e.g. bare persistent scene after a failed recovery): use a transient
            // empty runtime scene only as an Active Scene handoff until SceneFlow loads the target. Never rendered.
            global::UnityEngine.SceneManagement.Scene handoff = SceneManager.CreateScene("GameJam.ActiveSceneHandoff");
            if (!SceneManager.SetActiveScene(handoff))
            {
                if (handoff.isLoaded) SceneManager.UnloadSceneAsync(handoff);
                throw new InvalidOperationException("Could not prepare non-persistent Active Scene handoff for SceneFlow.");
            }

            handoffScene = handoff;
        }

        private async UniTask<SceneTransitionResult> SwitchInternalAsync(
            string sceneID,
            SceneTransitionStyle transitionStyle,
            bool allowFallbackToTitle,
            CancellationToken cancellationToken)
        {
            if (_shuttingDown || _runtime.LifetimeToken.IsCancellationRequested)
                throw new OperationCanceledException(_runtime.LifetimeToken);

            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(sceneID))
                throw new ArgumentException("Scene ID must not be empty.", nameof(sceneID));

            if (transitionStyle != SceneTransitionStyle.Default)
                _pendingStyleOverrides[sceneID] = transitionStyle;

            SceneTransitionResult result;
            global::UnityEngine.SceneManagement.Scene handoffScene = default;
            try
            {
                if (_runtime.Notifications != null && _runtime.Notifications.ClearPendingOnSceneChange)
                    _runtime.Notifications.ClearPending();

                // SceneFlow commit step 1 always calls SetActiveScene(persistentScene). Unity returns false when that
                // scene is ALREADY active, so persistent must not be active when SwitchToAsync starts.
                EnsureActiveSceneNotPersistent(ref handoffScene);

                // Bind a DefaultSceneLifecycle for any known non-subscene route that has no custom lifecycle yet,
                // so adding a scene in GameBootstrapConfig routes works by configuration alone.
                _runtime.EnsureLifecycleForRoute(sceneID);

                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _runtime.LifetimeToken);
                result = await _sceneFlow.SwitchToAsync(sceneID, linkedCts.Token);
            }
            finally
            {
                _pendingStyleOverrides.Remove(sceneID);
                if (handoffScene.IsValid() && handoffScene.isLoaded)
                {
                    try
                    {
                        var unloadHandoff = SceneManager.UnloadSceneAsync(handoffScene);
                        if (unloadHandoff != null) await unloadHandoff.ToUniTask();
                    }
                    catch (Exception handoffException)
                    {
                        UnityEngine.Debug.LogException(handoffException);
                    }
                }
            }

            // Release Scene_Launch once the first StreamingScene is active (NEGame proven order: ensure -> switch -> release).
            if (result.Status == SceneTransitionStatus.Succeeded && !_bootstrapReleaseRequested)
            {
                _bootstrapReleaseRequested = true;
                await _runtime.Environment.ReleaseBootstrapSceneAsync();
            }

            if (result.Status == SceneTransitionStatus.Failed || result.Status == SceneTransitionStatus.ConcurrentTransition)
            {
                try { TransitionFailed?.Invoke(result); }
                catch (Exception callbackException) { Log.Warning($"TransitionFailed subscriber threw: {callbackException.Message}"); }
            }

            // SceneFlow rejects a commit-time transition only AFTER unloading the previous streaming scene on failures.
            // Land the player back on an interactive Title screen instead of leaving an empty persistent scene.
            if (allowFallbackToTitle
                && result.Status == SceneTransitionStatus.Failed
                && !_shuttingDown
                && string.IsNullOrEmpty(_sceneFlow.CurrentStreamingSceneID)
                && !string.Equals(sceneID, _config.TitleSceneID, StringComparison.Ordinal))
            {
                Log.Warning($"Transition to '{sceneID}' failed ({result.FailureCode}); recovering to '{_config.TitleSceneID}'.");
                await SwitchInternalAsync(_config.TitleSceneID, SceneTransitionStyle.Simple, allowFallbackToTitle: false, CancellationToken.None);
            }

            return result;
        }
    }
}
