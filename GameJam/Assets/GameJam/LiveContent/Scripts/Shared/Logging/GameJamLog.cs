using CycloneGames.Logging;

namespace GameJam.Bootstrap
{
    /// <summary>
    /// 项目统一的日志门面(Facade)。
    /// 遵循 CycloneGames.Logging 的 producer 契约:业务程序集只声明类别并持有 LogChannel,
    /// 后端(队列、Sink、Unity Console 桥)由宿主在启动时通过 LoggingBootstrap 安装。
    /// 未安装后端时写入静默落入 NullLogWriter,不抛异常、零分配。
    /// </summary>
    internal static class GameJamLog
    {
        internal const string Category = "GameJam";

        // 绑定进程级 ambient writer(LogRuntime.Writer),宿主安装后端后自动生效。
        internal static readonly LogChannel Channel = LogChannel.Create(Category);
    }
}
