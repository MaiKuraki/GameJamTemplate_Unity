using System;
using Cysharp.Threading.Tasks;
using IngameDebugConsole;
using UnityDebugSheet;
using UnityEngine;

namespace GameJam.Cheat.Runtime
{
    public class DebugSheetManager : MonoBehaviour
    {
        private const int DebugSheetWaitFrameCount = 30;

        private DebugPage _debugPageRoot;
        private Canvas _debugCanvas;
        private CanvasGroup _debugCanvasGroup;

        public static DebugSheetManager Instance { get; private set; }

        [SerializeField] private bool _singleton = true;

        private void Awake()
        {
            if (!_singleton)
            {
                return;
            }

            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            GameCheat.Initialize();
        }

        private void Start()
        {
#if UNITY_EDITOR
            AttachEditorLogBridge();
#endif
            InitializeAsync().Forget();
        }

        private void OnDestroy()
        {
#if UNITY_EDITOR
            DetachEditorLogBridge();
#endif
            GameCheat.Shutdown();
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private async UniTask InitializeAsync()
        {
            try
            {
                if (!await WaitForDebugSheetAsync())
                {
                    return;
                }

                if (!PrepareDebugCanvasForInitialization())
                {
                    return;
                }

                _debugPageRoot = DebugSheet.Instance.GetOrCreateInitialPage();
                if (_debugPageRoot == null)
                {
                    Debug.LogError("[DebugSheetManager] GetOrCreateInitialPage returned null - buttons will not be registered.");
                    return;
                }

                ConfigureRootPage(_debugPageRoot);

                Debug.Log($"[DebugSheetManager] Root pages registered. Total cells: {_debugPageRoot.ItemInfos.Count}");

                await FinalizeDebugCanvasInitialization();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DebugSheetManager] Initialization failed: {ex}");
            }
        }

#if UNITY_EDITOR
        private CycloneGames.Logging.Pipeline.LogPipeline _editorLogPipeline;
        private IngameDebugConsoleLogBridgeSink _editorLogBridgeSink;

        /// <summary>
        /// Mirrors Editor-internal Console entries into IngameDebugConsole. Logs that fall back to
        /// Debug.LogFormat already reach the console via Application.logMessageReceivedThreaded.
        /// Player builds do not register this bridge.
        /// </summary>
        private void AttachEditorLogBridge()
        {
            if (_editorLogBridgeSink != null)
            {
                return;
            }

            DebugLogManager manager = FindDebugLogManager();
            if (manager == null)
            {
                Debug.LogWarning("[DebugSheetManager] DebugLogManager is missing; Editor log bridge was not attached.");
                return;
            }

            if (!IngameDebugConsoleLogBridgeSink.TryResolveOwnedPipeline(
                    out CycloneGames.Logging.Pipeline.LogPipeline pipeline))
            {
                Debug.LogWarning("[DebugSheetManager] Owned log pipeline is unavailable; Editor log bridge was not attached.");
                return;
            }

            var sink = new IngameDebugConsoleLogBridgeSink(manager);
            CycloneGames.Logging.Pipeline.LogSinkRegistrationResult result = pipeline.RegisterSink(
                sink,
                CycloneGames.Logging.Pipeline.LogSinkRegistrationMode.UniqueExactType);
            if (result.PipelineOwnsSink)
            {
                _editorLogPipeline = pipeline;
                _editorLogBridgeSink = sink;
            }
            else
            {
                sink.Dispose();
                Debug.LogWarning("[DebugSheetManager] Editor log bridge registration was rejected: " + result.Status);
            }
        }

        private void DetachEditorLogBridge()
        {
            CycloneGames.Logging.Pipeline.LogPipeline pipeline = _editorLogPipeline;
            IngameDebugConsoleLogBridgeSink sink = _editorLogBridgeSink;
            _editorLogPipeline = null;
            _editorLogBridgeSink = null;
            if (sink == null)
            {
                return;
            }

            if (pipeline != null)
            {
                try
                {
                    pipeline.RemoveSink(sink);
                }
                catch (Exception exception) when (!(exception is OutOfMemoryException))
                {
                    // Fall through to idempotent disposal.
                }
            }

            sink.Dispose();
        }
#endif

        private async UniTask<bool> WaitForDebugSheetAsync()
        {
            for (int i = 0; i < DebugSheetWaitFrameCount && DebugSheet.Instance == null; i++)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, destroyCancellationToken);
            }

            if (DebugSheet.Instance != null)
            {
                return true;
            }

            Debug.LogError("[DebugSheetManager] DebugSheet.Instance is null - buttons will not be registered.");
            return false;
        }

        private bool PrepareDebugCanvasForInitialization()
        {
            var debugSheet = DebugSheet.Instance;
            if (debugSheet == null)
            {
                Debug.LogError("[DebugSheetManager] DebugSheet.Instance is null - canvas cannot be prepared.");
                return false;
            }

            Transform debugTransform = debugSheet.transform;
            _debugCanvas = debugTransform != null ? debugTransform.GetComponent<Canvas>() : null;

            if (_debugCanvas == null)
            {
                Debug.LogError("[DebugSheetManager] DebugSheet canvas is missing.");
                return false;
            }

            _debugCanvasGroup = _debugCanvas.GetComponent<CanvasGroup>();
            if (_debugCanvasGroup == null)
            {
                _debugCanvasGroup = _debugCanvas.gameObject.AddComponent<CanvasGroup>();
            }

            _debugCanvasGroup.alpha = 0f;
            _debugCanvasGroup.interactable = false;
            _debugCanvasGroup.blocksRaycasts = false;
            _debugCanvas.enabled = true;
            Canvas.ForceUpdateCanvases();
            return true;
        }

        internal void ConfigureRootPage(DebugPage debugPageRoot)
        {
            if (debugPageRoot == null)
            {
                return;
            }

            IGameJamDebugEntryContributor[] contributors =
            {
                new InGameConsoleEntryContributor(FindDebugLogManager()),
                new FpsCounterEntryContributor(),
                new ProximaEntryContributor(),
                new CheatCommandEntryContributor(),
            };

            try
            {
                debugPageRoot.AddPageLinkButton<GameJamSystemDebugPage>("System");
                debugPageRoot.AddPageLinkButton<GameJamDiagnosticsDebugPage>(
                    "Diagnostics",
                    onLoad: x => x.page.Setup(contributors));
            }
            catch (Exception exception)
            {
                Debug.LogError($"[DebugSheetManager] Failed to add root page links: {exception}");
            }
        }

        private static DebugLogManager FindDebugLogManager()
        {
            var manager = DebugLogManager.Instance;
            if (manager != null)
            {
                return manager;
            }

            return UnityEngine.Object.FindAnyObjectByType<DebugLogManager>();
        }

        private async UniTask FinalizeDebugCanvasInitialization()
        {
            await UniTask.Yield(PlayerLoopTiming.Update, destroyCancellationToken);
            Canvas.ForceUpdateCanvases();
            _debugPageRoot?.Reload();

            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, destroyCancellationToken);
            Canvas.ForceUpdateCanvases();
            _debugPageRoot?.Reload();

            if (_debugCanvas != null)
            {
                _debugCanvas.enabled = true;
            }

            if (_debugCanvasGroup != null)
            {
                _debugCanvasGroup.alpha = 1f;
                _debugCanvasGroup.interactable = true;
                _debugCanvasGroup.blocksRaycasts = true;
            }

            Debug.Log($"[DebugSheetManager] Debug sheet initialized, canvas valid: {_debugCanvas != null}, enabled: {_debugCanvas?.enabled}, total cells: {_debugPageRoot?.ItemInfos.Count}");
        }
    }
}
