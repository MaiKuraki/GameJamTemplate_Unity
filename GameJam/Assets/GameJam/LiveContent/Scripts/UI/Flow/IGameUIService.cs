using System;
using System.Threading;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;

namespace GameJam.UI
{
    public sealed class ConfirmationRequest
    {
        public ConfirmationRequest(string contentLocalizationKey, Action onConfirm, Action onCancel = null)
        {
            ContentLocalizationKey = contentLocalizationKey ?? string.Empty;
            OnConfirm = onConfirm;
            OnCancel = onCancel;
        }

        public string ContentLocalizationKey { get; }
        public Action OnConfirm { get; }
        public Action OnCancel { get; }
    }

    /// <summary>
    /// Application-facing UI session. Owns idempotent Open, opener-aware child windows, Back handling,
    /// confirmation requests and scene/module UI scopes on top of CycloneGames.UIFramework's IUIService.
    /// </summary>
    public interface IGameUIService : IDisposable
    {
        IUIService Service { get; }
        UIRoot Root { get; }
        bool IsInitialized { get; }

        /// <summary>
        /// Opens a window or reuses an already-open one. Newly opened windows join the active scene scope
        /// unless they declare IGameWindowPolicy.CloseOnSceneExit = false. Window lifetimes are managed by
        /// UIScope, never by UIFramework's ActiveScene-bound window closing.
        /// </summary>
        UniTask<UIWindow> OpenAsync(
            string windowID,
            object context = null,
            string openerID = null,
            CancellationToken cancellationToken = default);

        UniTask<bool> CloseAsync(
            string windowID,
            ChildClosePolicy childPolicy = ChildClosePolicy.Cascade,
            CancellationToken cancellationToken = default);

        bool TryGetWindow(string windowID, out UIWindow window);

        UniTask<bool> NavigateBackAsync(CancellationToken cancellationToken = default);

        UniTask<UIWindow> OpenConfirmationAsync(
            ConfirmationRequest request,
            string windowID = null,
            CancellationToken cancellationToken = default);

        IGameUIScope CreateScope(string scopeID);

        UniTask ShutdownAsync(CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Window ownership set for one scene activation or feature module. Windows newly opened through this
    /// scope are tracked here (at most one owning scope per window) and closed by CloseAllAsync/Dispose;
    /// windows that were already open keep their existing owner. Scene scopes never track windows whose
    /// CloseOnSceneExit policy is false. Closing uses ChildClosePolicy.Cascade so descendants cannot outlive their opener.
    /// </summary>
    public interface IGameUIScope : IDisposable
    {
        string ScopeID { get; }
        bool IsDisposed { get; }

        UniTask<UIWindow> OpenAsync(
            string windowID,
            object context = null,
            string openerID = null,
            CancellationToken cancellationToken = default);

        UniTask<bool> CloseAsync(
            string windowID,
            ChildClosePolicy childPolicy = ChildClosePolicy.Cascade,
            CancellationToken cancellationToken = default);

        UniTask CloseAllAsync(CancellationToken cancellationToken = default);
    }
}
