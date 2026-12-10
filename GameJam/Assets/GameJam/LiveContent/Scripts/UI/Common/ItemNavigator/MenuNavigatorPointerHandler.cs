using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using CycloneGames.InputSystem.Runtime;
using R3;

namespace GameJam.UI
{
    /// <summary>
    /// Handles pointer input for one navigable item: hover focuses, click confirms.
    /// Button/Toggle clicks are routed by the navigator; CustomTransform items confirm here
    /// because they expose no Selectable.
    /// </summary>
    public class MenuNavigatorPointerHandler : MonoBehaviour, IPointerEnterHandler, IPointerDownHandler, IPointerClickHandler
    {
        private MenuNavigatorHorizontal _horizontalNavigator;
        private MenuNavigatorVertical _verticalNavigator;
        private Toggle _toggle;
        private Button _button;
        private bool _cachedToggleValue;
        private int _index;
        private bool _isInitialized;
        private bool _interceptToggleClick;
        private bool _isProcessingToggleChange;
        private bool _isCustomTransformItem;

        // Touch confirmation gate: the first pointer press after gamepad input only focuses.
        private IInputPlayer _inputPlayer;
        private InputDeviceKind _previousDeviceKind = InputDeviceKind.Unknown;
        private bool _touchConfirmationRequired;
        private int _focusedIndexOnFirstTouch = -1;
        private System.IDisposable _deviceKindSubscription;

        public void Initialize(MenuNavigatorHorizontal navigator, int index, bool interceptToggleClick = true, IInputPlayer inputPlayer = null)
        {
            CleanupSubscriptions();
            _horizontalNavigator = navigator;
            _verticalNavigator = null;
            _index = index;
            _isInitialized = navigator != null && index >= 0;
            _interceptToggleClick = interceptToggleClick;
            _inputPlayer = inputPlayer;
            SetupComponents();
            SetupDeviceKindSubscription();
        }

        public void Initialize(MenuNavigatorVertical navigator, int index, bool interceptToggleClick = true, IInputPlayer inputPlayer = null)
        {
            CleanupSubscriptions();
            _horizontalNavigator = null;
            _verticalNavigator = navigator;
            _index = index;
            _isInitialized = navigator != null && index >= 0;
            _interceptToggleClick = interceptToggleClick;
            _inputPlayer = inputPlayer;
            SetupComponents();
            SetupDeviceKindSubscription();
        }

        private void SetupDeviceKindSubscription()
        {
            if (_inputPlayer == null) return;

            _touchConfirmationRequired = false;
            _focusedIndexOnFirstTouch = -1;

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
                _focusedIndexOnFirstTouch = -1;
            }
            else if (_previousDeviceKind == InputDeviceKind.Gamepad)
            {
                _touchConfirmationRequired = false;
                _focusedIndexOnFirstTouch = -1;
            }

            _previousDeviceKind = newKind;
        }

        private void SetupComponents()
        {
            _toggle = GetComponent<Toggle>();
            _button = GetComponent<Button>();
            
            // CustomTransform items have no Selectable component to fall back on.
            _isCustomTransformItem = _toggle == null && _button == null && GetComponent<Slider>() == null;
            
            if (_toggle != null && _interceptToggleClick)
            {
                _cachedToggleValue = _toggle.isOn;
                _toggle.onValueChanged.AddListener(OnToggleValueChanged);
            }
        }

        private void OnToggleValueChanged(bool newValue)
        {
            if (!_isInitialized || !_interceptToggleClick || _isProcessingToggleChange) return;
            
            _isProcessingToggleChange = true;
            try
            {
                _toggle.SetIsOnWithoutNotify(_cachedToggleValue);
                
                if (ShouldBlockTouchConfirmation())
                {
                    _focusedIndexOnFirstTouch = _index;
                    return;
                }
                
                if (_horizontalNavigator != null)
                {
                    _horizontalNavigator.ConfirmSelection();
                }
                else if (_verticalNavigator != null)
                {
                    _verticalNavigator.ConfirmSelection();
                }
                
                _cachedToggleValue = _toggle.isOn;
                
                ResetTouchConfirmationGate();
            }
            finally
            {
                _isProcessingToggleChange = false;
            }
        }

        private void CleanupSubscriptions()
        {
            CleanupToggleSubscription();
            _deviceKindSubscription?.Dispose();
            _deviceKindSubscription = null;
        }

        private void CleanupToggleSubscription()
        {
            if (_toggle != null)
            {
                _toggle.onValueChanged.RemoveListener(OnToggleValueChanged);
            }
        }

        private bool IsNavigatorValid()
        {
            if (!_isInitialized) return false;
            if (!gameObject.activeInHierarchy || !enabled) return false;

            if (_horizontalNavigator != null)
            {
                return _horizontalNavigator.gameObject != null && _horizontalNavigator.gameObject.activeInHierarchy;
            }

            if (_verticalNavigator != null)
            {
                return _verticalNavigator.gameObject != null && _verticalNavigator.gameObject.activeInHierarchy;
            }

            return false;
        }

        /// <summary>
        /// </summary>
        private bool ShouldBlockTouchConfirmation()
        {
            if (_inputPlayer == null) return false;
            if (!_touchConfirmationRequired) return false;
            
            if (_inputPlayer.ActiveDeviceKind.CurrentValue != InputDeviceKind.Touchscreen) return false;

            if (_focusedIndexOnFirstTouch != _index)
            {
                return true;
            }

            return false;
        }

        private void ResetTouchConfirmationGate()
        {
            _touchConfirmationRequired = false;
            _focusedIndexOnFirstTouch = -1;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!IsNavigatorValid()) return;

            if (ShouldBlockPointerFocus())
            {
                ResetTouchConfirmationGate();
                return; // Don't change focus on this event
            }

            if (_horizontalNavigator != null)
            {
                _horizontalNavigator.SetFocusByIndex(_index);
            }
            else if (_verticalNavigator != null)
            {
                _verticalNavigator.SetFocusByIndex(_index);
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!IsNavigatorValid()) return;

            if (ShouldBlockPointerFocus())
            {
                ResetTouchConfirmationGate();
                return; // Don't change focus
            }

            if (_horizontalNavigator != null)
            {
                _horizontalNavigator.SetFocusByIndex(_index);
            }
            else if (_verticalNavigator != null)
            {
                _verticalNavigator.SetFocusByIndex(_index);
            }

            if (_touchConfirmationRequired && _focusedIndexOnFirstTouch == -1)
            {
                _focusedIndexOnFirstTouch = _index;
            }
        }

        /// <summary>
        /// </summary>
        private bool ShouldBlockPointerFocus()
        {
            if (_inputPlayer == null) return false;
            if (!_touchConfirmationRequired) return false;
            
            var currentKind = _inputPlayer.ActiveDeviceKind.CurrentValue;
            return currentKind == InputDeviceKind.Touchscreen || currentKind == InputDeviceKind.KeyboardMouse;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!IsNavigatorValid()) return;
            
            // Only CustomTransform items confirm here; Button/Toggle clicks are routed by the navigator.
            if (_isCustomTransformItem)
            {
                if (ShouldBlockTouchConfirmation())
                {
                    _focusedIndexOnFirstTouch = _index;
                    return;
                }

                if (_horizontalNavigator != null)
                {
                    _horizontalNavigator.ConfirmSelection();
                }
                else if (_verticalNavigator != null)
                {
                    _verticalNavigator.ConfirmSelection();
                }

                ResetTouchConfirmationGate();
            }
        }

        private void OnDisable()
        {
            _isInitialized = false;
            ResetTouchConfirmationGate();
        }

        private void OnDestroy()
        {
            CleanupSubscriptions();
            _horizontalNavigator = null;
            _verticalNavigator = null;
            _toggle = null;
            _button = null;
            _inputPlayer = null;
            _isInitialized = false;
            _isCustomTransformItem = false;
        }
    }
}