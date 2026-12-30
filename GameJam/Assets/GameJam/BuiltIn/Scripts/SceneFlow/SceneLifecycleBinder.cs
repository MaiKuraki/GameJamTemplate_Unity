using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Bridge;

namespace GameJam.AOT
{
    /// <summary>
    /// Bridges hot-domain lifecycle bindings onto the package registry, which forbids replacing an entry.
    /// Each scene ID gets one delegating slot registered once; hot code fills and clears that slot, so teardown
    /// never leaves a registry entry pointing at a disposed runtime. Unbound OnInitialize fails closed, while
    /// OnExit/OnFinalize tolerate an unbound slot so cleanup after hot teardown never throws.
    /// </summary>
    public sealed class SceneLifecycleBinder : ISceneLifecycleBinder
    {
        private readonly SceneLifecycleRegistry _registry;
        private readonly Dictionary<string, DelegateSceneLifecycle> _slots =
            new Dictionary<string, DelegateSceneLifecycle>(StringComparer.Ordinal);

        public SceneLifecycleBinder(SceneLifecycleRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        public void BindSceneLifecycle(string sceneID, ISceneLifecycle lifecycle)
        {
            if (string.IsNullOrWhiteSpace(sceneID))
                throw new ArgumentException("Scene ID must not be empty.", nameof(sceneID));
            if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));

            EnsureSlot(sceneID).Bind(lifecycle);
        }

        public void UnbindSceneLifecycle(string sceneID, ISceneLifecycle lifecycle)
        {
            if (string.IsNullOrWhiteSpace(sceneID)) return;
            if (_slots.TryGetValue(sceneID, out DelegateSceneLifecycle slot))
                slot.Unbind(lifecycle);
        }

        private DelegateSceneLifecycle EnsureSlot(string sceneID)
        {
            if (_slots.TryGetValue(sceneID, out DelegateSceneLifecycle slot)) return slot;

            slot = new DelegateSceneLifecycle(sceneID);
            if (!_registry.Register(sceneID, slot))
                throw new InvalidOperationException($"Scene lifecycle slot is already registered outside the binder: {sceneID}");

            _slots.Add(sceneID, slot);
            return slot;
        }

        private sealed class DelegateSceneLifecycle : ISceneLifecycle
        {
            private readonly string _sceneID;
            private ISceneLifecycle _current;

            public DelegateSceneLifecycle(string sceneID)
            {
                _sceneID = sceneID;
            }

            public void Bind(ISceneLifecycle lifecycle)
            {
                if (_current != null && !ReferenceEquals(_current, lifecycle))
                    throw new InvalidOperationException($"A different scene lifecycle is already bound for '{_sceneID}'.");
                _current = lifecycle;
            }

            public void Unbind(ISceneLifecycle lifecycle)
            {
                if (ReferenceEquals(_current, lifecycle)) _current = null;
            }

            public UniTask OnInitializeAsync(ISceneLease lease, ISceneTransitionProgressSink progress, CancellationToken cancellationToken)
            {
                ISceneLifecycle target = _current
                    ?? throw new InvalidOperationException($"No scene lifecycle is bound for scene '{_sceneID}'.");
                return target.OnInitializeAsync(lease, progress, cancellationToken);
            }

            public UniTask OnEnterAsync(ISceneLease lease, CancellationToken cancellationToken)
            {
                return _current != null ? _current.OnEnterAsync(lease, cancellationToken) : UniTask.CompletedTask;
            }

            public UniTask OnExitAsync(ISceneLease lease, CancellationToken cancellationToken)
            {
                return _current != null ? _current.OnExitAsync(lease, cancellationToken) : UniTask.CompletedTask;
            }

            public UniTask OnFinalizeAsync(ISceneLease lease, CancellationToken cancellationToken)
            {
                return _current != null ? _current.OnFinalizeAsync(lease, cancellationToken) : UniTask.CompletedTask;
            }
        }
    }
}
