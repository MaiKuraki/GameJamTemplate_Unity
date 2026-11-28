using UnityEngine;

namespace GameJam.UI.Notification
{
    /// <summary>
    /// Readonly struct for zero-copy notification data passing.
    /// </summary>
    public readonly struct NotificationData
    {
        public readonly string Message;
        public readonly Sprite Icon;
        public readonly float Duration;
        public readonly NotificationAnchor Anchor;
        public readonly NotificationType Type;

        public NotificationData(
            string message,
            NotificationAnchor anchor,
            float duration = 3f,
            Sprite icon = null,
            NotificationType type = NotificationType.Default)
        {
            Message = message;
            Icon = icon;
            Duration = duration;
            Anchor = anchor;
            Type = type;
        }
    }

    public enum NotificationAnchor : byte
    {
        TopLeft,
        TopRight,
        TopCenter,
        BottomLeft,
        BottomRight
    }

    public enum NotificationType : byte
    {
        Default,
        Left,
        Right,
        Center
    }
}