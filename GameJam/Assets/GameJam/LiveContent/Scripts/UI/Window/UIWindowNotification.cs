using UnityEngine;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using GameJam.Service;
using GameJam.UI.Notification;

namespace GameJam.UI
{
    /// <summary>
    /// Root window for the notification system.
    /// Manages containers for all anchor points.
    /// Handles cross-scene recreation gracefully.
    /// </summary>
    public class UIWindowNotification : UIWindow
    {
        [Header("Containers")]
        [SerializeField] private NotificationContainer containerTopLeft;
        [SerializeField] private NotificationContainer containerTopRight;
        [SerializeField] private NotificationContainer containerTopCenter;
        [SerializeField] private NotificationContainer containerBottomLeft;
        [SerializeField] private NotificationContainer containerBottomRight;

        [Header("Cell Prefabs")]
        [SerializeField] private NotificationCellBase prefabLeft;
        [SerializeField] private NotificationCellBase prefabRight;
        [SerializeField] private NotificationCellBase prefabCenter;

        [Header("Performance")]
        [SerializeField, Min(1)] private int pendingNotificationsPerFrame = 16;

        protected override void Awake()
        {
            base.Awake();
            RegisterPrefabs();
        }

        private void Start()
        {
            // Process any pending notifications queued before window was available
            ProcessPendingNotifications();
        }

        // 新版 UIWindow 基类不再声明 virtual Update,Unity 魔法方法直接定义即可。
        protected void Update()
        {
            // Continuously process pending notifications (handles cross-thread queuing)
            ProcessPendingNotifications();
        }

        private void ProcessPendingNotifications()
        {
            var service = Singleton<NotificationService>.Instance;
            if (service != null && service.HasPendingNotifications)
            {
                service.ProcessPending(pendingNotificationsPerFrame);
            }
        }

        private void RegisterPrefabs()
        {
            // Just register prefabs - pool system manages its own lifecycle
            if (prefabLeft != null)
                NotificationPoolSystem.RegisterPrefab(prefabLeft);
            if (prefabRight != null)
                NotificationPoolSystem.RegisterPrefab(prefabRight);
            if (prefabCenter != null)
                NotificationPoolSystem.RegisterPrefab(prefabCenter);
        }

        protected override void OnDestroy()
        {
            // Clear active notifications in containers
            ClearAllNotifications();

            base.OnDestroy();
        }

        /// <summary>
        /// Gets the container for the specified anchor position.
        /// </summary>
        public NotificationContainer GetContainer(NotificationAnchor anchor)
        {
            return anchor switch
            {
                NotificationAnchor.TopLeft => containerTopLeft,
                NotificationAnchor.TopRight => containerTopRight,
                NotificationAnchor.TopCenter => containerTopCenter,
                NotificationAnchor.BottomLeft => containerBottomLeft,
                NotificationAnchor.BottomRight => containerBottomRight,
                _ => containerTopLeft
            };
        }

        /// <summary>
        /// Gets the appropriate prefab for the notification data.
        /// </summary>
        public NotificationCellBase GetPrefab(in NotificationData data)
        {
            // Explicit type takes priority
            if (data.Type != NotificationType.Default)
            {
                return data.Type switch
                {
                    NotificationType.Left => prefabLeft,
                    NotificationType.Right => prefabRight,
                    NotificationType.Center => prefabCenter,
                    _ => prefabLeft
                };
            }

            // Auto-select based on anchor
            return data.Anchor switch
            {
                NotificationAnchor.TopLeft or NotificationAnchor.BottomLeft => prefabLeft,
                NotificationAnchor.TopRight or NotificationAnchor.BottomRight => prefabRight,
                NotificationAnchor.TopCenter => prefabCenter,
                _ => prefabLeft
            };
        }

        /// <summary>
        /// Shows a notification directly (called by NotificationService).
        /// </summary>
        public void ShowNotification(in NotificationData data)
        {
            var prefab = GetPrefab(data);
            if (prefab == null)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.LogWarning($"[UIWindowNotification] No prefab assigned for type {data.Type}");
#endif
                return;
            }

            var container = GetContainer(data.Anchor);
            if (container != null)
            {
                container.Enqueue(prefab, data);
            }
        }

        /// <summary>
        /// Clears all notifications in all containers.
        /// </summary>
        public void ClearAllNotifications()
        {
            containerTopLeft?.ClearAll();
            containerTopRight?.ClearAll();
            containerTopCenter?.ClearAll();
            containerBottomLeft?.ClearAll();
            containerBottomRight?.ClearAll();
        }
    }
}