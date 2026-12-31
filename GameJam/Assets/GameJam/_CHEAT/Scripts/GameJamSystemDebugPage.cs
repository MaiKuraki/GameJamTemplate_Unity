using System.Collections;
using UnityDebugSheet;
using UnityDebugSheet.Runtime.Extensions.Unity;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Groups display, system and application debug pages under one root entry.
    /// </summary>
    public sealed class GameJamSystemDebugPage : DefaultDebugPageBase
    {
        protected override string Title => "System";

        public override IEnumerator Initialize()
        {
            AddPageLinkButton<GameJamDisplayDebugPage>("Display");
            AddPageLinkButton<SystemInfoDebugPage>("System Info");
            AddPageLinkButton<ApplicationDebugPage>("Application");
            yield break;
        }
    }
}
