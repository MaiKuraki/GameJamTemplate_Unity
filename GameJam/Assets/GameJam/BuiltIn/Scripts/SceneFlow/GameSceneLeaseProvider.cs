using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.SceneManagement.Integrations.AssetManagement;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace GameJam.AOT
{
    /// <summary>
    /// Maps logical Scene IDs from <see cref="GameSceneCatalog"/> to asset locations and metadata labels,
    /// then delegates loading to <see cref="AssetManagementSceneLeaseProvider"/> (Additive, provider-side activation).
    /// Unknown IDs pass through unchanged as raw provider locations, keeping ad-hoc SubScenes open to custom callers.
    /// </summary>
    public sealed class GameSceneLeaseProvider : ISceneLeaseProvider
    {
        private readonly GameSceneCatalog _catalog;
        private readonly AssetManagementSceneLeaseProvider _inner;

        public GameSceneLeaseProvider(IAssetSceneLoader sceneLoader, GameSceneCatalog catalog)
        {
            if (sceneLoader == null) throw new System.ArgumentNullException(nameof(sceneLoader));
            _catalog = catalog ?? throw new System.ArgumentNullException(nameof(catalog));
            _inner = new AssetManagementSceneLeaseProvider(sceneLoader, progressSink: null);
        }

        public async UniTask<ISceneLease> LoadAsync(SceneLoadRequest request, CancellationToken cancellationToken)
        {
            if (_catalog.TryGet(request.SceneID, out GameSceneRoute route))
            {
                var mapped = new SceneLoadRequest(
                    route.Scene.Location,
                    string.IsNullOrWhiteSpace(request.Bucket) ? route.Bucket : request.Bucket,
                    string.IsNullOrWhiteSpace(request.Tag) ? route.Tag : request.Tag,
                    string.IsNullOrWhiteSpace(request.Owner) ? route.Owner : request.Owner);
                ISceneLease lease = await _inner.LoadAsync(mapped, cancellationToken);
                return new MappedSceneLease(request.SceneID, lease);
            }

            return await _inner.LoadAsync(request, cancellationToken);
        }

        private sealed class MappedSceneLease : ISceneLease
        {
            private readonly ISceneLease _innerLease;

            public MappedSceneLease(string sceneID, ISceneLease innerLease)
            {
                SceneID = sceneID;
                _innerLease = innerLease;
            }

            public string SceneID { get; }
            public Scene Scene => _innerLease.Scene;
            public bool IsLoaded => _innerLease.IsLoaded;

            public UniTask UnloadAsync(CancellationToken cancellationToken)
            {
                return _innerLease.UnloadAsync(cancellationToken);
            }
        }
    }
}
