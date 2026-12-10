using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.Factory.Runtime;
using CycloneGames.GameplayFramework.Runtime;
using GameJam.Services.Platform;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AssetManagement;
using GameJam.Bootstrap;
using GameJam.AOT;
using GameJam.Gameplay;
using GameJam.HotUpdate;
using GameJam.UI;
using MackySoft.Navigathena;
using MackySoft.Navigathena.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

using GameInstance = GameJam.HotUpdate.GameInstance;
using CycloneGames.Logging;

namespace GameJam.Scene
{
    public class SceneEntryPointGameplay : SceneEntryPointBase
    {
        private const string IntroVideoPath = "Videos/BigBuckBunny/big_buck_bunny_9s5_720p.mp4";
        private const string IntroDialoguePath = "Assets/GameJam/LiveContent/Dialogue/GameJamDialogue.yarnproject";
        private const string IntroDialogueNode = "Dialogue_Test";

        IAssetModule assetModule => Singleton<AddressablesModule>.Instance;
        IUnityObjectSpawner unityObjectSpawner => Singleton<DefaultUnityObjectSpawner>.Instance;
        IUIService uiService => Singleton<GameInstance>.Instance.UIService;


        [SerializeField] GameplayWorldHost worldHost;
        [SerializeField] AssetResolver sceneAssetResolver;

        CycloneGames.AssetManagement.Runtime.ISceneHandle subSceneHandle_Light;
        CycloneGames.AssetManagement.Runtime.ISceneHandle subSceneHandle_Proto;

        // Scene exit in progress: stop the intro movie callback from starting a dialogue.
        private bool _isFinalizing;

        protected override async UniTask OnInitialize(ISceneDataReader reader, IProgress<IProgressDataStore> progress, CancellationToken cancellationToken)
        {
            _isFinalizing = false;

            await GameBootstrap.EnsureFoundationAsync(
                ResolveSceneAssetResolver(),
                includeManualResolverEntries: true,
                failOnResolverFailure: false,
                cancellationToken: cancellationToken);

            var dialogueReadySource = new UniTaskCompletionSource<UIWindowDialogue>();
            await PlayIntroMovieAsync(dialogueReadySource.Task, cancellationToken);

            await LoadSubSceneAsync(cancellationToken);

            UnityEngine.SceneManagement.Scene gameplayScene = gameObject.scene;

            if (gameplayScene.IsValid() && !gameplayScene.isLoaded)
            {
                await UniTask.WaitUntil(() => gameplayScene.isLoaded, cancellationToken: cancellationToken);
            }

            if (gameplayScene.IsValid() && SceneManager.GetActiveScene() != gameplayScene)
            {
                SceneManager.SetActiveScene(gameplayScene);
            }

            await UniTask.Yield(PlayerLoopTiming.Update);

            LightingManager.Instance.ApplyLightingSettings();

            await GameplayFrameworkPipeline(gameplayScene, cancellationToken);

            // Dialogue input requires the gameplay pipeline to be initialized first.
            UIWindowDialogue dialogueWindow = await PrepareIntroDialogueAsync();
            dialogueReadySource.TrySetResult(dialogueWindow);

        }

        private AssetResolver ResolveSceneAssetResolver()
        {
            if (sceneAssetResolver != null)
                return sceneAssetResolver;

            return FindAnyObjectByType<AssetResolver>(FindObjectsInactive.Include);
        }

        private async UniTask<UIWindowFullScreenMovie> PlayIntroMovieAsync(UniTask<UIWindowDialogue> dialogueReadyTask, CancellationToken cancellationToken)
        {
            if (uiService.TryGetWindow(UIWindowName.FullScreenMovie, out UIWindow existingMovie))
                return existingMovie as UIWindowFullScreenMovie;

            UIWindowFullScreenMovie window = await uiService.OpenAsync(UIWindowName.FullScreenMovie) as UIWindowFullScreenMovie;
            if (window == null)
                return null;

            window.PlayVideo(
                IntroVideoPath,
                onMovieStoppedEvent: () =>
                {
                    if (_isFinalizing || cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    StartIntroDialogueWhenReadyAsync(dialogueReadyTask, cancellationToken)
                        .Forget(ReportIntroSequenceException);
                },
                bCanSkip: true);

            return window;
        }

        private async UniTask<UIWindowDialogue> PrepareIntroDialogueAsync()
        {
            UIWindowDialogue dialogueWindow = await uiService.OpenAsync(UIWindowName.Dialogue) as UIWindowDialogue;
            if (dialogueWindow != null)
            {
                await dialogueWindow.LoadDialogueAsync(IntroDialoguePath);
            }

            return dialogueWindow;
        }

        private async UniTask StartIntroDialogueWhenReadyAsync(UniTask<UIWindowDialogue> dialogueReadyTask, CancellationToken cancellationToken)
        {
            try
            {
                UIWindowDialogue dialogueWindow = await dialogueReadyTask.AttachExternalCancellation(cancellationToken);
                if (dialogueWindow == null || _isFinalizing || cancellationToken.IsCancellationRequested)
                    return;

                // UIWindowDialogue closes itself when the dialogue ends; closing here as well would race two close paths.
                await dialogueWindow.StartDialogueAsync(IntroDialogueNode);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private static void ReportIntroSequenceException(Exception exception)
        {
            // Cancellation is the normal scene-exit path; do not log it.
            if (exception is OperationCanceledException)
                return;

            GameJamLog.Channel.Warning($"[SceneEntryPointGameplay] 开场对话流程异常：{exception.Message}");
        }

        private async UniTask GameplayFrameworkPipeline(UnityEngine.SceneManagement.Scene gameplayScene, CancellationToken cancellationToken)
        {
            await uiService.OpenAsync(UIWindowName.HUD);
            await uiService.OpenAsync(UIWindowName.BattleInfo);
            await UniTask.Yield(PlayerLoopTiming.Update);

            // GameplayWorldHost owns GameInstance creation, World lifecycle and all Actor tick phases.
            GameplayWorldHost host = ResolveWorldHost();
            if (host == null)
            {
                GameJamLog.Channel.Error("[SceneEntryPointGameplay] No GameplayWorldHost in the gameplay scene.");
                return;
            }

            World world = await host.StartWorldAsync(cancellationToken);
            if (world == null)
            {
                GameJamLog.Channel.Error($"[SceneEntryPointGameplay] World start failed: {host.LastError}");
                return;
            }

            Singleton<GameInstance>.Instance.SetWorld(world);
            EnsureObjectsInCorrectScene(gameplayScene);

            if (!world.IsAuthority)
            {
                return;
            }

            PlayerController pc = world.GetFirstPlayerController();
            await UniTask.WaitUntil(() => pc != null, cancellationToken: cancellationToken);
            await UniTask.Yield(PlayerLoopTiming.Update);
        }

        private GameplayWorldHost ResolveWorldHost()
        {
            if (worldHost != null) return worldHost;
            return FindAnyObjectByType<GameplayWorldHost>(FindObjectsInactive.Include);
        }

        private async UniTask StopWorldAsync()
        {
            GameplayWorldHost host = ResolveWorldHost();
            if (host == null) return;

            try
            {
                if (host.State == GameplayWorldHostState.Running ||
                    host.State == GameplayWorldHostState.Starting)
                {
                    await host.StopWorldAsync();
                }
            }
            catch (Exception exception)
            {
                GameJamLog.Channel.Error($"[SceneEntryPointGameplay] Failed to stop the gameplay world: {exception}");
            }
            finally
            {
                Singleton<GameInstance>.Instance.SetWorld(null);
            }
        }

        protected override async UniTask OnFinalize(ISceneDataWriter writer, IProgress<IProgressDataStore> progress, CancellationToken cancellationToken)
        {
            _isFinalizing = true;

            // timeScale is global: leaving Gameplay with a pause still held would freeze the transitions too.
            Singleton<GameInstance>.Instance?.GameplayTime?.ResetAll();

            // Framework owns World shutdown: stop it before the scene (and its Actors) go away.
            await StopWorldAsync();
            await UnloadSubSceneAsync(cancellationToken);

            await uiService.CloseAsync(UIWindowName.HUD);
            await uiService.CloseAsync(UIWindowName.BattleInfo);

            // Must precede CloseAsync, which destroys the whole window tree: OptionsPresenter defers its cancel
            // cleanup to the next frame, where touching a destroyed OptionItem throws.
            await StopDialogueWindowAsync(cancellationToken);

            await uiService.CloseAsync(UIWindowName.Dialogue);
            await uiService.CloseAsync(UIWindowName.InGameMenu);
            await uiService.CloseAsync(UIWindowName.GameOver);
            await uiService.CloseAsync(UIWindowName.FullScreenMovie);

        }

        private async UniTask StopDialogueWindowAsync(CancellationToken cancellationToken)
        {
            try
            {
                IUIService service = uiService;
                if (service == null || service.IsDisposed)
                    return;

                if (!service.TryGetWindow(UIWindowName.Dialogue, out UIWindow window) || window == null)
                    return;

                if (window is not UIWindowDialogue dialogueWindow)
                    return;

                await dialogueWindow.StopDialogueAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                // A failed stop must not block the following CloseAsync.
                GameJamLog.Channel.Warning($"[SceneEntryPointGameplay] 停止对话失败，继续关闭窗口：{exception.Message}");
            }
        }

        async UniTask LoadSubSceneAsync(CancellationToken cancellationToken)
        {
            var pkg = assetModule.GetPackage(AssetPackageName.DefaultPackage).AsSceneLoader();

            subSceneHandle_Proto = pkg.LoadSceneAsync(
                ScenePath.Proto.GameplayProto,
                UnityEngine.SceneManagement.LoadSceneMode.Additive,
                true,
                bucket: GameJamAssetRuntimeLabels.Buckets.Scene.GameplayProto);
            await subSceneHandle_Proto.Task;

            subSceneHandle_Light = pkg.LoadSceneAsync(
                ScenePath.Gameplay.GameplayLight,
                UnityEngine.SceneManagement.LoadSceneMode.Additive,
                true,
                bucket: GameJamAssetRuntimeLabels.Buckets.Scene.GameplayLighting);
            await subSceneHandle_Light.Task;
        }

        async UniTask UnloadSubSceneAsync(CancellationToken cancellationToken)
        {
            if (subSceneHandle_Light != null)
            {
                var pkg = assetModule.GetPackage(AssetPackageName.DefaultPackage).AsSceneLoader();
                await pkg.UnloadSceneAsync(subSceneHandle_Proto);
                subSceneHandle_Proto = null;
                await pkg.UnloadSceneAsync(subSceneHandle_Light);
                subSceneHandle_Light = null;
            }
        }

        void EnsureObjectsInCorrectScene(UnityEngine.SceneManagement.Scene targetScene)
        {
            if (!targetScene.IsValid()) return;

            // World is a pure C# object; only the GameMode MonoBehaviour may need scene migration.
            var gameMode = Singleton<GameInstance>.Instance.World?.GetAuthGameMode();
            if (gameMode is MonoBehaviour gameModeMono && gameModeMono != null)
            {
                var gameModeScene = gameModeMono.gameObject.scene;
                if (gameModeScene != targetScene && gameModeScene.IsValid())
                {
                    SceneManager.MoveGameObjectToScene(gameModeMono.gameObject, targetScene);
                }
            }
        }
    }
}
