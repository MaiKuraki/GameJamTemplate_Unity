using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using R3;
using LitMotion;
using LitMotion.Extensions;

namespace GameJam.UI
{
    [DisallowMultipleComponent]
    public class AdvancedProgressBar : MonoBehaviour
    {
        #region Serialized Fields
        [Header("Fill Images")]
        [SerializeField] private Image _fillImage;
        [SerializeField] private Image _echoFillImage;
        [SerializeField] private Image _backgroundImage;

        [Header("Text Display")]
        [SerializeField] private TMP_Text _valueText;
        [SerializeField] private ProgressBarTextMode _textMode = ProgressBarTextMode.None;
        [SerializeField] private string _textFormat = "{0} / {1}";

        [Header("Visual Settings")]
        [SerializeField] private ProgressBarFillMode _fillMode = ProgressBarFillMode.SingleColor;
        [SerializeField] private Color _fillColor = Color.green;
        [SerializeField] private Color _echoColor = new(0.5f, 0.8f, 0.5f, 0.6f);
        [SerializeField] private Color _decreaseEchoColor = new(0.8f, 0.3f, 0.3f, 0.6f);

        [Header("Animation")]
        [SerializeField] private float _fillDuration = 0.3f;
        [SerializeField] private float _echoDuration = 0.5f;
        [SerializeField] private float _echoDelay = 0.15f;
        [SerializeField] private Ease _fillEase = Ease.OutCubic;
        [SerializeField] private Ease _echoEase = Ease.OutQuad;

        [Header("Quantization")]
        [SerializeField] private QuantizationSettings _quantization = QuantizationSettings.Default;

        [Header("Value Range")]
        [SerializeField] private float _minValue;
        [SerializeField] private float _maxValue = 100f;
        #endregion

        #region Private State
        private float _currentValue;
        private float _targetValue;
        private float _displayedValue;
        private float _echoValue;
        private float _lastValue;
        
        private MotionHandle _fillMotionHandle;
        private MotionHandle _echoMotionHandle;
        
        private ReactiveProperty<float> _valueProperty;
        private ReactiveProperty<float> _normalizedProperty;
        private IDisposable _externalBindingDisposable;

        // Zero-GC text buffer
        private readonly char[] _textBuffer = new char[32];
        #endregion

        #region Properties
        public float CurrentValue
        {
            get => _currentValue;
            set => SetValue(value, true);
        }

        public float TargetValue
        {
            get => _targetValue;
            set => SetTargetValue(value, true);
        }

        public float MinValue
        {
            get => _minValue;
            set
            {
                _minValue = value;
                RefreshDisplay();
            }
        }

        public float MaxValue
        {
            get => _maxValue;
            set
            {
                _maxValue = value;
                RefreshDisplay();
            }
        }

        public float NormalizedValue => GetNormalizedValue(_currentValue);

        public Observable<float> OnValueChanged => _valueProperty ??= new ReactiveProperty<float>(_currentValue);
        public Observable<float> OnNormalizedValueChanged => _normalizedProperty ??= new ReactiveProperty<float>(NormalizedValue);
        #endregion

        #region Unity Lifecycle
        private void Awake()
        {
            EnsureImageFillType();
            HideEchoIfSingleColor();
            
            _valueProperty = new ReactiveProperty<float>(_currentValue);
            _normalizedProperty = new ReactiveProperty<float>(NormalizedValue);
            _displayedValue = _currentValue;
            _echoValue = _currentValue;
            _lastValue = _currentValue;
        }

        private void OnDisable()
        {
            CancelMotions();
        }

        private void OnDestroy()
        {
            CancelMotions();
            _externalBindingDisposable?.Dispose();
            _valueProperty?.Dispose();
            _normalizedProperty?.Dispose();
        }

        private void OnValidate()
        {
            if (_maxValue <= _minValue) _maxValue = _minValue + 1f;
            EnsureImageFillType();
            RefreshDisplay();
        }
        
        // Auto-configure Image components to use Filled type (runs once, zero runtime cost)
        private void EnsureImageFillType()
        {
            ConfigureFilledImage(_fillImage);
            ConfigureFilledImage(_echoFillImage);
        }
        
        private static void ConfigureFilledImage(Image image)
        {
            if (image == null) return;
            if (image.type == Image.Type.Filled) return;
            
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = (int)Image.OriginHorizontal.Left;
        }

        private void HideEchoIfSingleColor()
        {
            if (_fillMode == ProgressBarFillMode.SingleColor && _echoFillImage != null)
            {
                _echoFillImage.fillAmount = 0f;
            }
        }
        #endregion

        #region Public API
        public void SetValue(float value, bool animate = true)
        {
            value = Mathf.Clamp(value, _minValue, _maxValue);
            if (Mathf.Approximately(_currentValue, value)) return;

            _lastValue = _currentValue;
            _currentValue = value;
            _targetValue = value;

            _valueProperty?.OnNext(value);
            _normalizedProperty?.OnNext(NormalizedValue);

            if (animate && gameObject.activeInHierarchy)
            {
                AnimateToValue(value);
            }
            else
            {
                SetDisplayImmediate(value);
            }
        }

        public void SetTargetValue(float value, bool animate = true)
        {
            value = Mathf.Clamp(value, _minValue, _maxValue);
            _targetValue = value;
            SetValue(value, animate);
        }

        public void SetValueImmediate(float value)
        {
            SetValue(value, false);
        }

        public void SetNormalizedValue(float normalized, bool animate = true)
        {
            float value = Mathf.Lerp(_minValue, _maxValue, Mathf.Clamp01(normalized));
            SetValue(value, animate);
        }

        public void BindToObservable(Observable<float> source, bool disposeOnDestroy = true)
        {
            _externalBindingDisposable?.Dispose();
            _externalBindingDisposable = source
                .Subscribe(v => SetValue(v, true));

            if (disposeOnDestroy)
            {
                _externalBindingDisposable.AddTo(this);
            }
        }

        public void BindToNormalizedObservable(Observable<float> source, bool disposeOnDestroy = true)
        {
            _externalBindingDisposable?.Dispose();
            _externalBindingDisposable = source
                .Subscribe(v => SetNormalizedValue(v, true));

            if (disposeOnDestroy)
            {
                _externalBindingDisposable.AddTo(this);
            }
        }
        #endregion

        #region Animation
        private void AnimateToValue(float targetValue)
        {
            // Note: We don't CancelMotions() immediately for echo, to verify if we can merge animations
            if (_fillMotionHandle.IsActive()) _fillMotionHandle.Cancel();
            
            float normalizedTarget = GetNormalizedValue(targetValue);
            float normalizedCurrent = GetNormalizedValue(_displayedValue);
            bool isDecrease = targetValue < _lastValue;

            if (_quantization.Enabled)
            {
                normalizedTarget = _quantization.Quantize(normalizedTarget);
                // Also quantize current start point to prevent jumping from a non-aligned value
                normalizedCurrent = _quantization.Quantize(normalizedCurrent);
            }

            // Main fill animation - Zero GC with BindWithState
            _fillMotionHandle = LMotion.Create(normalizedCurrent, normalizedTarget, _fillDuration)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithEase(_fillEase)
                .WithOnComplete(() => _displayedValue = targetValue)
                .Bind(OnFillAnimationUpdate);

            // Echo animation logic
            if (_fillMode != ProgressBarFillMode.SingleColor && _echoFillImage != null)
            {
                StartEchoAnimation(isDecrease, normalizedCurrent, normalizedTarget);
            }
        }

        private void OnFillAnimationUpdate(float v)
        {
            _displayedValue = Mathf.Lerp(_minValue, _maxValue, v);
            
            // If AnimatePerStep is enabled, snap the visual fill amount during animation too
            if (_quantization.Enabled && _quantization.AnimatePerStep)
            {
                v = _quantization.Quantize(v);
            }
            
            UpdateFillImage(v);
            UpdateText();
        }

        private void StartEchoAnimation(bool isDecrease, float fromNormalized, float toNormalized)
        {
            // Smart Echo Logic:
            // If we are continuously decreasing (Combo), echo should stay at the high watermark
            // and not jump down to current fill position immediately.
            
            float echoStart;
            float echoEnd = toNormalized;

            if (isDecrease)
            {
                // If echo is already active (waiting or playing), keep its current position as start
                // This creates the "Combo" effect where echo stays high while health drops rapidly
                if (_echoMotionHandle.IsActive())
                {
                    echoStart = _echoFillImage.fillAmount;
                    _echoMotionHandle.Cancel(); // Cancel old tween but keep start position
                }
                else
                {
                    echoStart = fromNormalized;
                }
            }
            else
            {
                // For increase, normally echo starts from current pos
                echoStart = toNormalized;
                if (_echoMotionHandle.IsActive()) _echoMotionHandle.Cancel();
            }

            switch (_fillMode)
            {
                case ProgressBarFillMode.ColorEcho:
                    _echoFillImage.color = isDecrease ? _decreaseEchoColor : _echoColor;
                    _echoFillImage.fillAmount = echoStart;
                    
                    _echoMotionHandle = LMotion.Create(echoStart, echoEnd, _echoDuration)
                        .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                        .WithDelay(_echoDelay)
                        .WithEase(_echoEase)
                        .BindToFillAmount(_echoFillImage);
                    break;

                case ProgressBarFillMode.EchoMerge:
                    _echoFillImage.color = isDecrease ? _decreaseEchoColor : _echoColor;
                    _echoFillImage.fillAmount = fromNormalized; // Merge mode typically tracks fill directly
                    
                    if (_echoMotionHandle.IsActive()) _echoMotionHandle.Cancel();
                    _echoMotionHandle = LMotion.Create(fromNormalized, toNormalized, _echoDuration)
                        .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                        .WithDelay(_echoDelay)
                        .WithEase(_echoEase)
                        .BindToFillAmount(_echoFillImage);
                    break;

                case ProgressBarFillMode.InverseEchoMerge:
                    if (isDecrease)
                    {
                        _echoFillImage.color = _decreaseEchoColor;
                        _echoFillImage.fillAmount = echoStart; // Use smart echo start
                        
                        _echoMotionHandle = LMotion.Create(echoStart, toNormalized, _echoDuration)
                            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                            .WithDelay(_echoDelay)
                            .WithEase(_echoEase)
                            .BindToFillAmount(_echoFillImage);
                    }
                    else
                    {
                        // Explicitly sync echo to target immediately when increasing
                        if (_echoMotionHandle.IsActive()) _echoMotionHandle.Cancel();
                        _echoFillImage.fillAmount = toNormalized;
                        _echoFillImage.color = new Color(0, 0, 0, 0); 
                    }
                    break;
            }
        }

        private void CancelMotions()
        {
            if (_fillMotionHandle.IsActive()) _fillMotionHandle.Cancel();
            if (_echoMotionHandle.IsActive()) _echoMotionHandle.Cancel();
        }

        private void SetDisplayImmediate(float value)
        {
            CancelMotions();
            _displayedValue = value;
            _echoValue = value;
            
            float normalized = GetNormalizedValue(value);
            if (_quantization.Enabled) normalized = _quantization.Quantize(normalized);
            
            UpdateFillImage(normalized);
            
            if (_echoFillImage != null)
            {
                // In SingleColor mode, hide echo completely. Otherwise, sync with fill.
                _echoFillImage.fillAmount = _fillMode == ProgressBarFillMode.SingleColor ? 0f : normalized;
                
                // For InverseEchoMerge, ensure immediate set clears any 'damage' color
                if (_fillMode == ProgressBarFillMode.InverseEchoMerge)
                {
                    _echoFillImage.color = new Color(0, 0, 0, 0);
                }
            }
            
            UpdateText();
        }
        #endregion

        #region Display Updates
        private void UpdateFillImage(float normalizedValue)
        {
            if (_fillImage == null) return;
            _fillImage.fillAmount = normalizedValue;
            _fillImage.color = _fillColor;
        }

        private void UpdateText()
        {
            if (_valueText == null || _textMode == ProgressBarTextMode.None) return;

            switch (_textMode)
            {
                case ProgressBarTextMode.ValueOnly:
                    FormatValueOnly();
                    break;
                case ProgressBarTextMode.ValueSlashMax:
                    FormatValueSlashMax();
                    break;
                case ProgressBarTextMode.Percentage:
                    FormatPercentage();
                    break;
            }
        }

        // Zero-GC text formatting using direct char buffer manipulation
        private void FormatValueOnly()
        {
            // Always show the actual value, even if visual bar is quantized
            int displayValue = Mathf.RoundToInt(_displayedValue);
            
            // Check if using default format (Zero-GC path)
            if (string.IsNullOrEmpty(_textFormat) || _textFormat == "{0}")
            {
                int length = IntToChars(displayValue, _textBuffer, 0);
                _valueText.SetCharArray(_textBuffer, 0, length);
            }
            else
            {
                // Custom format path (Allocates)
                _valueText.text = string.Format(_textFormat, displayValue);
            }
        }

        private void FormatValueSlashMax()
        {
            // Always show the actual value / max, even if visual bar is quantized
            int currentDisplay = Mathf.RoundToInt(_displayedValue);
            int maxDisplay = Mathf.RoundToInt(_maxValue);

            // Check if using default format (Zero-GC path)
            if (string.IsNullOrEmpty(_textFormat) || _textFormat == "{0} / {1}")
            {
                int pos = 0;
                pos = IntToChars(currentDisplay, _textBuffer, pos);
                _textBuffer[pos++] = ' ';
                _textBuffer[pos++] = '/';
                _textBuffer[pos++] = ' ';
                pos = IntToChars(maxDisplay, _textBuffer, pos);
                
                _valueText.SetCharArray(_textBuffer, 0, pos);
            }
            else
            {
                // Custom format path (Allocates)
                _valueText.text = string.Format(_textFormat, currentDisplay, maxDisplay);
            }
        }

        private void FormatPercentage()
        {
            // Use _displayedValue to animate the percentage text
            int percent = Mathf.RoundToInt(GetNormalizedValue(_displayedValue) * 100f);

            // Check if using default format (Zero-GC path)
            if (string.IsNullOrEmpty(_textFormat) || _textFormat == "{0}%")
            {
                int pos = IntToChars(percent, _textBuffer, 0);
                _textBuffer[pos++] = '%';
                
                _valueText.SetCharArray(_textBuffer, 0, pos);
            }
            else
            {
                // Custom format path (Allocates)
                _valueText.text = string.Format(_textFormat, percent);
            }
        }

        // Zero-allocation int to char array conversion
        private static int IntToChars(int value, char[] buffer, int startIndex)
        {
            if (value == 0)
            {
                buffer[startIndex] = '0';
                return startIndex + 1;
            }

            bool negative = value < 0;
            if (negative) value = -value;

            int endIndex = startIndex;
            while (value > 0)
            {
                buffer[endIndex++] = (char)('0' + value % 10);
                value /= 10;
            }

            if (negative) buffer[endIndex++] = '-';

            // Reverse the digits
            int left = startIndex;
            int right = endIndex - 1;
            while (left < right)
            {
                (buffer[left], buffer[right]) = (buffer[right], buffer[left]);
                left++;
                right--;
            }

            return endIndex;
        }
        #endregion

        #region Helpers
        private float GetNormalizedValue(float value)
        {
            float range = _maxValue - _minValue;
            if (range <= 0f) return 0f;
            return Mathf.Clamp01((value - _minValue) / range);
        }

        private void RefreshDisplay()
        {
            if (!Application.isPlaying) return;
            SetDisplayImmediate(_currentValue);
        }
        #endregion
    }
}
