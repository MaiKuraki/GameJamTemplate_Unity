using CycloneGames.UIFramework.Runtime;
using GameJam.Runtime;

namespace GameJam.UI
{
    /// <summary>
    /// Injects application context and open parameters into every window before OnOpening.
    /// Returns null from Bind (explicitly supported by UIFramework) so injection costs zero binding allocations.
    /// Additional binders (MVP, VContainer, analytics) can be registered alongside it through UIService.RegisterBinder.
    /// </summary>
    public sealed class GameWindowContextBinder : IUIWindowBinder
    {
        private readonly IGameContext _context;

        public GameWindowContextBinder(IGameContext context)
        {
            _context = context;
        }

        public IUIWindowBinding Bind(UIWindowBindingContext context)
        {
            if (context.Window is IGameWindowInitializer target)
            {
                target.Initialize(
                    _context,
                    new WindowOpenInfo(context.Window.WindowId, context.OpenerId, context.OpenContext, context.LifetimeToken));
            }

            return null;
        }
    }
}
