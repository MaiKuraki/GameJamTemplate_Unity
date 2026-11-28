using UnityEngine;
using LitMotion;

namespace GameJam.UI.Notification
{
    /// <summary>
    /// Center notification cell for top-center anchor with vertical slide.
    /// </summary>
    public sealed class Cell_Notification_Center : NotificationCellBase
    {
        [Header("Slide Settings")]
        [SerializeField] private float slideOffset = 80f;

        protected override Vector2 GetEnterStartOffset() => new Vector2(0f, slideOffset);
        protected override Vector2 GetExitEndOffset() => new Vector2(0f, slideOffset);
        protected override Ease GetEnterEase() => Ease.OutQuart;
        protected override Ease GetExitEase() => Ease.InQuart;
    }
}