using System;
using System.Collections.Generic;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Service;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.UI
{
    public class SelectionSwitcher : MonoBehaviour
    {
        private const string DEBUG_FLAG = "[SelectionSwitcher]";
        public struct localizationData
        {
            public string TableName { get; private set; }
            public string LocalizationKey { get; private set; }

            public localizationData(string tableName, string localizationKey)
            {
                TableName = tableName;
                LocalizationKey = localizationKey;
            }
        }

        ILocalizationService localizationService => Singleton<LocalizationService>.Instance;

        [SerializeField] private TMP_Text Text_DisplayValue;
        [SerializeField] private Button Btn_Previous;
        [SerializeField] private Button Btn_Next;
        [SerializeField] private Transform TF_AmountIndicatorRoot;
        [SerializeField] private Transform TF_AmountIndicatorCell;
        [SerializeField] private Color Color_IndicatorOn;
        [SerializeField] private Color Color_IndicatorOff;

        public Action OnSwitchToPrevious;
        public Action OnSwitchToNext;
        private IDisposable _previousBtnSubscription;
        private IDisposable _nextBtnSubscription;
        private List<Transform> _indicatorCells = new List<Transform>();
        private bool _bAllowLooping;

        public int CurrentIndex { get; private set; }
        public localizationData[] Options { get; private set; }

        void Awake()
        {
            // Ensure the template cell is hidden initially
            if (TF_AmountIndicatorCell != null)
            {
                TF_AmountIndicatorCell.gameObject.SetActive(false);
            }
        }

        public void InitializeSwitcher(localizationData[] options, int currentIndex, Action onSwitchToPrevious, Action onSwitchToNext, bool bAllowLooping = false)
        {
            // Clear all children in root except the template cell (including placeholders)
            for (int i = TF_AmountIndicatorRoot.childCount - 1; i >= 0; i--)
            {
                Transform child = TF_AmountIndicatorRoot.GetChild(i);
                if (child != TF_AmountIndicatorCell)
                {
                    Destroy(child.gameObject);
                }
            }
            _indicatorCells.Clear();

            int count = options.Length;

            Options = options;
            CurrentIndex = currentIndex;
            _bAllowLooping = bAllowLooping;

            // Reset and assign callbacks
            // IMPORTANT: Internal callbacks (ChangeToPrevious/ChangeToNext) must execute FIRST
            // to update CurrentIndex before external callbacks access it
            OnSwitchToPrevious = null;
            OnSwitchToPrevious += ChangeToPrevious;
            OnSwitchToPrevious += onSwitchToPrevious;

            OnSwitchToNext = null;
            OnSwitchToNext += ChangeToNext;
            OnSwitchToNext += onSwitchToNext;

            // Create indicator cells from template
            for (int i = 0; i < count; i++)
            {
                Transform cell = Instantiate(TF_AmountIndicatorCell, TF_AmountIndicatorRoot);
                cell.gameObject.SetActive(true);
                cell.GetComponent<Image>().color = i == currentIndex ? Color_IndicatorOn : Color_IndicatorOff;
                _indicatorCells.Add(cell);
            }

            UpdateDisplayValue(options[currentIndex]).Forget();

            // Dispose previous subscriptions to avoid duplicates
            _previousBtnSubscription?.Dispose();
            _nextBtnSubscription?.Dispose();

            _previousBtnSubscription = Btn_Previous.OnClickAsObservable().Subscribe(_ => OnSwitchToPrevious?.Invoke());
            _nextBtnSubscription = Btn_Next.OnClickAsObservable().Subscribe(_ => OnSwitchToNext?.Invoke());
        }

        void OnDestroy()
        {
            _previousBtnSubscription?.Dispose();
            _nextBtnSubscription?.Dispose();
        }

        private void ChangeToPrevious()
        {
            int targetIndex = -1;
            if (_bAllowLooping)
            {
                targetIndex = CurrentIndex - 1 >= 0 ? CurrentIndex - 1 : Options.Length - 1;
            }
            else
            {
                targetIndex = CurrentIndex - 1 >= 0 ? CurrentIndex - 1 : CurrentIndex;
            }
            CurrentIndex = targetIndex;
            UpdateDisplayValue(Options[targetIndex]).Forget();
            UpdateIndicators(targetIndex);
        }

        private void ChangeToNext()
        {
            int targetIndex = -1;
            if (_bAllowLooping)
            {
                targetIndex = CurrentIndex + 1 < Options.Length ? CurrentIndex + 1 : 0;
            }
            else
            {
                targetIndex = CurrentIndex + 1 < Options.Length ? CurrentIndex + 1 : CurrentIndex;
            }
            CurrentIndex = targetIndex;
            UpdateDisplayValue(Options[targetIndex]).Forget();
            UpdateIndicators(targetIndex);
        }

        private void UpdateIndicators(int activeIndex)
        {
            for (int i = 0; i < _indicatorCells.Count; i++)
            {
                if (_indicatorCells[i] != null)
                {
                    _indicatorCells[i].GetComponent<Image>().color = i == activeIndex ? Color_IndicatorOn : Color_IndicatorOff;
                }
            }
        }

        async UniTask UpdateDisplayValue(localizationData localizationData)
        {
            string displayValue = await localizationService.GetLocalizedStringAsync(localizationData.TableName, localizationData.LocalizationKey);
            Text_DisplayValue?.SetText(displayValue);
        }

        internal void InitializeSwitcher(List<localizationData> qualityLocalizations, object targetFrameRate, int v1, int v2)
        {
            throw new NotImplementedException();
        }
    }
}