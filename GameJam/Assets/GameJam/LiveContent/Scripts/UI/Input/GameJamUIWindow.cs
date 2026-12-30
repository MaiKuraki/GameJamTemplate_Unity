using System;
using System.Threading;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Runtime;
using UnityEngine.EventSystems;

namespace GameJam.UI
{
    /// <summary>
    /// Window base that receives IGameContext from GameWindowContextBinder and pushes an input context while open and
    /// visible. Do all service-dependent initialization in OnOpening (Binder runs before OnOpening, after Awake).
    /// Toggle visibility via SetVisible and close via CloseSelfAsync / IGameUIService, never GameObject.SetActive.
    /// </summary>
    public class GameJamUIWindow : UIWindow, IGameWindowInitializer, IGameWindowPolicy
    {
        private IInputContextController _windowInputPlayer;
        private InputContext _windowInputContext;
        private IInputContextLease _windowInputContextLease;

        /// <summary>
        /// All UI windows share one base priority; ordering comes from stack order above gameplay contexts.
        /// static readonly rather than const so hot-update assemblies cannot inline the value.
        /// </summary>
        private static readonly int DefaultInputPriority = 10;

        public IGameContext GameContext { get; private set; }
        public WindowOpenInfo OpenInfo { get; private set; }

        /// <summary>Default true: tracked by the active scene UIScope. Override to false for cross-scene overlays.</summary>
        public virtual bool CloseOnSceneExit => true;

        /// <summary>Default true: eligible for NavigateBackAsync. Override to false for passive HUD-style windows.</summary>
        public virtual bool SupportsBack => true;

        protected virtual int InputPriority => DefaultInputPriority;
        protected virtual bool BlocksLowerContexts => true;
        protected bool IsInputTop => UIWindowInputFocus.IsTop(this);

        public void Initialize(IGameContext context, WindowOpenInfo openInfo)
        {
            GameContext = context;
            OpenInfo = openInfo;
        }

        /// <summary>
        /// Called by IGameUIService.OpenAsync when an already-open window is reused instead of opened again.
        /// Override to apply the new context argument. Default does nothing; OpenInfo keeps its open-time values.
        /// </summary>
        public virtual void OnReuseWithContext(object context)
        {
        }

        protected UniTask<UIWindow> OpenChildAsync(string windowID, object context = null, CancellationToken cancellationToken = default)
        {
            if (GameContext == null) return UniTask.FromResult<UIWindow>(null);
            return GameContext.UI.OpenAsync(windowID, context, WindowId, cancellationToken);
        }

        protected UniTask<bool> CloseSelfAsync(ChildClosePolicy childPolicy = ChildClosePolicy.Cascade, CancellationToken cancellationToken = default)
        {
            if (GameContext == null) return UniTask.FromResult(false);
            return GameContext.UI.CloseAsync(WindowId, childPolicy, cancellationToken);
        }

        protected InputContext CreateWindowContext(string actionMapName, string contextName)
        {
            return new InputContext(actionMapName, contextName, InputPriority, BlocksLowerContexts);
        }

        /// <summary>
        /// Assigns the context this window uses. Takes effect immediately when the window is open and visible,
        /// otherwise on the next open or show. The context itself is long-lived; only the lease follows visibility.
        /// </summary>
        protected void SetWindowInputContext(IInputContextController inputPlayer, InputContext context)
        {
            if (inputPlayer == null) throw new ArgumentNullException(nameof(inputPlayer));
            if (context == null) throw new ArgumentNullException(nameof(context));

            if (!ReferenceEquals(_windowInputPlayer, inputPlayer) || !ReferenceEquals(_windowInputContext, context))
            {
                DeactivateWindowInputContext();
                _windowInputPlayer = inputPlayer;
                _windowInputContext = context;
            }

            ActivateWindowInputContext();
        }

        protected override void OnVisibilityChanged(bool visible)
        {
            if (!visible)
            {
                DeactivateWindowInputContext();
                UIWindowInputFocus.Remove(this);
                return;
            }

            if (State == UIWindowState.Open)
            {
                UIWindowInputFocus.Push(this);
                ActivateWindowInputContext();
            }
        }

        protected override void OnOpened()
        {
            base.OnOpened();
            if (IsVisibilityRequested)
            {
                UIWindowInputFocus.Push(this);
                ActivateWindowInputContext();
            }

            // Clear UGUI selection so a clicked button does not stay selected and double-submit through EventSystem.
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        protected override void OnClosing()
        {
            // Hand back input as soon as closing starts, not after fade or destroy.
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
            GameContext = null;
            base.OnDestroy();
        }

        private bool CanActivateWindowInputContext =>
            IsVisibilityRequested &&
            _windowInputContextLease == null &&
            _windowInputPlayer != null &&
            _windowInputContext != null &&
            State == UIWindowState.Open &&
            isActiveAndEnabled;

        private void ActivateWindowInputContext()
        {
            if (!CanActivateWindowInputContext) return;
            _windowInputContextLease = _windowInputPlayer.AcquireContextLease(_windowInputContext, this);
        }

        private void DeactivateWindowInputContext()
        {
            _windowInputContextLease?.Dispose();
            _windowInputContextLease = null;
        }
    }
}
