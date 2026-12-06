using System;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using UnityEngine.EventSystems;

namespace GameJam.UI
{
    /// <summary>
    /// 会压输入上下文的窗口基类。输入生命周期跟随 UIWindow 的正式窗口状态：
    /// <see cref="OnOpened"/>、<see cref="OnClosing"/>、<see cref="SetVisible"/> 和 <see cref="OnDestroy"/>。
    /// 业务层显隐应调用 <see cref="SetVisible"/>，窗口关闭应调用 UIService.CloseAsync，不应直接调用 SetActive。
    /// 子类处理导航前先看 <see cref="IsInputTop"/>，避免下层窗口在子窗口打开时仍响应按键。
    /// </summary>
    public class GameJamUIWindow : UIWindow
    {
        private IInputContextController _windowInputPlayer;
        private InputContext _windowInputContext;
        private IInputContextLease _windowInputContextLease;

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

        /// <summary>
        /// 设置窗口使用的输入上下文。窗口已打开且可见时立即生效，否则等待打开或重新显示。
        /// Context 本身可长期复用，只有 Lease 跟随窗口可见和打开状态切换。
        /// </summary>
        protected void SetWindowInputContext(IInputContextController inputPlayer, InputContext context)
        {
            if (inputPlayer == null) throw new ArgumentNullException(nameof(inputPlayer));
            if (context == null) throw new ArgumentNullException(nameof(context));

            if (!ReferenceEquals(_windowInputPlayer, inputPlayer) ||
                !ReferenceEquals(_windowInputContext, context))
            {
                DeactivateWindowInputContext();
                _windowInputPlayer = inputPlayer;
                _windowInputContext = context;
            }

            ActivateWindowInputContext();
        }

        /// <summary>本窗口是否是当前最上层的窗口。</summary>
        protected bool IsInputTop => UIWindowInputFocus.IsTop(this);

        public override void SetVisible(bool visible)
        {
            if (!visible)
            {
                DeactivateWindowInputContext();
                UIWindowInputFocus.Remove(this);
            }

            base.SetVisible(visible);

            if (visible && State == UIWindowState.Open)
            {
                UIWindowInputFocus.Push(this);
                ActivateWindowInputContext();
            }
        }

        protected override void OnOpened()
        {
            base.OnOpened();
            UIWindowInputFocus.Push(this);
            ActivateWindowInputContext();

            // 清掉 UGUI 选中态：按钮被点过后会一直保持 selected，
            // 之后按确认键会走 EventSystem 的 Submit 直接触发它，绕过输入上下文。
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        protected override void OnClosing()
        {
            // 开始关闭时立即交还输入，不等淡出结束或对象销毁。
            DeactivateWindowInputContext();
            UIWindowInputFocus.Remove(this);
            base.OnClosing();
        }

        protected override void OnDestroy()
        {
            DeactivateWindowInputContext();
            _windowInputPlayer = null;
            _windowInputContext = null;
            UIWindowInputFocus.Remove(this);
            base.OnDestroy();
        }

        private bool CanActivateWindowInputContext =>
            _windowInputContextLease == null &&
            _windowInputPlayer != null &&
            _windowInputContext != null &&
            State == UIWindowState.Open &&
            isActiveAndEnabled;

        private void ActivateWindowInputContext()
        {
            if (!CanActivateWindowInputContext) return;

            _windowInputContextLease =
                _windowInputPlayer.AcquireContextLease(_windowInputContext, this);
        }

        private void DeactivateWindowInputContext()
        {
            _windowInputContextLease?.Dispose();
            _windowInputContextLease = null;
        }
    }
}
