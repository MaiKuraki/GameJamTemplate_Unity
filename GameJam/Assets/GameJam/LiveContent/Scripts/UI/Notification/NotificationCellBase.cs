using UnityEngine;
using UnityEngine.UI;
using TMPro;
using LitMotion;
using LitMotion.Extensions;
using CycloneGames.Factory.Runtime;

namespace GameJam.UI.Notification
{
    /// <summary>
    /// Base notification cell: pooled, with manual layout instead of a Unity LayoutGroup.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public abstract class NotificationCellBase : MonoBehaviour, IPoolable<NotificationData, NotificationCellBase>
    {
        [Header("References")]
        [SerializeField] protected TextMeshProUGUI messageText;
        [SerializeField] protected Image iconImage;

        [Header("Layout Settings")]
        [SerializeField] protected float iconTextSpacing = 12f;
        [SerializeField] protected float horizontalPadding = 16f;

        [Header("Animation Settings")]
        [SerializeField] protected float enterDuration = 0.35f;
        [SerializeField] protected float exitDuration = 0.25f;
        [SerializeField] protected float repositionDuration = 0.2f;

        [Header("Stack Reposition Timing")]
        [Tooltip("Progress (0-1) at which stack should start repositioning during exit animation.")]
        [SerializeField, Range(0f, 1f)] protected float repositionTriggerProgress = 0.7f;

        protected RectTransform _rectTransform;
        protected CanvasGroup _canvasGroup;

        private IDespawnableMemoryPool<NotificationCellBase> _pool;
        private bool _isPooled;

        private MotionHandle _positionMotion;
        private MotionHandle _alphaMotion;
        private MotionHandle _enterMotion;

        private float _displayDuration;
        private float _elapsedTime;
        private bool _isExiting;
        private bool _hasTriggeredReposition;
        private float _exitStartTime;

        private Vector2 _targetPosition;
        private Vector2 _basePosition;

        private NotificationContainer _container;

        private static readonly Vector2 CenterPivot = new(0.5f, 0.5f);

        public RectTransform RectTransform => _rectTransform;
        public CanvasGroup CanvasGroup => _canvasGroup;
        public float CellHeight => _rectTransform != null ? _rectTransform.rect.height : 0f;
        public bool IsExiting => _isExiting;

        protected abstract Vector2 GetEnterStartOffset();
        protected abstract Vector2 GetExitEndOffset();
        protected abstract Ease GetEnterEase();
        protected abstract Ease GetExitEase();

        protected virtual void Awake()
        {
            _rectTransform = GetComponent<RectTransform>();
            _canvasGroup = GetComponent<CanvasGroup>();
        }

        public void OnSpawned(NotificationData data, IDespawnableMemoryPool<NotificationCellBase> pool)
        {
            _pool = pool;
            _isPooled = true;
            _isExiting = false;
            _hasTriggeredReposition = false;
            _elapsedTime = 0f;
            _displayDuration = data.Duration;
            _container = null;

            if (messageText != null)
            {
                messageText.text = data.Message;
                messageText.ForceMeshUpdate();
            }

            if (iconImage != null)
            {
                bool hasIcon = data.Icon != null;
                iconImage.gameObject.SetActive(hasIcon);
                if (hasIcon) iconImage.sprite = data.Icon;
            }

            UpdateLayout(data.Message, data.Icon);

            _canvasGroup.alpha = 0f;
            gameObject.SetActive(true);
        }

        public void OnDespawned()
        {
            CancelAllMotions();
            _isPooled = false;
            _pool = null;
            _container = null;
            gameObject.SetActive(false);
        }

        public void Dispose()
        {
            CancelAllMotions();
            if (this != null && gameObject != null)
                Destroy(gameObject);
        }

        /// <summary>
        /// Called by the container after it re-parents this cell.
        /// </summary>
        public void SetContainer(NotificationContainer container)
        {
            _container = container;
        }

        public void SetTargetPosition(Vector2 position, bool animate = true)
        {
            _basePosition = position;

            if (!_isPooled) return;

            if (_positionMotion.IsActive())
                _positionMotion.Cancel();

            if (animate && gameObject.activeInHierarchy)
            {
                _positionMotion = LMotion.Create(_rectTransform.anchoredPosition, position, repositionDuration)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                    .WithEase(Ease.OutQuart)
                    .BindToAnchoredPosition(_rectTransform);
            }
            else
            {
                _rectTransform.anchoredPosition = position;
            }

            _targetPosition = position;
        }

        public void PlayEnterAnimation()
        {
            Vector2 startOffset = GetEnterStartOffset();
            Vector2 startPos = _basePosition + startOffset;
            _rectTransform.anchoredPosition = startPos;

            CancelAllMotions();

            _enterMotion = LMotion.Create(startPos, _basePosition, enterDuration)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithEase(GetEnterEase())
                .BindToAnchoredPosition(_rectTransform);

            _alphaMotion = LMotion.Create(0f, 1f, enterDuration * 0.6f)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithEase(Ease.OutQuad)
                .BindToAlpha(_canvasGroup);
        }

        public void ForceExit()
        {
            if (_isExiting) return;
            PlayExitAnimation();
        }

        private void PlayExitAnimation()
        {
            if (_isExiting) return;
            _isExiting = true;
            _hasTriggeredReposition = false;
            _exitStartTime = Time.time;

            CancelAllMotions();

            Vector2 endOffset = GetExitEndOffset();
            Vector2 endPos = _rectTransform.anchoredPosition + endOffset;

            _positionMotion = LMotion.Create(_rectTransform.anchoredPosition, endPos, exitDuration)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithEase(GetExitEase())
                .WithOnComplete(OnExitComplete)
                .BindToAnchoredPosition(_rectTransform);

            _alphaMotion = LMotion.Create(_canvasGroup.alpha, 0f, exitDuration)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithEase(Ease.InQuad)
                .BindToAlpha(_canvasGroup);

            // Reposition fires from Update() once repositionTriggerProgress passes the threshold; 0 means fire now.
            if (repositionTriggerProgress <= 0f)
            {
                _hasTriggeredReposition = true;
                _container?.OnCellReadyForReposition();
            }
        }

        private void OnExitComplete()
        {
            if (!_isPooled) return;

            _container?.RemoveCell(this);
            _pool?.Despawn(this);
        }

        public void Tick(float deltaTime, float currentTime)
        {
            if (!_isPooled) return;

            if (_isExiting && !_hasTriggeredReposition)
            {
                float exitProgress = (currentTime - _exitStartTime) / exitDuration;
                if (exitProgress >= repositionTriggerProgress)
                {
                    _hasTriggeredReposition = true;
                    _container?.OnCellReadyForReposition();
                }
                return;
            }

            if (_isExiting) return;

            _elapsedTime += deltaTime;
            if (_elapsedTime >= _displayDuration)
            {
                PlayExitAnimation();
            }
        }

        /// <summary>
        /// Manual layout; no Unity LayoutGroup involved.
        /// </summary>
        protected virtual void UpdateLayout(string text, Sprite icon)
        {
            if (messageText == null) return;

            bool hasIcon = icon != null && iconImage != null;
            float textWidth = messageText.GetPreferredValues(text).x;
            float iconWidth = hasIcon ? iconImage.rectTransform.rect.width : 0f;
            float spacing = hasIcon ? iconTextSpacing : 0f;
            float totalWidth = horizontalPadding + iconWidth + spacing + textWidth + horizontalPadding;

            Vector2 size = _rectTransform.sizeDelta;
            size.x = totalWidth;
            _rectTransform.sizeDelta = size;

            float currentX = -totalWidth * 0.5f + horizontalPadding;

            if (hasIcon && iconImage != null)
            {
                iconImage.rectTransform.pivot = CenterPivot;
                iconImage.rectTransform.anchoredPosition = new Vector2(currentX + iconWidth * 0.5f, 0f);
                currentX += iconWidth + spacing;
            }

            if (messageText.rectTransform != null)
            {
                messageText.rectTransform.pivot = CenterPivot;
                messageText.rectTransform.sizeDelta = new Vector2(textWidth, messageText.rectTransform.sizeDelta.y);
                messageText.rectTransform.anchoredPosition = new Vector2(currentX + textWidth * 0.5f, 0f);
            }
        }

        private void CancelAllMotions()
        {
            if (_positionMotion.IsActive()) _positionMotion.Cancel();
            if (_alphaMotion.IsActive()) _alphaMotion.Cancel();
            if (_enterMotion.IsActive()) _enterMotion.Cancel();
        }

        private void OnDisable()
        {
            CancelAllMotions();
        }
    }
}