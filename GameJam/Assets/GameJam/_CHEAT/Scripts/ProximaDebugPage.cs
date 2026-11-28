using System.Collections;
using UnityDebugSheet;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Debug page for remote debugging. It only talks to <see cref="ProximaBridge"/>, so this page
    /// contains no reference to the commercial package and is never registered when it is absent.
    /// </summary>
    public sealed class ProximaDebugPage : DefaultDebugPageBase
    {
        private Component _inspector;

        protected override string Title => "Proxima Remote Debug";

        public void Setup(Component inspector)
        {
            _inspector = inspector;
            BuildPage();
        }

        public override IEnumerator Cleanup()
        {
            ProximaBridge.CloseConnectUI();
            yield break;
        }

        private void BuildPage()
        {
            AddButton("Start Server (pwd: debug)", clicked: OnStartClicked);
            AddButton("Stop Server", clicked: OnStopClicked);
            AddButton("Open Connect UI", clicked: OnShowConnectUIClicked);
            AddButton("Close Connect UI", clicked: OnCloseConnectUIClicked);
            AddButton("Open in Browser", clicked: OnOpenInBrowserClicked);
            AddButton("Copy Connect URL", clicked: OnCopyConnectInfoClicked);
        }

        private void OnStartClicked()
        {
            _inspector ??= ProximaBridge.GetOrCreateInspector();
            ProximaBridge.StartServer(_inspector);
        }

        private void OnStopClicked()
        {
            ProximaBridge.StopServer(_inspector);
        }

        private void OnShowConnectUIClicked()
        {
            _inspector ??= ProximaBridge.GetOrCreateInspector();
            ProximaBridge.ToggleConnectUI(_inspector);
        }

        private void OnCloseConnectUIClicked()
        {
            ProximaBridge.CloseConnectUI();
        }

        private void OnOpenInBrowserClicked()
        {
            if (!ProximaBridge.IsListening(_inspector)) return;
            string url = ProximaBridge.GetConnectInfo(_inspector);
            if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
        }

        private void OnCopyConnectInfoClicked()
        {
            string url = ProximaBridge.GetConnectInfo(_inspector);
            if (!string.IsNullOrEmpty(url)) GUIUtility.systemCopyBuffer = url;
        }
    }
}
