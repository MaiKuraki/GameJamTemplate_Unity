using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

#if UNITY_EDITOR
using UnityEditor;
#endif

// URP Support: The code automatically detects URP by checking if the URP assembly is available.
// For best performance, add URP package references to your Assembly Definition File (asmdef):
// - Unity.RenderPipelines.Universal.Runtime
// - Unity.RenderPipelines.Core.Runtime
// Then define URP_AVAILABLE in Project Settings > Player > Scripting Define Symbols
// If URP_AVAILABLE is defined, direct type access is used (best performance).
// Otherwise, runtime type checking is used (slightly slower but still efficient).

#if URP_AVAILABLE
using UnityEngine.Rendering.Universal;
#endif

namespace GameJam.Gameplay
{
    /// <summary>
    /// Scene-scoped singleton manager for managing lighting settings in multi-scene setups.
    /// Ensures lighting configuration from the Lighting scene is applied correctly without requiring ActiveScene changes.
    /// Supports both Built-in and URP rendering pipelines.
    /// 
    /// - Skybox: Works in both Built-in and URP (RenderSettings.skybox is global)
    /// - Main Sun: Works in both Built-in and URP (RenderSettings.sun is global)
    /// - Ambient Light: Works in both Built-in and URP (RenderSettings.ambient* is global)
    /// - Fog: In URP, if useURPFog=true, uses Volume Fog (recommended). If false, uses RenderSettings.fog (may have limited effect in URP).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LightingManager : MonoBehaviour
    {
        public static LightingManager Instance { get; private set; }

        [Header("Basic Settings")]
        [SerializeField] private Material skyboxMaterial;
        [SerializeField] private Light mainSun;
        [SerializeField] private bool enableFog = false;
        [SerializeField] private Color fogColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        [SerializeField] private FogMode fogMode = FogMode.ExponentialSquared;
        [SerializeField] private float fogDensity = 0.01f;
        [SerializeField] private float fogStartDistance = 0f;
        [SerializeField] private float fogEndDistance = 300f;
        [SerializeField] private Color ambientSkyColor = new Color(0.212f, 0.227f, 0.259f, 1f);
        [SerializeField] private Color ambientEquatorColor = new Color(0.114f, 0.125f, 0.133f, 1f);
        [SerializeField] private Color ambientGroundColor = new Color(0.047f, 0.043f, 0.035f, 1f);
        [SerializeField] private float ambientIntensity = 1f;
        [SerializeField] private AmbientMode ambientMode = AmbientMode.Skybox;
        [SerializeField] private bool updateGIOnChange = true;
        [SerializeField] private bool applyOnStart = true;

#if URP_AVAILABLE
        [Header("URP Settings")]
        [SerializeField] private Volume volume;
        [SerializeField] private VolumeProfile volumeProfile;
        [SerializeField] private bool useURPFog = true;
        [SerializeField] private FogMode urpFogMode = FogMode.ExponentialSquared;
        [SerializeField] private Color urpFogColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        [SerializeField] private float urpFogDensity = 0.01f;
        [SerializeField] private float urpFogStart = 0f;
        [SerializeField] private float urpFogEnd = 300f;
        [SerializeField] private float urpFogHeight = 0f;
        [SerializeField] private float urpFogHeightFalloff = 0.2f;
#else
        [Header("URP Settings")]
        [SerializeField] private UnityEngine.Object volume;
        [SerializeField] private ScriptableObject volumeProfile;
        [SerializeField] private bool useURPFog = true;
        [SerializeField] private FogMode urpFogMode = FogMode.ExponentialSquared;
        [SerializeField] private Color urpFogColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        [SerializeField] private float urpFogDensity = 0.01f;
        [SerializeField] private float urpFogStart = 0f;
        [SerializeField] private float urpFogEnd = 300f;
        [SerializeField] private float urpFogHeight = 0f;
        [SerializeField] private float urpFogHeightFalloff = 0.2f;
#endif

        private bool _isDirty = true;
        private UnityEngine.SceneManagement.Scene _ownerScene;
        private Material _cachedSkyboxMaterial;
        private Light _cachedMainSun;
        private bool _isURP;
        private bool _volumeSystemAvailable;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            _ownerScene = gameObject.scene;
            _cachedSkyboxMaterial = skyboxMaterial;
            _cachedMainSun = mainSun;

            DetectRenderPipeline();
            DetectVolumeSystem();

            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private void DetectRenderPipeline()
        {
            if (GraphicsSettings.defaultRenderPipeline == null)
            {
                _isURP = false;
                return;
            }

#if URP_AVAILABLE
            _isURP = GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset;

            if (!_isURP)
            {
                var baseType = GraphicsSettings.defaultRenderPipeline.GetType().BaseType;
                while (baseType != null && baseType != typeof(object))
                {
                    if (baseType.Name == "UniversalRenderPipelineAsset" ||
                        (baseType.Namespace != null && baseType.Namespace.Contains("Universal")))
                    {
                        _isURP = true;
                        break;
                    }
                    baseType = baseType.BaseType;
                }
            }
#else
            var assetType = GraphicsSettings.defaultRenderPipeline.GetType();
            _isURP = CheckIfURPType(assetType);
#endif
        }

#if !URP_AVAILABLE
        private bool CheckIfURPType(Type type)
        {
            if (type == null || type == typeof(object))
                return false;

            if (type.Name == "UniversalRenderPipelineAsset" || 
                (type.Namespace != null && type.Namespace.Contains("Universal")))
            {
                return true;
            }

            return CheckIfURPType(type.BaseType);
        }
#endif

        private void DetectVolumeSystem()
        {
#if URP_AVAILABLE
            _volumeSystemAvailable = typeof(Volume) != null;
#else
            _volumeSystemAvailable = false;
#endif
        }

        private void Start()
        {
            if (applyOnStart)
            {
                ApplyLightingSettings();
            }
        }

        private void OnEnable()
        {
            if (applyOnStart)
            {
                ApplyLightingSettings();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            SceneManager.sceneUnloaded -= OnSceneUnloaded;
        }

        private void OnSceneUnloaded(UnityEngine.SceneManagement.Scene scene)
        {
            if (scene == _ownerScene && Instance == this)
            {
                Instance = null;
            }
        }

        private void OnValidate()
        {
            if (Application.isPlaying && Instance == this)
            {
                MarkDirty();
            }
        }

        /// <summary>
        /// Marks the manager as dirty, forcing a refresh on next update cycle.
        /// </summary>
        public void MarkDirty()
        {
            _isDirty = true;
        }

        /// <summary>
        /// Applies all lighting settings immediately.
        /// </summary>
        public void ApplyLightingSettings()
        {
            if (!isActiveAndEnabled)
                return;

            ApplySkybox();
            ApplyFog();
            ApplyAmbientLight();
            ApplySun();
            if (_isURP || _volumeSystemAvailable)
            {
                ApplyURPVolume();
            }
            UpdateGlobalIllumination();

            _isDirty = false;
        }

        private void ApplySkybox()
        {
            if (_cachedSkyboxMaterial != skyboxMaterial)
            {
                _cachedSkyboxMaterial = skyboxMaterial;
            }

            if (RenderSettings.skybox != _cachedSkyboxMaterial)
            {
                RenderSettings.skybox = _cachedSkyboxMaterial;
            }
        }

        private void ApplyFog()
        {
            if (RenderSettings.fog != enableFog)
            {
                RenderSettings.fog = enableFog;
            }

            if (!enableFog)
                return;

            if (RenderSettings.fogColor != fogColor)
            {
                RenderSettings.fogColor = fogColor;
            }

            if (RenderSettings.fogMode != fogMode)
            {
                RenderSettings.fogMode = fogMode;
            }

            switch (fogMode)
            {
                case FogMode.Linear:
                    if (Math.Abs(RenderSettings.fogStartDistance - fogStartDistance) > 0.001f)
                    {
                        RenderSettings.fogStartDistance = fogStartDistance;
                    }
                    if (Math.Abs(RenderSettings.fogEndDistance - fogEndDistance) > 0.001f)
                    {
                        RenderSettings.fogEndDistance = fogEndDistance;
                    }
                    break;

                case FogMode.Exponential:
                case FogMode.ExponentialSquared:
                    if (Math.Abs(RenderSettings.fogDensity - fogDensity) > 0.0001f)
                    {
                        RenderSettings.fogDensity = fogDensity;
                    }
                    break;
            }
        }

        private void ApplyAmbientLight()
        {
            if (RenderSettings.ambientMode != ambientMode)
            {
                RenderSettings.ambientMode = ambientMode;
            }

            if (Math.Abs(RenderSettings.ambientIntensity - ambientIntensity) > 0.001f)
            {
                RenderSettings.ambientIntensity = ambientIntensity;
            }

            if (RenderSettings.ambientSkyColor != ambientSkyColor)
            {
                RenderSettings.ambientSkyColor = ambientSkyColor;
            }

            if (RenderSettings.ambientEquatorColor != ambientEquatorColor)
            {
                RenderSettings.ambientEquatorColor = ambientEquatorColor;
            }

            if (RenderSettings.ambientGroundColor != ambientGroundColor)
            {
                RenderSettings.ambientGroundColor = ambientGroundColor;
            }
        }

        private void ApplySun()
        {
            if (_cachedMainSun != mainSun)
            {
                _cachedMainSun = mainSun;
            }

            if (RenderSettings.sun != _cachedMainSun)
            {
                RenderSettings.sun = _cachedMainSun;
            }
        }

        private void UpdateGlobalIllumination()
        {
            if (updateGIOnChange)
            {
                DynamicGI.UpdateEnvironment();
            }
        }

        /// <summary>
        /// Sets the skybox material and applies changes.
        /// </summary>
        public void SetSkybox(Material material)
        {
            if (skyboxMaterial == material)
                return;

            skyboxMaterial = material;
            _cachedSkyboxMaterial = material;
            ApplySkybox();
            UpdateGlobalIllumination();
        }

        /// <summary>
        /// Sets the main sun light and applies changes.
        /// </summary>
        public void SetSun(Light sun)
        {
            if (mainSun == sun)
                return;

            mainSun = sun;
            _cachedMainSun = sun;
            ApplySun();
        }

        /// <summary>
        /// Sets fog parameters and applies changes.
        /// </summary>
        public void SetFog(bool enabled, Color color, FogMode mode, float density, float start = 0f, float end = 300f)
        {
            bool changed = false;

            if (enableFog != enabled)
            {
                enableFog = enabled;
                changed = true;
            }

            if (fogColor != color)
            {
                fogColor = color;
                changed = true;
            }

            if (fogMode != mode)
            {
                fogMode = mode;
                changed = true;
            }

            if (Math.Abs(fogDensity - density) > 0.0001f)
            {
                fogDensity = density;
                changed = true;
            }

            if (fogMode == FogMode.Linear)
            {
                if (Math.Abs(fogStartDistance - start) > 0.001f)
                {
                    fogStartDistance = start;
                    changed = true;
                }
                if (Math.Abs(fogEndDistance - end) > 0.001f)
                {
                    fogEndDistance = end;
                    changed = true;
                }
            }

            if (changed)
            {
                ApplyFog();
            }
        }

        /// <summary>
        /// Sets ambient light parameters and applies changes.
        /// </summary>
        public void SetAmbientLight(AmbientMode mode, Color skyColor, Color equatorColor, Color groundColor, float intensity)
        {
            bool changed = false;

            if (ambientMode != mode)
            {
                ambientMode = mode;
                changed = true;
            }

            if (ambientSkyColor != skyColor)
            {
                ambientSkyColor = skyColor;
                changed = true;
            }

            if (ambientEquatorColor != equatorColor)
            {
                ambientEquatorColor = equatorColor;
                changed = true;
            }

            if (ambientGroundColor != groundColor)
            {
                ambientGroundColor = groundColor;
                changed = true;
            }

            if (Math.Abs(ambientIntensity - intensity) > 0.001f)
            {
                ambientIntensity = intensity;
                changed = true;
            }

            if (changed)
            {
                ApplyAmbientLight();
                UpdateGlobalIllumination();
            }
        }

        /// <summary>
        /// Enables or disables automatic GI updates when settings change.
        /// </summary>
        public void SetUpdateGIOnChange(bool enabled)
        {
            updateGIOnChange = enabled;
        }

#if URP_AVAILABLE
        private void ApplyURPVolume()
        {
            if (!_isURP)
                return;

            Volume targetVolume = volume;
            if (targetVolume == null)
            {
                targetVolume = GetComponent<Volume>();
                if (targetVolume == null)
                {
                    return;
                }
            }

            if (volumeProfile != null && targetVolume.profile != volumeProfile)
            {
                targetVolume.profile = volumeProfile;
            }
        }
#else
        private void ApplyURPVolume()
        {
            // URP not available - URP Volume features disabled
        }
#endif

        /// <summary>
        /// Sets the Volume component to use for URP settings.
        /// </summary>
#if URP_AVAILABLE
        public void SetVolume(Volume vol)
#else
        public void SetVolume(UnityEngine.Object vol)
#endif
        {
            if (volume == vol)
                return;

            volume = vol;
            if (_isURP || _volumeSystemAvailable)
            {
                ApplyURPVolume();
            }
        }

        /// <summary>
        /// Sets the VolumeProfile to use for URP settings.
        /// </summary>
#if URP_AVAILABLE
        public void SetVolumeProfile(VolumeProfile profile)
#else
        public void SetVolumeProfile(ScriptableObject profile)
#endif
        {
            if (volumeProfile == profile)
                return;

            volumeProfile = profile;
            if (_isURP)
            {
                ApplyURPVolume();
            }
        }

        /// <summary>
        /// Sets URP fog parameters and applies changes.
        /// </summary>
        public void SetURPFog(bool enabled, Color color, FogMode mode, float density, float start = 0f, float end = 300f, float height = 0f, float heightFalloff = 0.2f)
        {
            bool changed = false;

            if (useURPFog != enabled)
            {
                useURPFog = enabled;
                changed = true;
            }

            if (urpFogColor != color)
            {
                urpFogColor = color;
                changed = true;
            }

            if (urpFogMode != mode)
            {
                urpFogMode = mode;
                changed = true;
            }

            if (Math.Abs(urpFogDensity - density) > 0.0001f)
            {
                urpFogDensity = density;
                changed = true;
            }

            if (urpFogMode == FogMode.Linear)
            {
                if (Math.Abs(urpFogStart - start) > 0.001f)
                {
                    urpFogStart = start;
                    changed = true;
                }
                if (Math.Abs(urpFogEnd - end) > 0.001f)
                {
                    urpFogEnd = end;
                    changed = true;
                }
            }

            if (Math.Abs(urpFogHeight - height) > 0.0001f)
            {
                urpFogHeight = height;
                changed = true;
            }

            if (Math.Abs(urpFogHeightFalloff - heightFalloff) > 0.0001f)
            {
                urpFogHeightFalloff = heightFalloff;
                changed = true;
            }

            if (changed && _isURP)
            {
                ApplyURPVolume();
            }
        }

        /// <summary>
        /// Returns true if URP is detected and available.
        /// </summary>
        public bool IsURP()
        {
            return _isURP;
        }

        /// <summary>
        /// Returns true if the current render pipeline is URP.
        /// </summary>
        public bool IsUsingURP()
        {
            return _isURP;
        }

#if UNITY_EDITOR
        private void LateUpdate()
        {
            if (_isDirty)
            {
                ApplyLightingSettings();
            }
        }
#endif
    }
}