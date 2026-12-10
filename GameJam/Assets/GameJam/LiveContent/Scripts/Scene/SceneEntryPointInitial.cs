using System;
using System.Threading;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using MackySoft.Navigathena;
using MackySoft.Navigathena.SceneManagement;
using GameJam.HotUpdate;
using GameJam.AssetManagement;
using GameJam.Bootstrap;
using CycloneGames.AssetManagement.Runtime;
using UnityEngine;
using CycloneGames.AssetManagement.Runtime.Integrations.Navigathena;
using UnityEngine.SceneManagement;
using GameJam.AOT;

namespace GameJam.Scene
{
    public class SceneEntryPointInitial : SceneEntryPointBase
    {
        [SerializeField] AssetResolver assetResolverRef;
        IAssetModule assetModule => Singleton<AddressablesModule>.Instance;
        protected override async UniTask OnInitialize(ISceneDataReader reader, IProgress<IProgressDataStore> progress, CancellationToken cancellationToken)
        {
            await RegisterFoundations(cancellationToken);
        }
        protected override async UniTask OnEnter(ISceneDataReader reader, CancellationToken cancellationToken)
        {
            var pkg = assetModule.GetPackage(AssetPackageName.DefaultPackage);
            var sceneIdentifier = new AssetManagementSceneIdentifier(
                pkg.AsSceneLoader(),
                ScenePath.Splash,
                // The newer Navigathena integration only supports Additive: Push unloads the current scene itself, so
                // replacement semantics belong to the navigator.
                LoadSceneMode.Additive,
                bucket: GameJamAssetRuntimeLabels.Buckets.Scene.Splash);
            await GlobalSceneNavigator.Instance.Push(sceneIdentifier);
        }
        private async UniTask RegisterFoundations(CancellationToken cancellationToken)
        {
            await GameBootstrap.EnsureFoundationAsync(
                assetResolverRef,
                includeManualResolverEntries: true,
                failOnResolverFailure: true,
                cancellationToken: cancellationToken);
        }
    }
}
