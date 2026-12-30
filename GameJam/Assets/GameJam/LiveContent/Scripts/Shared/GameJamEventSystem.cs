using System;
using CycloneGames.InputSystem.Runtime;
using GameJam.Runtime;
using UnityEngine;

namespace GameJam.Core
{
    /// <summary>
    /// Persistent EventSystem companion. Blocks player input while the application window loses focus by holding
    /// a BlockInputScope (disposed symmetrically on focus regain and OnDestroy, never by unbalanced UnblockInput calls).
    /// </summary>
    public class GameJamEventSystem : MonoBehaviour
    {
        public static GameJamEventSystem Instance { get; private set; }

        private IDisposable _focusBlockScope;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            // Lifecycle ownership of persistence belongs to SceneRootHost (persistent scene), not DontDestroyOnLoad.
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus)
            {
                ReleaseFocusBlock();
                return;
            }

            if (_focusBlockScope != null) return;
            IInputPlayer inputPlayer = GameRuntimeBridge.Current?.Input?.GetInputPlayer(0);
            if (inputPlayer != null)
                _focusBlockScope = inputPlayer.BlockInputScope();
        }

        private void OnDestroy()
        {
            ReleaseFocusBlock();
            if (Instance == this) Instance = null;
        }

        private void ReleaseFocusBlock()
        {
            _focusBlockScope?.Dispose();
            _focusBlockScope = null;
        }
    }
}
