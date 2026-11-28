using System.Collections;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    public class DelayActiveDebugCanvas : MonoBehaviour
    {
        [SerializeField] private Canvas canvas;
        [SerializeField] private float delaySeconds = 0.1f;

        private CanvasGroup _canvasGroup;

        private void Awake()
        {
            CacheComponents();
            HideImmediately();
        }

        private void Start()
        {
            StartCoroutine(DelayEnableCanvas());
        }

        private IEnumerator DelayEnableCanvas()
        {
            yield return new WaitForSeconds(delaySeconds);

            if (canvas != null)
            {
                canvas.enabled = true;
            }
        }

        private void CacheComponents()
        {
            if (canvas == null)
            {
                canvas = GetComponent<Canvas>();
            }

            if (!TryGetComponent(out _canvasGroup))
            {
                _canvasGroup = gameObject.AddComponent<CanvasGroup>();
            }
        }

        private void HideImmediately()
        {
            if (_canvasGroup != null)
            {
                _canvasGroup.alpha = 0f;
                _canvasGroup.interactable = false;
                _canvasGroup.blocksRaycasts = false;
            }

            if (canvas != null)
            {
                canvas.enabled = false;
            }
        }
    }
}
