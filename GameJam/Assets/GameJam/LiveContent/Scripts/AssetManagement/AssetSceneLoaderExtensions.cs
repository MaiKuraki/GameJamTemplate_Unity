using System;
using CycloneGames.AssetManagement.Runtime;

namespace GameJam.AssetManagement
{
    /// <summary>
    /// 新版 AssetManagement 将场景加载能力从 IAssetPackage 拆分到 IAssetSceneLoader。
    /// Addressables 包(AddressablesAssetPackage)同时实现两者,此扩展提供便捷转换。
    /// </summary>
    public static class AssetSceneLoaderExtensions
    {
        public static IAssetSceneLoader AsSceneLoader(this IAssetPackage package)
        {
            return package as IAssetSceneLoader
                ?? throw new InvalidOperationException(
                    $"Asset package '{package?.Name}' does not support scene loading.");
        }
    }
}
