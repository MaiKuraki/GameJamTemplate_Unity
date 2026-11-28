using System;
using System.Collections;
using System.Reflection;
using UnityDebugSheet;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    public sealed class GameJamScreenDebugPage : DefaultDebugPageBase
    {
        private const string UnsupportedValueText = "Unsupported on this platform";

        protected override string Title => "Screen";

        public override IEnumerator Initialize()
        {
            RebuildItems();
            yield break;
        }

        private void RebuildItems()
        {
            ClearItems();

            AddButton("Refresh", clicked: RebuildItems);
            AddScreenValue("Resolution", $"{Screen.width} x {Screen.height}");
            AddScreenValue("Current Resolution", Screen.currentResolution.ToString());
            AddScreenValue("Safe Area", Screen.safeArea.ToString());
            AddScreenValue("Cutout Count", Screen.cutouts == null ? "0" : Screen.cutouts.Length.ToString());
            AddScreenValue("DPI", Screen.dpi.ToString("0.##"));
            AddScreenValue("Orientation", Screen.orientation.ToString());
            AddScreenValue("Fullscreen", Screen.fullScreen.ToString());
            AddScreenValue("Fullscreen Mode", TryReadScreenProperty("fullScreenMode"));
            AddScreenValue("Sleep Timeout", Screen.sleepTimeout.ToString());
            AddScreenValue("Autorotate To Portrait", Screen.autorotateToPortrait.ToString());
            AddScreenValue("Autorotate To Portrait Upside Down", Screen.autorotateToPortraitUpsideDown.ToString());
            AddScreenValue("Autorotate To Landscape Left", Screen.autorotateToLandscapeLeft.ToString());
            AddScreenValue("Autorotate To Landscape Right", Screen.autorotateToLandscapeRight.ToString());
            AddScreenValue("Available Resolution Count", Screen.resolutions == null ? "0" : Screen.resolutions.Length.ToString());

            Reload();
        }

        private void AddScreenValue(string text, string value)
        {
            AddButton(text, subText: value, clicked: () => GUIUtility.systemCopyBuffer = $"{text}: {value}");
        }

        private static string TryReadScreenProperty(string propertyName)
        {
            var propertyInfo = typeof(Screen).GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static);
            if (propertyInfo == null || !propertyInfo.CanRead || propertyInfo.GetMethod == null)
            {
                return UnsupportedValueText;
            }

            try
            {
                object value = propertyInfo.GetValue(null);
                return value == null ? string.Empty : value.ToString();
            }
            catch (Exception ex)
            {
                return $"{UnsupportedValueText}: {ex.GetType().Name}";
            }
        }
    }
}
