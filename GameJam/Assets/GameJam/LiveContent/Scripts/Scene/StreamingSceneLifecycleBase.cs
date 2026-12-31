using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AssetManagement;
using GameJam.Rendering;
using GameJam.Runtime;
using GameJam.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameJam.Scene
{
    /// <summary>
    /// Base for pure C# StreamingScene lifecycles registered with ISceneLifecycleBinder.
    ///
    /// Contract with SceneFlow:
    /// - OnInitializeAsync runs AFTER SceneFlow activates the new StreamingScene and BEFORE HideAsync (cover is up).
    ///   Open primary scene windows here so the cover lifts only when UI is ready. SubScenes load here additively.
    /// - OnEnterAsync runs AFTER HideAsync. Start playback, dialogue progression or scene timers here.
    ///   NEVER call SceneFlow.SwitchToAsync inside either hook (flow is still in Commit and rejects re-entry).
    /// - OnExitAsync runs BEFORE SceneFlow unloads the StreamingScene lease. Stop World/domain work and unload all
    ///   SubScene leases here in reverse order.
    /// - OnFinalizeAsync runs AFTER StreamingScene unload and also runs on failure recovery for partially initialized
    ///   scenes. Cleanup is split into per-resource idempotent phases so a failure in one phase never abandons the rest.
    /// </summary>
    public abstract class StreamingSceneLifecycleBase : ISceneLifecycle
    {
        protected readonly GameRuntime Runtime;
        protected IGameContext Context => Runtime;

        public string SceneID { get; }
        protected global::UnityEngine.SceneManagement.Scene OwnerScene { get; private set; }
        protected IGameUIScope UIScope { get; private set; }
        protected IGameAssetScope AssetScope { get; private set; }
        protected IReadOnlyList<ISceneLease> SubSceneLeases => _subScenes;
        protected CancellationToken SceneLifetimeToken => _sceneCts != null ? _sceneCts.Token : CancellationToken.None;

        private readonly List<ISceneLease> _subScenes = new List<ISceneLease>();
        private CancellationTokenSource _sceneCts;
        private ISceneTransitionProgressSink _progressSink;

        private bool _domainExitDone;
        private bool _uiClosed;
        private bool _lightingCleared;
        private bool _subScenesReleased;
        private bool _assetScopeDisposed;
        private bool _postCleanupDone;

        protected StreamingSceneLifecycleBase(GameRuntime runtime, string sceneID)
        {
            Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            if (string.IsNullOrWhiteSpace(sceneID))
                throw new ArgumentException("Scene ID must not be empty.", nameof(sceneID));
            SceneID = sceneID;
        }

        public async UniTask OnInitializeAsync(ISceneLease lease, ISceneTransitionProgressSink progress, CancellationToken cancellationToken)
        {
            if (lease == null) throw new ArgumentNullException(nameof(lease));
            if (!lease.Scene.IsValid() || !lease.Scene.isLoaded)
                throw new InvalidOperationException($"StreamingScene '{SceneID}' lease is not loaded.");

            ResetActivationFlags(lease.Scene, progress);
            _sceneCts?.Dispose();
            _sceneCts = CancellationTokenSource.CreateLinkedTokenSource(Runtime.LifetimeToken);

            UIScope = Context.UI.CreateScope(SceneID);
            if (Context.UI is GameUIService sceneUIService) sceneUIService.AttachSceneScope(UIScope);
            AssetScope = Context.CreateAssetScope("Scene." + SceneID, tag: "Scene.Asset", owner: "Lifecycle." + SceneID);

            try
            {
                ReportProgress(0.05f);

                IReadOnlyList<string> subSceneIDs = null;
                if (Context.SceneCatalog.TryGet(SceneID, out GameJam.AOT.GameSceneRoute route))
                {
                    subSceneIDs = route.SubSceneIDs;
                }

                int subCount = subSceneIDs != null ? subSceneIDs.Count : 0;
                for (int i = 0; i < subCount; i++)
                {
                    string subID = subSceneIDs[i];
                    if (string.IsNullOrWhiteSpace(subID)) continue;

                    // Request carries logical sub-scene ID; GameSceneLeaseProvider resolves location and bucket labels.
                    ISceneLease subLease = await Context.SceneLeases.LoadAsync(new SceneLoadRequest(subID), SceneLifetimeToken);
                    if (subLease == null)
                        throw new InvalidOperationException($"SubScene lease load returned null for '{subID}'.");

                    _subScenes.Add(subLease);
                    float fraction = subCount > 0 ? (i + 1f) / subCount : 1f;
                    ReportProgress(Mathf.Lerp(0.05f, 0.4f, fraction));
                }

                if (routePreloadsAvailable(out IReadOnlyList<string> preloads))
                {
                    for (int i = 0; i < preloads.Count; i++)
                    {
                        if (string.IsNullOrWhiteSpace(preloads[i])) continue;
                        await AssetScope.LoadAsync<UnityEngine.Object>(preloads[i], SceneLifetimeToken);
                    }
                }

                ReportProgress(0.5f);
                await ApplySceneLightingAsync(SceneLifetimeToken);
                await OnInitializeSceneAsync(lease, SceneLifetimeToken);
                ReportProgress(1f);
            }
            catch
            {
                // Clean partial resources BEFORE SceneFlow unloads the main streaming scene lease.
                try { await CleanupCoreAsync(); }
                catch (Exception cleanupException) { Debug.LogException(cleanupException); }
                throw;
            }
        }

        public async UniTask OnEnterAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            await OnEnterSceneAsync(lease, SceneLifetimeToken);
        }

        public UniTask OnExitAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            return CleanupCoreAsync();
        }

        public UniTask OnFinalizeAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            return CleanupCoreAsync();
        }

        public async UniTask ShutdownLifecycleAsync()
        {
            _sceneCts?.Cancel();
            await CleanupCoreAsync();
        }

        public void DisposeResourcesSync()
        {
            _sceneCts?.Cancel();
            try { OnExitSceneSync(); }
            catch (Exception exception) { Debug.LogException(exception); }

            // Detach from the service first so closing callbacks cannot push new windows into a closing scope.
            if (Context.UI is GameUIService closingUIService) closingUIService.DetachSceneScope(UIScope);
            UIScope = null;

            if (!_subScenesReleased)
            {
                List<ISceneLease> pending = TakeSubScenes();
                for (int i = 0; i < pending.Count; i++)
                {
                    ISceneLease lease = pending[i];
                    if (lease == null) continue;
                    try { lease.UnloadAsync(CancellationToken.None).Forget(); }
                    catch (Exception exception) { Debug.LogException(exception); }
                }
                _subScenesReleased = true;
            }

            if (!_assetScopeDisposed)
            {
                IGameAssetScope scope = AssetScope;
                AssetScope = null;
                try { scope?.Dispose(); } catch (Exception exception) { Debug.LogException(exception); }
                _assetScopeDisposed = true;
            }

            try { OnSceneCleanupCompleted(); } catch (Exception exception) { Debug.LogException(exception); }
            _postCleanupDone = true;
            OwnerScene = default;
        }

        protected virtual UniTask OnInitializeSceneAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            return UniTask.CompletedTask;
        }

        protected virtual UniTask OnEnterSceneAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            return UniTask.CompletedTask;
        }

        protected virtual UniTask OnExitSceneAsync(global::UnityEngine.SceneManagement.Scene scene, CancellationToken cancellationToken)
        {
            return UniTask.CompletedTask;
        }

        protected virtual void OnExitSceneSync()
        {
        }

        protected virtual void OnSceneCleanupCompleted()
        {
        }

        protected void ReportProgress(float normalized)
        {
            _progressSink?.Report(new SceneTransitionProgress(SceneID, SceneFlowState.Commit, Mathf.Clamp01(normalized)));
        }

        private async UniTask ApplySceneLightingAsync(CancellationToken cancellationToken)
        {
            if (Context.Lighting == null) return;

            SceneLightingContext lightingContext =
                SceneObjectQuery.FindInSubScenes<SceneLightingContext>(SubSceneLeases, includeInactive: true);
            if (lightingContext == null)
                lightingContext = SceneObjectQuery.FindInScene<SceneLightingContext>(OwnerScene, includeInactive: true);

            if (lightingContext == null || !lightingContext.PresetRef.IsValid) return;
            await Context.Lighting.SetScenePresetAsync(
                lightingContext.PresetRef,
                this,
                lightingContext.BlendDurationSeconds,
                cancellationToken);
        }

        private async UniTask CleanupCoreAsync()
        {
            _sceneCts?.Cancel();

            if (!_domainExitDone)
            {
                try { await OnExitSceneAsync(OwnerScene, CancellationToken.None); }
                catch (Exception exception) { Debug.LogException(exception); }
                _domainExitDone = true;
            }

            if (!_lightingCleared)
            {
                if (Context.Lighting != null)
                {
                    try { await Context.Lighting.ClearScenePresetAsync(this, 0f, CancellationToken.None); }
                    catch (Exception exception) { Debug.LogException(exception); }
                }
                _lightingCleared = true;
            }

            if (!_uiClosed)
            {
                IGameUIScope scope = UIScope;
                UIScope = null;
                // Detach first so any window open callbacks triggered during shutdown cannot re-enter this scope.
                if (Context.UI is GameUIService closingUIService) closingUIService.DetachSceneScope(scope);
                if (scope != null)
                {
                    try { await scope.CloseAllAsync(CancellationToken.None); }
                    catch (Exception exception) { Debug.LogException(exception); }
                    scope.Dispose();
                }
                _uiClosed = true;
            }

            if (!_subScenesReleased)
            {
                // Take ownership of the list up front so a concurrent/repeated call cannot double-unload a lease.
                List<ISceneLease> pending = TakeSubScenes();
                for (int i = 0; i < pending.Count; i++)
                {
                    ISceneLease sub = pending[i];
                    if (sub == null) continue;
                    try
                    {
                        if (sub.IsLoaded) await sub.UnloadAsync(CancellationToken.None);
                    }
                    catch (Exception exception)
                    {
                        Debug.LogWarning($"[StreamingSceneLifecycleBase] SubScene '{sub.SceneID}' unload failed: {exception.Message}");
                    }
                }
                _subScenesReleased = true;
            }

            if (!_assetScopeDisposed)
            {
                IGameAssetScope scope = AssetScope;
                AssetScope = null;
                try { scope?.Dispose(); }
                catch (Exception exception) { Debug.LogException(exception); }
                _assetScopeDisposed = true;
            }

            if (!_postCleanupDone)
            {
                try { OnSceneCleanupCompleted(); }
                catch (Exception exception) { Debug.LogException(exception); }
                _postCleanupDone = true;
            }
        }

        private List<ISceneLease> TakeSubScenes()
        {
            var list = new List<ISceneLease>(_subScenes.Count);
            for (int i = _subScenes.Count - 1; i >= 0; i--)
                list.Add(_subScenes[i]);
            _subScenes.Clear();
            return list;
        }

        private bool routePreloadsAvailable(out IReadOnlyList<string> preloads)
        {
            if (Context.SceneCatalog.TryGet(SceneID, out GameJam.AOT.GameSceneRoute route))
            {
                preloads = route.PreloadLocations;
                return preloads != null && preloads.Count > 0;
            }

            preloads = null;
            return false;
        }

        private void ResetActivationFlags(global::UnityEngine.SceneManagement.Scene scene, ISceneTransitionProgressSink progress)
        {
            OwnerScene = scene;
            _progressSink = progress;
            _domainExitDone = false;
            _uiClosed = false;
            _lightingCleared = false;
            _subScenesReleased = false;
            _assetScopeDisposed = false;
            _postCleanupDone = false;
            _subScenes.Clear();
        }
    }
}
