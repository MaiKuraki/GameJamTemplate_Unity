using System;
using System.Collections.Generic;
using CycloneGames.Utility.Runtime;
using GameJam.HotUpdate;
using UnityEngine;
using R3;
using CycloneGames.InputSystem.Runtime;
using Yarn.Unity;

namespace GameJam.UI
{
    public sealed class YarnSpinnerInputAdapter : MonoBehaviour
    {
        private const string DEBUG_FLAG = "[YarnSpinnerInputAdapter]";
        [SerializeField] private DialogueRunner dialogueRunner;
        [SerializeField] private int playerIndex;
        [SerializeField] private int navigationThrottleMs = 150;
        [SerializeField] private bool wrapNavigation;

        private InputManager inputManager;
        private IInputPlayer inputPlayer;
        private InputContext inputContext;
        private IInputContextLease inputContextLease;

        private const int MAX_OPTIONS = 16;
        private readonly OptionItem[] optionItemsBuffer = new OptionItem[MAX_OPTIONS];

        private readonly List<OptionItem> _scratchComponentList = new List<OptionItem>(MAX_OPTIONS);
        private static readonly SiblingIndexComparer _comparer = new SiblingIndexComparer();

        private int activeOptionCount;
        private int currentSelectedIndex = -1;

        #region Public Properties

        public int NavigationThrottleMs => navigationThrottleMs;

        public bool WrapNavigation => wrapNavigation;

        #endregion

        private void Awake()
        {
            if (dialogueRunner == null)
            {
                Debug.LogError($"{DEBUG_FLAG} DialogueRunner not found!");
                enabled = false;
                return;
            }

            inputManager = GameJam.Runtime.GameRuntimeBridge.TryGet(out var runtimeContext) ? runtimeContext.Input : null;
            if (inputManager == null)
            {
                Debug.LogError($"{DEBUG_FLAG} InputManager not found!");
                enabled = false;
                return;
            }

            inputPlayer = inputManager.GetInputPlayer(playerIndex);
            if (inputPlayer == null)
            {
                Debug.LogError($"{DEBUG_FLAG} InputPlayer {playerIndex} not found!");
                enabled = false;
                return;
            }

            InitializeInput();
        }

        private void InitializeInput()
        {
            int navigationActionId = Input.Generated.InputActions.Actions.UI_FocusMove;
            int confirmActionId = Input.Generated.InputActions.Actions.UI_Confirm;
            string actionMapName = Input.Generated.InputActions.ActionMaps.UIActions;
            string contextName = Input.Generated.InputActions.Contexts.UI;

            var navigationCommand = new ThrottledMoveCommand(NavigateOptions, navigationThrottleMs);
            var confirmCommand = new ActionCommand(ConfirmSelection);

            inputContext = new InputContext(actionMapName, contextName)
                .AddBinding(inputPlayer.GetVector2Observable(navigationActionId), navigationCommand)
                .AddBinding(inputPlayer.GetButtonObservable(confirmActionId), confirmCommand)
                .AddTo(this);

            inputContextLease = inputPlayer.AcquireContextLease(inputContext, this);
        }

        private void OnDestroy()
        {
            inputContextLease?.Dispose();
            inputContextLease = null;

            if (inputContext != null)
            {
                inputContext.Dispose();
                inputContext = null;
            }
        }

        private void Update()
        {
            if (inputPlayer == null) return;

            UpdateActiveOptions();

            if (inputPlayer.ActiveDeviceKind.CurrentValue == InputDeviceKind.KeyboardMouse)
            {
                HandleMouseSelection();
            }

            // Keyboard/mouse and gamepad share one selection index; correcting the highlight each frame keeps the two
            // from overwriting each other.
            EnsureGamepadSelectionIntegrity();
        }

        private void HandleMouseSelection()
        {
            if (UnityEngine.EventSystems.EventSystem.current == null || activeOptionCount == 0) return;
            
            Vector2 mousePos = InputManager.GetMousePosition();

            var eventSystem = UnityEngine.EventSystems.EventSystem.current;
            var pointerData = new UnityEngine.EventSystems.PointerEventData(eventSystem)
            {
                position = mousePos
            };

            var results = new List<UnityEngine.EventSystems.RaycastResult>();
            eventSystem.RaycastAll(pointerData, results);

            foreach (var result in results)
            {
                var optionItem = result.gameObject.GetComponentInParent<OptionItem>();
                if (optionItem != null)
                {
                    for (int i = 0; i < activeOptionCount; i++)
                    {
                        if (optionItemsBuffer[i] == optionItem)
                        {
                            if (currentSelectedIndex != i)
                            {
                                SelectOption(i);
                            }
                            return; // Only select the top-most option item
                        }
                    }
                }
            }
        }

        private void EnsureGamepadSelectionIntegrity()
        {
            if (activeOptionCount == 0 || currentSelectedIndex < 0 || currentSelectedIndex >= activeOptionCount)
                return;

            bool needsCorrection = false;
            for (int i = 0; i < activeOptionCount; i++)
            {
                OptionItem item = optionItemsBuffer[i];
                if (i == currentSelectedIndex)
                {
                    if (!IsOptionSelected(item))
                    {
                        needsCorrection = true;
                        break;
                    }
                }
                else
                {
                    if (IsOptionSelected(item))
                    {
                        needsCorrection = true;
                        break;
                    }
                }
            }

            if (needsCorrection)
            {
                CorrectSelectionState();
            }
        }

        private static bool IsOptionSelected(OptionItem item)
        {
            return item.IsHighlighted;
        }

        private void CorrectSelectionState()
        {
            for (int i = 0; i < activeOptionCount; i++)
            {
                optionItemsBuffer[i].OnDeselect(null);
            }

            if (currentSelectedIndex >= 0 && currentSelectedIndex < activeOptionCount)
            {
                optionItemsBuffer[currentSelectedIndex].OnSelect(null);
            }
        }

        private void NavigateOptions(Vector2 direction)
        {
            UpdateActiveOptions();

            if (activeOptionCount == 0) return;

            if (currentSelectedIndex < 0)
            {
                SelectOption(0);
                return;
            }

            int newIndex = currentSelectedIndex;

            if (direction.y > 0.5f) // Up
            {
                newIndex = (newIndex <= 0) ?
                    (wrapNavigation ? activeOptionCount - 1 : 0) :
                    newIndex - 1;
            }
            else if (direction.y < -0.5f) // Down
            {
                newIndex = (newIndex >= activeOptionCount - 1) ?
                    (wrapNavigation ? 0 : activeOptionCount - 1) :
                    newIndex + 1;
            }

            if (newIndex != currentSelectedIndex)
            {
                SelectOption(newIndex);
            }
        }

        private void ConfirmSelection()
        {
            UpdateActiveOptions();

            if (activeOptionCount > 0 && currentSelectedIndex >= 0 && currentSelectedIndex < activeOptionCount)
            {
                OptionItem selectedItem = optionItemsBuffer[currentSelectedIndex];
                if (selectedItem.IsInteractable())
                {
                    selectedItem.InvokeOptionSelected();
                    return;  // Option selected, dialogue will advance automatically
                }
                else
                {
                    Debug.LogWarning($"{DEBUG_FLAG} Selected option is not interactable");
                }
            }

            if (dialogueRunner != null)
            {
                // RequestNextLine is deprecated since 3.3 and forwards to RequestNextContent (line, command, option).
                dialogueRunner.RequestNextContent();
            }
            else
            {
                Debug.LogWarning($"{DEBUG_FLAG} Cannot advance dialogue: DialogueRunner is null");
            }
        }

        private void SelectOption(int index)
        {
            if (index < 0 || index >= activeOptionCount) return;

            if (currentSelectedIndex >= 0 && currentSelectedIndex < activeOptionCount)
            {
                optionItemsBuffer[currentSelectedIndex].OnDeselect(null);
            }

            currentSelectedIndex = index;
            optionItemsBuffer[index].OnSelect(null);
        }

        private void UpdateActiveOptions()
        {
            activeOptionCount = 0;

            GetComponentsInChildren(true, _scratchComponentList);
            int count = _scratchComponentList.Count;

            for (int i = 0; i < count && activeOptionCount < MAX_OPTIONS; i++)
            {
                OptionItem item = _scratchComponentList[i];
                if (item.gameObject.activeInHierarchy && item.IsInteractable())
                {
                    optionItemsBuffer[activeOptionCount++] = item;
                }
            }

            _scratchComponentList.Clear();

            if (activeOptionCount > 1)
            {
                Array.Sort(optionItemsBuffer, 0, activeOptionCount, _comparer);
            }

            if (activeOptionCount == 0)
            {
                currentSelectedIndex = -1;
                return;
            }

            if (currentSelectedIndex >= activeOptionCount)
            {
                currentSelectedIndex = activeOptionCount - 1;
                CorrectSelectionState();
            }

            if (currentSelectedIndex < 0)
            {
                SelectOption(0);
            }
        }

        private struct SiblingIndexComparer : IComparer<OptionItem>
        {
            public int Compare(OptionItem a, OptionItem b)
            {
                if (ReferenceEquals(a, b)) return 0;
                if (ReferenceEquals(a, null)) return 1;
                if (ReferenceEquals(b, null)) return -1;

                int indexA = a.transform.GetSiblingIndex();
                int indexB = b.transform.GetSiblingIndex();
                return indexA.CompareTo(indexB);
            }
        }

        private void RebindInputIfNeeded()
        {
            if (inputContext != null && enabled)
            {
                OnDestroy();
                InitializeInput();
            }
        }
    }
}