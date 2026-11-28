using System.Collections.Generic;
using UnityEngine;

namespace GameJam.UI.Notification
{
    /// <summary>
    /// Manages notification stacking for a single anchor point.
    /// Implements manual layout calculation for optimal performance.
    /// </summary>
    public sealed class NotificationContainer : MonoBehaviour
    {
        private readonly struct PendingNotification
        {
            public readonly NotificationCellBase Prefab;
            public readonly NotificationData Data;

            public PendingNotification(NotificationCellBase prefab, in NotificationData data)
            {
                Prefab = prefab;
                Data = data;
            }
        }

        [SerializeField] private NotificationAnchor anchor;
        [SerializeField] private int maxVisibleNotifications = 6;
        [SerializeField] private float stackSpacing = 8f;

        private RectTransform _rectTransform;

        // Pre-allocated list to avoid resize GC
        private readonly List<NotificationCellBase> _activeCells = new(12);
        private readonly Queue<PendingNotification> _pendingNotifications = new(16);

        public NotificationAnchor Anchor => anchor;

        private void Awake()
        {
            _rectTransform = GetComponent<RectTransform>();
        }

        private void Update()
        {
            if (_activeCells.Count == 0) return;

            float deltaTime = Time.deltaTime;
            float currentTime = Time.time;

            for (int i = _activeCells.Count - 1; i >= 0; i--)
            {
                NotificationCellBase cell = _activeCells[i];
                if (cell == null) continue;

                cell.Tick(deltaTime, currentTime);
            }
        }

        /// <summary>
        /// Queues a notification and spawns it when this container has visual capacity.
        /// </summary>
        public void Enqueue(NotificationCellBase prefab, in NotificationData data)
        {
            if (prefab == null) return;

            _pendingNotifications.Enqueue(new PendingNotification(prefab, data));
            TrySpawnPending();
        }

        /// <summary>
        /// Removes a cell and triggers smooth stack repositioning.
        /// </summary>
        public void RemoveCell(NotificationCellBase cell)
        {
            if (cell == null) return;

            if (!_activeCells.Remove(cell)) return;

            TrySpawnPending();
            RecalculateStackLayout(animateExisting: true);
        }

        /// <summary>
        /// Called when an exiting cell reaches the reposition trigger point.
        /// Triggers smooth repositioning for remaining cells.
        /// </summary>
        public void OnCellReadyForReposition()
        {
            RecalculateStackLayout(animateExisting: true);
        }

        /// <summary>
        /// Simple stack layout: exiting cells are always skipped.
        /// Non-exiting cells are positioned sequentially.
        /// </summary>
        private void RecalculateStackLayout(bool animateExisting)
        {
            float currentY = 0f;
            bool stacksDownward = IsDownwardStack();
            float yDirection = stacksDownward ? -1f : 1f;

            for (int i = 0; i < _activeCells.Count; i++)
            {
                var cell = _activeCells[i];
                if (cell == null) continue;

                // Skip all exiting cells - they don't affect layout
                if (cell.IsExiting)
                {
                    continue;
                }

                float cellWidth = cell.RectTransform.rect.width;
                float cellHeight = cell.CellHeight;

                // Calculate Y position (centered on cell height)
                float yPosition = currentY + (cellHeight * 0.5f * yDirection);
                float xPosition = GetXPositionForAnchor(cellWidth);

                Vector2 targetPos = new Vector2(xPosition, yPosition);

                // New cells (alpha near 0) don't animate position, just set directly
                bool shouldAnimate = animateExisting && cell.CanvasGroup.alpha > 0.01f;
                cell.SetTargetPosition(targetPos, shouldAnimate);

                currentY += (cellHeight + stackSpacing) * yDirection;
            }
        }

        /// <summary>
        /// Gets X position offset based on anchor.
        /// </summary>
        private float GetXPositionForAnchor(float cellWidth)
        {
            float halfWidth = cellWidth * 0.5f;

            return anchor switch
            {
                NotificationAnchor.TopLeft or NotificationAnchor.BottomLeft => halfWidth,
                NotificationAnchor.TopRight or NotificationAnchor.BottomRight => -halfWidth,
                NotificationAnchor.TopCenter => 0f,
                _ => 0f
            };
        }

        /// <summary>
        /// Determines stack direction based on anchor position.
        /// </summary>
        private bool IsDownwardStack()
        {
            return anchor == NotificationAnchor.TopLeft
                || anchor == NotificationAnchor.TopRight
                || anchor == NotificationAnchor.TopCenter;
        }

        /// <summary>
        /// Clears all active notifications immediately.
        /// </summary>
        public void ClearAll()
        {
            _pendingNotifications.Clear();

            for (int i = _activeCells.Count - 1; i >= 0; i--)
            {
                if (_activeCells[i] != null && !_activeCells[i].IsExiting)
                {
                    _activeCells[i].ForceExit();
                }
            }
        }

        private void TrySpawnPending()
        {
            while (_pendingNotifications.Count > 0 && _activeCells.Count < maxVisibleNotifications)
            {
                PendingNotification request = _pendingNotifications.Peek();
                NotificationCellBase cell = NotificationPoolSystem.Spawn(request.Prefab, request.Data);
                if (cell == null)
                {
                    break;
                }

                _pendingNotifications.Dequeue();
                ActivateCell(cell);
            }
        }

        private void ActivateCell(NotificationCellBase cell)
        {
            cell.transform.SetParent(_rectTransform, false);
            cell.SetContainer(this);
            _activeCells.Add(cell);

            RecalculateStackLayout(animateExisting: true);
            cell.PlayEnterAnimation();
        }
    }
}