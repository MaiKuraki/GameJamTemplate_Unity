using System;
using System.Threading;
using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.Logging;
using CycloneGames.SceneManagement.Runtime;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Gameplay;
using GameJam.Runtime;
using GameJam.Service.Time;
using GameJam.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameJam.Scene
{
    /// <summary>
    /// Gameplay StreamingScene lifecycle. SubScenes are declared in the scene route and loaded by the base lifecycle.
    /// Scene UI windows opened during activation belong to the scene's UI scope and close automatically on exit.
    ///
    /// Intro presentation: movie preparation/playback, dialogue project preloading, HUD and World startup all run
    /// under the transition cover in OnInitializeAsync. SceneFlow lifts the cover only after OnInitializeAsync
    /// completes, so GridWipe reveals directly into playing video; dialogue starts when the movie stops or is skipped.
    /// </summary>
    public sealed class GameplaySceneLifecycle : StreamingSceneLifecycleBase
    {
        private static readonly LogChannel Log = LogChannel.Create("GameJam.Gameplay");

        private GameplayWorldHost _worldHost;
        private bool _worldStarted;
        private bool _exiting;
        private bool _moviePlaybackStarted;
        private bool _dialogueStartRequested;
        private UniTaskCompletionSource<UIWindowDialogue> _dialogueReadySource;

        public GameplaySceneLifecycle(GameRuntime runtime, string sceneID)
            : base(runtime, sceneID)
        {
        }

        public string IntroVideoPath { get; set; } = "Videos/BigBuckBunny/big_buck_bunny_9s5_720p.mp4";
        public string IntroDialoguePath { get; set; } = "Assets/GameJam/LiveContent/Dialogue/GameJamDialogue.yarnproject";
        public string IntroDialogueNode { get; set; } = "Dialogue_Test";
        public bool PlayIntroVideo { get; set; } = true;
        public bool PlayIntroDialogue { get; set; } = true;

        /// <summary>Pause-safe timeout (seconds) for preparing the intro video underneath the transition cover.</summary>
        public float IntroVideoPrepareTimeoutSeconds { get; set; } = 20f;

        protected override async UniTask OnInitializeSceneAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            _exiting = false;
            _moviePlaybackStarted = false;
            _dialogueStartRequested = false;
            _dialogueReadySource = new UniTaskCompletionSource<UIWindowDialogue>();

            global::UnityEngine.SceneManagement.Scene scene = lease.Scene;
            SplashSceneLifecycle.DisableExtraAudioListeners(scene);

            _worldHost = SceneObjectQuery.FindInScene<GameplayWorldHost>(scene, includeInactive: true);
            if (_worldHost == null)
                throw new InvalidOperationException($"No GameplayWorldHost found in StreamingScene '{scene.name}'.");

            LightingManager lighting = SceneObjectQuery.FindInSubScenes<LightingManager>(SubSceneLeases, includeInactive: true)
                ?? SceneObjectQuery.FindInScene<LightingManager>(scene, includeInactive: true);
            if (lighting != null) lighting.ApplyLightingSettings();

            CancellationToken sceneToken = SceneLifetimeToken;

            // Kick off movie preparation and Yarn loading under cover; they run concurrently with HUD/World startup.
            UniTask<bool> moviePrepareTask = PlayIntroVideo
                ? StartMoviePlaybackUnderCoverAsync(_dialogueReadySource, sceneToken)
                : UniTask.FromResult(false);
            UniTask dialoguePrepareTask = PrepareDialogueUnderCoverAsync(_dialogueReadySource, sceneToken);

            await UIScope.OpenAsync(UIWindowName.HUD, cancellationToken: cancellationToken);
            await UIScope.OpenAsync(UIWindowName.BattleInfo, cancellationToken: cancellationToken);

            World world = await _worldHost.StartWorldAsync(cancellationToken);
            if (world == null)
                throw new InvalidOperationException($"Gameplay World failed to start: {_worldHost.LastError}");

            _worldStarted = true;
            Runtime.SetWorld(world);
            EnsureGameModeInScene(world, scene);

            // Give World framework one tick to bind camera/possession references.
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);

            // Barrier before SceneFlow's rendered-frame gate and HideAsync (GridWipe reveal):
            // dialogue project is loaded and video is already playing (or failed cleanly and window removed).
            await dialoguePrepareTask;
            if (PlayIntroVideo)
                _moviePlaybackStarted = await moviePrepareTask;

            if (PlayIntroVideo && !_moviePlaybackStarted)
            {
                // Remove failed/unavailable movie window before reveal so it never covers Gameplay or Dialogue.
                await UIScope.CloseAsync(UIWindowName.FullScreenMovie, ChildClosePolicy.Cascade, CancellationToken.None);
            }
        }

        protected override UniTask OnEnterSceneAsync(ISceneLease lease, CancellationToken cancellationToken)
        {
            // Normal case: video is already playing and its OnMovieStoppedEvent starts dialogue on end/skip.
            // Fallback (no video configured, or video failed to start): begin dialogue once cover is lifted.
            if (PlayIntroDialogue && !_moviePlaybackStarted && !_exiting)
            {
                StartIntroDialogueWhenReadyAsync(_dialogueReadySource, SceneLifetimeToken)
                    .Forget(ReportIntroException);
            }

            return UniTask.CompletedTask;
        }

        protected override async UniTask OnExitSceneAsync(global::UnityEngine.SceneManagement.Scene scene, CancellationToken cancellationToken)
        {
            _exiting = true;
            // Unblock any callback waiting on dialogue readiness immediately; it will see _exiting / cancelled token.
            _dialogueReadySource?.TrySetResult(null);

            // Reset global gameplay time first so transitions and menus never stay frozen behind a leaked pause handle.
            Runtime.GameplayTime?.ResetAll();

            IGameUIService ui = Context.UI;
            if (ui != null)
                await ui.CloseAsync(UIWindowName.FullScreenMovie, ChildClosePolicy.Cascade, CancellationToken.None);

            await StopDialogueWindowAsync();
            await StopWorldAsync();

            // All scene-owned windows (HUD, menus, and their child popups) close via UIScope in the base cleanup.
        }

        protected override void OnExitSceneSync()
        {
            _exiting = true;
            _dialogueReadySource?.TrySetResult(null);
            try { Runtime.GameplayTime?.ResetAll(); } catch { }
            Runtime.SetWorld(null);
        }

        protected override void OnSceneCleanupCompleted()
        {
            // SubScenes (including lighting) are unloaded before this hook runs.
            LightingManager.ResetToDefaults();
            _worldHost = null;
            _worldStarted = false;
            _moviePlaybackStarted = false;
        }

        private async UniTask<bool> StartMoviePlaybackUnderCoverAsync(
            UniTaskCompletionSource<UIWindowDialogue> dialogueReadySource,
            CancellationToken sceneToken)
        {
            try
            {
                UIWindowFullScreenMovie movie = await UIScope.OpenAsync(
                    UIWindowName.FullScreenMovie,
                    cancellationToken: sceneToken) as UIWindowFullScreenMovie;

                if (movie == null)
                    return false;

                CancellationToken callbackToken = sceneToken;
                Action onMovieStopped = () =>
                {
                    if (_exiting || callbackToken.IsCancellationRequested) return;
                    StartIntroDialogueWhenReadyAsync(dialogueReadySource, callbackToken)
                        .Forget(ReportIntroException);
                };

                return await movie.PlayVideoAndWaitForPlaybackAsync(
                    IntroVideoPath,
                    onMovieStopped,
                    bCanSkip: true,
                    prepareTimeoutSeconds: IntroVideoPrepareTimeoutSeconds,
                    cancellationToken: sceneToken);
            }
            catch (OperationCanceledException) when (sceneToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                Log.Warning($"Intro movie preparation failed; falling back cleanly: {exception.Message}");
                return false;
            }
        }

        private async UniTask PrepareDialogueUnderCoverAsync(
            UniTaskCompletionSource<UIWindowDialogue> dialogueReadySource,
            CancellationToken sceneToken)
        {
            try
            {
                if (!PlayIntroDialogue)
                {
                    dialogueReadySource.TrySetResult(null);
                    return;
                }

                UIWindowDialogue dialogue = await UIScope.OpenAsync(
                    UIWindowName.Dialogue,
                    cancellationToken: sceneToken) as UIWindowDialogue;

                bool loaded = dialogue != null && await dialogue.LoadDialogueAsync(IntroDialoguePath);
                dialogueReadySource.TrySetResult(loaded ? dialogue : null);
            }
            catch (OperationCanceledException) when (sceneToken.IsCancellationRequested)
            {
                dialogueReadySource.TrySetResult(null);
                throw;
            }
            catch (Exception exception)
            {
                Log.Warning($"Intro dialogue preparation failed: {exception.Message}");
                dialogueReadySource.TrySetResult(null);
            }
            finally
            {
                dialogueReadySource.TrySetResult(null);
            }
        }

        private async UniTask StartIntroDialogueWhenReadyAsync(
            UniTaskCompletionSource<UIWindowDialogue> dialogueReadySource,
            CancellationToken sceneToken)
        {
            if (_dialogueStartRequested || _exiting || sceneToken.IsCancellationRequested || dialogueReadySource == null)
                return;

            // Claim start right away so movie-stop callback and fallback cannot start dialogue twice.
            _dialogueStartRequested = true;
            try
            {
                UIWindowDialogue dialogue = await dialogueReadySource.Task.AttachExternalCancellation(sceneToken);
                if (_exiting || sceneToken.IsCancellationRequested || dialogue == null)
                    return;

                await dialogue.StartDialogueAsync(IntroDialogueNode);
            }
            catch (OperationCanceledException)
            {
                // Normal on scene exit / application shutdown.
            }
            catch (Exception exception)
            {
                ReportIntroException(exception);
            }
        }

        private async UniTask StopDialogueWindowAsync()
        {
            try
            {
                IUIService service = Context.UIService;
                if (service == null || service.IsDisposed) return;
                if (!service.TryGetWindow(UIWindowName.Dialogue, out UIWindow window) || window is not UIWindowDialogue dialogue)
                    return;

                await dialogue.StopDialogueAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                Log.Warning($"Stopping dialogue failed; window close will still proceed: {exception.Message}");
            }
        }

        private async UniTask StopWorldAsync()
        {
            GameplayWorldHost host = _worldHost;
            try
            {
                if (host != null
                    && (host.State == GameplayWorldHostState.Running || host.State == GameplayWorldHostState.Starting)
                    && (_worldStarted || host.IsRunning))
                {
                    await host.StopWorldAsync();
                }
            }
            catch (Exception exception)
            {
                Log.Error($"Failed to stop gameplay World cleanly: {exception.Message}");
            }
            finally
            {
                _worldStarted = false;
                Runtime.SetWorld(null);
            }
        }

        private void EnsureGameModeInScene(World world, global::UnityEngine.SceneManagement.Scene targetScene)
        {
            if (!targetScene.IsValid()) return;
            var gameMode = world?.GetAuthGameMode();
            if (gameMode is MonoBehaviour gameModeMono && gameModeMono != null)
            {
                global::UnityEngine.SceneManagement.Scene current = gameModeMono.gameObject.scene;
                if (current != targetScene && current.IsValid())
                    SceneManager.MoveGameObjectToScene(gameModeMono.gameObject, targetScene);
            }
        }

        private static void ReportIntroException(Exception exception)
        {
            if (exception is OperationCanceledException) return;
            Log.Warning($"Gameplay intro sequence aborted: {exception.Message}");
        }
    }
}
