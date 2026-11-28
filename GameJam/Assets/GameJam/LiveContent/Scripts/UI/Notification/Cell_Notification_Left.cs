using UnityEngine;
using LitMotion;

namespace GameJam.UI.Notification
{
    /// <summary>
    /// Left-sliding notification cell for left-side anchors.
    /// </summary>
    public sealed class Cell_Notification_Left : NotificationCellBase
    {
        [Header("Slide Settings")]
        [SerializeField] private float slideOffset = 300f;

        protected override Vector2 GetEnterStartOffset() => new Vector2(-slideOffset, 0f);
        protected override Vector2 GetExitEndOffset() => new Vector2(-slideOffset, 0f);
        protected override Ease GetEnterEase() => Ease.OutBack;
        protected override Ease GetExitEase() => Ease.InBack;
    }
}