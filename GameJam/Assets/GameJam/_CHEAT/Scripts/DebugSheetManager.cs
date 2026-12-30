using System;
using System.Reflection;
using Cysharp.Threading.Tasks;
using IngameDebugConsole;
using UnityDebugSheet;
using UnityDebugSheet.Runtime.Extensions.IngameDebugConsole;
using UnityDebugSheet.Runtime.Extensions.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.Cheat.Runtime
{
    public class DebugSheetManager : MonoBehaviour
    {
        private const int DebugSheetWaitFrameCount = 30;

        private DebugPage _debugPageRoot;
        private Canvas _debugCanvas;
        private CanvasGroup _debugCanvasGroup;
        private bool _isFpsVisible = true;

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

                TryAddButton("Toggle FPS", () =>
                {
                    _isFpsVisible = !_isFpsVisible;
                    SetFPSVisibility(_isFpsVisible);
                });

                var debugLogManager = FindDebugLogManager();
                if (debugLogManager != null)
                {
                    TryAddPageLinkButton<IngameDebugConsoleDebugPage>("In-Game Console Debug",
                        onLoad: x => x.page.Setup(debugLogManager));
                }
                else
                {
                    TryAddButton("In-Game Console Debug", () =>
                        Debug.LogError("[DebugSheetManager] DebugLogManager is missing - cannot open In-Game Console Debug page."));
                }

                // Commercial, optional: the page is only offered when the package is present.
                if (ProximaBridge.IsAvailable)
                {
                    TryAddPageLinkButton<ProximaDebugPage>("Proxima Remote Debug",
                        onLoad: x => x.page.Setup(ProximaBridge.GetOrCreateInspector()));
                }

                TryAddPageLinkButton<GameJamScreenDebugPage>("Screen");
                TryAddPageLinkButton<SystemInfoDebugPage>("System Info");
                TryAddButton("Cheat Ping", () => GameCheat.Publish(GameCheat.Ping));

                Debug.Log($"[DebugSheetManager] Buttons registered. Total cells: {_debugPageRoot.ItemInfos.Count}");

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
        private CycloneGames.Logging.Pipeline.ILogSink _editorLogBridgeSink;

        /// <summary>
        /// In Editor, CycloneGames.Logging writes straight into Unity's internal Console (for double-click source
        /// links) and bypasses Application.logMessageReceivedThreaded. Mirror those events into IngameDebugConsole
        /// (and the DebugSheet In-Game Console page) via a public ILogSink without touching Unity Console twice.
        /// Player builds already receive logs through Debug.LogFormat and do not register this bridge.
        /// </summary>
        private void AttachEditorLogBridge()
        {
            if (_editorLogBridgeSink != null) return;
            if (!(CycloneGames.Logging.LogRuntime.Writer is CycloneGames.Logging.Pipeline.LogPipeline pipeline)) return;

            var sink = new IngameDebugConsoleLogBridgeSink();
            var result = pipeline.RegisterSink(sink, CycloneGames.Logging.Pipeline.LogSinkRegistrationMode.UniqueExactType);
            if (result.PipelineOwnsSink)
            {
                _editorLogPipeline = pipeline;
                _editorLogBridgeSink = sink;
            }
            else
            {
                sink.Dispose();
            }
        }

        private void DetachEditorLogBridge()
        {
            if (_editorLogBridgeSink == null) return;
            if (_editorLogPipeline != null)
            {
                try { _editorLogPipeline.RemoveSink(_editorLogBridgeSink); } catch { }
                _editorLogPipeline = null;
            }
            _editorLogBridgeSink.Dispose();
            _editorLogBridgeSink = null;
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

        private void TryAddButton(string text, Action clicked)
        {
            try
            {
                _debugPageRoot.AddButton(text, clicked: clicked);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DebugSheetManager] Failed to add button '{text}': {ex}");
            }
        }

        private void TryAddPageLinkButton<TPage>(string text, Action<(string pageId, TPage page)> onLoad = null)
            where TPage : DebugPageBase
        {
            try
            {
                _debugPageRoot.AddPageLinkButton(text, onLoad: onLoad);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[DebugSheetManager] Failed to add page link button '{text}': {ex}");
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

        // 6000.7 deprecated the FindObjectsSortMode overloads in favour of unordered lookups; earlier
        // editors only expose the sorted form.
        private static UnityEngine.Object[] FindOptionalObjects(Type type)
        {
#if UNITY_6000_7_OR_NEWER
            return UnityEngine.Object.FindObjectsByType(type);
#else
            return UnityEngine.Object.FindObjectsByType(type, FindObjectsSortMode.None);
#endif
        }

        /// <summary>
        /// FPSCounter is an optional diagnostic component, resolved by reflection so a build without
        /// CycloneGames.Utility simply loses the toggle instead of logging errors.
        /// </summary>
        private void SetFPSVisibility(bool isVisible)
        {
            Type fpsType = Type.GetType("CycloneGames.Utility.Runtime.FPSCounter, CycloneGames.Utility.Runtime")
                           ?? Type.GetType("CycloneGames.Utility.Runtime.FPSCounter, Assembly-CSharp");
            if (fpsType == null) return;

            UnityEngine.Object[] counters = FindOptionalObjects(fpsType);
            if (counters.Length == 0) return;

            try
            {
                MethodInfo setter = fpsType.GetMethod(
                    "SetVisible", BindingFlags.Public | BindingFlags.Instance,
                    null, new[] { typeof(bool) }, null);
                if (setter == null)
                {
                    return;
                }

                foreach (UnityEngine.Object counter in counters) setter.Invoke(counter, new object[] { isVisible });
            }
            catch (Exception)
            {
                // Optional diagnostic component: silently disabled.
            }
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
