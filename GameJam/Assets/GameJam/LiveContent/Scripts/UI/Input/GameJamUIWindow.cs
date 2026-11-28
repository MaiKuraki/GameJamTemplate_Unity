using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using UnityEngine.EventSystems;

namespace GameJam.UI
{
    /// <summary>
    /// 会压输入上下文的窗口基类：打开时登记进 <see cref="UIWindowInputFocus"/>，关闭时移除。
    /// 子类处理导航前先看 <see cref="IsInputTop"/>，避免下层窗口在子窗口打开时仍响应按键。
    /// </summary>
    public class GameJamUIWindow : UIWindow
    {
        /// <summary>
        /// 所有 UI 窗口共用同一个优先级，窗口之间只按入栈顺序决定上下；数值高于玩法上下文。
        /// 用 static readonly 而非 const，避免被内联进热更新程序集。
        /// </summary>
        private static readonly int DefaultInputPriority = 10;

        /// <summary>窗口的输入优先级，需要分层的子类重写；同一层的窗口必须使用相同的值。</summary>
        protected virtual int InputPriority => DefaultInputPriority;

        /// <summary>是否阻断下层上下文的输入，默认阻断。</summary>
        protected virtual bool BlocksLowerContexts => true;

        /// <summary>创建本窗口的输入上下文。</summary>
        protected InputContext CreateWindowContext(string actionMapName, string contextName)
        {
            return new InputContext(actionMapName, contextName, InputPriority, BlocksLowerContexts);
        }

        /// <summary>本窗口是否是当前最上层的窗口。</summary>
        protected bool IsInputTop => UIWindowInputFocus.IsTop(this);

        protected override void OnOpened()
        {
            base.OnOpened();
            UIWindowInputFocus.Push(this);

            // 清掉 UGUI 选中态：按钮被点过后会一直保持 selected，
            // 之后按确认键会走 EventSystem 的 Submit 直接触发它，绕过输入上下文。
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        protected override void OnClosing()
        {
            // 一开始关闭就交还输入，不等淡出结束。
            UIWindowInputFocus.Remove(this);
            base.OnClosing();
        }

        protected override void OnDestroy()
        {
            UIWindowInputFocus.Remove(this);
            base.OnDestroy();
        }
    }
}
