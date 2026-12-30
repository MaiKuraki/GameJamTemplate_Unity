using UnityEngine;
using CycloneGames.UIFramework.Runtime;
using GameJam.Service;
using GameJam.UI.Notification;

namespace GameJam.UI
{
    /// <summary>
    /// Root window of the notification system: one container per anchor point, recreated with the scene.
    /// </summary>
    public class UIWindowNotification : UIWindow, IGameWindowInitializer
    {
        public GameJam.Runtime.IGameContext GameContext { get; private set; }

        public void Initialize(GameJam.Runtime.IGameContext context, WindowOpenInfo openInfo)
        {
            GameContext = context;
        }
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
            ProcessPendingNotifications();
        }

        // The UIWindow base no longer declares a virtual Update, so define the magic method here.
        protected void Update()
        {
            // Runs every frame because notifications can be queued from other threads.
            ProcessPendingNotifications();
        }

        private void ProcessPendingNotifications()
        {
            var service = GameContext != null ? GameContext.Notifications : GameWindowContextResolver.Resolve(this)?.Notifications;
            if (service != null && service.HasPendingNotifications)
            {
                service.ProcessPending(pendingNotificationsPerFrame);
            }
        }

        private void RegisterPrefabs()
        {
            // Cell lifetime belongs to the pool system; the window only registers prefabs.
            if (prefabLeft != null)
                NotificationPoolSystem.RegisterPrefab(prefabLeft);
            if (prefabRight != null)
                NotificationPoolSystem.RegisterPrefab(prefabRight);
            if (prefabCenter != null)
                NotificationPoolSystem.RegisterPrefab(prefabCenter);
        }

        protected override void OnDestroy()
        {
            ClearAllNotifications();

            base.OnDestroy();
        }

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

            return data.Anchor switch
            {
                NotificationAnchor.TopLeft or NotificationAnchor.BottomLeft => prefabLeft,
                NotificationAnchor.TopRight or NotificationAnchor.BottomRight => prefabRight,
                NotificationAnchor.TopCenter => prefabCenter,
                _ => prefabLeft
            };
        }

        /// <summary>
        /// Shows a notification directly; NotificationService owns queueing and window selection.
        /// </summary>
        public void ShowNotification(in NotificationData data)
        {
            var prefab = GetPrefab(data);
            if (prefab == null)
            {
                // DEVELOPMENT_BUILD is deprecated by UAC0009 in Unity 6.7 and never applied to the editor; the runtime
                // check covers editor and development builds without allocating in release players.
                if (Debug.isDebugBuild)
                {
                    Debug.LogWarning($"[UIWindowNotification] No prefab assigned for type {data.Type}");
                }
                return;
            }

            var container = GetContainer(data.Anchor);
            if (container != null)
            {
                container.Enqueue(prefab, data);
            }
        }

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