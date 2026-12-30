#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Text;
using System.Threading;
using CycloneGames.Logging;
using CycloneGames.Logging.Pipeline;
using Cysharp.Threading.Tasks;
using IngameDebugConsole;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Editor-only mirror sink that copies CycloneGames.Logging events into IngameDebugConsole (and thus the
    /// DebugSheet "In-Game Console Debug" page).
    ///
    /// Why this exists: in the Editor, CycloneGames.Logging.Unity routes messages through LoggingUnityConsoleBridge
    /// (UnityEditor.LogEntries.AddMessageWithDoubleClickCallback) so Editor Console rows keep file/line hyperlinks.
    /// That path bypasses UnityEngine.Debug.Log and never raises Application.logMessageReceivedThreaded, which is the
    /// only stream IngameDebugConsole listens to. Player builds use Debug.LogFormat normally, so this sink is compiled
    /// only for UNITY_EDITOR — logs are never duplicated on any platform, and Editor Console keeps its hyperlinks.
    ///
    /// Thread contract (ILogSink): Emit may run on a worker thread and never retains the borrowed LogEvent; strings
    /// are copied into a bounded concurrent queue and drained on the main thread via UniTask PlayerLoop.
    /// </summary>
    public sealed class IngameDebugConsoleLogBridgeSink : ILogSink
    {
        private const int MaxQueuedLogs = 2048;
        private const int MaxDrainPerFrame = 256;

        private readonly struct PendingLog
        {
            public readonly string Message;
            public readonly LogType Type;

            public PendingLog(string message, LogType type)
            {
                Message = message;
                Type = type;
            }
        }

        private readonly ConcurrentQueue<PendingLog> _queue = new ConcurrentQueue<PendingLog>();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private int _queuedCount;
        private int _disposed;

        // Reuse builder per emitting thread to avoid allocating StringBuilder instances on bursts.
        // The final string itself is still copied once per event (pipeline contract forbids retaining LogEvent),
        // and only for Editor debug mirroring (this sink never ships in Player builds).
        [ThreadStatic]
        private static StringBuilder t_builder;

        public IngameDebugConsoleLogBridgeSink()
        {
            PumpLoopAsync(_cts.Token).Forget();
        }

        public void Emit(LogEvent logEvent)
        {
            if (logEvent == null || Volatile.Read(ref _disposed) != 0) return;
            // Only mirror logs that CycloneGames.Logging.Unity's EditorConsoleWriter intercepts (valid file+line).
            // Logs without source location fall back to UnityConsoleOutput.Write (Debug.LogFormat), which already
            // raises Application.logMessageReceivedThreaded into IngameDebugConsole — forwarding them here too would duplicate.
            if (string.IsNullOrEmpty(logEvent.FilePath) || logEvent.LineNumber <= 0) return;

            string message;
            StringBuilder sb = t_builder;
            if (sb == null || sb.Capacity > 65536)
            {
                sb = new StringBuilder(Mathf.Max(64, logEvent.MessageLength + (logEvent.Category?.Length ?? 0) + 64));
                t_builder = sb;
            }
            else
            {
                sb.Length = 0;
            }

            if (!string.IsNullOrEmpty(logEvent.Category))
            {
                sb.Append('[').Append(logEvent.Category).Append("] ");
            }
            logEvent.AppendMessageTo(sb);
            if (!string.IsNullOrEmpty(logEvent.FilePath))
            {
                sb.Append(" (at ").Append(System.IO.Path.GetFileName(logEvent.FilePath)).Append(':').Append(logEvent.LineNumber).Append(')');
            }
            message = sb.ToString();

            LogType logType;
            switch (logEvent.Severity)
            {
                case LogSeverity.Warning:
                    logType = LogType.Warning;
                    break;
                case LogSeverity.Error:
                case LogSeverity.Fatal:
                    logType = LogType.Error;
                    break;
                default:
                    logType = LogType.Log;
                    break;
            }

            // Drop oldest first so fresh logs always surface during log bursts.
            while (Interlocked.Increment(ref _queuedCount) > MaxQueuedLogs)
            {
                PendingLog discarded;
                if (_queue.TryDequeue(out discarded)) Interlocked.Decrement(ref _queuedCount);
                else break;
            }
            _queue.Enqueue(new PendingLog(message, logType));
        }

        private async UniTaskVoid PumpLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
                {
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, token);
                    DrainOnMainThread();
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on dispose / teardown.
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogWarning($"[IngameDebugConsoleLogBridgeSink] Pump stopped: {exception.Message}");
            }
        }

        private void DrainOnMainThread()
        {
            if (_queue.IsEmpty) return;
            DebugLogManager manager = DebugLogManager.Instance;
            if (manager == null) return; // Keep bounded queue until the console manager exists.

            int processed = 0;
            PendingLog item;
            while (processed < MaxDrainPerFrame && _queue.TryDequeue(out item))
            {
                Interlocked.Decrement(ref _queuedCount);
                processed++;

                manager = DebugLogManager.Instance;
                if (manager == null) break;
                // Feed the console directly without calling Debug.Log (avoids double-writing Unity Editor Console).
                manager.ReceivedLog(item.Message, string.Empty, item.Type);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _cts.Cancel(); } catch { }
            while (_queue.TryDequeue(out _)) { }
            _queuedCount = 0;
        }
    }
}
#endif
