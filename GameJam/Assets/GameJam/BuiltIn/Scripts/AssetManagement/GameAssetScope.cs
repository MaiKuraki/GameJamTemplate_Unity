using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameJam.AssetManagement
{
    /// <summary>
    /// Default <see cref="IGameAssetScope"/> implementation over an <see cref="IAssetPackage"/>.
    /// All methods run on the Unity main thread. Prefab instances are instantiated through
    /// <see cref="IAssetPackage.InstantiateAsync"/> so provider instance handles are released with the scope.
    /// </summary>
    public sealed class GameAssetScope : IGameAssetScope
    {
        private readonly IAssetPackage _package;
        private readonly AssetBucketScope _bucket;
        private readonly List<IInstantiateHandle> _instances = new List<IInstantiateHandle>();
        private readonly List<IDisposable> _handles = new List<IDisposable>();
        private bool _disposed;

        public GameAssetScope(IAssetPackage package, string bucket, string tag = null, string owner = null)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            if (string.IsNullOrWhiteSpace(bucket))
                throw new ArgumentException("Asset scope bucket must not be empty.", nameof(bucket));

            _bucket = package.CreateBucketScope(bucket, tag, owner ?? bucket);
            Name = bucket;
        }

        public string Name { get; }
        public AssetBucketScope Bucket => _bucket;
        public bool IsDisposed => _disposed;

        public UniTask<IAssetHandle<T>> LoadAsync<T>(AssetRef<T> assetRef, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object
        {
            return LoadAsync<T>(assetRef.Location, cancellationToken);
        }

        public async UniTask<IAssetHandle<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(location))
                throw new ArgumentException("Asset location must not be empty.", nameof(location));

            IAssetHandle<T> handle = _package.LoadAssetAsync<T>(
                location,
                _bucket.Bucket,
                _bucket.Tag,
                _bucket.Owner,
                cancellationToken);
            if (handle == null)
                throw new InvalidOperationException($"Asset package returned no handle for '{location}'.");

            _handles.Add(handle);
            try
            {
                await handle.Task.AttachExternalCancellation(cancellationToken);
                ThrowIfDisposed();
                if (handle.Asset == null)
                {
                    throw new InvalidOperationException(
                        $"Asset '{location}' completed without an asset object. Provider diagnostic: {handle.Error ?? "none"}");
                }

                return handle;
            }
            catch
            {
                _handles.Remove(handle);
                handle.Dispose();
                throw;
            }
        }

        public UniTask<GameObject> InstantiateAsync(
            AssetRef<GameObject> prefabRef,
            Transform parent = null,
            bool worldPositionStays = false,
            CancellationToken cancellationToken = default)
        {
            return InstantiateAsync(prefabRef.Location, parent, worldPositionStays, cancellationToken);
        }

        public async UniTask<GameObject> InstantiateAsync(
            string prefabLocation,
            Transform parent = null,
            bool worldPositionStays = false,
            CancellationToken cancellationToken = default)
        {
            IAssetHandle<GameObject> prefabHandle = await LoadAsync<GameObject>(prefabLocation, cancellationToken);
            ThrowIfDisposed();

            IInstantiateHandle instanceHandle = _package.InstantiateAsync(
                prefabHandle,
                parent,
                worldPositionStays,
                setActive: true);
            if (instanceHandle == null)
                throw new InvalidOperationException($"Instantiate failed to create a handle for '{prefabLocation}'.");

            _instances.Add(instanceHandle);
            try
            {
                await instanceHandle.Task.AttachExternalCancellation(cancellationToken);
                ThrowIfDisposed();
                if (instanceHandle.Instance == null)
                {
                    throw new InvalidOperationException(
                        $"Instantiate completed without an instance for '{prefabLocation}'. Diagnostic: {instanceHandle.Error ?? "none"}");
                }

                return instanceHandle.Instance;
            }
            catch
            {
                _instances.Remove(instanceHandle);
                instanceHandle.Dispose();
                throw;
            }
        }

        public void ClearIdleCache()
        {
            ThrowIfDisposed();
            _bucket.ClearHierarchy();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            // Instances reference prefab assets: release instances before their prefab asset handles.
            for (int i = _instances.Count - 1; i >= 0; i--)
                SafeDispose(_instances[i]);
            _instances.Clear();

            for (int i = _handles.Count - 1; i >= 0; i--)
                SafeDispose(_handles[i]);
            _handles.Clear();

            // Only idle (RefCount == 0) handles are evicted; live handles owned by other scopes are untouched.
            _bucket.ClearHierarchy();
        }

        private static void SafeDispose(IDisposable disposable)
        {
            if (disposable == null) return;
            try
            {
                disposable.Dispose();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameAssetScope), $"Asset scope '{Name}' is disposed.");
        }
    }
}
