using Cysharp.Threading.Tasks;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.Utility.Runtime;
using UnityEngine;

namespace GameJam.Input
{
    /// <summary>
    /// Warms prompt icons when this object starts. Instantiate it during bootstrap so windows never wait for icons.
    /// </summary>
    public sealed class PromptIconWarmer : MonoBehaviour
    {
        [SerializeField] private InputDeviceIconSet[] iconSets;

        private async UniTaskVoid Start()
        {
            GameJamPromptIconProvider provider = Singleton<GameJam.HotUpdate.GameInstance>.Instance.PromptIcons;
            if (provider == null) return;
            await provider.WarmupAsync(iconSets, this.GetCancellationTokenOnDestroy());
        }
    }
}
