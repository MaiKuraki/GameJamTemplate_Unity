using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.Logging;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.UIFramework.Runtime.Integrations;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.Runtime;
using UnityEngine;

namespace GameJam.UI
{
    /// <summary>
    /// Default <see cref="IGameUIService"/> over CycloneGames.UIFramework. The UIRoot GameObject itself is owned by
    /// the foundation host; this class owns the UIService session, navigation graph and context binder.
    /// </summary>
    public sealed class GameUIService : IGameUIService
    {
        private static readonly LogChannel Log = LogChannel.Create("GameJam.UI");

        private readonly IUIService _service;
        private readonly List<GameUIScope> _scopes = new List<GameUIScope>();
        private readonly Dictionary<string, GameUIScope> _windowOwners = new Dictionary<string, GameUIScope>(StringComparer.Ordinal);
        private readonly List<UIWindow> _activeScratch = new List<UIWindow>(16);
        private GameUIScope _activeSceneScope;
        private bool _disposed;

        private GameUIService(UIService service, UIRoot root)
        {
            UIWindowInputFocus.Clear();
            _service = service;
            Root = root;
        }

        public static GameUIService Create(IGameContext context, GameObject uiFrameworkRoot, IAssetPackage package, GameBootstrapConfig config)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (uiFrameworkRoot == null) throw new ArgumentNullException(nameof(uiFrameworkRoot));
            if (package == null) throw new ArgumentNullException(nameof(package));

            UIRoot root = uiFrameworkRoot.GetComponentInChildren<UIRoot>(true);
            if (root == null)
                throw new InvalidOperationException("UIFramework root does not contain a UIRoot component.");

            var assetProvider = new AssetManagementUIWindowAssetProvider(
                package,
                new GameUIConfigurationPathBuilder(config != null ? config.UIWindowLocationOverrides : null));

            var options = new UIServiceOptions
            {
                InitialWindowCapacity = 16,
                MaxActiveWindows = 64,
                MaxInstantiatesPerFrame = 4,
                DefaultAssetLoadContext = GameJam.AssetManagement.GameJamAssetRuntimeLabels.CreateDefaultUIAssetLoadContext(),
                NavigationService = new UINavigationService(16),
            };

            IUIWindowBinder[] binders = { new GameWindowContextBinder(context) };
            var service = new UIService(root, assetProvider: assetProvider, options: options, binders: binders);
            return new GameUIService(service, root);
        }

        public IUIService Service => _service;
        public UIRoot Root { get; }
        public bool IsInitialized => !_disposed && _service != null && !_service.IsDisposed;

        public UniTask<UIWindow> OpenAsync(string windowID, object context = null, string openerID = null, CancellationToken cancellationToken = default)
        {
            return OpenCoreAsync(windowID, context, openerID, null, cancellationToken);
        }

        private UniTask<UIWindow> OpenCoreAsync(string windowID, object context, string openerID, GameUIScope requestedScope, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(windowID)) throw new ArgumentException("Window ID must not be empty.", nameof(windowID));
            cancellationToken.ThrowIfCancellationRequested();

            if (requestedScope != null && requestedScope.IsDisposed)
                throw new ObjectDisposedException(nameof(GameUIScope), $"UI scope '{requestedScope.ScopeID}' is disposed.");

            if (TryGetReusableWindow(windowID, out UIWindow existing))
            {
                if (!existing.IsVisibilityRequested) existing.SetVisible(true);
                if (existing is GameJamUIWindow gameWindow) gameWindow.OnReuseWithContext(context);
                return UniTask.FromResult(existing);
            }

            return OpenInternalAsync(windowID, context, openerID, requestedScope, cancellationToken);
        }

        private async UniTask<UIWindow> OpenInternalAsync(string windowID, object context, string openerID, GameUIScope requestedScope, CancellationToken cancellationToken)
        {
            // Ownership is decided by the scope captured at open start, never re-read from the next scene's scope.
            GameUIScope scopeAtStart = requestedScope ?? _activeSceneScope;

            // Window lifetime belongs to UIScope. Passing sceneBoundOverride = false prevents UIFramework's
            // ActiveSceneChanged handler from closing windows when SceneFlow activates the persistent scene.
            var options = new UIOpenOptions(openerID, context, sceneBoundOverride: false);

            UIWindow window;
            try
            {
                window = await _service.OpenAsync(windowID, options, cancellationToken);
                await UniTask.SwitchToMainThread();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // IUIService cancellation only detaches the caller wait; close explicitly so the session cannot finish unowned.
                await CloseWindowSilentlyAsync(windowID);
                throw;
            }

            if (window == null) return null;

            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                await CloseWindowSilentlyAsync(windowID);
                if (cancellationToken.IsCancellationRequested)
                    throw new OperationCanceledException(cancellationToken);
                return null;
            }

            // Windows declaring CloseOnSceneExit = false stay global and are never owned by a scene scope.
            if (scopeAtStart != null && scopeAtStart.IsSceneScope && !ShouldCloseOnSceneExit(window))
                scopeAtStart = null;

            if (scopeAtStart == null) return window;

            bool scopeAlive = !scopeAtStart.IsDisposed
                && (!scopeAtStart.IsSceneScope || ReferenceEquals(_activeSceneScope, scopeAtStart));
            bool windowAlive = window.State != UIWindowState.Closed && window.State != UIWindowState.Closing;
            if (scopeAlive && windowAlive)
            {
                TrackWindow(scopeAtStart, windowID);
                return window;
            }

            // Late completion for an exited scene or disposed scope: close instead of leaking into the next scene.
            await CloseWindowSilentlyAsync(windowID);
            return null;
        }

        public async UniTask<bool> CloseAsync(string windowID, ChildClosePolicy childPolicy = ChildClosePolicy.Cascade, CancellationToken cancellationToken = default)
        {
            if (_disposed || string.IsNullOrWhiteSpace(windowID)) return false;
            try
            {
                return await _service.CloseAsync(windowID, childPolicy, cancellationToken);
            }
            finally
            {
                UntrackWindow(windowID);
            }
        }

        public bool TryGetWindow(string windowID, out UIWindow window)
        {
            window = null;
            if (_disposed || string.IsNullOrWhiteSpace(windowID)) return false;
            return _service.TryGetWindow(windowID, out window);
        }

        public async UniTask<bool> NavigateBackAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();

            UIWindow candidate = ResolveBackCandidate();
            if (candidate == null) return false;

            if (candidate is IGameBackHandler handler && handler.HandleBack()) return true;

            // Cascade closes children owned by this menu as well; underlying open windows survive.
            return await CloseAsync(candidate.WindowId, ChildClosePolicy.Cascade, cancellationToken);
        }

        public UniTask<UIWindow> OpenConfirmationAsync(ConfirmationRequest request, string windowID = null, CancellationToken cancellationToken = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            string id = string.IsNullOrWhiteSpace(windowID) ? UIWindowName.TwoStepConfirmationOverlayMenu : windowID;
            string opener = UIWindowInputFocus.Top != null ? UIWindowInputFocus.Top.WindowId : null;
            return OpenAsync(id, request, opener, cancellationToken);
        }

        public IGameUIScope CreateScope(string scopeID)
        {
            ThrowIfDisposed();
            var scope = new GameUIScope(this, scopeID);
            _scopes.Add(scope);
            return scope;
        }

        public async UniTask ShutdownAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed) return;

            for (int i = 0; i < _scopes.Count; i++)
                _scopes[i].DisposeFromOwner();
            _scopes.Clear();
            _windowOwners.Clear();
            _activeSceneScope = null;

            try
            {
                if (!_service.IsDisposed)
                    await _service.ShutdownAsync(UIShutdownMode.Immediate, cancellationToken);
            }
            catch (Exception exception)
            {
                Log.Warning($"UIService ShutdownAsync reported: {exception.Message}");
            }
            finally
            {
                DisposeService();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _activeSceneScope = null;
            for (int i = 0; i < _scopes.Count; i++)
                _scopes[i].DisposeFromOwner();
            _scopes.Clear();
            _windowOwners.Clear();
            DisposeService();
        }

        internal void AttachSceneScope(IGameUIScope scope)
        {
            if (scope is GameUIScope concrete && !concrete.IsDisposed)
            {
                concrete.IsSceneScope = true;
                _activeSceneScope = concrete;
            }
        }

        internal void DetachSceneScope(IGameUIScope scope)
        {
            if (scope is GameUIScope concrete && ReferenceEquals(_activeSceneScope, concrete))
                _activeSceneScope = null;
        }

        private bool TryGetReusableWindow(string windowID, out UIWindow window)
        {
            if (_service.TryGetWindow(windowID, out window)
                && window != null
                && window.State != UIWindowState.Closed
                && window.State != UIWindowState.Closing)
                return true;

            window = null;
            return false;
        }

        private async UniTask CloseWindowSilentlyAsync(string windowID)
        {
            UntrackWindow(windowID);
            if (_service == null || _service.IsDisposed) return;

            try
            {
                await _service.CloseAsync(windowID, ChildClosePolicy.Cascade, CancellationToken.None);
            }
            catch (Exception exception)
            {
                Log.Warning($"Failed to close unowned UI window '{windowID}': {exception.Message}");
            }
        }

        private void TrackWindow(GameUIScope scope, string windowID)
        {
            if (scope == null || scope.IsDisposed || string.IsNullOrWhiteSpace(windowID)) return;

            if (_windowOwners.TryGetValue(windowID, out GameUIScope currentOwner))
            {
                if (ReferenceEquals(currentOwner, scope)) return;
                currentOwner.RemoveTracked(windowID);
            }

            _windowOwners[windowID] = scope;
            scope.AddTracked(windowID);
        }

        private void UntrackWindow(string windowID)
        {
            if (!_windowOwners.TryGetValue(windowID, out GameUIScope owner)) return;
            _windowOwners.Remove(windowID);
            owner.RemoveTracked(windowID);
        }

        private void DisposeService()
        {
            if (_disposed) return;
            _disposed = true;
            UIWindowInputFocus.Clear();
            if (_service != null && !_service.IsDisposed) _service.Dispose();
        }

        private UIWindow ResolveBackCandidate()
        {
            UIWindow focused = UIWindowInputFocus.Top;
            if (IsEligibleForBack(focused)) return focused;

            string currentID = _service.NavigationService?.CurrentWindow;
            if (!string.IsNullOrEmpty(currentID) && _service.TryGetWindow(currentID, out UIWindow current) && IsEligibleForBack(current))
                return current;

            _activeScratch.Clear();
            _service.CopyActiveWindows(_activeScratch);
            UIWindow best = null;
            int bestOrder = int.MinValue;
            for (int i = 0; i < _activeScratch.Count; i++)
            {
                UIWindow candidate = _activeScratch[i];
                if (!IsEligibleForBack(candidate)) continue;
                int order = VisualOrder(candidate);
                if (order >= bestOrder)
                {
                    bestOrder = order;
                    best = candidate;
                }
            }

            _activeScratch.Clear();
            return best;
        }

        private static bool IsEligibleForBack(UIWindow window)
        {
            if (window == null || !window.IsVisibilityRequested) return false;
            if (window.State != UIWindowState.Open) return false;
            return window is not IGameWindowPolicy policy || policy.SupportsBack;
        }

        private static bool ShouldCloseOnSceneExit(UIWindow window)
        {
            return window is not IGameWindowPolicy policy || policy.CloseOnSceneExit;
        }

        private static int VisualOrder(UIWindow window)
        {
            Transform t = window.transform;
            Transform parent = t.parent;
            int layerOrder = parent != null ? parent.GetSiblingIndex() : 0;
            int sibling = t.GetSiblingIndex();
            return layerOrder * 1000 + sibling;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameUIService));
        }

        private sealed class GameUIScope : IGameUIScope
        {
            private readonly GameUIService _owner;
            private readonly List<string> _order = new List<string>();
            private readonly HashSet<string> _tracked = new HashSet<string>(StringComparer.Ordinal);
            private bool _disposed;

            public GameUIScope(GameUIService owner, string scopeID)
            {
                _owner = owner;
                ScopeID = scopeID ?? string.Empty;
            }

            public string ScopeID { get; }
            public bool IsDisposed => _disposed;
            public bool IsSceneScope { get; set; }

            public UniTask<UIWindow> OpenAsync(string windowID, object context = null, string openerID = null, CancellationToken cancellationToken = default)
            {
                return _owner.OpenCoreAsync(windowID, context, openerID, this, cancellationToken);
            }

            public UniTask<bool> CloseAsync(string windowID, ChildClosePolicy childPolicy = ChildClosePolicy.Cascade, CancellationToken cancellationToken = default)
            {
                if (_disposed || string.IsNullOrWhiteSpace(windowID)) return UniTask.FromResult(false);
                return _owner.CloseAsync(windowID, childPolicy, cancellationToken);
            }

            public UniTask CloseAllAsync(CancellationToken cancellationToken = default)
            {
                if (_disposed) return UniTask.CompletedTask;
                return CloseAllCoreAsync(cancellationToken);
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (ReferenceEquals(_owner._activeSceneScope, this)) _owner._activeSceneScope = null;
                _owner._scopes.Remove(this);

                UniTask closeTask = CloseAllCoreAsync(CancellationToken.None);
                closeTask.Forget(exception => Log.Warning($"UI scope '{ScopeID}' dispose close failed: {exception.Message}"));
            }

            internal void AddTracked(string windowID)
            {
                if (_disposed || string.IsNullOrWhiteSpace(windowID)) return;
                if (_tracked.Add(windowID)) _order.Add(windowID);
            }

            internal void RemoveTracked(string windowID)
            {
                if (!_tracked.Remove(windowID)) return;
                _order.Remove(windowID);
            }

            private async UniTask CloseAllCoreAsync(CancellationToken cancellationToken)
            {
                // Snapshot before the first await because each CloseAsync untracks its own ID from _order.
                string[] windowIDs = _order.ToArray();
                for (int i = windowIDs.Length - 1; i >= 0; i--)
                {
                    string id = windowIDs[i];
                    try
                    {
                        await _owner.CloseAsync(id, ChildClosePolicy.Cascade, cancellationToken);
                    }
                    catch (Exception exception)
                    {
                        Log.Warning($"UI scope '{ScopeID}' failed to close '{id}': {exception.Message}");
                    }
                }

                _tracked.Clear();
                _order.Clear();
            }

            internal void DisposeFromOwner()
            {
                if (_disposed) return;
                _disposed = true;
                _tracked.Clear();
                _order.Clear();
            }
        }
    }
}
