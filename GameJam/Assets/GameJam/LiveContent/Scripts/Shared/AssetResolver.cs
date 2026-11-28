using System.Collections.Generic;
using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameJam.AssetManagement
{
    /// <summary>
    /// Loads and persists GameObjects across scene transitions via <see cref="Object.DontDestroyOnLoad"/>.
    /// Each entry uses <see cref="AssetRef{T}"/> for type-safe, GUID-tracked asset references that
    /// auto-heal on rename/move and are validated by the AssetRef build-time validator.
    /// </summary>
    public class AssetResolver : MonoBehaviour
    {
        private const string DEBUG_FLAG = "[AssetResolver]";

        [SerializeField]
        private List<AssetResolverEntry> entries = new List<AssetResolverEntry>();

        [SerializeField]
        private bool waitForDelayedEntries;

        private IAssetHandle<GameObject>[] _loadedHandles;
        private GameObject[] _instances;
        private bool[] _isInstantiating;
        private readonly Dictionary<string, int> _entryIdToIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private int[] _dependencyStarts;
        private int[] _dependencyCounts;
        private int[] _dependencyIndices;
        private int[] _missingDependencyCounts;
        private bool[] _entryHasCycle;
        private IAssetPackage _assetPackage;
        private AssetBucketScope _assetScope;

        public async UniTask InitializeAsync(IAssetPackage assetPackage)
        {
            if (assetPackage == null)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Invalid asset package.");
                return;
            }

            var ct = this.GetCancellationTokenOnDestroy();
            int count = entries.Count;

            DisposeLoadedHandles();
            _assetPackage = assetPackage;
            _assetScope = GameJamAssetRuntimeLabels.CreateAssetResolverScope(assetPackage);
            BuildRuntimeCache();

            // ── Phase 1: Fire all loads in parallel ──
            var tasks = new UniTask[count];
            for (int i = 0; i < count; i++)
            {
                tasks[i] = UniTask.CompletedTask;
                var entry = entries[i];
                if (!entry.PreloadOnInitialize)
                {
                    continue;
                }

                if (!entry.Prefab.IsValid)
                {
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} Skipping invalid entry: {entry.DisplayName}");
                    continue;
                }

                var handle = _assetScope.LoadAsync(
                    entry.Prefab,
                    owner: GetEntryOwner(entry),
                    cancellationToken: ct);
                _loadedHandles[i] = handle;
                tasks[i] = handle.Task;
            }

            await UniTask.WhenAll(tasks).AttachExternalCancellation(ct);

            // ── Phase 2: Instantiate based on per-entry policy ──
            var immediateTasks = new UniTask[count];
            var delayedTasks = new UniTask[count];
            var manualNames = new List<string>();
            var immediateIndices = new List<int>();
            var delayedIndices = new List<int>();
            for (int i = 0; i < count; i++)
            {
                immediateTasks[i] = UniTask.CompletedTask;
                delayedTasks[i] = UniTask.CompletedTask;

                var entry = entries[i];
                if (entry.InstantiationMode == AssetResolverInstantiationMode.Manual)
                {
                    manualNames.Add(entry.DisplayName);
                    continue;
                }

                if (entry.InstantiationMode == AssetResolverInstantiationMode.Delayed)
                {
                    delayedIndices.Add(i);
                    var delayedTask = InstantiateEntryWithPolicyAsync(i, entry, ct);
                    if (waitForDelayedEntries)
                    {
                        delayedTasks[i] = delayedTask;
                    }
                    else
                    {
                        ForgetWithLogging(delayedTask);
                    }
                    continue;
                }

                immediateIndices.Add(i);
                immediateTasks[i] = InstantiateEntryWithPolicyAsync(i, entry, ct);
            }

            await UniTask.WhenAll(immediateTasks).AttachExternalCancellation(ct);

            LogInstantiationSummary(immediateIndices);

            if (waitForDelayedEntries)
            {
                await UniTask.WhenAll(delayedTasks).AttachExternalCancellation(ct);
                LogInstantiationSummary(delayedIndices);
            }

            if (manualNames.Count > 0)
            {
                GameJamLog.Channel.Info($"{DEBUG_FLAG} Loaded (manual): {string.Join(", ", manualNames)}");
            }
        }

        public async UniTask InitializeAndWaitAllAsync(
            IAssetPackage assetPackage,
            bool includeManual = true,
            bool failOnAnyFailure = true,
            CancellationToken cancellationToken = default)
        {
            await InitializeAsync(assetPackage);

            var token = GetEffectiveToken(cancellationToken);
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (!includeManual && entry.InstantiationMode == AssetResolverInstantiationMode.Manual)
                {
                    continue;
                }

                bool success = await WaitEntryInstantiatedAsync(i, token);
                if (success)
                {
                    continue;
                }

                string message = $"{DEBUG_FLAG} Wait-all instantiate skipped/failed: {GetEntryDisplay(i)}";
                if (failOnAnyFailure)
                {
                    throw new InvalidOperationException(message);
                }

                GameJamLog.Channel.Warning(message);
            }
        }

        public async UniTask<bool> InstantiateEntryAsync(int index, CancellationToken cancellationToken = default)
        {
            var token = GetEffectiveToken(cancellationToken);
            return await InstantiateEntryInternalAsync(index, token, true, true);
        }

        public async UniTask<bool> InstantiateEntryByIdAsync(string entryId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(entryId))
                return false;

            if (_entryIdToIndex.TryGetValue(entryId, out var index))
                return await InstantiateEntryAsync(index, cancellationToken);

            GameJamLog.Channel.Warning($"{DEBUG_FLAG} Cannot find entry by id: {entryId}");
            return false;
        }

        private async UniTask<bool> WaitEntryInstantiatedAsync(int index, CancellationToken token)
        {
            if (index < 0 || index >= entries.Count)
            {
                return false;
            }

            return await InstantiateEntryInternalAsync(index, token, true, true);
        }

        public bool TryGetInstance(int index, out GameObject instance)
        {
            instance = null;
            if (_instances == null || index < 0 || index >= _instances.Length)
                return false;

            instance = _instances[index];
            return instance != null;
        }

        public bool TryGetInstance(string entryId, out GameObject instance)
        {
            instance = null;
            if (string.IsNullOrEmpty(entryId))
                return false;

            if (!_entryIdToIndex.TryGetValue(entryId, out var index))
                return false;

            return TryGetInstance(index, out instance);
        }

        private CancellationToken GetEffectiveToken(CancellationToken callerToken)
        {
            if (callerToken.CanBeCanceled)
                return callerToken;

            return this.GetCancellationTokenOnDestroy();
        }

        private async UniTask<bool> InstantiateEntryInternalAsync(int index, CancellationToken cancellationToken, bool respectDelay, bool resolveDependencies)
        {
            if (_loadedHandles == null || index < 0 || index >= _loadedHandles.Length)
                return false;

            if (_entryHasCycle != null && _entryHasCycle[index])
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Cyclic dependency prevents instantiate: {GetEntryDisplay(index)}");
                return false;
            }

            if (HasLiveInstance(index))
                return true;

            var entry = entries[index];
            bool delayBeforeDependencies = respectDelay
                                           && entry.InstantiationMode == AssetResolverInstantiationMode.Delayed
                                           && entry.DelayStartMode == AssetDelayStartMode.BeforeDependencies;
            bool delayAfterDependencies = respectDelay
                                          && entry.InstantiationMode == AssetResolverInstantiationMode.Delayed
                                          && entry.DelayStartMode == AssetDelayStartMode.AfterDependencies;

            if (delayBeforeDependencies)
            {
                await DelayByEntryAsync(entry, cancellationToken);
            }

            if (resolveDependencies)
            {
                bool dependenciesReady = await EnsureDependenciesAsync(index, entry, cancellationToken);
                if (!dependenciesReady)
                {
                    return false;
                }
            }

            if (delayAfterDependencies)
            {
                await DelayByEntryAsync(entry, cancellationToken);
            }

            if (_isInstantiating[index])
            {
                await WaitForInstantiationAsync(index, cancellationToken);
                return HasLiveInstance(index);
            }

            _isInstantiating[index] = true;

            try
            {
                var handle = _loadedHandles[index];
                if (handle == null)
                {
                    if (_assetPackage == null)
                        return false;

                    if (!entry.Prefab.IsValid)
                        return false;

                    handle = _assetScope.LoadAsync(
                        entry.Prefab,
                        owner: GetEntryOwner(entry),
                        cancellationToken: cancellationToken);
                    _loadedHandles[index] = handle;
                }

                await handle.Task.AttachExternalCancellation(cancellationToken);
                await UniTask.SwitchToMainThread(cancellationToken);

                return InstantiateLoadedHandle(index, handle);
            }
            finally
            {
                _isInstantiating[index] = false;
            }
        }

        private static UniTask DelayByEntryAsync(AssetResolverEntry entry, CancellationToken cancellationToken)
        {
            float delay = entry.GetDelaySeconds();
            if (delay <= 0f)
            {
                return UniTask.CompletedTask;
            }

            // 资源加载的重试节奏不应随玩法时间倍率变化，否则暂停期间会一直挂住。
            return UniTask.Delay(TimeSpan.FromSeconds(delay), DelayType.Realtime, PlayerLoopTiming.Update, cancellationToken);
        }

        private async UniTask<bool> EnsureDependenciesAsync(int index, AssetResolverEntry entry, CancellationToken cancellationToken)
        {
            int dependencyCount = _dependencyCounts[index];
            if (dependencyCount == 0)
                return true;

            int dependencyStart = _dependencyStarts[index];
            int satisfied = 0;
            int valid = 0;

            for (int i = 0; i < dependencyCount; i++)
            {
                int depIndex = _dependencyIndices[dependencyStart + i];

                valid++;
                bool isReady = HasLiveInstance(depIndex);

                if (!isReady && entry.AutoInstantiateDependencies)
                {
                    isReady = await InstantiateEntryInternalAsync(depIndex, cancellationToken, true, true);
                }

                if (!isReady && entry.DependencyWaitTimeoutSeconds > 0f)
                {
                    isReady = await WaitUntilDependencyReadyAsync(depIndex, entry.DependencyWaitTimeoutSeconds, cancellationToken);
                }

                if (isReady)
                {
                    satisfied++;
                }

                if (entry.DependencyMode == AssetDependencyMode.Any && satisfied > 0)
                {
                    return true;
                }
            }

            int missing = _missingDependencyCounts[index];

            if (entry.DependencyMode == AssetDependencyMode.Any)
            {
                bool ok = satisfied > 0;
                if (!ok)
                {
                    LogDependencyUnsatisfied(index, entry, valid, satisfied, missing);
                }
                return ok;
            }

            bool allOk = valid > 0 && satisfied == valid;
            if (!allOk)
            {
                LogDependencyUnsatisfied(index, entry, valid, satisfied, missing);
            }
            return allOk;
        }

        private void LogDependencyUnsatisfied(int index, AssetResolverEntry entry, int valid, int satisfied, int missing)
        {
            string message = $"{DEBUG_FLAG} Dependency check failed for '{GetEntryDisplay(index)}' ({satisfied}/{valid}, missing:{missing}).";
            if (entry.DependencyMissingPolicy == AssetDependencyMissingPolicy.Error)
                GameJamLog.Channel.Error(message);
            else
                GameJamLog.Channel.Warning(message);
        }

        private async UniTask WaitForInstantiationAsync(int index, CancellationToken cancellationToken)
        {
            while (_isInstantiating[index])
            {
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
        }

        private async UniTask<bool> WaitUntilDependencyReadyAsync(int index, float timeoutSeconds, CancellationToken cancellationToken)
        {
            float elapsed = 0f;
            while (elapsed < timeoutSeconds)
            {
                if (HasLiveInstance(index))
                    return true;

                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                elapsed += Time.deltaTime;
            }

            return HasLiveInstance(index);
        }

        private bool HasLiveInstance(int index)
        {
            return _instances != null
                   && index >= 0
                   && index < _instances.Length
                   && _instances[index] != null;
        }

        private void LogInstantiationSummary(List<int> indices)
        {
            if (indices.Count == 0)
                return;

            var parts = new List<string>(indices.Count);
            int successCount = 0;
            for (int i = 0; i < indices.Count; i++)
            {
                int idx = indices[i];
                if (HasLiveInstance(idx))
                {
                    var entry = entries[idx];
                    string display = string.IsNullOrWhiteSpace(entry.DisplayName)
                        ? $"#{idx}"
                        : entry.DisplayName;
                    string id = entry.EntryId?.Trim();
                    string tag = !string.IsNullOrEmpty(id) && !string.Equals(id, display, System.StringComparison.OrdinalIgnoreCase)
                        ? $" <{id}>"
                        : string.Empty;
                    parts.Add($"- #{idx} {display}{tag}");
                    successCount++;
                }
            }

            if (successCount == 0)
                return;

            GameJamLog.Channel.Info($"{DEBUG_FLAG} Instantiate {successCount}/{indices.Count}:\n{string.Join("\n", parts)}");
        }

        private string GetEntryDisplay(int index)
        {
            if (index < 0 || index >= entries.Count)
                return $"#{index}";

            var entry = entries[index];
            return string.IsNullOrWhiteSpace(entry.DisplayName) ? $"#{index}" : entry.DisplayName;
        }

        private void BuildRuntimeCache()
        {
            int count = entries.Count;

            _loadedHandles = new IAssetHandle<GameObject>[count];
            _instances = new GameObject[count];
            _isInstantiating = new bool[count];
            _dependencyStarts = new int[count];
            _dependencyCounts = new int[count];
            _missingDependencyCounts = new int[count];
            _entryHasCycle = new bool[count];

            _entryIdToIndex.Clear();

            for (int i = 0; i < entries.Count; i++)
            {
                string id = entries[i].EntryId;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                id = id.Trim();
                if (_entryIdToIndex.ContainsKey(id))
                {
                    GameJamLog.Channel.Warning($"{DEBUG_FLAG} Duplicate EntryId found: {id}. First one will be used.");
                    continue;
                }

                _entryIdToIndex.Add(id, i);
            }

            var flatDependencies = new List<int>(count * 2);

            for (int i = 0; i < count; i++)
            {
                _dependencyStarts[i] = flatDependencies.Count;

                string raw = entries[i].DependsOnIds;
                if (!string.IsNullOrEmpty(raw))
                {
                    ParseAndAppendDependencies(i, raw, flatDependencies);
                }

                _dependencyCounts[i] = flatDependencies.Count - _dependencyStarts[i];
            }

            _dependencyIndices = flatDependencies.Count == 0 ? Array.Empty<int>() : flatDependencies.ToArray();
            MarkCycleEntries();
        }

        private static string GetEntryOwner(AssetResolverEntry entry)
        {
            if (!string.IsNullOrWhiteSpace(entry.EntryId))
            {
                return entry.EntryId.Trim();
            }

            if (!string.IsNullOrWhiteSpace(entry.DisplayName))
            {
                return entry.DisplayName.Trim();
            }

            return GameJamAssetRuntimeLabels.Owners.AssetResolver;
        }

        private void ParseAndAppendDependencies(int entryIndex, string raw, List<int> flatDependencies)
        {
            int tokenStart = 0;
            int length = raw.Length;

            for (int i = 0; i <= length; i++)
            {
                bool isEnd = i == length;
                if (!isEnd)
                {
                    char c = raw[i];
                    isEnd = c == ',' || c == ';';
                }

                if (!isEnd)
                {
                    continue;
                }

                int tokenLength = i - tokenStart;
                if (tokenLength > 0)
                {
                    string token = raw.Substring(tokenStart, tokenLength).Trim();
                    if (!string.IsNullOrEmpty(token))
                    {
                        if (_entryIdToIndex.TryGetValue(token, out int depIndex))
                        {
                            if (depIndex == entryIndex)
                            {
                                _missingDependencyCounts[entryIndex]++;
                                GameJamLog.Channel.Warning($"{DEBUG_FLAG} Self dependency ignored for '{GetEntryDisplay(entryIndex)}'.");
                            }
                            else if (!ContainsDependency(flatDependencies, _dependencyStarts[entryIndex], depIndex))
                            {
                                flatDependencies.Add(depIndex);
                            }
                        }
                        else
                        {
                            _missingDependencyCounts[entryIndex]++;
                            string message = $"{DEBUG_FLAG} Missing dependency '{token}' for '{GetEntryDisplay(entryIndex)}'.";
                            if (entries[entryIndex].DependencyMissingPolicy == AssetDependencyMissingPolicy.Error)
                                GameJamLog.Channel.Error(message);
                            else
                                GameJamLog.Channel.Warning(message);
                        }
                    }
                }

                tokenStart = i + 1;
            }
        }

        private static bool ContainsDependency(List<int> flatDependencies, int start, int candidate)
        {
            for (int i = start; i < flatDependencies.Count; i++)
            {
                if (flatDependencies[i] == candidate)
                    return true;
            }

            return false;
        }

        private void MarkCycleEntries()
        {
            int count = entries.Count;
            if (count == 0)
                return;

            var state = new byte[count];
            var stack = new int[count];
            int depth = 0;

            for (int i = 0; i < count; i++)
            {
                if (state[i] == 0)
                {
                    DfsMarkCycles(i, state, stack, ref depth);
                }
            }
        }

        private void DfsMarkCycles(int node, byte[] state, int[] stack, ref int depth)
        {
            state[node] = 1;
            stack[depth] = node;
            depth++;

            int start = _dependencyStarts[node];
            int count = _dependencyCounts[node];
            for (int i = 0; i < count; i++)
            {
                int next = _dependencyIndices[start + i];
                byte nextState = state[next];

                if (nextState == 0)
                {
                    DfsMarkCycles(next, state, stack, ref depth);
                    continue;
                }

                if (nextState == 1)
                {
                    int cycleStart = -1;
                    for (int s = 0; s < depth; s++)
                    {
                        if (stack[s] == next)
                        {
                            cycleStart = s;
                            break;
                        }
                    }

                    if (cycleStart >= 0)
                    {
                        for (int s = cycleStart; s < depth; s++)
                        {
                            _entryHasCycle[stack[s]] = true;
                        }
                    }
                }
            }

            depth--;
            state[node] = 2;
        }

        public async UniTask<bool> InstantiateEntryAsync(string displayName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                return false;

            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].DisplayName, displayName, StringComparison.OrdinalIgnoreCase))
                    return await InstantiateEntryAsync(i, cancellationToken);
            }

            return false;
        }

        private async UniTask InstantiateEntryWithPolicyAsync(int index, AssetResolverEntry entry, CancellationToken ct)
        {
            await InstantiateEntryInternalAsync(index, ct, true, true);
        }

        private bool InstantiateLoadedHandle(int index, IAssetHandle<GameObject> handle)
        {
            if (HasLiveInstance(index))
            {
                return false;
            }

            if (string.IsNullOrEmpty(handle.Error) && handle.AssetObject is GameObject prefab)
            {
                var instance = Instantiate(prefab);
                DontDestroyOnLoad(instance);
                _instances[index] = instance;
                return true;
            }

            GameJamLog.Channel.Error($"{DEBUG_FLAG} Failed to load: {entries[index].Prefab.Location}");
            return false;
        }

        private void DisposeLoadedHandles()
        {
            if (_loadedHandles == null)
                return;

            for (int i = 0; i < _loadedHandles.Length; i++)
                _loadedHandles[i]?.Dispose();

            _loadedHandles = null;
            _instances = null;
            _isInstantiating = null;
            _dependencyStarts = null;
            _dependencyCounts = null;
            _dependencyIndices = null;
            _missingDependencyCounts = null;
            _entryHasCycle = null;
            _assetPackage = null;
            _assetScope = null;
            _entryIdToIndex.Clear();
            GameJamLog.Channel.Info($"{DEBUG_FLAG} All handles disposed.");
        }

        private static async void ForgetWithLogging(UniTask task)
        {
            try
            {
                await task;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Delayed instantiate exception: {ex.Message}");
            }
        }

        private void OnDestroy()
        {
            DisposeLoadedHandles();
        }
    }

    public enum AssetResolverInstantiationMode
    {
        Immediate = 0,
        Delayed = 1,
        Manual = 2,
    }

    [System.Serializable]
    public struct AssetResolverEntry
    {
        public string EntryId;
        public string DisplayName;
        public AssetRef<GameObject> Prefab;
        public bool PreloadOnInitialize;
        public AssetResolverInstantiationMode InstantiationMode;
        [Min(0f)]
        public float DelaySeconds;
        public AssetDelayStartMode DelayStartMode;

        public string DependsOnIds;
        public AssetDependencyMode DependencyMode;
        public bool AutoInstantiateDependencies;
        [Min(0f)]
        public float DependencyWaitTimeoutSeconds;
        public AssetDependencyMissingPolicy DependencyMissingPolicy;

        public float GetDelaySeconds()
        {
            if (InstantiationMode != AssetResolverInstantiationMode.Delayed)
                return 0f;

            return Mathf.Max(0f, DelaySeconds);
        }
    }

    public enum AssetDelayStartMode
    {
        BeforeDependencies = 0,
        AfterDependencies = 1,
    }

    public enum AssetDependencyMode
    {
        All = 0,
        Any = 1,
    }

    public enum AssetDependencyMissingPolicy
    {
        Skip = 0,
        Error = 1,
    }
}
