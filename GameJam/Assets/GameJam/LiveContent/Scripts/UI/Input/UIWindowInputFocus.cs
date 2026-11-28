using System.Collections.Generic;
using CycloneGames.UIFramework.Runtime;

namespace GameJam.UI
{
    /// <summary>
    /// 打开中的窗口栈，后进先出，只有栈顶窗口处理导航输入。
    /// 参加的是「会压输入上下文」的窗口：标题、暂停菜单、设置、教程、制作名单、二次确认、结算、全屏视频。
    /// 常驻窗口（HUD、通知、战斗信息）不进栈，否则弹一条通知就会顶掉菜单的输入。
    /// </summary>
    public static class UIWindowInputFocus
    {
        private static readonly List<UIWindow> s_windows = new List<UIWindow>(8);

        /// <summary>当前最上层窗口；已销毁的条目在读取时顺带剔除。</summary>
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
    }
}
