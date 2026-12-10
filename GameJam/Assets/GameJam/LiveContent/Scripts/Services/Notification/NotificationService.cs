using System;
using System.Collections.Concurrent;
using UnityEngine;
using UnityEngine.SceneManagement;
using CycloneGames.Utility.Runtime;
using CycloneGames.UIFramework.Runtime;
using GameJam.UI;
using GameJam.UI.Notification;
using GameJam.HotUpdate;

namespace GameJam.Service
{
    /// <summary>
    /// Routes notifications to the highest-priority notification window that is currently available.
    /// </summary>
    public sealed class NotificationService : IDisposable
    {
        private readonly ConcurrentQueue<NotificationData> _pendingNotifications = new();
        private bool _disposed;

        private readonly int _mainThreadId;
        private IUIService _uiService => Singleton<GameInstance>.Instance.UIService;

        // Window names in priority order (first available will be used)
        private static readonly string[] NOTIFICATION_WINDOW_NAMES =
        {
            UIWindowName.NotificationOverlayMenu,  // Higher priority (modal/overlay)
            UIWindowName.NotificationGameplay      // Lower priority (gameplay)
        };

        public bool ClearPendingOnSceneChange { get; set; } = true;

        public NotificationService()
        {
            _mainThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private void OnSceneUnloaded(UnityEngine.SceneManagement.Scene scene)
        {
            if (ClearPendingOnSceneChange)
            {
                ClearPending();
            }
        }

        private UIWindowNotification GetWindow()
        {
            if (_uiService == null) return null;

            for (int i = 0; i < NOTIFICATION_WINDOW_NAMES.Length; i++)
            {
                var window = GetTypedWindow(NOTIFICATION_WINDOW_NAMES[i]);
                if (window != null) return window;
            }

            return null;
        }

        private UIWindowNotification GetWindow(string windowName)
        {
            if (_uiService == null || string.IsNullOrEmpty(windowName)) return null;
            return GetTypedWindow(windowName);
        }

        private UIWindowNotification GetTypedWindow(string windowId)
        {
            return _uiService != null && _uiService.TryGetWindow(windowId, out UIWindow window)
                ? window as UIWindowNotification
                : null;
        }

        /// <summary>
        /// Thread-safe; routes to the highest-priority available window.
        /// </summary>
        public void Show(in NotificationData data)
        {
            if (_disposed) return;

            if (System.Threading.Thread.CurrentThread.ManagedThreadId == _mainThreadId)
            {
                var window = GetWindow();
                if (window != null)
                {
                    window.ShowNotification(data);
                }
                else
                {
                    _pendingNotifications.Enqueue(data);
                }
            }
            else
            {
                _pendingNotifications.Enqueue(data);
            }
        }

        /// <summary>
        /// Falls back to the priority window when the requested one is unavailable.
        /// </summary>
        public void ShowOn(string windowName, in NotificationData data)
        {
            if (_disposed) return;

            if (System.Threading.Thread.CurrentThread.ManagedThreadId == _mainThreadId)
            {
                var window = GetWindow(windowName) ?? GetWindow();
                if (window != null)
                {
                    window.ShowNotification(data);
                }
                else
                {
                    _pendingNotifications.Enqueue(data);
                }
            }
            else
            {
                _pendingNotifications.Enqueue(data);
            }
        }

        public void ShowOnGameplay(string message, NotificationAnchor anchor = NotificationAnchor.TopLeft, float duration = 3f)
        {
            ShowOn(UIWindowName.NotificationGameplay, new NotificationData(message, anchor, duration));
        }

        public void ShowOnOverlayMenu(string message, NotificationAnchor anchor = NotificationAnchor.TopLeft, float duration = 3f)
        {
            ShowOn(UIWindowName.NotificationOverlayMenu, new NotificationData(message, anchor, duration));
        }

        public void Show(
            string message,
            NotificationAnchor anchor = NotificationAnchor.TopLeft,
            float duration = 3f)
        {
            Show(new NotificationData(message, anchor, duration));
        }

        public void Show(
            string message,
            Sprite icon,
            NotificationAnchor anchor = NotificationAnchor.TopLeft,
            float duration = 3f)
        {
            Show(new NotificationData(message, anchor, duration, icon));
        }

        /// <summary>
        /// Feeds queued notifications into the UI window; driven by UIWindowNotification.Update().
        /// </summary>
        public void ProcessPending(int maxCount = int.MaxValue)
        {
            if (_disposed) return;

            var window = GetWindow();
            if (window == null) return;

            if (maxCount <= 0)
            {
                maxCount = int.MaxValue;
            }

            int processedCount = 0;
            while (processedCount < maxCount && _pendingNotifications.TryDequeue(out var data))
            {
                window.ShowNotification(data);
                processedCount++;
            }
        }

        public bool HasPendingNotifications => !_pendingNotifications.IsEmpty;

        public int PendingCount => _pendingNotifications.Count;

        public void ClearPending()
        {
            _pendingNotifications.Clear();
        }

        public void ClearAll()
        {
            _pendingNotifications.Clear();

            if (_uiService == null) return;

            for (int i = 0; i < NOTIFICATION_WINDOW_NAMES.Length; i++)
            {
                var window = GetTypedWindow(NOTIFICATION_WINDOW_NAMES[i]);
                window?.ClearAllNotifications();
            }
        }

        public bool IsWindowAvailable => GetWindow() != null;

        public bool IsSpecificWindowAvailable(string windowName) => GetWindow(windowName) != null;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            _pendingNotifications.Clear();
        }
    }
}