using IngameDebugConsole;
using UnityDebugSheet;
using UnityDebugSheet.Runtime.Extensions.IngameDebugConsole;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Links the foundation-owned IngameDebugConsole into the Diagnostics page.
    /// </summary>
    internal sealed class InGameConsoleEntryContributor : IGameJamDebugEntryContributor
    {
        private readonly DebugLogManager _manager;

        internal InGameConsoleEntryContributor(DebugLogManager manager)
        {
            _manager = manager;
        }

        public void Contribute(DefaultDebugPageBase page)
        {
            if (page == null)
            {
                return;
            }

            DebugLogManager captured = _manager;
            if (captured != null)
            {
                page.AddPageLinkButton<IngameDebugConsoleDebugPage>(
                    "In-Game Console",
                    onLoad: x => x.page.Setup(captured));
            }
            else
            {
                page.AddButton(
                    "In-Game Console",
                    subText: "DebugLogManager is missing",
                    clicked: OnMissingConsoleClicked);
            }
        }

        private static void OnMissingConsoleClicked()
        {
            Debug.LogError("[GameJam.Cheat] DebugLogManager is missing; cannot open the In-Game Console page.");
        }
    }

    /// <summary>
    /// Contributes the live FPSCounter visibility switch. State is read from the component on every
    /// page build so external changes never desynchronize the switch.
    /// </summary>
    internal sealed class FpsCounterEntryContributor : IGameJamDebugEntryContributor
    {
        private readonly Component _counter;

        internal FpsCounterEntryContributor()
            : this(FpsCounterBridge.FindCounter())
        {
        }

        internal FpsCounterEntryContributor(Component counter)
        {
            _counter = counter;
        }

        public void Contribute(DefaultDebugPageBase page)
        {
            if (page == null || _counter == null || !FpsCounterBridge.IsAvailable)
            {
                return;
            }

            bool visible = FpsCounterBridge.TryGetVisible(_counter, out bool current) && current;
            Component captured = _counter;
            page.AddSwitch(
                visible,
                "FPS Counter",
                subText: "Show frame rate overlay",
                valueChanged: value => FpsCounterBridge.SetVisible(captured, value));
        }
    }

    /// <summary>
    /// Contributes the optional Proxima remote-debug page when its package is present.
    /// </summary>
    internal sealed class ProximaEntryContributor : IGameJamDebugEntryContributor
    {
        public void Contribute(DefaultDebugPageBase page)
        {
            if (page == null || !ProximaBridge.IsAvailable)
            {
                return;
            }

            page.AddPageLinkButton<ProximaDebugPage>(
                "Proxima Remote Debug",
                onLoad: x => x.page.Setup(ProximaBridge.GetOrCreateInspector()));
        }
    }

    /// <summary>
    /// Keeps the cheat-command smoke button on the Diagnostics hub instead of the root page.
    /// </summary>
    internal sealed class CheatCommandEntryContributor : IGameJamDebugEntryContributor
    {
        public void Contribute(DefaultDebugPageBase page)
        {
            page?.AddButton(
                "Cheat Ping",
                subText: "Publish test cheat command",
                clicked: OnCheatPingClicked);
        }

        private static void OnCheatPingClicked()
        {
            GameCheat.Publish(GameCheat.Ping);
        }
    }
}
