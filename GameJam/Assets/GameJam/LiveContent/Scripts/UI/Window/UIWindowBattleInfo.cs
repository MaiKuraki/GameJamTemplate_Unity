using CycloneGames.UIFramework.Runtime;
using CycloneGames.Factory.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using GameJam.Services.Platform;
using CycloneGames.Utility.Runtime;
using UnityEngine;

namespace GameJam.UI
{
    public class UIWindowBattleInfo : UIWindow, IGameWindowPolicy
    {
        private const string DEBUG_FLAG = "[UIWindowBattleInfo]";

        public bool CloseOnSceneExit => true;
        public bool SupportsBack => false;

        [Header("Unit Widget Settings")]
        [SerializeField] private PooledBattleUnitWidget _widgetPrefab;
        [SerializeField] private Transform _widgetContainer;
        [SerializeField] private int _initialCapacity = 16;
        [SerializeField] private Vector3 _worldTermOffset = new Vector3(0, 0, 0);

        private struct BattleUnitTracker
        {
            public Transform Target;
            public PooledBattleUnitWidget Widget;
            public RectTransform WidgetRect;
            public Vector3 Offset;
        }

        private MonoFastPool<PooledBattleUnitWidget> _widgetPool;

        private BattleUnitTracker[] _activeUnits;
        private int _activeCount = 0;

        private Camera _mainCamera;
        private RectTransform _containerRect;
        private Canvas _parentCanvas;
        private Vector3 _widgetLocalScale = Vector3.one;

        protected override void Awake()
        {
            base.Awake();

            _mainCamera = MainCamera.Get()?.CameraInst;

            if (_mainCamera == null)
            {
                GameJamLog.Channel.Warning($"{DEBUG_FLAG} MainCamera not available.");
            }

            if (_widgetPrefab == null || _widgetContainer == null)
            {
                Debug.LogError($"{DEBUG_FLAG} Missing Prefab or Container reference!");
                return;
            }

            _containerRect = _widgetContainer.GetComponent<RectTransform>();
            _parentCanvas = _containerRect.GetComponentInParent<Canvas>();
            _widgetLocalScale = _widgetPrefab.transform.localScale;

            _activeUnits = new BattleUnitTracker[_initialCapacity];
            _activeCount = 0;

            _widgetPool = new MonoFastPool<PooledBattleUnitWidget>(
                _widgetPrefab,
                _initialCapacity,
                _widgetContainer
            );
        }

        public PooledBattleUnitWidget RegisterUnitInfo(Transform targetMountPoint, string unitName, Sprite icon = null, float maxHP = -1f, float currentHP = -1f, Vector3? customOffset = null)
        {
            if (targetMountPoint == null || _widgetPool == null) return null;

            if (_activeCount >= _activeUnits.Length)
            {
                ExpandActiveUnitsArray();
            }

            PooledBattleUnitWidget widget = _widgetPool.Spawn();

            widget.Setup(unitName, icon, currentHP, maxHP);

            ref BattleUnitTracker tracker = ref _activeUnits[_activeCount];
            tracker.Target = targetMountPoint;
            tracker.Widget = widget;
            tracker.WidgetRect = widget.GetComponent<RectTransform>();
            // MonoFastPool instantiates with worldPositionStays=true; restore prefab local scale so CanvasScaler applies.
            tracker.WidgetRect.localScale = _widgetLocalScale;
            tracker.Offset = customOffset ?? _worldTermOffset;

            _activeCount++;

            // The main camera may not exist yet in Awake; LateUpdate re-fetches it and refreshes the position.
            // Must stay exception-safe: RegisterUnitInfo runs inside the possession transaction, and a throw
            // rolls back the whole player login (SpawnFailed).
            if (_mainCamera != null)
            {
                UpdateTrackerPosition(ref tracker);
            }

            return widget;
        }

        private void ExpandActiveUnitsArray()
        {
            int newCapacity = _activeUnits.Length * 2;
            GameJamLog.Channel.Info($"{DEBUG_FLAG} Expanding tracker array: {_activeUnits.Length} -> {newCapacity}");

            var newArray = new BattleUnitTracker[newCapacity];

            for (int i = 0; i < _activeCount; i++)
            {
                newArray[i] = _activeUnits[i];
            }

            _activeUnits = newArray;
        }

        private void LateUpdate()
        {
            if (_mainCamera == null)
            {
                _mainCamera = MainCamera.Get()?.CameraInst;
            }

            if (_mainCamera == null || _activeCount == 0) return;

            for (int i = _activeCount - 1; i >= 0; i--)
            {
                ref var tracker = ref _activeUnits[i];

                if (tracker.Target == null)
                {
                    ReturnWidgetToPool(tracker.Widget);
                    RemoveTrackerAtSwapBack(i);
                    continue;
                }

                UpdateTrackerPosition(ref tracker);
            }
        }

        private void RemoveTrackerAtSwapBack(int index)
        {
            _activeCount--;
            if (index < _activeCount)
            {
                _activeUnits[index] = _activeUnits[_activeCount];
            }
            _activeUnits[_activeCount] = default;
        }

        private void UpdateTrackerPosition(ref BattleUnitTracker tracker)
        {
            if (_containerRect == null || tracker.WidgetRect == null || tracker.Target == null)
            {
                return;
            }

            Vector3 worldPos = tracker.Target.position + tracker.Offset;
            Vector3 screenPos = _mainCamera.WorldToScreenPoint(worldPos);

            if (screenPos.z < 0)
            {
                if (tracker.Widget.gameObject.activeSelf) tracker.Widget.gameObject.SetActive(false);
                return;
            }

            // Overlay canvases convert screen pixels with a null event camera; camera-space canvases use worldCamera.
            Camera eventCamera = _parentCanvas != null && _parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? _parentCanvas.worldCamera
                : null;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _containerRect,
                    screenPos,
                    eventCamera,
                    out Vector2 localPoint))
            {
                return;
            }

            if (!tracker.Widget.gameObject.activeSelf)
            {
                tracker.Widget.gameObject.SetActive(true);
            }

            tracker.WidgetRect.localPosition = new Vector3(localPoint.x, localPoint.y, 0f);
        }

        private void ReturnWidgetToPool(PooledBattleUnitWidget widget)
        {
            if (widget != null)
            {
                _widgetPool.Despawn(widget);
            }
        }

        public void UnregisterUnitInfo(PooledBattleUnitWidget widget)
        {
            for (int i = 0; i < _activeCount; i++)
            {
                if (_activeUnits[i].Widget == widget)
                {
                    ReturnWidgetToPool(widget);
                    RemoveTrackerAtSwapBack(i);
                    return;
                }
            }
        }

        protected override void OnDestroy()
        {
            if (_widgetPool != null)
            {
                _widgetPool.Clear();
                _widgetPool = null;
            }

            if (_activeUnits != null)
            {
                for (int i = 0; i < _activeCount; i++)
                {
                    _activeUnits[i] = default;
                }
                _activeCount = 0;
                _activeUnits = null;
            }

            base.OnDestroy();
        }
    }
}