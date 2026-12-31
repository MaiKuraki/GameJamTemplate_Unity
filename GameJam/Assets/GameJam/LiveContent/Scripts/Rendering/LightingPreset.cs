using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GameJam.Rendering
{
    /// <summary>
    /// Authoring-time directional light setting (class so Unity Inspector edits and serializes List elements cleanly).
    /// Converted once into flat value-type DirectionalLightParams arrays when cached for runtime blending.
    /// </summary>
    [Serializable]
    public sealed class DirectionalLightSetting
    {
        [Tooltip("Inspector note only (e.g. Key Sun, Moon, Cool Rim Fill). Not used as an ID.")]
        [SerializeField] private string label = "Key Light";
        [SerializeField] private bool enabled = true;
        [SerializeField] private Color color = Color.white;
        [SerializeField, Min(0f)] private float intensity = 1f;
        [SerializeField] private Vector3 eulerAngles = new Vector3(50f, -30f, 0f);
        [SerializeField] private LightShadows shadows = LightShadows.None;
        [SerializeField, Range(0f, 1f)] private float shadowStrength = 0.85f;
        [Tooltip("Enable physical color temperature instead of plain RGB tint.")]
        [SerializeField] private bool useColorTemperature = false;
        [SerializeField] private float colorTemperature = 6570f;
        [Tooltip("Unity Light rendering layer mask bitfield (1 = layer 0).")]
        [SerializeField] private int renderingLayerMask = 1;

        public string Label => label;
        public bool Enabled => enabled;
        public Color Color => color;
        public float Intensity => intensity;
        public Vector3 EulerAngles => eulerAngles;
        public LightShadows Shadows => shadows;
        public float ShadowStrength => shadowStrength;
        public bool UseColorTemperature => useColorTemperature;
        public float ColorTemperature => colorTemperature;
        public int RenderingLayerMask => renderingLayerMask;
    }

    /// <summary>
    /// Pure-data lighting preset. Holds parameters and shared project assets (skybox material, VolumeProfile),
    /// never scene object references. Subclass and override CreateValues() to add custom runtime-applied fields.
    /// </summary>
    [CreateAssetMenu(fileName = "LightingPreset", menuName = "GameJam/Lighting/Lighting Preset")]
    public class LightingPreset : ScriptableObject
    {
        [Tooltip("Environment directional lights (key sun, fill, rim, moon). Index 0 enabled light becomes RenderSettings.sun.")]
        [SerializeField] private List<DirectionalLightSetting> directionalLights = new List<DirectionalLightSetting>();

        [Tooltip("Environment skybox material. Required when Ambient Mode is Skybox.")]
        [SerializeField] private Material skyboxMaterial;
        [SerializeField] private AmbientMode ambientMode = AmbientMode.Skybox;
        [Tooltip("Skybox ambient intensity multiplier (used by Unity only when Ambient Mode is Skybox).")]
        [SerializeField, Min(0f)] private float ambientIntensity = 1f;
        [SerializeField] private Color ambientLight = new Color(0.2f, 0.2f, 0.2f, 1f);
        [SerializeField] private Color ambientSkyColor = new Color(0.212f, 0.227f, 0.259f, 1f);
        [SerializeField] private Color ambientEquatorColor = new Color(0.114f, 0.125f, 0.133f, 1f);
        [SerializeField] private Color ambientGroundColor = new Color(0.047f, 0.043f, 0.035f, 1f);
        [SerializeField] private DefaultReflectionMode defaultReflectionMode = DefaultReflectionMode.Skybox;
        [SerializeField, Range(0f, 1f)] private float reflectionIntensity = 1f;

        [SerializeField] private bool fogEnabled = false;
        [SerializeField] private Color fogColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        [SerializeField] private FogMode fogMode = FogMode.ExponentialSquared;
        [SerializeField, Min(0f)] private float fogDensity = 0.01f;
        [SerializeField, Min(0f)] private float fogStartDistance = 0f;
        [SerializeField, Min(0f)] private float fogEndDistance = 300f;

        [Tooltip("Optional global URP VolumeProfile asset. Applied through LightingService's sharedProfile without cloning.")]
        [SerializeField] private VolumeProfile volumeProfile;
        [SerializeField, Range(0f, 1f)] private float volumeWeight = 1f;
        [SerializeField] private float volumePriority = 50f;

        public IReadOnlyList<DirectionalLightSetting> DirectionalLights => directionalLights;
        public Material SkyboxMaterial => skyboxMaterial;
        public AmbientMode AmbientMode => ambientMode;
        public float AmbientIntensity => ambientIntensity;
        public Color AmbientLight => ambientLight;
        public Color AmbientSkyColor => ambientSkyColor;
        public Color AmbientEquatorColor => ambientEquatorColor;
        public Color AmbientGroundColor => ambientGroundColor;
        public DefaultReflectionMode DefaultReflectionMode => defaultReflectionMode;
        public float ReflectionIntensity => reflectionIntensity;

        public bool FogEnabled => fogEnabled;
        public Color FogColor => fogColor;
        public FogMode FogMode => fogMode;
        public float FogDensity => fogDensity;
        public float FogStartDistance => fogStartDistance;
        public float FogEndDistance => fogEndDistance;

        public VolumeProfile VolumeProfile => volumeProfile;
        public float VolumeWeight => volumeWeight;
        public float VolumePriority => volumePriority;

        /// <summary>
        /// Factory method for the cached snapshot type. Override in preset subclasses:
        /// var v = new MyPresetValues(); v.PopulateFromPreset(this); return v;
        /// </summary>
        public virtual LightingPresetValues CreateValues()
        {
            var values = new LightingPresetValues();
            values.PopulateFromPreset(this);
            return values;
        }
    }

    /// <summary>
    /// Pure value-type light parameters. Stored inline in flat arrays (contiguous memory, zero per-element object headers).
    /// </summary>
    public struct DirectionalLightParams
    {
        public Color Color;
        public float Intensity;
        public Quaternion Rotation;
        public LightShadows Shadows;
        public float ShadowStrength;
        public bool Enabled;
        public bool UseColorTemperature;
        public float ColorTemperature;
        public int RenderingLayerMask;

        public static readonly DirectionalLightParams Zero = new DirectionalLightParams
        {
            Color = Color.white,
            Rotation = Quaternion.identity,
            RenderingLayerMask = 1
        };

        public static DirectionalLightParams FromSetting(DirectionalLightSetting s)
        {
            if (s == null) return Zero;
            return new DirectionalLightParams
            {
                Color = s.Color,
                Intensity = s.Intensity,
                Rotation = Quaternion.Euler(s.EulerAngles),
                Shadows = s.Shadows,
                ShadowStrength = s.ShadowStrength,
                Enabled = s.Enabled,
                UseColorTemperature = s.UseColorTemperature,
                ColorTemperature = s.ColorTemperature,
                RenderingLayerMask = s.RenderingLayerMask
            };
        }

        public static DirectionalLightParams ZeroLike(in DirectionalLightParams template)
        {
            DirectionalLightParams r = template;
            r.Enabled = false;
            r.Intensity = 0f;
            return r;
        }

        public static void LerpInto(in DirectionalLightParams a, in DirectionalLightParams b, float t, out DirectionalLightParams result)
        {
            t = Mathf.Clamp01(t);
            float ia = a.Enabled ? a.Intensity : 0f;
            float ib = b.Enabled ? b.Intensity : 0f;
            float intensity = Mathf.Lerp(ia, ib, t);

            result = new DirectionalLightParams
            {
                Color = Color.Lerp(a.Color, b.Color, t),
                Intensity = intensity,
                Rotation = Quaternion.Slerp(a.Rotation, b.Rotation, t),
                Shadows = t < 0.5f ? a.Shadows : b.Shadows,
                ShadowStrength = Mathf.Lerp(a.ShadowStrength, b.ShadowStrength, t),
                Enabled = (a.Enabled && b.Enabled) || intensity > 0.0001f,
                UseColorTemperature = t < 0.5f ? a.UseColorTemperature : b.UseColorTemperature,
                ColorTemperature = Mathf.Lerp(a.ColorTemperature, b.ColorTemperature, t),
                RenderingLayerMask = t < 0.5f ? a.RenderingLayerMask : b.RenderingLayerMask
            };
        }
    }

    /// <summary>
    /// Value-struct hardware performance caps applied at write time (never mutates preset data). Passed by value/in (zero boxing).
    /// MaxEnabledDirectionalLights &lt;= 0 disables all preset directional lights.
    /// </summary>
    public readonly struct LightingPerformanceLimits
    {
        public readonly int MaxEnabledDirectionalLights;
        public readonly bool ForceDisableShadows;
        public readonly bool ApplyVolumeProfile;
        public readonly bool AllowDynamicGIUpdate;

        public LightingPerformanceLimits(int maxEnabledDirectionalLights, bool forceDisableShadows, bool applyVolumeProfile, bool allowDynamicGIUpdate)
        {
            MaxEnabledDirectionalLights = maxEnabledDirectionalLights < 0 ? 0 : maxEnabledDirectionalLights;
            ForceDisableShadows = forceDisableShadows;
            ApplyVolumeProfile = applyVolumeProfile;
            AllowDynamicGIUpdate = allowDynamicGIUpdate;
        }

        public static readonly LightingPerformanceLimits Unrestricted = new LightingPerformanceLimits(64, false, true, true);
    }

    /// <summary>
    /// Preallocated reusable apply context shared by LightingService and Editor preview (zero per-frame allocations).
    /// PoolCount is the number of valid entries in Pool.
    /// </summary>
    public sealed class LightingApplyContext
    {
        public Light[] Pool = new Light[4];
        public int PoolCount;
        public Volume Volume;
        public LightingPerformanceLimits Limits = LightingPerformanceLimits.Unrestricted;

        /// <summary>Grows the backing array only (never allocates per frame once large enough).</summary>
        public void EnsurePoolCapacity(int required)
        {
            if (required <= 0) return;
            if (Pool == null)
                Pool = new Light[Mathf.Max(4, required)];
            else if (Pool.Length < required)
                Array.Resize(ref Pool, Mathf.Max(required, Pool.Length * 2));
        }
    }

    /// <summary>
    /// Reusable in-place snapshot. PopulateFromPreset / CaptureFromLive / LerpFrom mutate this instance (and its flat
    /// struct array Lights) in place so steady-state transitions allocate zero managed bytes.
    ///
    /// Subclass contract (zero-GC polymorphic extension):
    /// 1. Preset overrides CreateValues() to create your snapshot subclass and call PopulateFromPreset(this).
    /// 2. Snapshot overrides CreateCompatibleInstance() to return a new instance of your subclass.
    /// 3. Override PopulateFromPreset / CaptureFromLive / LerpFrom / ApplyTo, always calling base and mutating preallocated
    ///    custom fields/arrays in place (allocate custom arrays in EnsureCapacity style helpers, never per-frame new).
    ///    In CaptureFromLive, custom fields that cannot be read back from global state must reset to their type default so
    ///    blending back to the baseline snapshot behaves predictably.
    /// </summary>
    public class LightingPresetValues
    {
        public DirectionalLightParams[] Lights = new DirectionalLightParams[4];
        public int LightCount;

        public Material Skybox;
        public AmbientMode AmbientMode = AmbientMode.Skybox;
        public float AmbientIntensity = 1f;
        public Color AmbientFlat = new Color(0.2f, 0.2f, 0.2f, 1f);
        public Color AmbientSky = new Color(0.212f, 0.227f, 0.259f, 1f);
        public Color AmbientEquator = new Color(0.114f, 0.125f, 0.133f, 1f);
        public Color AmbientGround = new Color(0.047f, 0.043f, 0.035f, 1f);
        public DefaultReflectionMode DefaultReflectionMode = DefaultReflectionMode.Skybox;
        public float ReflectionIntensity = 1f;

        public bool FogEnabled;
        public Color FogColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        public FogMode FogMode = FogMode.ExponentialSquared;
        public float FogDensity = 0.01f;
        public float FogStart;
        public float FogEnd = 300f;

        public VolumeProfile VolumeProfile;
        public float VolumeWeight = 1f;
        public float VolumePriority = 50f;

        /// <summary>Scene sun captured from RenderSettings.sun (used only when this snapshot enables no pool light).</summary>
        public Light SunReference;

        public virtual LightingPresetValues CreateCompatibleInstance()
        {
            return new LightingPresetValues();
        }

        protected void EnsureLightCapacity(int required)
        {
            if (Lights == null)
            {
                Lights = new DirectionalLightParams[Mathf.Max(4, required)];
                return;
            }
            if (Lights.Length < required)
                Array.Resize(ref Lights, Mathf.Max(required, Lights.Length * 2));
        }

        public virtual void PopulateFromPreset(LightingPreset preset)
        {
            if (preset == null) throw new ArgumentNullException(nameof(preset));

            Skybox = preset.SkyboxMaterial;
            AmbientMode = preset.AmbientMode;
            AmbientIntensity = preset.AmbientIntensity;
            AmbientFlat = preset.AmbientLight;
            AmbientSky = preset.AmbientSkyColor;
            AmbientEquator = preset.AmbientEquatorColor;
            AmbientGround = preset.AmbientGroundColor;
            DefaultReflectionMode = preset.DefaultReflectionMode;
            ReflectionIntensity = preset.ReflectionIntensity;

            FogEnabled = preset.FogEnabled;
            FogColor = preset.FogColor;
            FogMode = preset.FogMode;
            FogDensity = preset.FogDensity;
            FogStart = preset.FogStartDistance;
            FogEnd = preset.FogEndDistance;

            VolumeProfile = preset.VolumeProfile;
            VolumeWeight = preset.VolumeWeight;
            VolumePriority = preset.VolumePriority;
            SunReference = null;

            IReadOnlyList<DirectionalLightSetting> list = preset.DirectionalLights;
            int count = list != null ? list.Count : 0;
            EnsureLightCapacity(Mathf.Max(1, count));
            LightCount = count;
            for (int i = 0; i < count; i++)
                Lights[i] = DirectionalLightParams.FromSetting(list[i]);
        }

        public virtual void CaptureFromLive(LightingApplyContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            Skybox = RenderSettings.skybox;
            AmbientMode = RenderSettings.ambientMode;
            AmbientIntensity = RenderSettings.ambientIntensity;
            AmbientFlat = RenderSettings.ambientLight;
            AmbientSky = RenderSettings.ambientSkyColor;
            AmbientEquator = RenderSettings.ambientEquatorColor;
            AmbientGround = RenderSettings.ambientGroundColor;
            DefaultReflectionMode = RenderSettings.defaultReflectionMode;
            ReflectionIntensity = RenderSettings.reflectionIntensity;

            FogEnabled = RenderSettings.fog;
            FogColor = RenderSettings.fogColor;
            FogMode = RenderSettings.fogMode;
            FogDensity = RenderSettings.fogDensity;
            FogStart = RenderSettings.fogStartDistance;
            FogEnd = RenderSettings.fogEndDistance;
            SunReference = RenderSettings.sun;

            if (ctx.Volume != null)
            {
                VolumeProfile = ctx.Volume.sharedProfile;
                VolumeWeight = ctx.Volume.weight;
                VolumePriority = ctx.Volume.priority;
            }

            int count = ctx.PoolCount;
            EnsureLightCapacity(Mathf.Max(1, count));
            LightCount = count;
            Light[] pool = ctx.Pool;
            for (int i = 0; i < count; i++)
            {
                Light l = pool[i];
                if (l == null)
                {
                    Lights[i] = DirectionalLightParams.Zero;
                    continue;
                }

                Lights[i] = new DirectionalLightParams
                {
                    Color = l.color,
                    Intensity = l.intensity,
                    Rotation = l.transform.rotation,
                    Shadows = l.shadows,
                    ShadowStrength = l.shadowStrength,
                    Enabled = l.enabled,
                    UseColorTemperature = l.useColorTemperature,
                    ColorTemperature = l.colorTemperature,
                    RenderingLayerMask = l.renderingLayerMask
                };
            }
        }

        public virtual void LerpFrom(LightingPresetValues start, LightingPresetValues target, float t)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            if (target == null) throw new ArgumentNullException(nameof(target));
            t = Mathf.Clamp01(t);

            Skybox = t < 0.5f ? start.Skybox : target.Skybox;
            AmbientMode = t < 0.5f ? start.AmbientMode : target.AmbientMode;
            AmbientIntensity = Mathf.Lerp(start.AmbientIntensity, target.AmbientIntensity, t);
            AmbientFlat = Color.Lerp(start.AmbientFlat, target.AmbientFlat, t);
            AmbientSky = Color.Lerp(start.AmbientSky, target.AmbientSky, t);
            AmbientEquator = Color.Lerp(start.AmbientEquator, target.AmbientEquator, t);
            AmbientGround = Color.Lerp(start.AmbientGround, target.AmbientGround, t);
            DefaultReflectionMode = t < 0.5f ? start.DefaultReflectionMode : target.DefaultReflectionMode;
            ReflectionIntensity = Mathf.Lerp(start.ReflectionIntensity, target.ReflectionIntensity, t);

            FogEnabled = t < 0.5f ? start.FogEnabled : target.FogEnabled;
            FogColor = Color.Lerp(start.FogColor, target.FogColor, t);
            FogMode = t < 0.5f ? start.FogMode : target.FogMode;
            FogDensity = Mathf.Lerp(start.FogDensity, target.FogDensity, t);
            FogStart = Mathf.Lerp(start.FogStart, target.FogStart, t);
            FogEnd = Mathf.Lerp(start.FogEnd, target.FogEnd, t);

            if (ReferenceEquals(start.VolumeProfile, target.VolumeProfile))
            {
                VolumeProfile = target.VolumeProfile;
                VolumeWeight = Mathf.Lerp(start.VolumeWeight, target.VolumeWeight, t);
            }
            else if (t < 0.5f)
            {
                VolumeProfile = start.VolumeProfile;
                VolumeWeight = Mathf.Lerp(start.VolumeWeight, 0f, t * 2f);
            }
            else
            {
                VolumeProfile = target.VolumeProfile;
                VolumeWeight = Mathf.Lerp(0f, target.VolumeWeight, (t - 0.5f) * 2f);
            }
            VolumePriority = Mathf.Lerp(start.VolumePriority, target.VolumePriority, t);
            SunReference = t < 0.5f ? start.SunReference : target.SunReference;

            int count = Mathf.Max(start.LightCount, target.LightCount);
            EnsureLightCapacity(Mathf.Max(1, count));
            LightCount = count;

            for (int i = 0; i < count; i++)
            {
                DirectionalLightParams a = i < start.LightCount
                    ? start.Lights[i]
                    : (i < target.LightCount ? DirectionalLightParams.ZeroLike(target.Lights[i]) : DirectionalLightParams.Zero);
                DirectionalLightParams b = i < target.LightCount
                    ? target.Lights[i]
                    : (i < start.LightCount ? DirectionalLightParams.ZeroLike(start.Lights[i]) : DirectionalLightParams.Zero);
                DirectionalLightParams.LerpInto(in a, in b, t, out Lights[i]);
            }
        }

        public virtual void ApplyTo(LightingApplyContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            RenderSettings.skybox = Skybox;
            RenderSettings.ambientMode = AmbientMode;
            RenderSettings.ambientIntensity = AmbientIntensity;
            RenderSettings.ambientLight = AmbientFlat;
            RenderSettings.ambientSkyColor = AmbientSky;
            RenderSettings.ambientEquatorColor = AmbientEquator;
            RenderSettings.ambientGroundColor = AmbientGround;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode;
            RenderSettings.reflectionIntensity = ReflectionIntensity;

            RenderSettings.fog = FogEnabled;
            RenderSettings.fogColor = FogColor;
            RenderSettings.fogMode = FogMode;
            RenderSettings.fogDensity = FogDensity;
            RenderSettings.fogStartDistance = FogStart;
            RenderSettings.fogEndDistance = FogEnd;

            LightingPerformanceLimits limits = ctx.Limits;
            Light[] pool = ctx.Pool;
            if (pool == null) return;
            int poolCount = ctx.PoolCount < pool.Length ? ctx.PoolCount : pool.Length;
            int lightBudget = limits.MaxEnabledDirectionalLights;
            Light firstEnabledSun = null;

            for (int i = 0; i < poolCount; i++)
            {
                Light light = pool[i];
                if (light == null) continue;

                DirectionalLightParams p = i < LightCount ? Lights[i] : DirectionalLightParams.Zero;
                if (!p.Enabled || lightBudget <= 0)
                {
                    // Disabled pool slots skip every other native property write.
                    if (light.enabled) light.enabled = false;
                    continue;
                }

                lightBudget--;
                if (!light.enabled) light.enabled = true;
                light.color = p.Color;
                light.intensity = p.Intensity;
                light.transform.rotation = p.Rotation;
                LightShadows effectiveShadows = limits.ForceDisableShadows ? LightShadows.None : p.Shadows;
                if (light.shadows != effectiveShadows) light.shadows = effectiveShadows;
                light.shadowStrength = p.ShadowStrength;
                if (light.useColorTemperature != p.UseColorTemperature) light.useColorTemperature = p.UseColorTemperature;
                if (p.UseColorTemperature) light.colorTemperature = p.ColorTemperature;
                if (light.renderingLayerMask != p.RenderingLayerMask) light.renderingLayerMask = p.RenderingLayerMask;

                if (firstEnabledSun == null) firstEnabledSun = light;
            }

            RenderSettings.sun = firstEnabledSun != null ? firstEnabledSun : SunReference;

            if (ctx.Volume != null)
            {
                bool useVolume = limits.ApplyVolumeProfile && VolumeProfile != null;
                VolumeProfile desiredProfile = useVolume ? VolumeProfile : null;
                if (ctx.Volume.sharedProfile != desiredProfile) ctx.Volume.sharedProfile = desiredProfile;
                if (!Mathf.Approximately(ctx.Volume.priority, VolumePriority)) ctx.Volume.priority = VolumePriority;
                float desiredWeight = useVolume ? VolumeWeight : 0f;
                if (!Mathf.Approximately(ctx.Volume.weight, desiredWeight)) ctx.Volume.weight = desiredWeight;
            }
        }
    }
}
