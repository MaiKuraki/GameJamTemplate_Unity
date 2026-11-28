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
            // 新版 AssetManagement 收敛了模块级选项:
            // operationSystemMaxTimeSliceMs / bundleLoadingMaxConcurrency 等运行时参数不再外露,
            // 缓存策略通过 AssetCacheTuning 配置,此处使用平台自动档。
            return new AssetManagementOptions(AssetCacheTuning.Automatic);
        }

        private static AssetPackageInitOptions CreatePackageInitOptions()
        {
            // Addressables 包初始化不接受 providerOptions(传入非空会抛异常),使用默认值。
            return new AssetPackageInitOptions();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            s_InitializedDefaultPackage = null;
        }
    }
}
