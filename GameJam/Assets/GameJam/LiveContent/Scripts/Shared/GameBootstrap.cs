using CycloneGames.AssetManagement.Runtime;
using CycloneGames.Logging;
using CycloneGames.Logging.Unity;
using GameJam.Bootstrap;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.AssetManagement;
using GameJam.HotUpdate;
using System.Threading;

namespace GameJam.Bootstrap
{
    public static class GameBootstrap
    {
        private const string DEBUG_FLAG = "[GameBootstrap]";
        private static readonly SemaphoreSlim s_BootstrapLock = new SemaphoreSlim(1, 1);
        private static bool s_FoundationReady;

        public static bool FoundationReady => s_FoundationReady;

        public static async UniTask<IAssetPackage> EnsureAssetPackageAsync(CancellationToken cancellationToken = default)
        {
            var assetModule = Singleton<AddressablesModule>.Instance;
            IAssetPackage package = await AssetPackageBootstrap.EnsureDefaultPackageAsync(assetModule, cancellationToken);
            GameJamAssetCacheRuntime.EnsureStarted(package);
            return package;
        }

        public static async UniTask EnsureFoundationAsync(
            AssetResolver assetResolver,
            bool includeManualResolverEntries = true,
            bool failOnResolverFailure = true,
            CancellationToken cancellationToken = default)
        {
            // The logging backend has to exist before anything bootstrap-related can report problems:
            // the asset resolver and the package bootstrap both run long before GameInstance.Initialize(),
            // and a silent failure there looks exactly like a hang.
            LoggingBootstrap.Initialize();

            if (s_FoundationReady && Singleton<GameInstance>.Instance.IsInitialized)
                return;

            await s_BootstrapLock.WaitAsync(cancellationToken);
            try
            {
                if (s_FoundationReady && Singleton<GameInstance>.Instance.IsInitialized)
                    return;

                var package = await EnsureAssetPackageAsync(cancellationToken);

                if (assetResolver != null)
                {
                    await assetResolver.InitializeAndWaitAllAsync(
                        package,
                        includeManual: includeManualResolverEntries,
                        failOnAnyFailure: failOnResolverFailure,
                        cancellationToken: cancellationToken);
                }
                else if (!Singleton<GameInstance>.Instance.IsInitialized)
                {
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} No AssetResolver provided while foundations are not initialized.");
                }

                await Singleton<GameInstance>.Instance.Initialize();
                await UniTask.WaitUntil(() => Singleton<GameInstance>.Instance.IsInitialized, cancellationToken: cancellationToken);

                s_FoundationReady = true;
            }
            finally
            {
                s_BootstrapLock.Release();
            }
        }
    }
}
