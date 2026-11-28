using System;
using System.Threading;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.UI;
using MackySoft.Navigathena;
using MackySoft.Navigathena.SceneManagement;
using GameJam.HotUpdate;

namespace GameJam.Scene
{
    public class SceneEntryPointTitle : SceneEntryPointBase
    {
        IUIService uiService => Singleton<GameInstance>.Instance.UIService;
        protected override async UniTask OnInitialize(ISceneDataReader reader, IProgress<IProgressDataStore> progress, CancellationToken cancellationToken)
        {
            await uiService.OpenAsync(UIWindowName.Title);
            await UniTask.CompletedTask;
        }

        protected override async UniTask OnEnter(ISceneDataReader reader, CancellationToken cancellationToken)
        {
            await UniTask.CompletedTask;
        }

        protected override async UniTask OnFinalize(ISceneDataWriter writer, IProgress<IProgressDataStore> progress, CancellationToken cancellationToken)
        {
            await uiService.CloseAsync(UIWindowName.Title);
            await UniTask.CompletedTask;
        }
    }
}