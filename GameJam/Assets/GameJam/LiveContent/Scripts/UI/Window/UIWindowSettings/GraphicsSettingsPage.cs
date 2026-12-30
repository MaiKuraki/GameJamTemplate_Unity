using System.Collections.Generic;
using CycloneGames.InputSystem.Runtime;
using GameJam.Services.Platform;
using Cysharp.Threading.Tasks;
using GameJam.Service;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.UI
{

    public class GraphicsSettingsPage : MonoBehaviour
    {
        private const string DEBUG_FLAG = "[GraphicsSettingsPage]";

        DeviceSettingsService deviceSettingsService => GameWindowContextResolver.Resolve(this)?.DeviceSettings;
        IGraphicsSettingService graphicsSettingService => GameWindowContextResolver.Resolve(this)?.GraphicsSettings;

        [SerializeField] private MenuNavigatorVertical menuNavigator;
        [SerializeField] private Transform TF_SelectableMenuIndicator;
        [SerializeField] private SelectionSwitcher qualitySwitcher;
        [SerializeField] private SelectionSwitcher vSyncSwitcher;
        [SerializeField] private Transform TF_SelectableQualitySwitcher;
        [SerializeField] private Transform TF_SelectableVSyncSwitcher;



        // Find this from GameJam_UI localization table
        private SelectionSwitcher.localizationData[] QualityLocalizations =
        {
            new SelectionSwitcher.localizationData("GameJam_UI", "GRAPHICS_QUALITY_PERFORMANT"),
            new SelectionSwitcher.localizationData("GameJam_UI", "GRAPHICS_QUALITY_BALANCED"),
            new SelectionSwitcher.localizationData("GameJam_UI", "GRAPHICS_QUALITY_HIGH_FIDELITY"),
        };
        private SelectionSwitcher.localizationData[] VSyncLocalizations =
        {
            new SelectionSwitcher.localizationData("GameJam_UI", "GRAPHICS_VSYNC_NONE"),
            new SelectionSwitcher.localizationData("GameJam_UI", "GRAPHICS_VSYNC_EVERY_VBLANK"),
        };

        private void Start()
        {

        }

        private IInputPlayer _cachedInputPlayer;

        private void OnEnable()
        {
            if (_cachedInputPlayer != null)
            {
                InitializeOptionsSwitcherDelayed(_cachedInputPlayer).Forget();
            }
        }

        private async UniTaskVoid InitializeOptionsSwitcherDelayed(IInputPlayer inputPlayer)
        {
            // Wait for one frame to ensure UI layout (RectTransforms) are built and valid
            // This fixes the issue where SelectionIndicator appears at (0,0) or incorrect position on first show
            await UniTask.Yield();
            if (this == null || gameObject == null) return;
            
            await InitializeOptionsSwitcher(inputPlayer);
        }

        public UniTask InitializeOptionsSwitcher(IInputPlayer inputPlayer)
        {
            if (deviceSettingsService == null || qualitySwitcher == null || vSyncSwitcher == null || menuNavigator == null) return UniTask.CompletedTask;
            _cachedInputPlayer = inputPlayer;
            qualitySwitcher.InitializeSwitcher(
                QualityLocalizations,
                deviceSettingsService.Settings.Graphics.QualityLevel,
                SetQualityDown,
                SetQualityUp,
                bAllowLooping: false);
            vSyncSwitcher.InitializeSwitcher(
                VSyncLocalizations,
                deviceSettingsService.Settings.Graphics.VSyncCount,
                SetVSyncDown,
                SetVSyncUp,
                bAllowLooping: false);

            var setupData = new List<NavigableItemSetup>
            {
                new NavigableItemSetup{ CustomTransform = TF_SelectableQualitySwitcher, OnNavigateLeft = qualitySwitcher.OnSwitchToPrevious, OnNavigateRight = qualitySwitcher.OnSwitchToNext },
                new NavigableItemSetup{ CustomTransform = TF_SelectableVSyncSwitcher, OnNavigateLeft = vSyncSwitcher.OnSwitchToPrevious, OnNavigateRight = vSyncSwitcher.OnSwitchToNext },
            };

            menuNavigator.Initialize(setupData, focusIndicator: TF_SelectableMenuIndicator, allowLooping: true, defaultFocusIndex: 0, inputPlayer: inputPlayer);

            return UniTask.CompletedTask;
        }

        void SetQualityDown()
        {
            if (deviceSettingsService == null || graphicsSettingService == null) return;
            // Use SelectionSwitcher.CurrentIndex which respects allowLooping setting
            int targetIndex = qualitySwitcher.CurrentIndex;

            // Skip if value hasn't changed
            if (deviceSettingsService.Settings.Graphics.QualityLevel == targetIndex) return;

            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var graphicsData = settings.Graphics;
                graphicsData.QualityLevel = targetIndex;
                settings.SetGraphics(graphicsData);
            });
            deviceSettingsService.SaveSettings();

            graphicsSettingService.SetQualityLevel(targetIndex);
        }

        void SetQualityUp()
        {
            if (deviceSettingsService == null || graphicsSettingService == null) return;
            // Use SelectionSwitcher.CurrentIndex which respects allowLooping setting
            int targetIndex = qualitySwitcher.CurrentIndex;

            // Skip if value hasn't changed
            if (deviceSettingsService.Settings.Graphics.QualityLevel == targetIndex) return;

            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var graphicsData = settings.Graphics;
                graphicsData.QualityLevel = targetIndex;
                settings.SetGraphics(graphicsData);
            });
            deviceSettingsService.SaveSettings();

            graphicsSettingService.SetQualityLevel(targetIndex);
        }

        void SetVSyncDown()
        {
            if (deviceSettingsService == null || graphicsSettingService == null) return;
            // Use SelectionSwitcher.CurrentIndex which respects allowLooping setting
            int targetIndex = vSyncSwitcher.CurrentIndex;

            // Skip if value hasn't changed
            if (deviceSettingsService.Settings.Graphics.VSyncCount == targetIndex) return;

            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var graphicsData = settings.Graphics;
                graphicsData.VSyncCount = targetIndex;
                settings.SetGraphics(graphicsData);
            });
            deviceSettingsService.SaveSettings();

            graphicsSettingService.SetVSyncCount(targetIndex);
        }

        void SetVSyncUp()
        {
            if (deviceSettingsService == null || graphicsSettingService == null) return;
            // Use SelectionSwitcher.CurrentIndex which respects allowLooping setting
            int targetIndex = vSyncSwitcher.CurrentIndex;

            // Skip if value hasn't changed
            if (deviceSettingsService.Settings.Graphics.VSyncCount == targetIndex) return;

            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var graphicsData = settings.Graphics;
                graphicsData.VSyncCount = targetIndex;
                settings.SetGraphics(graphicsData);
            });
            deviceSettingsService.SaveSettings();

            graphicsSettingService.SetVSyncCount(targetIndex);
        }

        public MenuNavigatorVertical GetNavigator() => menuNavigator;
    }
}