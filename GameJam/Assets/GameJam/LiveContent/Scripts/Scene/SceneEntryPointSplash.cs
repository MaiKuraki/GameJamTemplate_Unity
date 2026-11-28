using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.AssetManagement.Runtime.Integrations.Navigathena;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.AssetManagement;
using MackySoft.Navigathena.SceneManagement;
using UnityEngine.SceneManagement;

namespace GameJam.Scene
{
    public class SceneEntryPointSplash : SceneEntryPointBase
    {
        IAssetModule assetModule => Singleton<AddressablesModule>.Instance;
        protected override async UniTask OnEnter(ISceneDataReader reader, CancellationToken cancellationToken)
        {
            await EnterNextScene(cancellationToken);
        }
        private async UniTask EnterNextScene(CancellationToken cancellationToken)
        {
            int SplashDuration = 3000;
            await UniTask.Delay(SplashDuration, true, PlayerLoopTiming.Update, cancellationToken);

            

            var pkg = assetModule.GetPackage(AssetPackageName.DefaultPackage);
            AssetManagementSceneIdentifier sceneTitle = new AssetManagementSceneIdentifier(
                pkg.AsSceneLoader(),
                ScenePath.Title,
                LoadSceneMode.Additive,
                true,
                GameJamAssetRuntimeLabels.Buckets.Scene.Title);
            AssetManagementSceneIdentifier sceneTransition = new AssetManagementSceneIdentifier(
                pkg.AsSceneLoader(),
                ScenePath.SimpleTransition,
                LoadSceneMode.Additive,
                true,
                GameJamAssetRuntimeLabels.Buckets.Scene.Transition);
            await GlobalSceneNavigator.Instance.Push(
                sceneTitle,
                interruptOperation: GameJamAssetCacheRuntime.CreateSceneTransitionOperation(pkg),
                transitionDirector: new SimpleTransitionDirector(sceneTransition, new TransitionDisplayData(0.25f, 0.25f)));
        }
    }
}

