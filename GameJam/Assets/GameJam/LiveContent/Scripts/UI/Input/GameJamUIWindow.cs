using System;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using UnityEngine.EventSystems;

namespace GameJam.UI
{
    /// <summary>
    /// Window base that pushes an input context. The context follows the window lifecycle handled by
    /// <see cref="OnOpened"/>, <see cref="OnClosing"/>, <see cref="OnVisibilityChanged"/> and <see cref="OnDestroy"/>.
    /// Toggle visibility through <see cref="SetVisible"/> and close through UIService.CloseAsync, never SetActive.
    /// </summary>
    public class GameJamUIWindow : UIWindow
    {
        private IInputContextController _windowInputPlayer;
        private InputContext _windowInputContext;
        private IInputContextLease _windowInputContextLease;

        /// <summary>
        /// All UI windows share one priority; ordering comes from the stack, which sits above gameplay contexts.
        /// static readonly rather than const so hot-update assemblies cannot inline the value.
        /// </summary>
        private static readonly int DefaultInputPriority = 10;

        /// <summary>Input priority of this window; layered subclasses override it and must share it within a layer.</summary>
        protected virtual int InputPriority => DefaultInputPriority;

        /// <summary>Whether this window blocks the context below it. Defaults to blocking.</summary>
        protected virtual bool BlocksLowerContexts => true;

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

            if (!ReferenceEquals(_windowInputPlayer, inputPlayer) ||
                !ReferenceEquals(_windowInputContext, context))
            {
                DeactivateWindowInputContext();
                _windowInputPlayer = inputPlayer;
                _windowInputContext = context;
            }

            ActivateWindowInputContext();
        }

        /// <summary>Whether this is the topmost window in the input stack.</summary>
        protected bool IsInputTop => UIWindowInputFocus.IsTop(this);

        // Base SetVisible already wrote IsVisibilityRequested and the view state before calling this hook.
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

            // Clear the UGUI selection: a clicked button stays selected and a later submit would fire it through
            // EventSystem, bypassing the input context entirely.
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        protected override void OnClosing()
        {
            // Hand back the input as soon as closing starts, not after the fade or destroy.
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
            IsVisibilityRequested &&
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
