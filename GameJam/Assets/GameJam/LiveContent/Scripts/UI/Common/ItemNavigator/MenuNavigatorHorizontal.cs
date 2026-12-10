using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections.Generic;
using R3;
using CycloneGames.InputSystem.Runtime;

namespace GameJam.UI
{
    public struct HorizontalNavItemSetup
    {
        public Button Button;
        public Toggle Toggle;
        /// <summary>
        /// Optional transform for non-Selectable items (e.g. SelectionSwitcher); takes
        /// precedence over Button/Toggle for focus handling.
        /// </summary>
        public Transform CustomTransform;
        public Action OnConfirm;
        public Action OnNavigateUp;
        public Action OnNavigateDown;
        public Action<Transform> OnFocused;
        public Action<Transform> OnUnfocused;
    }

    public class MenuNavigatorHorizontal : MonoBehaviour
    {
        private class InternalNavItem
        {
            public Button Button;
            public Toggle Toggle;
            public Transform CustomTransform;
            public Action OnConfirm;
            public Action OnNavigateUp;
            public Action OnNavigateDown;
            public Action<Transform> OnFocused;
            public Action<Transform> OnUnfocused;
            public Selectable CachedSelectable;
            public Transform CachedTransform;
            public bool CachedIsActive;
            public bool CachedIsInteractable;
            public bool IsCustomTransformItem;

            public void UpdateCache()
            {
                // Priority: CustomTransform > Button > Toggle
                if (CustomTransform != null && CustomTransform.gameObject != null)
                {
                    IsCustomTransformItem = true;
                    CachedSelectable = null;
                    CachedTransform = CustomTransform;
                    CachedIsActive = CustomTransform.gameObject.activeInHierarchy;
                    CachedIsInteractable = true; // CustomTransform is always "interactable"
                }
                else
                {
                    IsCustomTransformItem = false;
                    CachedSelectable = Button != null ? (Selectable)Button : Toggle;
                    if (IsSelectableValid())
                    {
                        CachedTransform = CachedSelectable.transform;
                        CachedIsActive = CachedSelectable.gameObject.activeInHierarchy;
                        CachedIsInteractable = CachedSelectable.interactable;
                    }
                    else
                    {
                        CachedSelectable = null;
                        CachedTransform = null;
                        CachedIsActive = false;
                        CachedIsInteractable = false;
                    }
                }
            }

            public bool IsSelectableValid()
            {
                return CachedSelectable != null && CachedSelectable.gameObject != null;
            }

            public bool IsTransformValid()
            {
                return CachedTransform != null && CachedTransform.gameObject != null;
            }

            public bool IsSelectable()
            {
                if (IsCustomTransformItem)
                {
                    return IsTransformValid() && CachedIsActive;
                }
                return IsSelectableValid() && CachedIsActive && CachedIsInteractable;
            }
        }

        private readonly List<InternalNavItem> _navigableItems = new List<InternalNavItem>();
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
        private Transform _focusIndicator;
        private bool _allowLooping;
        private bool _focusIndicatorOnTop;
        private int _currentFocusIndex = -1;
        private bool _isInitialized;

        private const float NAVIGATION_THRESHOLD = 0.5f;

        // Touch confirmation gate support
        private IInputPlayer _inputPlayer;
        private InputDeviceKind _previousDeviceKind = InputDeviceKind.Unknown;
        private bool _touchConfirmationRequired;
        private System.IDisposable _deviceKindSubscription;

        /// <summary>
        /// Builds the navigable list and binds click/pointer handlers.
        /// <paramref name="autoSubscribeButtonClick"/> hands every click to OnConfirm; when false
        /// only gamepad/keyboard submit is routed and the caller owns mouse clicks.
        /// </summary>
        public void Initialize(List<HorizontalNavItemSetup> setupData, Transform focusIndicator, bool allowLooping, int defaultFocusIndex = 0, bool autoSubscribeButtonClick = false, bool focusIndicatorOnTop = true, IInputPlayer inputPlayer = null)
        {

            _focusIndicator = focusIndicator;
            _allowLooping = allowLooping;
            _focusIndicatorOnTop = focusIndicatorOnTop;
            _inputPlayer = inputPlayer;

            Cleanup();

            int count = setupData.Count;
            _navigableItems.Capacity = count > _navigableItems.Capacity ? count : _navigableItems.Capacity;

            for (int i = 0; i < count; i++)
            {
                var itemSetup = setupData[i];
                var item = new InternalNavItem
                {
                    Button = itemSetup.Button,
                    Toggle = itemSetup.Toggle,
                    CustomTransform = itemSetup.CustomTransform,
                    OnConfirm = itemSetup.OnConfirm,
                    OnNavigateUp = itemSetup.OnNavigateUp,
                    OnNavigateDown = itemSetup.OnNavigateDown,
                    OnFocused = itemSetup.OnFocused,
                    OnUnfocused = itemSetup.OnUnfocused
                };
                item.UpdateCache();
                _navigableItems.Add(item);

                int index = i;

                // Non-Selectable items (e.g. SelectionSwitcher) get a pointer handler instead of a click binding.
                if (item.IsCustomTransformItem && item.CachedTransform != null && item.CachedTransform.gameObject != null)
                {
                    var customPointerHandler = item.CachedTransform.gameObject.GetComponent<MenuNavigatorPointerHandler>();
                    if (customPointerHandler == null)
                    {
                        customPointerHandler = item.CachedTransform.gameObject.AddComponent<MenuNavigatorPointerHandler>();
                    }
                    customPointerHandler.Initialize(this, index, true, _inputPlayer);
                }
                else if (item.CachedSelectable != null && item.CachedSelectable.gameObject != null)
                {
                    if (itemSetup.Button != null && itemSetup.Button.gameObject != null)
                    {
                        if (autoSubscribeButtonClick)
                        {
                            // autoSubscribeButtonClick: the navigator owns every click path.
                            var clickSubscription = item.Button.OnClickAsObservable().Subscribe(_ => OnButtonClicked(index));
                            _subscriptions.Add(clickSubscription);
                            clickSubscription.AddTo(item.CachedSelectable.gameObject);
                        }
                        else
                        {
                            // Otherwise only submit on the focused item is routed; the caller owns mouse clicks.
                            var clickSubscription = item.Button.OnClickAsObservable().Subscribe(_ =>
                            {
                                if (_isInitialized && _currentFocusIndex == index && IsItemSelectable(index))
                                {
                                    ConfirmSelection();
                                }
                            });
                            _subscriptions.Add(clickSubscription);
                            clickSubscription.AddTo(item.CachedSelectable.gameObject);
                        }

                        // Button pointer handler for mouse-hover focus.
                        var buttonPointerHandler = itemSetup.Button.gameObject.GetComponent<MenuNavigatorPointerHandler>();
                        if (buttonPointerHandler == null)
                        {
                            buttonPointerHandler = itemSetup.Button.gameObject.AddComponent<MenuNavigatorPointerHandler>();
                        }
                        buttonPointerHandler.Initialize(this, index, true, _inputPlayer);
                    }
                    
                    // No onValueChanged subscription: the pointer handler swallows clicks so isOn never auto-toggles.
                    if (itemSetup.Toggle != null && itemSetup.Toggle.gameObject != null)
                    {
                        var togglePointerHandler = item.Toggle.gameObject.GetComponent<MenuNavigatorPointerHandler>();
                        if (togglePointerHandler == null)
                        {
                            togglePointerHandler = item.Toggle.gameObject.AddComponent<MenuNavigatorPointerHandler>();
                        }
                        togglePointerHandler.Initialize(this, index, true, _inputPlayer);
                    }
                }
            }

            _isInitialized = true;

            try
            {
                // Two-phase init: clear stale focus visuals first, then focus the target item.
                // This ensures correct initial visual state when UI elements default to focused appearance
                int targetFocusIndex = -1;
                int itemCount = _navigableItems.Count;
                
                if (IsItemSelectable(defaultFocusIndex))
                {
                    targetFocusIndex = defaultFocusIndex;
                }
                else
                {
                    for (int i = 0; i < itemCount; i++)
                    {
                        if (IsItemSelectable(i))
                        {
                            targetFocusIndex = i;
                            break;
                        }
                    }
                }

                if (targetFocusIndex >= 0)
                {
                    for (int i = 0; i < itemCount; i++)
                    {
                        if (i != targetFocusIndex && IsItemSelectable(i))
                        {
                            var item = _navigableItems[i];
                            if (item.CachedTransform != null && item.OnUnfocused != null)
                            {
                                try
                                {
                                    item.OnUnfocused.Invoke(item.CachedTransform);
                                }
                                catch
                                {
                                }
                            }
                        }
                    }
                }

                if (targetFocusIndex >= 0)
                {
                    SetFocusWithoutUnfocus(targetFocusIndex);
                }
                else
                {
                    _currentFocusIndex = -1;
                    if (_focusIndicator != null && _focusIndicator.gameObject != null)
                    {
                        _focusIndicator.gameObject.SetActive(false);
                    }
                }
            }
            catch
            {
                _isInitialized = false;
                UpdateFocusIndicator();
            }
            
            // Must run after Cleanup(); the gate only arms when the session starts on a gamepad.
            // Must be called after Cleanup() and after _isInitialized is set
            SetupDeviceKindSubscription();
        }

        public void RefreshFocus()
        {
            if (!_isInitialized) return;
            UpdateCaches();
            FocusFirstAvailable();
        }

        public void SetFocusByIndex(int index)
        {
            if (!_isInitialized || this == null || gameObject == null) return;
            if (!gameObject.activeInHierarchy || !enabled) return;
            SetFocus(index);
        }

        public void Navigate(Vector2 direction)
        {
            if (!_isInitialized || this == null || gameObject == null) return;
            if (!gameObject.activeInHierarchy || !enabled) return;

            float absX = direction.x >= 0 ? direction.x : -direction.x;
            float absY = direction.y >= 0 ? direction.y : -direction.y;

            if (absX > NAVIGATION_THRESHOLD)
            {
                try
                {
                    MoveSelection(direction.x > 0 ? 1 : -1);
                }
                catch
                {
                }
            }
            else if (absY > NAVIGATION_THRESHOLD)
            {
                try
                {
                    TriggerVerticalNavigation(direction.y > 0);
                }
                catch
                {
                }
            }
        }

        private void TriggerVerticalNavigation(bool isUp)
        {
            if (!_isInitialized) return;
            if (!IsItemSelectable(_currentFocusIndex)) return;

            var item = _navigableItems[_currentFocusIndex];
            var action = isUp ? item.OnNavigateUp : item.OnNavigateDown;
            if (action != null)
            {
                try
                {
                    action.Invoke();
                }
                catch
                {
                }
            }
        }

        public void ConfirmSelection()
        {
            if (!_isInitialized || _currentFocusIndex < 0) return;
            if (!IsValidIndex(_currentFocusIndex)) return;

            var item = _navigableItems[_currentFocusIndex];
            if (item.OnConfirm != null)
            {
                try
                {
                    item.OnConfirm.Invoke();
                }
                catch
                {
                }
            }
        }

        private void MoveSelection(int direction)
        {
            int count = _navigableItems.Count;
            if (count < 2) return;

            int startIndex = _currentFocusIndex < 0 ? 0 : _currentFocusIndex;
            int newIndex = startIndex;
            int searchCount = _allowLooping ? count : count - 1;

            for (int i = 0; i < searchCount; i++)
            {
                newIndex += direction;

                if (_allowLooping)
                {
                    if (newIndex < 0)
                    {
                        newIndex = count - 1;
                    }
                    else if (newIndex >= count)
                    {
                        newIndex = 0;
                    }
                }
                else
                {
                    if (newIndex < 0)
                    {
                        newIndex = 0;
                    }
                    else if (newIndex >= count)
                    {
                        newIndex = count - 1;
                    }

                    if ((newIndex == 0 && direction < 0) || (newIndex == count - 1 && direction > 0))
                    {
                        if (!IsItemSelectable(newIndex))
                        {
                            return;
                        }
                    }
                }

                if (newIndex != _currentFocusIndex && IsItemSelectable(newIndex))
                {
                    SetFocus(newIndex);
                    return;
                }
            }
        }

        private void OnButtonClicked(int index)
        {
            if (!_isInitialized) return;
            if (!IsValidIndex(index)) return;
            try
            {
                // First pointer press after gamepad input is swallowed: no focus change, no confirm.
                if (ShouldBlockTouchConfirmation())
                {
                    ResetTouchConfirmationGate();
                    return; // First touch does nothing - no focus change, no confirm
                }
                
                SetFocus(index);
                ConfirmSelection();
            }
            catch
            {
            }
        }

        private void SetupDeviceKindSubscription()
        {
            _deviceKindSubscription?.Dispose();
            if (_inputPlayer == null) return;

            // Reset first: the gate must only arm when this session actually starts on a gamepad.
            // This ensures the gate is only active when actually starting in Gamepad mode,
            // not when re-initializing from a previous Gamepad session
            _touchConfirmationRequired = false;

            _previousDeviceKind = _inputPlayer.ActiveDeviceKind.CurrentValue;
            
            if (_previousDeviceKind == InputDeviceKind.Gamepad)
            {
                _touchConfirmationRequired = true;
            }
            
            _deviceKindSubscription = _inputPlayer.ActiveDeviceKind.Subscribe(OnDeviceKindChanged);
        }

        private void OnDeviceKindChanged(InputDeviceKind newKind)
        {
            if (newKind == InputDeviceKind.Gamepad)
            {
                _touchConfirmationRequired = true;
            }
            else if (_previousDeviceKind == InputDeviceKind.Gamepad)
            {
                _touchConfirmationRequired = false;
            }
            
            _previousDeviceKind = newKind;
        }

        private bool ShouldBlockTouchConfirmation()
        {
            if (_inputPlayer == null) return false;
            if (!_touchConfirmationRequired) return false;
            
            var currentKind = _inputPlayer.ActiveDeviceKind.CurrentValue;
            return currentKind == InputDeviceKind.Touchscreen || currentKind == InputDeviceKind.KeyboardMouse;
        }

        private void ResetTouchConfirmationGate()
        {
            _touchConfirmationRequired = false;
        }

        private void SetFocus(int index)
        {
            if (!_isInitialized) return;
            if (!IsValidIndex(index)) return;
            if (_currentFocusIndex == index) return;
            if (!IsItemSelectable(index)) return;

            int previousIndex = _currentFocusIndex;
            if (previousIndex >= 0 && IsValidIndex(previousIndex))
            {
                var previousItem = _navigableItems[previousIndex];
                if (previousItem.CachedTransform != null && previousItem.OnUnfocused != null)
                {
                    try
                    {
                        previousItem.OnUnfocused.Invoke(previousItem.CachedTransform);
                    }
                    catch
                    {
                    }
                }
            }

            SetFocusWithoutUnfocus(index);
        }

        // Focus without firing OnUnfocused; used by the two-phase init path.
        private void SetFocusWithoutUnfocus(int index)
        {
            _currentFocusIndex = index;
            var item = _navigableItems[index];
            if (item.CachedTransform != null && item.OnFocused != null)
            {
                try
                {
                    item.OnFocused.Invoke(item.CachedTransform);
                }
                catch
                {
                }
            }
            UpdateFocusIndicator();
        }

        private void UpdateFocusIndicator()
        {
            if (!_isInitialized) return;
            if (_focusIndicator == null || _focusIndicator.gameObject == null) return;

            try
            {
                // Cached active state goes stale after rebuilds; refresh before testing selectability.
                if (IsValidIndex(_currentFocusIndex))
                {
                    _navigableItems[_currentFocusIndex].UpdateCache();
                }

                if (!IsValidIndex(_currentFocusIndex) || !IsItemSelectable(_currentFocusIndex))
                {
                    if (_focusIndicator.gameObject != null)
                    {
                        _focusIndicator.gameObject.SetActive(false);
                    }
                    return;
                }

                var item = _navigableItems[_currentFocusIndex];
                if (item.CachedTransform != null && item.CachedTransform.gameObject != null && item.CachedIsActive)
                {
                    _focusIndicator.SetParent(item.CachedTransform, false);
                    _focusIndicator.localPosition = Vector3.zero;
                    _focusIndicator.gameObject.SetActive(true);
                    if (_focusIndicatorOnTop)
                    {
                        _focusIndicator.SetAsLastSibling();
                    }
                    else
                    {
                        _focusIndicator.SetAsFirstSibling();
                    }
                }
                else
                {
                    if (_focusIndicator.gameObject != null)
                    {
                        _focusIndicator.gameObject.SetActive(false);
                    }
                }
            }
            catch
            {
            }
        }

        public void FocusFirstAvailable()
        {
            if (!_isInitialized) return;

            int count = _navigableItems.Count;
            for (int i = 0; i < count; i++)
            {
                if (IsItemSelectable(i))
                {
                    SetFocus(i);
                    return;
                }
            }

            _currentFocusIndex = -1;
            if (_focusIndicator != null && _focusIndicator.gameObject != null)
            {
                _focusIndicator.gameObject.SetActive(false);
            }
        }

        private void UpdateCaches()
        {
            if (!_isInitialized) return;

            int count = _navigableItems.Count;
            for (int i = 0; i < count; i++)
            {
                _navigableItems[i].UpdateCache();
            }
        }

        private bool IsItemSelectable(int index)
        {
            if (!IsValidIndex(index)) return false;
            return _navigableItems[index].IsSelectable();
        }

        private bool IsValidIndex(int index)
        {
            return index >= 0 && index < _navigableItems.Count;
        }

        private void Cleanup()
        {
            if (!_isInitialized) return;

            _deviceKindSubscription?.Dispose();
            _deviceKindSubscription = null;

            int subscriptionCount = _subscriptions.Count;
            for (int i = 0; i < subscriptionCount; i++)
            {
                _subscriptions[i]?.Dispose();
            }
            _subscriptions.Clear();

            int itemCount = _navigableItems.Count;
            for (int i = 0; i < itemCount; i++)
            {
                try
                {
                    var item = _navigableItems[i];
                    if (item.CachedSelectable != null)
                    {
                        var selectableObj = item.CachedSelectable.gameObject;
                        if (selectableObj != null)
                        {
                            var handler = selectableObj.GetComponent<MenuNavigatorPointerHandler>();
                            if (handler != null)
                            {
                                handler.Initialize((MenuNavigatorHorizontal)null, -1);
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            _navigableItems.Clear();
            _isInitialized = false;
            _currentFocusIndex = -1;
        }

        private void OnDestroy()
        {
            Cleanup();
        }

        private void OnDisable()
        {
            if (_isInitialized)
            {
                Cleanup();
            }
        }


    }
}