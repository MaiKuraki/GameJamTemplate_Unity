using System.Threading;
using GameJam.Runtime;
using UnityEngine;

namespace GameJam.UI
{
    public readonly struct WindowOpenInfo
    {
        public WindowOpenInfo(string windowID, string openerID, object context, CancellationToken lifetimeToken)
        {
            WindowID = windowID ?? string.Empty;
            OpenerID = openerID ?? string.Empty;
            Context = context;
            LifetimeToken = lifetimeToken;
        }

        public string WindowID { get; }
        public string OpenerID { get; }
        public object Context { get; }
        public CancellationToken LifetimeToken { get; }

        public bool TryGetContext<T>(out T context)
        {
            if (Context is T typed)
            {
                context = typed;
                return true;
            }

            context = default;
            return false;
        }
    }

    public interface IGameWindowContextProvider
    {
        IGameContext GameContext { get; }
    }

    /// <summary>
    /// Implemented by windows that receive application services from <see cref="GameWindowContextBinder"/>.
    /// Binder.Bind runs after UIFramework InitializeRuntime and before OnStartOpen / OnOpening, so services and
    /// OpenInfo are always available inside OnOpening.
    /// </summary>
    public interface IGameWindowInitializer : IGameWindowContextProvider
    {
        void Initialize(IGameContext context, WindowOpenInfo openInfo);
    }

    /// <summary>Optional window hook for custom Back-button handling. Return true when handled.</summary>
    public interface IGameBackHandler
    {
        bool HandleBack();
    }

    /// <summary>
    /// Optional declarative policy for scene lifetime and Back eligibility. Windows that do not implement
    /// this interface default to CloseOnSceneExit = true and SupportsBack = true.
    /// </summary>
    public interface IGameWindowPolicy
    {
        /// <summary>
        /// True attaches the window to the active scene UIScope and closes it when that scene exits.
        /// False keeps the window global across scene switches; scene scopes never track or auto-close it.
        /// Non-scene feature scopes created via IGameUIService.CreateScope still own windows opened through them.
        /// </summary>
        bool CloseOnSceneExit { get; }

        /// <summary>Whether NavigateBackAsync may select this window as a Back target.</summary>
        bool SupportsBack { get; }
    }

    public static class GameWindowContextResolver
    {
        /// <summary>Resolves context from the nearest parent window, falling back to GameRuntimeBridge for non-window widgets.</summary>
        public static IGameContext Resolve(Component component)
        {
            if (component != null)
            {
                Transform current = component.transform;
                while (current != null)
                {
                    if (current.TryGetComponent(out IGameWindowContextProvider provider) && provider.GameContext != null)
                        return provider.GameContext;
                    current = current.parent;
                }
            }

            return GameRuntimeBridge.TryGet(out IGameContext context) ? context : null;
        }
    }
}
