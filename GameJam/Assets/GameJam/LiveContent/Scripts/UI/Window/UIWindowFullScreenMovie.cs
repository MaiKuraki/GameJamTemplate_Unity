using System;
using System.Text;
using System.Threading;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Input.Generated;
using GameJam.Service.Media;
using UnityEngine;
using UnityEngine.UI;
using R3;
using CycloneGames.IO.Unity;
using GameJam.HotUpdate;

namespace GameJam.UI
{
    public class UIWindowFullScreenMovie : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowFullScreenMovie]";
        private IUnityVideoPlayer unityVideoPlayer => MonoSingleton<UnityVideoProvider>.Instance;
        private ITimeline movieTimeline => Singleton<Timeline>.Instance;
        private IUIService uiSerivce => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;
        private InputManager inputManager => Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;
        private IInputPlayer cachedInputPlayer;
        private InputContext inputContext;
        private IDisposable skipInputCapture;
        private bool hasSkipInputCapture;

        [SerializeField] UnityVideoRender unityVideoRender;
        [SerializeField] Image progressBar;

        [SerializeField] Transform TF_SkipInputIndicatorRoot;
        [SerializeField] Image img_LongPressIconFG;
        [SerializeField] Image img_LongPressIconBG;
        [SerializeField] InputDeviceIconSet iconSet_LongPressFG;
        [SerializeField] InputDeviceIconSet iconSet_LongPressBG;

        private StringBuilder videoFileName = new StringBuilder();

        public Action OnMovieStoppedEvent;
        private bool isSkippable = false;

        protected override void Awake()
        {
            base.Awake();

            cachedInputPlayer = inputManager.GetInputPlayer(0);

            InitializeTimeline();
            SubscribeEvents();

            BindInput();

            TF_SkipInputIndicatorRoot?.gameObject?.SetActive(false);
        }

        private void SubscribeEvents()
        {
            ((Timeline)movieTimeline).OnPlaybackEnded += OnMovieStopped;
        }

        private void UnsubscribeEvents()
        {
            if (movieTimeline != null)
                ((Timeline)movieTimeline).OnPlaybackEnded -= OnMovieStopped;
        }

        void BindInput()
        {
            if (inputContext != null) return;
            if (cachedInputPlayer == null) return;

            ScalarCommand scalarCommand = new ScalarCommand(
                progress =>
                {
                    if (!isSkippable)
                    {
                        return;
                    }

                    if (progress < 0)
                    {
                        progressBar?.gameObject?.SetActive(false);
                    }
                    else
                    {
                        if (progressBar != null)
                        {
                            progressBar.gameObject?.SetActive(true);
                            progressBar.fillAmount = progress;
                        }

                        if (progress >= 1f)
                        {
                            OnMovieStopped();
                        }
                    }
                }
            );

            inputContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(cachedInputPlayer.GetLongPressProgressObservable(InputActions.Actions.UI_SkipMovie), scalarCommand)
                .AddTo(gameObject);

            cachedInputPlayer.GetActiveDeviceKindObservableForContext(inputContext).Subscribe(OnDeviceChanged).AddTo(this);
            SetWindowInputContext(cachedInputPlayer, inputContext);

            UpdateInputDisplay();
        }

        public void FocusSkipInput()
        {
            if (cachedInputPlayer == null)
            {
                cachedInputPlayer = inputManager.GetInputPlayer(0);
            }

            BindInput();
            if (!hasSkipInputCapture && inputContext != null)
            {
                skipInputCapture = cachedInputPlayer?.CaptureContext(inputContext);
                hasSkipInputCapture = skipInputCapture != null;
            }

            UpdateInputDisplay();
        }

        private void OnDeviceChanged(InputDeviceKind deviceKind)
        {
            UpdateInputDisplay();
        }

        private void UpdateInputDisplay()
        {
            RefreshInputIcons();
        }

        private void RefreshInputIcons()
        {
            if (cachedInputPlayer == null) return;

            var kind = cachedInputPlayer.ActiveDeviceKind.CurrentValue;
            if (kind == InputDeviceKind.Gamepad)
            {
                img_LongPressIconFG.sprite = iconSet_LongPressFG != null ? iconSet_LongPressFG.GetIcon(kind) : null;
                img_LongPressIconBG.sprite = iconSet_LongPressBG != null ? iconSet_LongPressBG.GetIcon(kind) : null;
            }
            else
            {
                img_LongPressIconFG.sprite = iconSet_LongPressFG != null ? iconSet_LongPressFG.GetIcon(kind) : null;
                img_LongPressIconBG.sprite = iconSet_LongPressBG != null ? iconSet_LongPressBG.GetIcon(kind) : null;
            }
        }

        protected override void OnClosed()
        {
            base.OnClosed();
            StopMovie();
            ReleaseSkipInputCapture();
            UnsubscribeEvents();
        }

        private void InitializeTimeline()
        {
            ((Timeline)movieTimeline).Construct(
                unityMusicPlayer: null,             //  Implement Wwise or Unity Audio.
                unityVideoPlayer: unityVideoPlayer
            );
        }

        public void PlayVideo(string videoUrl, Action onMovieStoppedEvent = null, bool bCanSkip = true)
        {
            isSkippable = bCanSkip;
            TF_SkipInputIndicatorRoot?.gameObject.SetActive(isSkippable);
            FocusSkipInput();

            OnMovieStoppedEvent -= onMovieStoppedEvent;
            OnMovieStoppedEvent += onMovieStoppedEvent;

            PrepareAndPlayVideoAsync(videoUrl, gameObject.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTask PrepareAndPlayVideoAsync(string videoUrl, CancellationToken cancellationToken)
        {
            bool isVideoPrepared = false;
            videoFileName.Clear();
            videoFileName.Append(UnityFileUri.Create(videoUrl, UnityFileLocation.StreamingAssets));
            unityVideoPlayer.InitializeVideoPlayer(
                videoUrl: videoFileName.ToString(),
                bLoop: false,
                OnPrepared: () => { isVideoPrepared = true; });

            await UniTask.WaitUntil(() => isVideoPrepared, PlayerLoopTiming.Update, cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            unityVideoRender.SetTargetTexture(((UnityVideoProvider)unityVideoPlayer).CurrentVideoTexture);
            movieTimeline.Play();
        }

        public void StopMovie()
        {
            movieTimeline?.Stop();
        }

        private void OnMovieStopped()
        {
            StopMovie();
            ReleaseSkipInputCapture();
            uiSerivce.CloseAsync(UIWindowName.FullScreenMovie).Forget();

            OnMovieStoppedEvent?.Invoke();
        }

        private void ReleaseSkipInputCapture()
        {
            skipInputCapture?.Dispose();
            skipInputCapture = null;
            hasSkipInputCapture = false;
        }
    }
}
