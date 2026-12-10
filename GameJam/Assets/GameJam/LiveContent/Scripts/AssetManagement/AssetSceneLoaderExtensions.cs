using System;
using CycloneGames.AssetManagement.Runtime;

namespace GameJam.AssetManagement
{
    /// <summary>
    /// AssetManagement split scene loading out of IAssetPackage into IAssetSceneLoader; the Addressables package
    /// implements both, and these extensions bridge between them.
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
