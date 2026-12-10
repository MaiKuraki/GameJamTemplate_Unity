using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.AssetManagement.Runtime.Integrations.Navigathena;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using MackySoft.Navigathena;
using MackySoft.Navigathena.SceneManagement;
using UnityEngine.SceneManagement;

namespace GameJam.AOT
{
    public class SceneEntryPointLaunch : SceneEntryPointBase
    {
        IAssetModule assetModule => Singleton<AddressablesModule>.Instance;

        protected override async UniTask OnInitialize(ISceneDataReader reader, IProgress<IProgressDataStore> progress, CancellationToken cancellationToken)
        {
            var pkg = await AssetPackageBootstrap.EnsureDefaultPackageAsync(assetModule, cancellationToken);
            // The newer AssetManagement split scene loading into IAssetSceneLoader; the Addressables package implements it.
            var sceneLoader = pkg as IAssetSceneLoader;
            if (sceneLoader == null)
            {
                throw new InvalidOperationException(
                    $"[{nameof(SceneEntryPointLaunch)}] Default asset package does not support scene loading.");
            }
            var sceneIdentifier = new AssetManagementSceneIdentifier(
                sceneLoader,
                "Assets/GameJam/LiveContent/Scenes/Scene_Initial.unity",
                // The newer Navigathena integration only supports Additive: Push unloads the current scene itself.
                LoadSceneMode.Additive,
                bucket: AotAssetRuntimeLabels.Buckets.BootstrapScene);
            await GlobalSceneNavigator.Instance.Push(sceneIdentifier);
        }
    }
}
