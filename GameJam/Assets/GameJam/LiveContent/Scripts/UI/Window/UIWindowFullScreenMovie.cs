using System;
using System.Text;
using System.Threading;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Input.Generated;
using GameJam.Service.Media;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.UI
{
    public class UIWindowFullScreenMovie : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowFullScreenMovie]";

        private IUnityVideoPlayer unityVideoPlayer => GameContext != null ? GameContext.VideoPlayer : null;
        private Timeline movieTimeline => GameContext != null ? GameContext.MovieTimeline : null;

        private IInputPlayer _cachedInputPlayer;
        private InputContext _inputContext;
        private IDisposable _skipInputCapture;
        private bool _hasSkipInputCapture;
        private bool _viewInitialized;
        private bool _eventsSubscribed;
        private bool _isClosing;

        [SerializeField] private UnityVideoRender unityVideoRender;
        [SerializeField] private Image progressBar;
        [SerializeField] private Transform TF_SkipInputIndicatorRoot;
        [SerializeField] private Image img_LongPressIconFG;
        [SerializeField] private Image img_LongPressIconBG;
        [SerializeField] private InputDeviceIconSet iconSet_LongPressFG;
        [SerializeField] private InputDeviceIconSet iconSet_LongPressBG;

        private readonly StringBuilder _videoFileName = new StringBuilder();
        public Action OnMovieStoppedEvent;

        private bool _isSkippable;

        /// <summary>True once the timeline has entered PlayingState for this window session.</summary>
        public bool IsPlaybackStarted => !_isClosing && movieTimeline != null && movieTimeline.State == movieTimeline.PlayingState;

        /// <summary>Frame count when timeline.Play() was executed for the current playback; 0 before playback.</summary>
        public int PlaybackStartedFrame { get; private set; }

        protected override void OnOpening()
        {
            base.OnOpening();
            _isClosing = false;

            if (!_viewInitialized)
            {
                _cachedInputPlayer = GameContext?.Input != null ? GameContext.Input.GetInputPlayer(0) : null;
                BindInput();
                _viewInitialized = true;
            }

            SubscribeEvents();
            if (TF_SkipInputIndicatorRoot != null) TF_SkipInputIndicatorRoot.gameObject.SetActive(false);
        }

        private void SubscribeEvents()
        {
            if (_eventsSubscribed || movieTimeline == null) return;
            movieTimeline.OnPlaybackEnded += OnMovieStopped;
            _eventsSubscribed = true;
        }

        private void UnsubscribeEvents()
        {
            if (!_eventsSubscribed) return;
            if (movieTimeline != null)
                movieTimeline.OnPlaybackEnded -= OnMovieStopped;
            _eventsSubscribed = false;
        }

        private void BindInput()
        {
            if (_inputContext != null || _cachedInputPlayer == null) return;

            ScalarCommand scalarCommand = new ScalarCommand(progress =>
            {
                if (!_isSkippable) return;
                if (progress < 0)
                {
                    if (progressBar != null) progressBar.gameObject.SetActive(false);
                }
                else
                {
                    if (progressBar != null)
                    {
                        progressBar.gameObject.SetActive(true);
                        progressBar.fillAmount = progress;
                    }

                    if (progress >= 1f) OnMovieStopped();
                }
            });

            _inputContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(_cachedInputPlayer.GetLongPressProgressObservable(InputActions.Actions.UI_SkipMovie), scalarCommand)
                .AddTo(gameObject);

            _cachedInputPlayer.GetActiveDeviceKindObservableForContext(_inputContext).Subscribe(OnDeviceChanged).AddTo(this);
            SetWindowInputContext(_cachedInputPlayer, _inputContext);
            RefreshInputIcons();
        }

        public void FocusSkipInput()
        {
            if (_cachedInputPlayer == null && GameContext?.Input != null)
                _cachedInputPlayer = GameContext.Input.GetInputPlayer(0);

            BindInput();
            if (!_hasSkipInputCapture && _inputContext != null && _cachedInputPlayer != null)
            {
                _skipInputCapture = _cachedInputPlayer.CaptureContext(_inputContext);
                _hasSkipInputCapture = _skipInputCapture != null;
            }

            RefreshInputIcons();
        }

        private void OnDeviceChanged(InputDeviceKind deviceKind)
        {
            RefreshInputIcons();
        }

        private void RefreshInputIcons()
        {
            if (_cachedInputPlayer == null) return;
            InputDeviceKind kind = _cachedInputPlayer.ActiveDeviceKind.CurrentValue;
            if (img_LongPressIconFG != null)
                img_LongPressIconFG.sprite = iconSet_LongPressFG != null ? iconSet_LongPressFG.GetIcon(kind) : null;
            if (img_LongPressIconBG != null)
                img_LongPressIconBG.sprite = iconSet_LongPressBG != null ? iconSet_LongPressBG.GetIcon(kind) : null;
        }

        protected override void OnClosing()
        {
            _isClosing = true;
            // Unsubscribe BEFORE StopMovie so Stop cannot re-enter OnMovieStopped and fire the scene callback during exit.
            UnsubscribeEvents();
            StopMovie();
            ReleaseSkipInputCapture();
            base.OnClosing();
        }

        protected override void OnDestroy()
        {
            UnsubscribeEvents();
            StopMovie();
            ReleaseSkipInputCapture();
            base.OnDestroy();
        }

        /// <summary>Fire-and-forget playback for callers that do not need a readiness barrier.</summary>
        public void PlayVideo(string videoUrl, Action onMovieStoppedEvent = null, bool bCanSkip = true)
        {
            PreparePlaybackRequest(onMovieStoppedEvent, bCanSkip);
            PlayLegacyFlowAsync(videoUrl, this.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>
        /// Opens playback and resolves once the video is prepared, playing and has rendered a full frame.
        /// Intended for scene lifecycles that call this inside OnInitializeAsync under the opaque transition cover,
        /// so SceneFlow only lifts the cover after playback is already running. On failure/timeout returns false
        /// without invoking onMovieStoppedEvent, leaving fallback to the caller.
        /// </summary>
        public async UniTask<bool> PlayVideoAndWaitForPlaybackAsync(
            string videoUrl,
            Action onMovieStoppedEvent = null,
            bool bCanSkip = true,
            float prepareTimeoutSeconds = 20f,
            CancellationToken cancellationToken = default)
        {
            PreparePlaybackRequest(onMovieStoppedEvent, bCanSkip);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this.GetCancellationTokenOnDestroy());
            return await PrepareAndPlayInternalAsync(videoUrl, prepareTimeoutSeconds, linked.Token);
        }

        private void PreparePlaybackRequest(Action onMovieStoppedEvent, bool bCanSkip)
        {
            _isSkippable = bCanSkip;
            _isClosing = false;
            if (TF_SkipInputIndicatorRoot != null) TF_SkipInputIndicatorRoot.gameObject.SetActive(_isSkippable);
            FocusSkipInput();

            OnMovieStoppedEvent = onMovieStoppedEvent;
            SubscribeEvents();
        }

        private async UniTask PlayLegacyFlowAsync(string videoUrl, CancellationToken cancellationToken)
        {
            bool started = await PrepareAndPlayInternalAsync(videoUrl, 0f, cancellationToken);
            if (!started && !cancellationToken.IsCancellationRequested && !_isClosing)
                OnMovieStopped();
        }

        private async UniTask<bool> PrepareAndPlayInternalAsync(string videoUrl, float prepareTimeoutSeconds, CancellationToken cancellationToken)
        {
            IUnityVideoPlayer player = unityVideoPlayer;
            Timeline timeline = movieTimeline;
            if (player == null || timeline == null || unityVideoRender == null)
            {
                Debug.LogWarning($"{DEBUG_FLAG} Video player, timeline or render target unavailable; skipping movie.");
                return false;
            }

            bool isVideoPrepared = false;
            _videoFileName.Clear();
            _videoFileName.Append(CycloneGames.IO.Unity.UnityFileUri.Create(videoUrl, CycloneGames.IO.Unity.UnityFileLocation.StreamingAssets));
            player.InitializeVideoPlayer(
                videoUrl: _videoFileName.ToString(),
                bLoop: false,
                OnPrepared: () => { isVideoPrepared = true; });

            // Pause-aware wait: freezes while Unity Editor is paused and caps per-frame unscaled delta so resume never fast-forwards.
            float elapsed = 0f;
            bool hasTimeout = prepareTimeoutSeconds > 0f;
            while (!isVideoPrepared)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (this == null) return false;

                if (hasTimeout && elapsed >= prepareTimeoutSeconds)
                {
                    Debug.LogWarning($"{DEBUG_FLAG} Video prepare timed out after {prepareTimeoutSeconds:F1}s: {videoUrl}");
                    return false;
                }

                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                if (!IsEditorPaused) elapsed += Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (player is UnityVideoProvider concreteProvider)
                unityVideoRender.SetTargetTexture(concreteProvider.CurrentVideoTexture);
            timeline.Play();
            PlaybackStartedFrame = Time.frameCount;

            float playWait = 0f;
            while (!IsVideoPlaying(player) && playWait < 2f)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (this == null) return false;
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                if (!IsEditorPaused) playWait += Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
            }

            if (!IsVideoPlaying(player))
            {
                Debug.LogWarning($"{DEBUG_FLAG} Video player did not enter playing state after Play().");
                return false;
            }

            // Ensure the decoded frame is in RenderTexture before the transition presenter is allowed to reveal it.
            await UniTask.NextFrame(PlayerLoopTiming.LastPostLateUpdate, cancellationToken);
            return true;
        }

        public void StopMovie()
        {
            movieTimeline?.Stop();
        }

        private void OnMovieStopped()
        {
            if (_isClosing) return;
            _isClosing = true;

            UnsubscribeEvents();
            StopMovie();
            ReleaseSkipInputCapture();

            Action callback = OnMovieStoppedEvent;
            OnMovieStoppedEvent = null;

            if (GameContext != null)
                GameContext.UI.CloseAsync(WindowId, ChildClosePolicy.Cascade, CancellationToken.None).Forget();

            callback?.Invoke();
        }

        private void ReleaseSkipInputCapture()
        {
            _skipInputCapture?.Dispose();
            _skipInputCapture = null;
            _hasSkipInputCapture = false;
        }

        private static bool IsVideoPlaying(IUnityVideoPlayer player)
        {
            return player is UnityVideoProvider concrete ? concrete.IsCurrentVideoPlaying : true;
        }

        private static bool IsEditorPaused
        {
            get
            {
#if UNITY_EDITOR
                return UnityEditor.EditorApplication.isPaused;
#else
                return false;
#endif
            }
        }
    }
}
