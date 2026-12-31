using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameJam.Rendering
{
    public enum LightingShadowPolicy
    {
        UsePreset = 0,
        ForceDisableShadows = 1,
    }

    /// <summary>
    /// Inline hardware performance policy for one quality tier (plain C# class so static defaults need no ScriptableObject).
    /// Applied at write time without mutating preset assets.
    /// </summary>
    [Serializable]
    public sealed class LightingTierProfile
    {
        private static readonly LightingTierProfile s_builtinFallback = new LightingTierProfile();

        [SerializeField] private string tierName = "High";
        [Tooltip("Maximum number of directional lights from presets allowed to be enabled simultaneously (0 disables all). Match URP 1 main + maxAdditionalLightsCount to avoid unused culling/setup cost.")]
        [SerializeField, Min(0)] private int maxEnabledDirectionalLights = 3;
        [SerializeField] private LightingShadowPolicy shadowPolicy = LightingShadowPolicy.UsePreset;
        [Tooltip("When false, preset VolumeProfile overrides are skipped on this tier (saves post-process passes).")]
        [SerializeField] private bool applyVolumeProfile = true;
        [Tooltip("When false, skips DynamicGI.UpdateEnvironment rebakes (saves CPU environment sampling spikes).")]
        [SerializeField] private bool allowDynamicGIUpdate = true;

        public LightingTierProfile()
        {
        }

        public LightingTierProfile(string tierName, int maxLights, LightingShadowPolicy shadowPolicy, bool applyVolume, bool allowGI)
        {
            this.tierName = tierName;
            maxEnabledDirectionalLights = maxLights < 0 ? 0 : maxLights;
            this.shadowPolicy = shadowPolicy;
            applyVolumeProfile = applyVolume;
            allowDynamicGIUpdate = allowGI;
        }

        public static LightingTierProfile BuiltInFallback => s_builtinFallback;

        public string TierName => tierName;
        public int MaxEnabledDirectionalLights => maxEnabledDirectionalLights;
        public LightingShadowPolicy ShadowPolicy => shadowPolicy;
        public bool ApplyVolumeProfile => applyVolumeProfile;
        public bool AllowDynamicGIUpdate => allowDynamicGIUpdate;

        public LightingPerformanceLimits ToLimits()
        {
            return new LightingPerformanceLimits(
                maxEnabledDirectionalLights,
                shadowPolicy == LightingShadowPolicy.ForceDisableShadows,
                applyVolumeProfile,
                allowDynamicGIUpdate);
        }
    }

    /// <summary>Maps a Unity QualitySettings quality level index to an inline lighting tier profile.</summary>
    [Serializable]
    public sealed class LightingQualityBinding
    {
        [SerializeField] private int qualityLevel;
        [SerializeField] private LightingTierProfile profile = new LightingTierProfile();

        public LightingQualityBinding()
        {
        }

        public LightingQualityBinding(int qualityLevel, string tierName, int maxLights, LightingShadowPolicy shadowPolicy, bool applyVolume, bool allowGI)
        {
            this.qualityLevel = qualityLevel;
            profile = new LightingTierProfile(tierName, maxLights, shadowPolicy, applyVolume, allowGI);
        }

        public int QualityLevel => qualityLevel;
        public LightingTierProfile Profile => profile;
    }

    /// <summary>
    /// Quality-tier lighting performance policy. Maps Unity QualitySettings levels (Performant=0, Balanced=1,
    /// High Fidelity=2 in this project) to lighting caps resolved once per quality change (never reloaded from Addressables).
    /// </summary>
    [CreateAssetMenu(fileName = "LightingPerformanceSettings", menuName = "GameJam/Lighting/Lighting Performance Settings")]
    public class LightingPerformanceSettings : ScriptableObject
    {
        public const string DefaultAssetLocation = "Assets/GameJam/LiveContent/Config/Lighting/LightingPerformanceSettings.asset";

        [SerializeField] private List<LightingQualityBinding> qualityBindings = new List<LightingQualityBinding>();
        [SerializeField] private LightingTierProfile fallbackProfile = new LightingTierProfile();

        public IReadOnlyList<LightingQualityBinding> QualityBindings => qualityBindings;
        public LightingTierProfile FallbackProfile => fallbackProfile;

        public LightingTierProfile ResolveTier(int qualityLevel)
        {
            if (qualityBindings != null)
            {
                for (int i = 0; i < qualityBindings.Count; i++)
                {
                    LightingQualityBinding binding = qualityBindings[i];
                    if (binding != null && binding.QualityLevel == qualityLevel && binding.Profile != null)
                        return binding.Profile;
                }
            }
            return fallbackProfile != null ? fallbackProfile : LightingTierProfile.BuiltInFallback;
        }

        /// <summary>Creates a runtime-only fallback settings instance when the Addressables config asset is missing.</summary>
        public static LightingPerformanceSettings CreateFallbackInstance()
        {
            var settings = CreateInstance<LightingPerformanceSettings>();
            settings.ResetToDefaultTiers();
            return settings;
        }

        /// <summary>Replaces bindings with project defaults mapped to QualitySettings indices 0/1/2 (Performant/Balanced/High Fidelity).</summary>
        public void ResetToDefaultTiers()
        {
            qualityBindings = new List<LightingQualityBinding>
            {
                // Defaults match project URP assets:
                // - Performant_PipelineAsset: Main Light Disabled, Additional Lights PerVertex (4/obj), shadows off -> 1 dir light, no shadow/volume/GI cost.
                // - Balanced_PipelineAsset: Main Light PerPixel + Additional Lights PerPixel (maxAdditionalLightsCount = 1) -> 1 + 1 = 2 dir lights.
                // - High Fidelity_PipelineAsset: Main Light PerPixel + Additional Lights PerPixel (maxAdditionalLightsCount = 2) -> 1 + 2 = 3 dir lights.
                new LightingQualityBinding(0, "Low (Performant)", 1, LightingShadowPolicy.ForceDisableShadows, false, false),
                new LightingQualityBinding(1, "Medium (Balanced)", 2, LightingShadowPolicy.UsePreset, true, true),
                new LightingQualityBinding(2, "High (High Fidelity)", 3, LightingShadowPolicy.UsePreset, true, true),
            };
            fallbackProfile = new LightingTierProfile("High Fallback", 3, LightingShadowPolicy.UsePreset, true, true);
        }
    }
}
