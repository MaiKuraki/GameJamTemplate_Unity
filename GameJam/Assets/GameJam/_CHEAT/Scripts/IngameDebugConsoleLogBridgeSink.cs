#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using CycloneGames.Logging;
using CycloneGames.Logging.Pipeline;
using CycloneGames.Logging.Unity;
using Cysharp.Threading.Tasks;
using IngameDebugConsole;
using UnityEditor.PackageManager;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    /// <summary>
    /// Editor-only mirror sink that copies CycloneGames.Logging events handled by the Editor
    /// internal Console writer into IngameDebugConsole without duplicating the public Unity log stream.
    /// </summary>
    internal sealed class IngameDebugConsoleLogBridgeSink : ILogSink, IIdempotentLogSinkDisposal
    {
        private delegate bool TryGetOwnedPipelineFunc(out LogPipeline pipeline);

        private readonly struct PendingLog
        {
            internal readonly string Message;
            internal readonly string StackTrace;
            internal readonly LogType Type;

            internal PendingLog(string message, string stackTrace, LogType type)
            {
                Message = message;
                StackTrace = stackTrace;
                Type = type;
            }
        }

        private const int MaxQueuedLogs = 2048;
        private const int MaxDrainPerFrame = 256;
        private const int MaxBuilderCapacity = 65536;

        private static readonly TryGetOwnedPipelineFunc CachedPipelineResolver = CreatePipelineResolver();

        private readonly ConcurrentQueue<PendingLog> queue = new ConcurrentQueue<PendingLog>();
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly StringBuilder messageBuilder = new StringBuilder(512);
        private readonly StringBuilder stackBuilder = new StringBuilder(256);

        private DebugLogManager targetManager;
        private Action<string, string, LogType> deliver;
        private Func<bool> isEditorBridgeAvailable;
        private string projectRoot;
        private string[] packageRoots;
        private string[] packageNames;
        private StringComparison pathComparison;
        private bool usesManagerTarget;
        private int queuedCount;
        private int pumpStopped;
        private int disposed;

        internal IngameDebugConsoleLogBridgeSink(DebugLogManager manager)
        {
            targetManager = manager ?? throw new ArgumentNullException(nameof(manager));
            usesManagerTarget = true;
            deliver = manager.ReceivedLog;
            isEditorBridgeAvailable = CreateEditorBridgeAvailabilityProbe();
            InitializePaths();
            StartPump();
        }

        internal IngameDebugConsoleLogBridgeSink(
            Action<string, string, LogType> deliverCallback,
            Func<bool> editorBridgeAvailable)
        {
            targetManager = null;
            usesManagerTarget = false;
            deliver = deliverCallback ?? throw new ArgumentNullException(nameof(deliverCallback));
            isEditorBridgeAvailable = editorBridgeAvailable ?? throw new ArgumentNullException(nameof(editorBridgeAvailable));
            InitializePaths();
        }

        internal static bool TryResolveOwnedPipeline(out LogPipeline pipeline)
        {
            pipeline = null;
            if (CachedPipelineResolver == null)
            {
                return false;
            }

            try
            {
                return CachedPipelineResolver(out pipeline) && pipeline != null;
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                pipeline = null;
                return false;
            }
        }

        internal int QueuedCount => Volatile.Read(ref queuedCount);

        public void Emit(LogEvent logEvent)
        {
            if (logEvent == null || Volatile.Read(ref disposed) != 0)
            {
                return;
            }

            try
            {
                if (!TryResolveEditorSource(logEvent.FilePath, logEvent.LineNumber, out string displayAssetPath))
                {
                    return;
                }

                // Emit is dispatched serially by the owning pipeline processor, so the builder fields
                // are single-thread state; only immutable string copies cross into the queue.
                string message = FormatMessage(logEvent);
                string stackTrace = FormatStackTrace(displayAssetPath, logEvent.LineNumber);
                LogType logType = ToLogType(logEvent.Severity);

                queue.Enqueue(new PendingLog(message, stackTrace, logType));
                if (Interlocked.Increment(ref queuedCount) > MaxQueuedLogs)
                {
                    TrimOverflow();
                }
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                // Mirror failures must never trip the shared pipeline's sink failure accounting.
            }
        }

        internal bool ShouldMirrorEditorInternalWrite(
            string filePath,
            int lineNumber,
            out string displayAssetPath)
        {
            return TryResolveEditorSource(filePath, lineNumber, out displayAssetPath);
        }

        internal int DrainOnMainThread()
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                return 0;
            }

            if (usesManagerTarget && targetManager == null)
            {
                DiscardQueued();
                StopPump();
                return 0;
            }

            int processed = 0;
            while (processed < MaxDrainPerFrame && queue.TryDequeue(out PendingLog item))
            {
                Interlocked.Decrement(ref queuedCount);
                if (usesManagerTarget && targetManager == null)
                {
                    break;
                }

                try
                {
                    deliver(item.Message, item.StackTrace, item.Type);
                }
                catch (Exception exception) when (!(exception is OutOfMemoryException))
                {
                    // Drop a rejected entry without stopping delivery of subsequent logs.
                }

                processed++;
            }

            return processed;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
            {
                return;
            }

            StopPump();
            DiscardQueued();
        }

        private void StopPump()
        {
            if (Interlocked.Exchange(ref pumpStopped, 1) != 0)
            {
                return;
            }

            try
            {
                // CancellationTokenSource is not disposed here: the UniTask PlayerLoop continuation
                // releases its token registration asynchronously after cancellation.
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void StartPump()
        {
            try
            {
                PumpLoopAsync(cancellation.Token).Forget();
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                StopPump();
            }
        }

        private async UniTask PumpLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested
                    && Volatile.Read(ref pumpStopped) == 0
                    && Volatile.Read(ref disposed) == 0)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                    DrainOnMainThread();
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when component teardown or pipeline shutdown cancels the pump.
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                StopPump();
            }
        }

        private void TrimOverflow()
        {
            while (Volatile.Read(ref queuedCount) > MaxQueuedLogs)
            {
                if (!queue.TryDequeue(out _))
                {
                    break;
                }

                Interlocked.Decrement(ref queuedCount);
            }
        }

        private void DiscardQueued()
        {
            while (queue.TryDequeue(out _))
            {
                Interlocked.Decrement(ref queuedCount);
            }
        }

        private void InitializePaths()
        {
            projectRoot = NormalizePath(
                    Path.GetFullPath(Path.Combine(Application.dataPath, "..")))
                .TrimEnd('/');
            pathComparison = Application.platform == RuntimePlatform.WindowsEditor
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            packageRoots = Array.Empty<string>();
            packageNames = Array.Empty<string>();
            PackageInfo[] packages;
            try
            {
                packages = PackageInfo.GetAllRegisteredPackages();
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                packages = null;
            }

            if (packages == null || packages.Length == 0)
            {
                return;
            }

            var roots = new string[packages.Length];
            var names = new string[packages.Length];
            int count = 0;
            for (int index = 0; index < packages.Length; index++)
            {
                string resolved = packages[index]?.resolvedPath;
                if (string.IsNullOrEmpty(resolved))
                {
                    continue;
                }

                try
                {
                    roots[count] = NormalizePath(Path.GetFullPath(resolved)).TrimEnd('/');
                    names[count] = packages[index].name;
                    count++;
                }
                catch (Exception exception) when (!(exception is OutOfMemoryException))
                {
                    // An unresolvable package path simply cannot match logs from that root.
                }
            }

            if (count == 0)
            {
                return;
            }

            var compactRoots = new string[count];
            var compactNames = new string[count];
            Array.Copy(roots, compactRoots, count);
            Array.Copy(names, compactNames, count);
            packageRoots = compactRoots;
            packageNames = compactNames;
        }

        private bool TryResolveEditorSource(string filePath, int lineNumber, out string displayAssetPath)
        {
            displayAssetPath = null;
            if (string.IsNullOrEmpty(filePath)
                || lineNumber <= 0
                || isEditorBridgeAvailable == null
                || !isEditorBridgeAvailable())
            {
                return false;
            }

            string candidate = Path.IsPathRooted(filePath)
                ? Path.GetFullPath(filePath)
                : Path.GetFullPath(Path.Combine(projectRoot, filePath));
            candidate = NormalizePath(candidate);
            if (string.IsNullOrEmpty(candidate) || !Path.IsPathRooted(candidate))
            {
                return false;
            }

            // Allowed roots form a union (registered package roots OR project root); package roots
            // are checked first to prefer canonical Packages/<name>/... paths for MonoScript lookup.
            for (int index = 0; index < packageRoots.Length; index++)
            {
                string root = packageRoots[index];
                if (!IsSameOrChildPath(candidate, root) || candidate.Length <= root.Length)
                {
                    continue;
                }

                if (!File.Exists(candidate))
                {
                    return false;
                }

                string packageName = packageNames[index];
                string remainder = candidate.Substring(root.Length + 1);
                displayAssetPath = !string.IsNullOrEmpty(packageName)
                    ? "Packages/" + packageName + "/" + remainder
                    : remainder;
                return true;
            }

            if (!IsSameOrChildPath(candidate, projectRoot) || candidate.Length <= projectRoot.Length)
            {
                return false;
            }

            if (!File.Exists(candidate))
            {
                return false;
            }

            displayAssetPath = candidate.Substring(projectRoot.Length + 1);
            return true;
        }

        private string FormatMessage(LogEvent logEvent)
        {
            StringBuilder builder = messageBuilder;
            if (builder.Capacity > MaxBuilderCapacity)
            {
                builder.Capacity = 512;
            }

            builder.Length = 0;
            if (!string.IsNullOrEmpty(logEvent.Category))
            {
                builder.Append('[');
                AppendSafe(builder, logEvent.Category);
                builder.Append("] ");
            }

            logEvent.AppendMessageTo(builder);
            return builder.ToString();
        }

        private string FormatStackTrace(string displayAssetPath, int lineNumber)
        {
            // DebugLogItem's Editor right-click handler matches a trailing "(at path.cs:line)" line and
            // resolves "path" via AssetDatabase.LoadAssetAtPath<MonoScript>, so emit a project-relative
            // Assets/... or Packages/<name>/... path rather than an absolute filesystem path.
            StringBuilder builder = stackBuilder;
            if (builder.Capacity > MaxBuilderCapacity)
            {
                builder.Capacity = 256;
            }

            builder.Length = 0;
            builder.Append("(at ");
            AppendSafe(builder, displayAssetPath);
            builder.Append(':').Append(lineNumber.ToString(CultureInfo.InvariantCulture)).Append(')');
            return builder.ToString();
        }

        private bool IsSameOrChildPath(string candidate, string root)
        {
            if (string.IsNullOrEmpty(candidate) || string.IsNullOrEmpty(root))
            {
                return false;
            }

            if (!candidate.StartsWith(root, pathComparison))
            {
                return false;
            }

            return candidate.Length == root.Length || candidate[root.Length] == '/';
        }

        private static string NormalizePath(string path)
        {
            return path.Replace('\\', '/');
        }

        private static void AppendSafe(StringBuilder builder, string value)
        {
            for (int index = 0; index < value.Length; index++)
            {
                char character = value[index];
                if (char.IsControl(character) || character == '<' || character == '>' || character == '"')
                {
                    builder.Append('_');
                }
                else
                {
                    builder.Append(character == '\\' ? '/' : character);
                }
            }
        }

        private static LogType ToLogType(LogSeverity severity)
        {
            switch (severity)
            {
                case LogSeverity.Warning:
                    return LogType.Warning;
                case LogSeverity.Error:
                case LogSeverity.Fatal:
                    return LogType.Error;
                default:
                    return LogType.Log;
            }
        }

        private static TryGetOwnedPipelineFunc CreatePipelineResolver()
        {
            try
            {
                MethodInfo method = typeof(LoggingBootstrap).GetMethod(
                    "TryGetOwnedPipeline",
                    BindingFlags.Static | BindingFlags.NonPublic);
                return method == null
                    ? null
                    : (TryGetOwnedPipelineFunc)method.CreateDelegate(typeof(TryGetOwnedPipelineFunc));
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                return null;
            }
        }

        private static Func<bool> CreateEditorBridgeAvailabilityProbe()
        {
            try
            {
                Type bridgeType = Type.GetType(
                    "CycloneGames.Logging.Unity.Editor.LoggingUnityConsoleBridge, CycloneGames.Logging.Unity.Editor",
                    throwOnError: false);
                MethodInfo getter = bridgeType
                    ?.GetProperty("IsAvailable", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.GetGetMethod(nonPublic: true);
                return getter == null
                    ? EditorBridgeDisabled
                    : (Func<bool>)getter.CreateDelegate(typeof(Func<bool>));
            }
            catch (Exception exception) when (!(exception is OutOfMemoryException))
            {
                return EditorBridgeDisabled;
            }
        }

        private static bool EditorBridgeDisabled()
        {
            return false;
        }
    }
}
#endif
