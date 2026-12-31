using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.Logging;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AssetManagement;
using GameJam.Services.Platform;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GameJam.Rendering
{
    /// <summary>
    /// Single application owner of global environment lighting (preset directional light pool, skybox, ambient, reflections,
    /// fog, global Volume) and quality-tier lighting caps. Scene presets belong to a scene lifecycle owner;
    /// push/pop overrides form a last-in-first-out stack on top.
    /// </summary>
    public interface ILightingService
    {
        bool IsTransitioning { get; }

        /// <summary>Display name of the resolved quality-tier profile currently applied (e.g. "Low (Performant)").</summary>
        string ActiveTierName { get; }

        /// <summary>Current hardware performance limits applied at write time (value struct, no boxing).</summary>
        LightingPerformanceLimits CurrentLimits { get; }

        UniTask SetScenePresetAsync(
            AssetRef<LightingPreset> presetRef,
            object owner,
            float blendDurationSeconds = 0f,
            CancellationToken cancellationToken = default);

        UniTask ClearScenePresetAsync(
            object owner,
            float blendDurationSeconds = 0f,
            CancellationToken cancellationToken = default);

        UniTask PushOverrideAsync(
            string overrideID,
            AssetRef<LightingPreset> presetRef,
            float blendDurationSeconds = 0.5f,
            CancellationToken cancellationToken = default);

        UniTask RemoveOverrideAsync(
            string overrideID,
            float blendDurationSeconds = 0.5f,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Re-evaluates QualitySettings.GetQualityLevel() immediately and re-applies current lighting under new tier caps
        /// without reloading presets. Optional for normal SetQualityLevel calls (a 0.5s poll already covers them).
        /// </summary>
        void RefreshPerformanceTier();
    }

    /// <summary>
    /// Persistent environment lighting service owned by GameRuntime.
    ///
    /// Performance &amp; memory policy (main-thread single owner, no worker threads / Job System on Unity native objects):
    /// - Directional lights live in a grow-only pool under [LightingService]; disabled pool slots skip all property writes
    ///   except turning Light.enabled off. URP UniversalAdditionalLightData is attached once per pool light.
    /// - Presets are cached once per Addressables location as PresetCacheEntry { Values, Scratch, LiveStart }, where
    ///   Scratch and LiveStart are created by Values.CreateCompatibleInstance() so subclasses get matching buffers.
    /// - Steady state and per-frame transitions do 0 bytes of managed GC: snapshots mutate in place over flat
    ///   DirectionalLightParams[] arrays (contiguous value structs, no per-element object headers), overrides reuse pooled
    ///   OverrideEntry records, and dictionaries/lists are queried with O(1) lookups or explicit for loops (no LINQ/closures).
    /// - Quality changes only re-evaluate LightingPerformanceLimits at write time: preset data and asset handles are never
    ///   reloaded from Addressables and preset ScriptableObjects are never mutated.
    /// </summary>
    public sealed class LightingService : ILightingService, IDisposable
    {
        private const int InitialPoolSize = 4;
        private const int QualityPollIntervalMs = 500;
        private static readonly LogChannel Log = LogChannel.Create("GameJam.Lighting");

        private sealed class PresetCacheEntry
        {
            internal readonly LightingPresetValues Values;
            internal readonly LightingPresetValues Scratch;
            internal readonly LightingPresetValues LiveStart;

            internal PresetCacheEntry(LightingPresetValues values)
            {
                Values = values ?? throw new ArgumentNullException(nameof(values));
                Scratch = values.CreateCompatibleInstance();
                LiveStart = values.CreateCompatibleInstance();
            }
        }

        private sealed class OverrideEntry
        {
            internal string Key;
            internal PresetCacheEntry Entry;

            internal void Set(string key, PresetCacheEntry entry)
            {
                Key = key;
                Entry = entry;
            }

            internal void Reset()
            {
                Key = null;
                Entry = null;
            }
        }

        private readonly IGameAssetScope _assetScope;
        private readonly SceneRootHost _rootHost;
        private readonly IGraphicsSettingService _graphicsSettings;
        private readonly CancellationTokenSource _lifetimeCts = new CancellationTokenSource();

        private readonly Dictionary<string, PresetCacheEntry> _presetCache = new Dictionary<string, PresetCacheEntry>(StringComparer.Ordinal);
        private readonly List<OverrideEntry> _overrides = new List<OverrideEntry>();
        private readonly Stack<OverrideEntry> _overridePool = new Stack<OverrideEntry>();
        private readonly List<Light> _pool = new List<Light>(InitialPoolSize);
        private readonly LightingApplyContext _applyContext = new LightingApplyContext();

        private LightingPerformanceSettings _performanceSettings;
        private bool _ownsPerformanceSettings;
        private GameObject _root;
        private Volume _globalVolume;

        private PresetCacheEntry _baselineEntry;
        private PresetCacheEntry _sceneEntry;
        private object _scenePresetOwner;
        private LightingPresetValues _activeValues;

        private CancellationTokenSource _transitionCts;
        private LightingPerformanceLimits _currentLimits = LightingPerformanceLimits.Unrestricted;
        private string _activeTierName = string.Empty;
        private int _lastQualityLevel = -1;
        private Material _lastAppliedSkybox;
        private bool _environmentDirty;
        private bool _disposed;

        private LightingService(IAssetPackage package, SceneRootHost rootHost, IGraphicsSettingService graphicsSettings)
        {
            _rootHost = rootHost;
            _graphicsSettings = graphicsSettings;
            _assetScope = new GameAssetScope(package, "Lighting", "Lighting.Preset", "LightingService");
        }

        public static async UniTask<LightingService> CreateAsync(
            IAssetPackage package,
            SceneRootHost rootHost,
            IGraphicsSettingService graphicsSettings = null,
            CancellationToken cancellationToken = default)
        {
            if (package == null) throw new ArgumentNullException(nameof(package));
            if (rootHost == null) throw new ArgumentNullException(nameof(rootHost));
            cancellationToken.ThrowIfCancellationRequested();

            var service = new LightingService(package, rootHost, graphicsSettings);
            try
            {
                await service.InitializePerformanceSettingsAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                service.InitializeSceneObjects();
                service.RefreshPerformanceTierInternal(true);
                service._activeValues = service._baselineEntry.Values;
                service.ApplyValues(service._activeValues, true);

                if (service._graphicsSettings != null)
                    service._graphicsSettings.OnSettingsApplied += service.HandleGraphicsSettingsApplied;
                service.QualityWatchLoopAsync().Forget();
                return service;
            }
            catch
            {
                service.Dispose();
                throw;
            }
        }

        public bool IsTransitioning => _transitionCts != null && !_disposed;
        public string ActiveTierName => _activeTierName;
        public LightingPerformanceLimits CurrentLimits => _currentLimits;

        public async UniTask SetScenePresetAsync(
            AssetRef<LightingPreset> presetRef,
            object owner,
            float blendDurationSeconds = 0f,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (owner == null) throw new ArgumentNullException(nameof(owner));

            PresetCacheEntry entry = await LoadPresetEntryAsync(presetRef, cancellationToken);
            ThrowIfDisposed();
            _sceneEntry = entry;
            _scenePresetOwner = owner;
            await TransitionToEffectiveAsync(blendDurationSeconds, cancellationToken);
        }

        public UniTask ClearScenePresetAsync(object owner, float blendDurationSeconds = 0f, CancellationToken cancellationToken = default)
        {
            // Owner guard: a late exit from an older scene must never clear a newer scene's lighting.
            if (_disposed || owner == null || !ReferenceEquals(_scenePresetOwner, owner) || _sceneEntry == null)
                return UniTask.CompletedTask;

            _sceneEntry = null;
            _scenePresetOwner = null;
            return TransitionToEffectiveAsync(blendDurationSeconds, cancellationToken);
        }

        public async UniTask PushOverrideAsync(
            string overrideID,
            AssetRef<LightingPreset> presetRef,
            float blendDurationSeconds = 0.5f,
            CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(overrideID))
                throw new ArgumentException("Lighting override ID must not be empty.", nameof(overrideID));

            PresetCacheEntry entry = await LoadPresetEntryAsync(presetRef, cancellationToken);
            ThrowIfDisposed();

            RemoveOverrideEntries(overrideID);
            OverrideEntry item = _overridePool.Count > 0 ? _overridePool.Pop() : new OverrideEntry();
            item.Set(overrideID, entry);
            _overrides.Add(item);
            await TransitionToEffectiveAsync(blendDurationSeconds, cancellationToken);
        }

        public UniTask RemoveOverrideAsync(string overrideID, float blendDurationSeconds = 0.5f, CancellationToken cancellationToken = default)
        {
            if (_disposed || string.IsNullOrWhiteSpace(overrideID)) return UniTask.CompletedTask;
            int removed = RemoveOverrideEntries(overrideID);
            return removed > 0 ? TransitionToEffectiveAsync(blendDurationSeconds, cancellationToken) : UniTask.CompletedTask;
        }

        public void RefreshPerformanceTier()
        {
            if (_disposed) return;
            RefreshPerformanceTierInternal(false);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_graphicsSettings != null)
            {
                try { _graphicsSettings.OnSettingsApplied -= HandleGraphicsSettingsApplied; }
                catch { }
            }

            try { _lifetimeCts.Cancel(); }
            catch (ObjectDisposedException) { }

            // Restore boot RenderSettings and original scene sun before destroying owned roots.
            if (_baselineEntry != null)
            {
                try
                {
                    _applyContext.Limits = LightingPerformanceLimits.Unrestricted;
                    _baselineEntry.Values.ApplyTo(_applyContext);
                }
                catch { }
            }

            if (_root != null)
            {
                try { _rootHost.TryUnregister(_root); } catch { }
                if (Application.isPlaying) UnityEngine.Object.Destroy(_root);
                else UnityEngine.Object.DestroyImmediate(_root);
                _root = null;
            }

            _pool.Clear();
            _globalVolume = null;
            _applyContext.PoolCount = 0;
            _overrides.Clear();
            _overridePool.Clear();
            _presetCache.Clear();
            _assetScope.Dispose();

            if (_ownsPerformanceSettings && _performanceSettings != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_performanceSettings);
                else UnityEngine.Object.DestroyImmediate(_performanceSettings);
            }
            _performanceSettings = null;
            _ownsPerformanceSettings = false;

            _lifetimeCts.Dispose();
        }

        private async UniTask InitializePerformanceSettingsAsync(CancellationToken cancellationToken)
        {
            try
            {
                IAssetHandle<LightingPerformanceSettings> handle = await _assetScope
                    .LoadAsync<LightingPerformanceSettings>(LightingPerformanceSettings.DefaultAssetLocation, cancellationToken);

                if (handle?.Asset != null)
                {
                    _performanceSettings = handle.Asset;
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                Log.Warning($"LightingPerformanceSettings load failed ({LightingPerformanceSettings.DefaultAssetLocation}); using built-in tier defaults. {exception.Message}");
            }

            _performanceSettings = LightingPerformanceSettings.CreateFallbackInstance();
            _performanceSettings.name = "LightingPerformanceSettings_Fallback";
            _ownsPerformanceSettings = true;
        }

        private void InitializeSceneObjects()
        {
            _root = new GameObject("[LightingService]")
            {
                hideFlags = HideFlags.None
            };
            _root.transform.localRotation = Quaternion.identity;
            if (!_rootHost.TryRegister(_root))
                UnityEngine.Object.DontDestroyOnLoad(_root);

            _globalVolume = _root.AddComponent<Volume>();
            _globalVolume.isGlobal = true;
            _globalVolume.priority = 50f;
            _globalVolume.weight = 0f;
            _globalVolume.sharedProfile = null;

            EnsureLightPoolSize(InitialPoolSize);

            // Baseline captures pre-existing RenderSettings verbatim (no preset lights enabled); Dispose and fallback
            // restore return the environment to what the project/scene had before any preset took over.
            var baselineValues = new LightingPresetValues();
            baselineValues.CaptureFromLive(_applyContext);
            _baselineEntry = new PresetCacheEntry(baselineValues);
        }

        private void EnsureLightPoolSize(int required)
        {
            if (required <= _pool.Count) return;

            for (int i = _pool.Count; i < required; i++)
            {
                var lightObject = new GameObject($"Directional Light {i}");
                lightObject.transform.SetParent(_root.transform, false);
                lightObject.transform.localRotation = Quaternion.identity;
                Light light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.enabled = false;
                light.shadows = LightShadows.None;
                // Ensure URP light-layer / additional-data component exists once (never queried per frame).
                light.GetUniversalAdditionalLightData();
                _pool.Add(light);
            }

            _applyContext.EnsurePoolCapacity(_pool.Count);
            for (int i = 0; i < _pool.Count; i++)
                _applyContext.Pool[i] = _pool[i];
            _applyContext.PoolCount = _pool.Count;
        }

        private PresetCacheEntry EffectiveEntry()
        {
            if (_overrides.Count > 0)
            {
                OverrideEntry top = _overrides[_overrides.Count - 1];
                if (top?.Entry != null) return top.Entry;
            }
            return _sceneEntry ?? _baselineEntry;
        }

        private int RemoveOverrideEntries(string key)
        {
            int removed = 0;
            for (int i = _overrides.Count - 1; i >= 0; i--)
            {
                OverrideEntry item = _overrides[i];
                if (item == null || !string.Equals(item.Key, key, StringComparison.Ordinal)) continue;
                _overrides.RemoveAt(i);
                item.Reset();
                _overridePool.Push(item);
                removed++;
            }
            return removed;
        }

        private async UniTask<PresetCacheEntry> LoadPresetEntryAsync(AssetRef<LightingPreset> presetRef, CancellationToken cancellationToken)
        {
            if (!presetRef.IsValid)
                throw new InvalidOperationException("LightingPreset AssetRef has an empty Runtime Location. Set the preset asset reference first.");

            string location = presetRef.Location;
            if (_presetCache.TryGetValue(location, out PresetCacheEntry cached))
                return cached;

            IAssetHandle<LightingPreset> handle = await _assetScope.LoadAsync<LightingPreset>(location, cancellationToken);
            LightingPreset preset = handle?.Asset;
            if (preset == null)
                throw new InvalidOperationException($"LightingPreset load failed at location '{location}'.");

            // Another request may have populated the cache while awaiting IO.
            if (_presetCache.TryGetValue(location, out PresetCacheEntry existing))
                return existing;

            var values = preset.CreateValues();
            if (values == null)
                throw new InvalidOperationException($"LightingPreset '{preset.name}' CreateValues() returned null.");

            var entry = new PresetCacheEntry(values);
            _presetCache[location] = entry;
            EnsureLightPoolSize(values.LightCount);
            Log.Info($"Lighting preset cached: {preset.name} ({location}, {values.LightCount} directional lights)");
            return entry;
        }

        private async UniTask TransitionToEffectiveAsync(float duration, CancellationToken callerToken)
        {
            if (_disposed) return;
            PresetCacheEntry entry = EffectiveEntry();
            EnsureLightPoolSize(entry.Values.LightCount);

            // Cancel previous transition; its own finally disposes its local CTS and clears _transitionCts if still owner.
            _transitionCts?.Cancel();

            if (duration <= 0.0001f)
            {
                _activeValues = entry.Values;
                ApplyValues(entry.Values, true);
                return;
            }

            // Capture exact current pool/RenderSettings state once at transition start (zero per-frame allocation).
            entry.LiveStart.CaptureFromLive(_applyContext);

            var cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken, _lifetimeCts.Token);
            _transitionCts = cts;
            try
            {
                float elapsed = 0f;
                while (elapsed < duration)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    elapsed += Time.unscaledDeltaTime;
                    float t = Mathf.Clamp01(elapsed / duration);
                    float smooth = t * t * (3f - 2f * t);

                    entry.Scratch.LerpFrom(entry.LiveStart, entry.Values, smooth);
                    _activeValues = entry.Scratch;
                    ApplyValues(entry.Scratch, false);
                    await UniTask.Yield(PlayerLoopTiming.Update, cts.Token);
                }

                _activeValues = entry.Values;
                ApplyValues(entry.Values, true);
            }
            catch (OperationCanceledException) when (!callerToken.IsCancellationRequested || _disposed)
            {
                // Superseded by a newer transition or cancelled by service shutdown: newest state owns lighting.
            }
            finally
            {
                if (ReferenceEquals(_transitionCts, cts)) _transitionCts = null;
                cts.Dispose();
            }
        }

        private void ApplyValues(LightingPresetValues values, bool forceEnvironmentUpdate)
        {
            if (values == null || _disposed) return;
            values.ApplyTo(_applyContext);

            LightingPerformanceLimits limits = _applyContext.Limits;
            bool skyChanged = !ReferenceEquals(_lastAppliedSkybox, values.Skybox);
            if (skyChanged || forceEnvironmentUpdate)
            {
                if (limits.AllowDynamicGIUpdate)
                {
                    DynamicGI.UpdateEnvironment();
                    _environmentDirty = false;
                }
                else if (skyChanged)
                {
                    _environmentDirty = true;
                }
                _lastAppliedSkybox = values.Skybox;
            }
            else if (_environmentDirty && limits.AllowDynamicGIUpdate)
            {
                DynamicGI.UpdateEnvironment();
                _environmentDirty = false;
            }
        }

        private void HandleGraphicsSettingsApplied()
        {
            if (!_disposed) RefreshPerformanceTierInternal(false);
        }

        private void RefreshPerformanceTierInternal(bool forceApply)
        {
            if (_performanceSettings == null) return;

            int qualityLevel = QualitySettings.GetQualityLevel();
            LightingTierProfile tier = _performanceSettings.ResolveTier(qualityLevel) ?? LightingTierProfile.BuiltInFallback;
            LightingPerformanceLimits next = tier.ToLimits();
            bool changed = qualityLevel != _lastQualityLevel || !LimitsEqual(_currentLimits, next);

            _lastQualityLevel = qualityLevel;
            _currentLimits = next;
            _applyContext.Limits = next;
            _activeTierName = tier.TierName ?? string.Empty;

            if ((changed || forceApply) && _activeValues != null && !_disposed)
            {
                EnsureLightPoolSize(Mathf.Min(_activeValues.LightCount, next.MaxEnabledDirectionalLights));
                ApplyValues(_activeValues, false);
            }
        }

        private static bool LimitsEqual(in LightingPerformanceLimits a, in LightingPerformanceLimits b)
        {
            return a.MaxEnabledDirectionalLights == b.MaxEnabledDirectionalLights
                && a.ForceDisableShadows == b.ForceDisableShadows
                && a.ApplyVolumeProfile == b.ApplyVolumeProfile
                && a.AllowDynamicGIUpdate == b.AllowDynamicGIUpdate;
        }

        private async UniTaskVoid QualityWatchLoopAsync()
        {
            CancellationToken token = _lifetimeCts.Token;
            try
            {
                while (!token.IsCancellationRequested && !_disposed)
                {
                    await UniTask.Delay(QualityPollIntervalMs, true, PlayerLoopTiming.Update, token);
                    if (token.IsCancellationRequested || _disposed) break;
                    // Catches GraphicsSettingService.SetQualityLevel (which does not raise OnSettingsApplied).
                    RefreshPerformanceTierInternal(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested || _disposed)
            {
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(LightingService));
        }
    }
}
