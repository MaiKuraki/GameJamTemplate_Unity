using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using LitMotion.Extensions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.Scene
{
    public class SimpleTransitionDirectorBehaviour : MonoBehaviour
    {
        [SerializeField] CanvasGroup m_CanvasGroup;
        [SerializeField] TMP_Text m_ProgressText;
        [SerializeField] TMP_Text m_MessageText;
        [SerializeField] Slider m_ProgressSlider;
        [SerializeField] Transform m_Spinner;

        public CanvasGroup CanvasGroup => m_CanvasGroup;
        public TMP_Text ProgressText => m_ProgressText;
        public TMP_Text MessageText => m_MessageText;
        public Slider ProgressSlider => m_ProgressSlider;

        private float EnterTransitionDuration;
        private float ExitTransitionDuration;

        void Awake()
        {
            if (m_CanvasGroup) m_CanvasGroup.alpha = 0;
            SetPorgressGroupVisibility(false);
            SetSpinnerVisibility(false);
        }

        public void SetPorgressGroupVisibility(bool bNewVisible)
        {
            if (ProgressText?.gameObject.activeInHierarchy != bNewVisible) ProgressText?.gameObject.SetActive(bNewVisible);
            if (MessageText?.gameObject.activeInHierarchy != bNewVisible) MessageText?.gameObject.SetActive(bNewVisible);
            if (ProgressSlider?.gameObject.activeInHierarchy != bNewVisible) ProgressSlider?.gameObject.SetActive(bNewVisible);
        }

        public void SetSpinnerVisibility(bool bNewVisible)
        {
            m_Spinner?.gameObject?.SetActive(bNewVisible);
        }

        public void InitTransitionData(float EnterTransitionDuration, float ExitTransitionDuration)
        {
            this.EnterTransitionDuration = EnterTransitionDuration;
            this.ExitTransitionDuration = ExitTransitionDuration;
        }

        public async UniTask StartTransition(CancellationToken cancellationToken)
        {
            if (this == null || gameObject == null)
            {
                UnityEngine.Debug.LogError("[SimpleTransitionDirectorBehaviour] StartTransition called but object is null or destroyed");
                return;
            }

            if (m_CanvasGroup == null)
            {
                UnityEngine.Debug.LogWarning("[SimpleTransitionDirectorBehaviour] StartTransition: m_CanvasGroup is null, skipping fade-in animation");
                return;
            }

            if (m_CanvasGroup.gameObject == null)
            {
                UnityEngine.Debug.LogError("[SimpleTransitionDirectorBehaviour] StartTransition: m_CanvasGroup.gameObject is null");
                return;
            }

            try
            {
                await LMotion.Create(m_CanvasGroup.alpha, 1f, EnterTransitionDuration)
                            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                            .WithCancelOnError(true)
                            .WithOnComplete(() => { SetSpinnerVisibility(true); })
                            .BindToAlpha(m_CanvasGroup)
                            .ToUniTask(cancellationToken);
            }
            catch (System.OperationCanceledException)
            {
                UnityEngine.Debug.LogWarning("[SimpleTransitionDirectorBehaviour] StartTransition animation was canceled");
                throw;
            }
            catch (System.Exception ex)
            {
                UnityEngine.Debug.LogError($"[SimpleTransitionDirectorBehaviour] StartTransition animation failed: {ex.Message}\n{ex.StackTrace}");
                throw;
            }
        }

        public async UniTask EndTransition(CancellationToken cancellationToken)
        {
            if (this == null || gameObject == null)
            {
                UnityEngine.Debug.LogError("[SimpleTransitionDirectorBehaviour] EndTransition called but object is null or destroyed");
                return;
            }

            if (m_CanvasGroup == null)
            {
                UnityEngine.Debug.LogWarning("[SimpleTransitionDirectorBehaviour] EndTransition: m_CanvasGroup is null, skipping fade-out animation");
            }
            else if (m_CanvasGroup.gameObject == null)
            {
                UnityEngine.Debug.LogError("[SimpleTransitionDirectorBehaviour] EndTransition: m_CanvasGroup.gameObject is null");
            }
            else
            {
                try
                {
                    await LMotion.Create(m_CanvasGroup.alpha, 0f, ExitTransitionDuration)
                        .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                        .WithCancelOnError(true)
                        .BindToAlpha(m_CanvasGroup)
                        .ToUniTask(cancellationToken);
                }
                catch (System.OperationCanceledException)
                {
                    UnityEngine.Debug.LogWarning("[SimpleTransitionDirectorBehaviour] EndTransition animation was canceled");
                    throw;
                }
                catch (System.Exception ex)
                {
                    // Animation may fail if object is destroyed during execution
                    // Log as error for debugging - this should not happen in normal flow
                    UnityEngine.Debug.LogError($"[SimpleTransitionDirectorBehaviour] EndTransition animation failed: {ex.Message}\n{ex.StackTrace}");
                }
            }
            
            if (this == null || gameObject == null)
            {
                UnityEngine.Debug.LogWarning("[SimpleTransitionDirectorBehaviour] Object was destroyed during EndTransition, skipping cleanup");
                return;
            }

            try
            {
                SetSpinnerVisibility(false);
            }
            catch (System.Exception ex)
            {
                UnityEngine.Debug.LogError($"[SimpleTransitionDirectorBehaviour] Failed to set spinner visibility: {ex.Message}\n{ex.StackTrace}");
            }
        }
    }
}