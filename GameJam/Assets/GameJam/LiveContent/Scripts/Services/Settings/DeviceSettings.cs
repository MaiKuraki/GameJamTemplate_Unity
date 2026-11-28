using UnityEngine;
using VYaml.Annotations;

namespace GameJam.Service
{
    // Graphics
    [YamlObject]
    public partial struct GraphicsSettingsData
    {
        public int ResolutionWidth;
        public int ResolutionHeight;
        public bool IsFullScreen;
        public int QualityLevel;
        public int TargetFrameRate;
        public int VSyncCount;
    }

    // Audio
    [YamlObject]
    public partial struct AudioSettingsData
    {
        public float MasterVolume;
        public float MusicVolume;
        public float SfxVolume;
        public float NPCVoiceVolume;
    }

    // Localization
    [YamlObject]
    public partial struct LocalizationSettingsData
    {
        public int LanguageIndex;
    }

    /// <summary>
    /// Stores device-specific settings like graphics, audio, and localization.
    /// </summary>
    [YamlObject]
    public partial struct DeviceSettings
    {
        public GraphicsSettingsData Graphics { get; private set; }
        public AudioSettingsData Audio { get; private set; }
        public LocalizationSettingsData Localization { get; private set; }

        public void SetGraphics(GraphicsSettingsData value) => Graphics = value;
        public void SetAudio(AudioSettingsData value) => Audio = value;
        public void SetLocalization(LocalizationSettingsData value) => Localization = value;
    }
}