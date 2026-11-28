using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityStarter.UI;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.Scene
{
    /// <summary>
    /// Lives on the root of the additively loaded GridWipe transition scene.
    /// Cover = Progress 1 -> 0 (tiles fill the screen), Reveal = 0 -> 1 (tiles clear away).
    /// </summary>
    public sealed class GridWipeTransitionBehaviour : MonoBehaviour
    {
        /// <summary>
        /// Overlay ordering contract (UIFramework.prefab layer ranges are 1000-9000):
        /// - Below Layer_System_9000, other transition scenes (10000) and the debug canvases
        ///   (DebugSheetCanvas 10001, IngameDebugConsole 10002): system and debug UI stay on top.
        /// - Above Layer_FullScreenMovieOverlay_8000 and every lower game layer.
        /// NOTE: this Canvas is ScreenSpaceOverlay, so it still draws after all WorldSpace /
        /// ScreenSpaceCamera layers. The numeric contract matches the framework's layer ordering;
        /// final draw order is determined by renderMode, not by sortingOrder alone.
        /// </summary>
        public const int TransitionOverlayOrder = 8500;

        [SerializeField] private UGUIGridWipeEffect _effect;
        [SerializeField] private GameObject _progressRoot;
        [SerializeField] private TMP_Text _progressText;
        [SerializeField] private TMP_Text _messageText;
        [SerializeField] private Slider _progressSlider;

        private GridWipeTransitionData _data;

        private void Awake()
        {
            // Single source of truth: the prefab value is only an editor preview.
            Canvas canvas = GetComponentInChildren<Canvas>(true);
            if (canvas != null) canvas.sortingOrder = TransitionOverlayOrder;

            if (_effect == null) _effect = GetComponentInChildren<UGUIGridWipeEffect>(true);
            if (_effect != null) _effect.Progress = 1f; // fully cleared, nothing covering the screen
            ShowProgress(false);
        }

        public void InitTransitionData(GridWipeTransitionData data)
        {
            _data = data;
            if (_effect == null) return;

            if (data.EnterTextureA != null) _effect.SetTextureA(data.EnterTextureA);
            if (data.EnterTextureB != null)
            {
                _effect.SetTextureB(data.EnterTextureB);
                _effect.SetUseTextureB(true);
            }
        }

        public async UniTask StartTransition(CancellationToken cancellationToken)
        {
            if (_effect == null) return;

            _effect.Configure(_data.EnterPattern, _data.EnterAnim, _data.Shape);
            await AnimateProgress(1f, 0f, _data.EnterDuration, cancellationToken);

            ShowProgress(true);
            if (_data.LoadingDelay > 0f)
            {
                await UniTask.Delay(System.TimeSpan.FromSeconds(_data.LoadingDelay),
                    DelayType.Realtime, PlayerLoopTiming.Update, cancellationToken);
            }
        }

        public async UniTask EndTransition(CancellationToken cancellationToken)
        {
            if (_effect == null) return;

            ShowProgress(false);
            _effect.Configure(_data.ExitPattern, _data.ExitAnim, _data.Shape);
            await AnimateProgress(0f, 1f, _data.ExitDuration, cancellationToken);
        }

        public void Report(LoadingProgressData progress)
        {
            ShowProgress(progress.State != ELoadingState.Loaded && progress.Progress > 0.001f);
            if (_progressText != null) _progressText.text = progress.Progress.ToString("P1");
            if (_messageText != null) _messageText.text = progress.Message;
            if (_progressSlider != null) _progressSlider.value = progress.Progress;
        }

        private async UniTask AnimateProgress(float from, float to, float duration, CancellationToken cancellationToken)
        {
            float elapsed = 0f;
            _effect.Progress = from;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                _effect.Progress = Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / duration));
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken: cancellationToken);
            }

            _effect.Progress = to;
        }

        private void ShowProgress(bool visible)
        {
            if (_progressRoot != null) _progressRoot.SetActive(visible);
        }
    }
}
