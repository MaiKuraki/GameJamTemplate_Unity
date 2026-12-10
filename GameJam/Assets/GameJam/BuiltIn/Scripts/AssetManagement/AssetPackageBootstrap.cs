using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameJam.AOT
{
    public static class AssetPackageBootstrap
    {
        private static IAssetPackage s_InitializedDefaultPackage;

        public static async UniTask<IAssetPackage> EnsureDefaultPackageAsync(
            IAssetModule assetModule,
            CancellationToken cancellationToken = default)
        {
            if (assetModule == null)
            {
                throw new ArgumentNullException(nameof(assetModule));
            }

            if (!assetModule.Initialized)
            {
                await assetModule.InitializeAsync(CreateModuleOptions());
            }

            IAssetPackage package = assetModule.GetPackage(AssetPackageName.DefaultPackage);
            if (package == null)
            {
                package = assetModule.CreatePackage(AssetPackageName.DefaultPackage);
            }

            if (!ReferenceEquals(s_InitializedDefaultPackage, package))
            {
                bool initialized = await package.InitializeAsync(CreatePackageInitOptions(), cancellationToken);
                if (!initialized)
                {
                    throw new InvalidOperationException(
                        $"{nameof(AssetPackageBootstrap)}: Default asset package '{AssetPackageName.DefaultPackage}' failed to initialize.");
                }
                s_InitializedDefaultPackage = package;
            }

            return package;
        }

        private static AssetManagementOptions CreateModuleOptions()
        {
            // The newer AssetManagement collapsed module-level options: runtime knobs such as operationSystemMaxTimeSliceMs
            // and bundleLoadingMaxConcurrency are no longer exposed, cache policy comes from AssetCacheTuning, and the
            // platform default profile is used here.
            return new AssetManagementOptions(AssetCacheTuning.Automatic);
        }

        private static AssetPackageInitOptions CreatePackageInitOptions()
        {
            // The Addressables package throws on non-null providerOptions, so pass the defaults.
            return new AssetPackageInitOptions();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            s_InitializedDefaultPackage = null;
        }
    }
}
