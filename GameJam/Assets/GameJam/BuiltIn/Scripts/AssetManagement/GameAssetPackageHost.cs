using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.AssetManagement.Runtime.CacheRetention;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameJam.AOT
{
    /// <summary>
    /// Owns the process-lifetime asset module, the default logical package and its idle-cache retention scheduler.
    /// Teardown is deterministic and idempotent: scheduler stops first, then package and module destroy in order.
    /// </summary>
    public sealed class GameAssetPackageHost : IDisposable
    {
        private static readonly TimeSpan RetentionIdleFor = TimeSpan.FromSeconds(180d);
        private static readonly TimeSpan RetentionCheckInterval = TimeSpan.FromSeconds(30d);

        private IAssetModule _module;
        private AssetCacheRetentionScheduler _scheduler;
        private bool _disposeStarted;
        private bool _disposed;

        public IAssetModule Module => _module;
        public IAssetPackage Package { get; private set; }
        public IAssetSceneLoader SceneLoader { get; private set; }

        public async UniTask InitializeAsync(CancellationToken cancellationToken = default)
        {
            if (_disposeStarted) throw new ObjectDisposedException(nameof(GameAssetPackageHost));
            if (Package != null) return;

            // A private module instance avoids a global Singleton locator and gives this host sole destroy ownership.
            IAssetModule module = new AddressablesModule();
            _module = module;
            if (!module.Initialized)
                await module.InitializeAsync(new AssetManagementOptions(AssetCacheTuning.Automatic));

            cancellationToken.ThrowIfCancellationRequested();
            IAssetPackage package = module.GetPackage(AssetPackageName.DefaultPackage)
                ?? module.CreatePackage(AssetPackageName.DefaultPackage);

            bool initialized = await package.InitializeAsync(new AssetPackageInitOptions(), cancellationToken);
            if (!initialized)
                throw new InvalidOperationException($"Default asset package '{AssetPackageName.DefaultPackage}' failed to initialize.");

            Package = package;
            SceneLoader = package as IAssetSceneLoader
                ?? throw new InvalidOperationException($"Asset package '{package.Name}' does not implement IAssetSceneLoader.");

            _scheduler = new AssetCacheRetentionScheduler(package, AssetCacheRetentionPolicy.IdleForAtLeast(RetentionIdleFor), RetentionCheckInterval);
            _scheduler.Start();
        }

        public async UniTask DisposeAsync()
        {
            if (_disposed || _disposeStarted) return;
            _disposeStarted = true;

            StopScheduler();

            IAssetPackage package = Package;
            Package = null;
            SceneLoader = null;
            if (package != null)
            {
                try { await package.DestroyAsync(); }
                catch (Exception exception) { Debug.LogException(exception); }
            }

            IAssetModule module = _module;
            _module = null;
            if (module != null)
            {
                try { await module.DestroyAsync(); }
                catch (Exception exception) { Debug.LogException(exception); }
            }

            _disposed = true;
        }

        public void Dispose()
        {
            if (_disposed || _disposeStarted) return;
            _disposeStarted = true;
            StopScheduler();

            IAssetPackage package = Package;
            Package = null;
            SceneLoader = null;
            IAssetModule module = _module;
            _module = null;
            _disposed = true;

            // Emergency teardown (OnDestroy / domain unload): start provider teardown in order without blocking main thread.
            if (package != null || module != null)
                DisposeProviderTailAsync(package, module).Forget();
        }

        private static async UniTask DisposeProviderTailAsync(IAssetPackage package, IAssetModule module)
        {
            if (package != null)
            {
                try { await package.DestroyAsync(); }
                catch (Exception exception) { Debug.LogException(exception); }
            }

            if (module != null)
            {
                try { await module.DestroyAsync(); }
                catch (Exception exception) { Debug.LogException(exception); }
            }
        }

        private void StopScheduler()
        {
            if (_scheduler == null) return;
            try { _scheduler.Dispose(); }
            catch (Exception exception) { Debug.LogException(exception); }
            _scheduler = null;
        }
    }
}
