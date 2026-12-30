using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AssetManagement;
using UnityEngine;

namespace GameJam.AOT
{
    /// <summary>
    /// Loads and instantiates persistent foundation root prefabs declared in <see cref="GameBootstrapConfig"/>
    /// in deterministic dependency order, moves each root into the persistent scene through
    /// <see cref="SceneRootHost"/>, and owns all prefab and instance leases for the application lifetime.
    /// </summary>
    public sealed class GameFoundationHost : IDisposable
    {
        private readonly IGameAssetScope _scope;
        private readonly SceneRootHost _rootHost;
        private readonly Dictionary<string, GameObject> _instances = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private bool _disposed;

        public GameFoundationHost(IAssetPackage package, SceneRootHost rootHost)
        {
            if (package == null) throw new ArgumentNullException(nameof(package));
            _rootHost = rootHost ?? throw new ArgumentNullException(nameof(rootHost));
            _scope = new GameAssetScope(package, "Foundation", "Foundation.Prefab", "GameFoundation");
        }

        public bool TryGetInstance(string entryID, out GameObject instance)
        {
            if (!_disposed && _instances.TryGetValue(entryID, out GameObject value) && value != null)
            {
                instance = value;
                return true;
            }

            instance = null;
            return false;
        }

        public async UniTask InitializeAsync(IReadOnlyList<GameFoundationEntry> entries, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (entries == null) return;

            List<GameFoundationEntry> ordered = TopologicalSort(entries);
            var enabledIDs = new HashSet<string>(StringComparer.Ordinal);

            foreach (GameFoundationEntry entry in ordered)
            {
                if (!IsEntryActive(entry)) continue;

                bool dependenciesMet = true;
                foreach (string dependencyID in ParseDependencies(entry.DependsOnIDs))
                {
                    if (enabledIDs.Contains(dependencyID)) continue;
                    dependenciesMet = false;
                    break;
                }

                if (!dependenciesMet)
                {
                    if (entry.Required)
                    {
                        throw new InvalidOperationException(
                            $"Required foundation entry '{entry.EntryID}' depends on a disabled, missing, or failed foundation entry ({entry.DependsOnIDs}).");
                    }

                    Debug.LogWarning($"[GameFoundationHost] Optional foundation '{entry.EntryID}' skipped: dependencies ({entry.DependsOnIDs}) are not active.");
                    continue; // Do NOT mark enabledIDs: downstream entries must observe that this entry is absent.
                }

                try
                {
                    if (!entry.Prefab.IsValid)
                        throw new InvalidOperationException($"Foundation entry '{entry.EntryID}' has an invalid prefab reference.");

                    GameObject instance = await _scope.InstantiateAsync(entry.Prefab, parent: null, worldPositionStays: false, cancellationToken: cancellationToken);
                    instance.name = instance.name.Replace("(Clone)", string.Empty).Trim();

                    if (!_rootHost.TryRegister(instance))
                    {
                        throw new InvalidOperationException($"Foundation root '{entry.EntryID}' could not be registered in SceneRootHost.");
                    }

                    _instances[entry.EntryID] = instance;
                    enabledIDs.Add(entry.EntryID);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (!entry.Required)
                {
                    Debug.LogWarning($"[GameFoundationHost] Optional foundation '{entry.EntryID}' skipped: {exception.Message}");
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            foreach (string id in new List<string>(_instances.Keys))
            {
                if (_instances.TryGetValue(id, out GameObject go) && go != null)
                    _rootHost.TryUnregister(go);
            }

            _instances.Clear();
            _scope.Dispose();
        }

        private static bool IsEntryActive(GameFoundationEntry entry)
        {
            return entry != null
                && entry.IsEnabled
                && (!entry.RequiresCheat || CheatRuntimeGate.IsEnabled)
                && !string.IsNullOrWhiteSpace(entry.EntryID);
        }

        private static IEnumerable<string> ParseDependencies(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
            var parts = raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
            return parts;
        }

        private static List<GameFoundationEntry> TopologicalSort(IReadOnlyList<GameFoundationEntry> entries)
        {
            var byID = new Dictionary<string, GameFoundationEntry>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                GameFoundationEntry entry = entries[i];
                if (!IsEntryActive(entry)) continue;
                if (byID.ContainsKey(entry.EntryID))
                    throw new InvalidOperationException($"Duplicate foundation entryID '{entry.EntryID}'.");
                byID.Add(entry.EntryID, entry);
            }

            var sorted = new List<GameFoundationEntry>(byID.Count);
            var done = new HashSet<string>(StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);

            foreach (GameFoundationEntry entry in entries)
            {
                if (IsEntryActive(entry)) Visit(entry.EntryID);
            }

            return sorted;

            void Visit(string id)
            {
                if (done.Contains(id)) return;
                if (!byID.TryGetValue(id, out GameFoundationEntry current)) return; // External/missing dependency reported during instantiation.
                if (!visiting.Add(id))
                    throw new InvalidOperationException($"Cyclic dependency in foundation entries at '{id}'.");

                foreach (string dep in ParseDependencies(current.DependsOnIDs))
                    Visit(dep);

                visiting.Remove(id);
                done.Add(id);
                sorted.Add(current);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameFoundationHost));
        }
    }
}
