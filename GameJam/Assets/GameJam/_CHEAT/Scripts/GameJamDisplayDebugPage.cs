using System.Collections;
using UnityDebugSheet;
using UnityDebugSheet.Runtime.Extensions.Unity;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Groups display-related debug pages under one System sub-page.
    /// </summary>
    public sealed class GameJamDisplayDebugPage : DefaultDebugPageBase
    {
        protected override string Title => "Display";

        public override IEnumerator Initialize()
        {
            AddPageLinkButton<GameJamScreenDebugPage>("Screen");
            AddPageLinkButton<QualitySettingsDebugPage>("Quality Settings");
            yield break;
        }
    }
}
