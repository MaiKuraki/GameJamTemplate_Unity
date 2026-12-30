using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameJam.AssetManagement
{
    /// <summary>
    /// Explicit ownership boundary for a group of asset leases and prefab instance leases.
    /// Disposing the scope releases instances first and asset handles second in reverse acquisition order,
    /// then evicts idle (RefCount == 0) cache entries belonging to its bucket hierarchy.
    /// Callers may read returned assets while the scope is alive, but must not dispose the returned handle
    /// individually and must not retain references past scope disposal.
    /// </summary>
    public interface IGameAssetScope : IDisposable
    {
        string Name { get; }
        AssetBucketScope Bucket { get; }
        bool IsDisposed { get; }

        UniTask<IAssetHandle<T>> LoadAsync<T>(AssetRef<T> assetRef, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object;

        UniTask<IAssetHandle<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object;

        UniTask<GameObject> InstantiateAsync(
            AssetRef<GameObject> prefabRef,
            Transform parent = null,
            bool worldPositionStays = false,
            CancellationToken cancellationToken = default);

        UniTask<GameObject> InstantiateAsync(
            string prefabLocation,
            Transform parent = null,
            bool worldPositionStays = false,
            CancellationToken cancellationToken = default);

        void ClearIdleCache();
    }
}
