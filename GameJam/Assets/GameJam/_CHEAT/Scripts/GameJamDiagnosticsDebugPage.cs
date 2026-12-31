using System;
using System.Collections;
using System.Collections.Generic;
using UnityDebugSheet;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Contributes optional tool entries to the Diagnostics page.
    /// </summary>
    internal interface IGameJamDebugEntryContributor
    {
        void Contribute(DefaultDebugPageBase page);
    }

    /// <summary>
    /// Diagnostics hub. Optional debug tools contribute their own entries via
    /// setup instead of being hard-coupled to this page or global state.
    /// </summary>
    public sealed class GameJamDiagnosticsDebugPage : DefaultDebugPageBase
    {
        private IReadOnlyList<IGameJamDebugEntryContributor> _contributors;

        protected override string Title => "Diagnostics";

        internal void Setup(IReadOnlyList<IGameJamDebugEntryContributor> entryContributors)
        {
            _contributors = entryContributors ?? Array.Empty<IGameJamDebugEntryContributor>();
        }

        public override IEnumerator Initialize()
        {
            if (_contributors != null)
            {
                for (int index = 0; index < _contributors.Count; index++)
                {
                    try
                    {
                        _contributors[index]?.Contribute(this);
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError("[GameJam.Cheat] Failed to add diagnostics entry: " + exception);
                    }
                }
            }

            AddButton(
                "Reload Debug Sheet",
                subText: "Refresh all open debug pages",
                clicked: ReloadOpenPages);
            yield break;
        }

        private static void ReloadOpenPages()
        {
            DebugSheet debugSheet = DebugSheet.Instance;
            if (debugSheet == null)
            {
                return;
            }

            foreach (Page page in debugSheet.Pages.Values)
            {
                if (page is DebugPageBase debugPage)
                {
                    debugPage.Reload();
                }
            }
        }
    }
}
