namespace GameJam.AOT
{
    /// <summary>
    /// Single runtime switch for cheat/debug tools, driven exclusively by the ENABLE_CHEAT scripting symbol.
    /// - Editor: follows ProjectSettings scripting define symbols (ENABLE_CHEAT is enabled by default on Standalone).
    /// - Player builds: the project's BuildPipeline transaction overrides ENABLE_CHEAT according to
    ///   BuildProfile.CheatBuildMode (Disabled / DevelopmentBuilds / Enabled, plus --cheat/--no-cheat CLI overrides)
    ///   and restores the Editor's original symbols after the build finishes.
    /// Code and prefabs stay in normal assemblies (no defineConstraints stripping) so disabling ENABLE_CHEAT
    /// never produces missing-script components on prefabs; gated entries simply are not instantiated.
    /// </summary>
    public static class CheatRuntimeGate
    {
        public static bool IsEnabled
        {
            get
            {
#if ENABLE_CHEAT
                return true;
#else
                return false;
#endif
            }
        }
    }
}
