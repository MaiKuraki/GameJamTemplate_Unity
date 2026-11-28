using System;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.AssetManagement.Runtime.CacheRetention;
using CycloneGames.AssetManagement.Runtime.Integrations.Navigathena;
using UnityEngine;

namespace GameJam.AssetManagement
{
    public static class GameJamAssetCacheRuntime
    {
        public const double DEFAULT_IDLE_CACHE_RETENTION_SECONDS = 180d;
        public const double DEFAULT_RETENTION_CHECK_INTERVAL_SECONDS = 30d;

        private static readonly AssetCacheRetentionPolicy DefaultRetentionPolicy =
            AssetCacheRetentionPolicy.IdleForAtLeast(TimeSpan.FromSeconds(DEFAULT_IDLE_CACHE_RETENTION_SECONDS));

        private static readonly TimeSpan DefaultCheckInterval =
            TimeSpan.FromSeconds(DEFAULT_RETENTION_CHECK_INTERVAL_SECONDS);

        private static AssetCacheRetentionScheduler _scheduler;
        private static IAssetPackage _boundPackage;

        public static AssetCacheRetentionPolicy DefaultCacheRetentionPolicy => DefaultRetentionPolicy;

        public static void EnsureStarted(IAssetPackage package)
        {
            if (package == null)
            {
                throw new ArgumentNullException(nameof(package));
            }

            if (_scheduler != null && ReferenceEquals(_boundPackage, package))
            {
                return;
            }

            Shutdown();

            _boundPackage = package;
            _scheduler = new AssetCacheRetentionScheduler(
                package,
                DefaultRetentionPolicy,
                DefaultCheckInterval);
            _scheduler.Start();

            Application.quitting -= Shutdown;
            Application.quitting += Shutdown;
        }

        public static int TrimNow(IAssetPackage package)
        {
            return package == null ? 0 : package.TrimIdleCache(DefaultRetentionPolicy);
        }

        public static ApplyPackageCacheRetentionOperation CreateSceneTransitionOperation(IAssetPackage package)
        {
            return new ApplyPackageCacheRetentionOperation(package, DefaultRetentionPolicy);
        }

        public static void Shutdown()
        {
            Application.quitting -= Shutdown;
            _scheduler?.Dispose();
            _scheduler = null;
            _boundPackage = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Shutdown();
        }
    }
}
