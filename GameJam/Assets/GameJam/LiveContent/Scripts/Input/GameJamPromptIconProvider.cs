using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.InputSystem.Runtime;
using UnityEngine;

namespace GameJam.Input
{
    /// <summary>
    /// Loads prompt icons through the project asset package. Callers await <see cref="EnsureAsync"/>, which caches
    /// the sprite and releases the handle with the caller token, so no event or teardown hook is required.
    /// </summary>
    public sealed class GameJamPromptIconProvider : IInputPromptIconProvider
    {
        private readonly IAssetPackage _package;
        private readonly Dictionary<string, Sprite> _icons = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly Dictionary<string, IAssetHandle<Sprite>> _handles = new Dictionary<string, IAssetHandle<Sprite>>(StringComparer.Ordinal);

        public GameJamPromptIconProvider(IAssetPackage package)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
        }

        /// <summary>Addressables location of one sub-sprite, for example <c>Assets/.../sheet.png[name]</c>.</summary>
        public static string LocationOf(in InputPromptKey key)
        {
            return key.AssetPath + "[" + key.SubAssetName + "]";
        }

        /// <summary>Loads one icon and caches it. Await once per key before the first lookup.</summary>
        public async UniTask<bool> EnsureAsync(InputPromptKey key, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(key.AssetPath) || string.IsNullOrEmpty(key.SubAssetName)) return false;
            return await EnsureLocationAsync(LocationOf(key), cancellationToken);
        }

        /// <summary>Loads one location and caches it. Await once per location before the first lookup.</summary>
        public async UniTask<bool> EnsureLocationAsync(string location, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(location)) return false;
            if (_icons.ContainsKey(location)) return true;

            IAssetHandle<Sprite> handle = null;
            try
            {
                handle = _package.LoadAssetAsync<Sprite>(location);
                await handle.Task.AttachExternalCancellation(cancellationToken);
                Sprite sprite = handle.Asset;
                if (sprite == null)
                {
                    Debug.LogWarning("[PromptIcons] " + location + " resolved to a null sprite.");
                    handle?.Dispose();
                    return false;
                }

                _icons[location] = sprite;
                if (_handles.TryGetValue(location, out IAssetHandle<Sprite> previous)) previous.Dispose();
                _handles[location] = handle;
                handle = null;
                return true;
            }
            catch (OperationCanceledException)
            {
                handle?.Dispose();
                return false;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PromptIcons] " + location + " load failed: " + exception.Message);
                handle?.Dispose();
                return false;
            }
        }

        /// <summary>Loads every device icon a set can display.</summary>
        public async UniTask<bool> EnsureAsync(InputDeviceIconSet set, CancellationToken cancellationToken)
        {
            bool mouse = await EnsureAsync(set.KeyboardMouseKey, cancellationToken);
            bool gamepad = await EnsureAsync(set.GamepadKey, cancellationToken);
            bool touch = await EnsureAsync(set.TouchKey, cancellationToken);
            return mouse || gamepad || touch;
        }

        /// <summary>Loads every location up front. Call once during startup, before any window opens.</summary>
        public async UniTask WarmupAsync(IReadOnlyList<string> locations, CancellationToken cancellationToken)
        {
            if (locations == null) return;
            for (int i = 0; i < locations.Count; i++)
            {
                await EnsureLocationAsync(locations[i], cancellationToken);
            }
        }

        /// <summary>Loads every icon set up front. Call once during startup, before any window opens.</summary>
        public async UniTask WarmupAsync(IReadOnlyList<InputDeviceIconSet> sets, CancellationToken cancellationToken)
        {
            if (sets == null) return;
            for (int i = 0; i < sets.Count; i++)
            {
                if (sets[i] == null) continue;
                sets[i].SetProvider(this);
                await EnsureAsync(sets[i], cancellationToken);
            }
        }

        /// <summary>Synchronous lookup used by the icon set after <see cref="EnsureAsync"/> succeeded.</summary>
        public bool TryGet(in InputPromptKey key, out Sprite icon)
        {
            return _icons.TryGetValue(LocationOf(key), out icon);
        }

        /// <summary>Releases every handle. Call when the owning UI layer is torn down.</summary>
        public void Clear()
        {
            foreach (KeyValuePair<string, IAssetHandle<Sprite>> pair in _handles) pair.Value.Dispose();
            _handles.Clear();
            _icons.Clear();
        }
    }
}
