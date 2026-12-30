using System.Collections.Generic;
using CycloneGames.UIFramework.Runtime;

namespace GameJam.UI
{
    /// <summary>
    /// Stack of currently open windows, last in first out: only the top window handles navigation input.
    /// Only windows that push an input context join the stack: title, pause menu, settings, tutorial, credits,
    /// confirmation, results and full-screen video.
    /// </summary>
    public static class UIWindowInputFocus
    {
        private static readonly List<UIWindow> s_windows = new List<UIWindow>(8);

        /// <summary>Topmost window; destroyed entries are pruned on read.</summary>
        public static UIWindow Top
        {
            get
            {
                for (int i = s_windows.Count - 1; i >= 0; i--)
                {
                    UIWindow window = s_windows[i];
                    if (window == null)
                    {
                        s_windows.RemoveAt(i);
                        continue;
                    }

                    return window;
                }

                return null;
            }
        }

        public static void Push(UIWindow window)
        {
            if (window == null) return;

            for (int i = s_windows.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(s_windows[i], window))
                {
                    s_windows.RemoveAt(i);
                }
            }

            s_windows.Add(window);
        }

        public static void Remove(UIWindow window)
        {
            if (window == null) return;

            for (int i = s_windows.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(s_windows[i], window))
                {
                    s_windows.RemoveAt(i);
                }
            }
        }

        public static bool IsTop(UIWindow window)
        {
            return window != null && ReferenceEquals(Top, window);
        }

        /// <summary>
        /// Clears the focus stack at UI session start and teardown. Driven by GameUIService instead of
        /// RuntimeInitializeOnLoadMethod, which is not invoked on HybridCLR hot-update assemblies.
        /// </summary>
        internal static void Clear()
        {
            s_windows.Clear();
        }
    }
}
