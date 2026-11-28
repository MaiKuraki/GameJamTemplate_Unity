using UnityDebugSheet;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    [RequireComponent(typeof(CanvasGroup))]
    public class GameJamCanvasGroupDrawerBackdrop : DrawerBackdrop
    {
        [SerializeField] private CanvasGroup _canvasGroup;

        private bool _missingCanvasGroupReported;

        private void Awake()
        {
            TryCacheCanvasGroup();
        }

        protected override void OnStart()
        {
            base.OnStart();
            TryCacheCanvasGroup();
        }

        protected override void SetProgressInternal(float visibility)
        {
            if (!TryCacheCanvasGroup())
            {
                return;
            }

            _canvasGroup.alpha = visibility;
        }

        protected override void SetInteractable(bool interactable)
        {
            if (!TryCacheCanvasGroup())
            {
                return;
            }

            _canvasGroup.interactable = interactable;
        }

        private bool TryCacheCanvasGroup()
        {
            if (_canvasGroup != null)
            {
                return true;
            }

            if (TryGetComponent(out _canvasGroup))
            {
                return true;
            }

            if (!_missingCanvasGroupReported)
            {
                Debug.LogError("[GameJamCanvasGroupDrawerBackdrop] CanvasGroup is missing.");
                _missingCanvasGroupReported = true;
            }

            return false;
        }
    }
}
