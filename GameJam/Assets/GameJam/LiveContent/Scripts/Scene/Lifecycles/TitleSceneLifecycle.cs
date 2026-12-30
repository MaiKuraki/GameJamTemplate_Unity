using System.Threading;
using CycloneGames.SceneManagement.Runtime;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Runtime;
using GameJam.UI;
using UnityEngine.SceneManagement;

namespace GameJam.Scene
{
    /// <summary>
    /// Title StreamingScene lifecycle. Opens UIWindowTitle before the transition cover lifts.
    /// The scene UI scope is closed automatically on exit and cleans up Title together with all child menus.
    /// </summary>
    public sealed class TitleSceneLifecycle : StreamingSceneLifecycleBase
    {
        public TitleSceneLifecycle(GameRuntime runtime, string sceneID)
            : base(runtime, sceneID)
        {
        }

        protected override async UniTask OnInitializeSceneAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            SplashSceneLifecycle.DisableExtraAudioListeners(lease.Scene);
            await UIScope.OpenAsync(UIWindowName.Title, cancellationToken: cancellationToken);
        }
    }
}
