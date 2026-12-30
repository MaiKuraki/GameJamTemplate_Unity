using System.Collections.Generic;
using CycloneGames.InputSystem.Runtime;
using GameJam.Services.Platform;
using GameJam.Service;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.UI
{
    public class AudioSettingsPage : MonoBehaviour
    {
        private const string DEBUG_FLAG = "[AudioSettingsPage]";

        DeviceSettingsService deviceSettingsService => GameWindowContextResolver.Resolve(this)?.DeviceSettings;

        [SerializeField] private MenuNavigatorVertical menuNavigator;
        [SerializeField] private Transform TF_FocusIndicator;
        [SerializeField] private Slider SLD_MasterVolume;
        [SerializeField] private Slider SLD_MusicVolume;
        [SerializeField] private Slider SLD_SFXVolume;
        [SerializeField] private Slider SLD_NPCVoiceVolume;
        private const float SLIDER_TOTAL_VALUE = 5f;

        private void Awake()
        {
            InitializeSliderValues();
        }

        private void Start()
        {

        }

        private IInputPlayer _cachedInputPlayer;

        private void OnEnable()
        {
            if (_cachedInputPlayer != null)
            {
                Initialize(_cachedInputPlayer);
            }
        }

        void InitializeSliderValues()
        {
            if (deviceSettingsService == null || SLD_MasterVolume == null) return;
            SLD_MasterVolume.maxValue = SLIDER_TOTAL_VALUE;
            SLD_MusicVolume.maxValue = SLIDER_TOTAL_VALUE;
            SLD_SFXVolume.maxValue = SLIDER_TOTAL_VALUE;
            SLD_NPCVoiceVolume.maxValue = SLIDER_TOTAL_VALUE;

            if (deviceSettingsService == null) return;
            SLD_MasterVolume.value = SLIDER_TOTAL_VALUE * Mathf.Clamp01(deviceSettingsService.Settings.Audio.MasterVolume);
            SLD_MusicVolume.value = SLIDER_TOTAL_VALUE * Mathf.Clamp01(deviceSettingsService.Settings.Audio.MusicVolume);
            SLD_SFXVolume.value = SLIDER_TOTAL_VALUE * Mathf.Clamp01(deviceSettingsService.Settings.Audio.SfxVolume);
            SLD_NPCVoiceVolume.value = SLIDER_TOTAL_VALUE * Mathf.Clamp01(deviceSettingsService.Settings.Audio.NPCVoiceVolume);

            // Subscribe to slider value changes
            SLD_MasterVolume.onValueChanged.AddListener(OnMasterVolumeChanged);
            SLD_MusicVolume.onValueChanged.AddListener(OnMusicVolumeChanged);
            SLD_SFXVolume.onValueChanged.AddListener(OnSFXVolumeChanged);
            SLD_NPCVoiceVolume.onValueChanged.AddListener(OnNPCVoiceVolumeChanged);
        }

        private void OnDestroy()
        {
            // Unsubscribe to avoid memory leaks
            if (SLD_MasterVolume != null) SLD_MasterVolume.onValueChanged.RemoveListener(OnMasterVolumeChanged);
            if (SLD_MusicVolume != null) SLD_MusicVolume.onValueChanged.RemoveListener(OnMusicVolumeChanged);
            if (SLD_SFXVolume != null) SLD_SFXVolume.onValueChanged.RemoveListener(OnSFXVolumeChanged);
            if (SLD_NPCVoiceVolume != null) SLD_NPCVoiceVolume.onValueChanged.RemoveListener(OnNPCVoiceVolumeChanged);
        }

        #region Audio Settings Callbacks
        private void OnMasterVolumeChanged(float value)
        {
            if (deviceSettingsService == null) return;
            float normalizedValue = value / SLIDER_TOTAL_VALUE;
            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var audioData = settings.Audio;
                audioData.MasterVolume = normalizedValue;
                settings.SetAudio(audioData);
            });
            deviceSettingsService.SaveSettings();
        }

        private void OnMusicVolumeChanged(float value)
        {
            if (deviceSettingsService == null) return;
            float normalizedValue = value / SLIDER_TOTAL_VALUE;
            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var audioData = settings.Audio;
                audioData.MusicVolume = normalizedValue;
                settings.SetAudio(audioData);
            });
            deviceSettingsService.SaveSettings();
        }

        private void OnSFXVolumeChanged(float value)
        {
            if (deviceSettingsService == null) return;
            float normalizedValue = value / SLIDER_TOTAL_VALUE;
            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var audioData = settings.Audio;
                audioData.SfxVolume = normalizedValue;
                settings.SetAudio(audioData);
            });
            deviceSettingsService.SaveSettings();
        }

        private void OnNPCVoiceVolumeChanged(float value)
        {
            if (deviceSettingsService == null) return;
            float normalizedValue = value / SLIDER_TOTAL_VALUE;
            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var audioData = settings.Audio;
                audioData.NPCVoiceVolume = normalizedValue;
                settings.SetAudio(audioData);
            });
            deviceSettingsService.SaveSettings();
        }
        #endregion

        public void Initialize(IInputPlayer inputPlayer)
        {
            _cachedInputPlayer = inputPlayer;
            var setupData = new List<NavigableItemSetup>
            {
                new NavigableItemSetup{Slider = SLD_MasterVolume },
                new NavigableItemSetup{Slider = SLD_MusicVolume },
                new NavigableItemSetup{Slider = SLD_SFXVolume },
                new NavigableItemSetup{Slider = SLD_NPCVoiceVolume },
            };

            menuNavigator.Initialize(setupData,
                focusIndicator: TF_FocusIndicator,
                allowLooping: false,
                defaultFocusIndex: 0,
                autoSubscribeButtonClick: false,
                focusIndicatorOnTop: false,
                inputPlayer: inputPlayer);
        }

        /// <summary>
        /// Returns the MenuNavigator for this page, allowing parent UIWindowSettings to route input.
        /// </summary>
        public MenuNavigatorVertical GetNavigator() => menuNavigator;
    }
}