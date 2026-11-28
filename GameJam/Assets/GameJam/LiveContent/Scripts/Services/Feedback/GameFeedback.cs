using CycloneGames.DeviceFeedback.Runtime;

namespace GameJam.Service
{
    /// <summary>
    /// Single entry point for haptic feedback.
    /// CycloneGames.DeviceFeedback owns the platform implementations (mobile vibration, gamepad
    /// rumble, device light) and falls back to no-ops on unsupported platforms, so game code never
    /// needs platform #if branches.
    /// </summary>
    public static class GameFeedback
    {
        public static void Initialize() => MobileVibration.Init();

        public static void Play(HapticPreset preset) => MobileVibration.PlayPreset(preset);

        public static void Shutdown() => MobileVibration.Shutdown();
    }
}
