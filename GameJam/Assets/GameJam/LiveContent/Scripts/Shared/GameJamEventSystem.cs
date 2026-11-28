using CycloneGames.InputSystem.Runtime;
using CycloneGames.Utility.Runtime;
using GameJam.HotUpdate;
using UnityEngine;

namespace GameJam.Core
{
    public class GameJamEventSystem : MonoBehaviour
    {
        public static GameJamEventSystem Instance { get; private set; }

        private bool _singleton = true;
        void Awake()
        {
            if (_singleton)
            {
                if (Instance != null && Instance != this)
                {
                    Destroy(gameObject);
                    return;
                }

                Instance = this;
                DontDestroyOnLoad(gameObject);
            }
        }

        /// <summary>
        /// Blocks/unblocks input when application loses/gains focus.
        /// This prevents unintended input while the game window is in background.
        /// </summary>
        private void OnApplicationFocus(bool hasFocus)
        {
            var inputPlayer = Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input?.GetInputPlayer(0);
            if (inputPlayer == null) return;

            if (hasFocus)
            {
                inputPlayer.UnblockInput();
            }
            else
            {
                inputPlayer.BlockInput();
            }
        }
    }
}
