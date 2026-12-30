using System;
using System.Collections.Generic;
using CycloneGames.AssetManagement.Runtime;
using GameJam.AOT;

namespace GameJam.UI
{
    /// <summary>Maps a window ID to its UIWindowConfiguration asset location with optional config-driven overrides.</summary>
    public sealed class GameUIConfigurationPathBuilder : IAssetPathBuilder
    {
        private readonly Dictionary<string, string> _overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly string _defaultFolder;

        public GameUIConfigurationPathBuilder(
            IEnumerable<GameUIWindowLocationEntry> overrides = null,
            string defaultFolder = "Assets/GameJam/LiveContent/Prefabs/UI/Window")
        {
            _defaultFolder = defaultFolder.TrimEnd('/');
            if (overrides == null) return;

            foreach (GameUIWindowLocationEntry entry in overrides)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.WindowID) || string.IsNullOrWhiteSpace(entry.ConfigurationLocation))
                    continue;
                _overrides[entry.WindowID] = entry.ConfigurationLocation;
            }
        }

        public string GetAssetPath(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            return _overrides.TryGetValue(key, out string location)
                ? location
                : $"{_defaultFolder}/{key}_Config.asset";
        }
    }
}
