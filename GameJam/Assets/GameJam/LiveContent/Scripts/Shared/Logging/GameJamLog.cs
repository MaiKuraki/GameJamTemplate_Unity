using CycloneGames.Logging;

namespace GameJam.Bootstrap
{
    /// <summary>
    /// Project-wide logging facade. Following the CycloneGames.Logging producer contract, business
    /// assemblies only declare categories and hold a LogChannel; the host installs the backend (queue, sinks,
    /// Unity Console bridge) through LoggingBootstrap. Without a backend writes fall into NullLogWriter.
    /// </summary>
    internal static class GameJamLog
    {
        internal const string Category = "GameJam";

        // bound to the process-wide ambient writer (LogRuntime.Writer); active once the host installs a backend.
        internal static readonly LogChannel Channel = LogChannel.Create(Category);
    }
}
