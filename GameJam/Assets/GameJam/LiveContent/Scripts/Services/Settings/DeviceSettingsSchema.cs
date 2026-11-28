using CycloneGames.Settings;
using UnityEngine;

namespace GameJam.Service
{
    /// <summary>
    /// <see cref="DeviceSettings"/> 的默认值、克隆边界与校验策略。
    /// 由 CycloneGames.Settings 承担：非法候选在进入持久化层之前就会被状态机拒绝。
    ///
    /// 这里不再声明内容版本号：持久化记录的身份由编解码器 token（vyaml-utf8-lf）表达，
    /// 负载结构一旦变化就应换 token，旧记录会被整条拒绝而不是按版本号迁移。
    /// </summary>
    public sealed class DeviceSettingsSchema : ISettingsSchema<DeviceSettings>
    {
        public DeviceSettings CreateDefault()
        {
            // DeviceSettings 的属性是私有 setter，默认值通过它的 Set* 接口组装。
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

        // DeviceSettings 是纯值类型，结构体拷贝本身就是一份隔离的候选值。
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
