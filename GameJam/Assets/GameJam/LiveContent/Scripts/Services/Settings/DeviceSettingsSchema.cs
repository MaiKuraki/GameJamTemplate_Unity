using CycloneGames.Settings;
using UnityEngine;

namespace GameJam.Service
{
    /// <summary>
    /// Defaults, clone boundary and validation policy for <see cref="DeviceSettings"/>, enforced by
    /// CycloneGames.Settings: an invalid candidate is rejected before it reaches persistence.
    ///
    /// No content version here: the record identity is the codec token (vyaml-utf8-lf), so a payload change
    /// must switch the token and older records are rejected wholesale instead of migrated.
    /// </summary>
    public sealed class DeviceSettingsSchema : ISettingsSchema<DeviceSettings>
    {
        public DeviceSettings CreateDefault()
        {
            // DeviceSettings exposes private setters, so defaults are assembled through its Set* methods.
            var settings = new DeviceSettings();
            settings.SetGraphics(new GraphicsSettingsData
            {
                ResolutionWidth = 1920,
                ResolutionHeight = 1080,
                IsFullScreen = true,
                QualityLevel = Mathf.Max(0, QualitySettings.names.Length - 1),
                TargetFrameRate = 60,
                VSyncCount = 1
            });
            settings.SetAudio(new AudioSettingsData
            {
                MasterVolume = 1f,
                MusicVolume = 1f,
                SfxVolume = 1f,
                NPCVoiceVolume = 1f
            });
            settings.SetLocalization(new LocalizationSettingsData
            {
                LanguageIndex = 0
            });

            return settings;
        }

        // DeviceSettings is a plain value type: a struct copy is already an isolated candidate.
        public DeviceSettings Clone(in DeviceSettings value) => value;

        public SettingsValidationResult Validate(in DeviceSettings value)
        {
            if (value.Graphics.ResolutionWidth < 0 || value.Graphics.ResolutionHeight < 0)
            {
                return SettingsValidationResult.Invalid("Resolution cannot be negative.");
            }

            if (value.Graphics.QualityLevel < 0)
            {
                return SettingsValidationResult.Invalid("Quality level cannot be negative.");
            }

            if (value.Graphics.VSyncCount < 0)
            {
                return SettingsValidationResult.Invalid("VSync count cannot be negative.");
            }

            if (value.Localization.LanguageIndex < 0)
            {
                return SettingsValidationResult.Invalid("Language index cannot be negative.");
            }

            if (!IsFinite(value.Audio.MasterVolume) ||
                !IsFinite(value.Audio.MusicVolume) ||
                !IsFinite(value.Audio.SfxVolume) ||
                !IsFinite(value.Audio.NPCVoiceVolume))
            {
                return SettingsValidationResult.Invalid("Audio volumes must be finite numbers.");
            }

            return SettingsValidationResult.Valid();
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
