using UnityEngine;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using UIImage = UnityEngine.UI.Image;

namespace GameJam.UI.Editor
{
    [CustomEditor(typeof(AdvancedProgressBar), true)]
    public sealed class AdvancedProgressBarEditor : UnityEditor.Editor
    {
        private AdvancedProgressBar _target;
        private VisualElement _previewContainer;
        private VisualElement _fillPreview;
        private VisualElement _echoPreview;
        private UnityEngine.UIElements.Slider _testSlider;
        private Label _valueLabel;
        
        private SerializedProperty _fillImageProp;
        private SerializedProperty _echoFillImageProp;
        private SerializedProperty _minValueProp;
        private SerializedProperty _maxValueProp;
        private SerializedProperty _fillColorProp;
        private SerializedProperty _echoColorProp;
        private SerializedProperty _textModeProp;
        private SerializedProperty _textFormatProp;
        private SerializedProperty _quantizationProp;

        private float _editorPreviewValue = 50f;

        public override VisualElement CreateInspectorGUI()
        {
            _target = (AdvancedProgressBar)target;
            var root = new VisualElement();

            CacheProperties();

            // Default inspector fields (excluding TextMode/Format to handle manually)
            var iterator = serializedObject.GetIterator();
            if (iterator.NextVisible(true))
            {
                do
                {
                    if (iterator.propertyPath == "m_Script") continue;
                    if (iterator.propertyPath == "_textMode") continue;
                    if (iterator.propertyPath == "_textFormat") continue;
                    root.Add(new PropertyField(iterator));
                }
                while (iterator.NextVisible(false));
            }

            // Custom Text Mode Handling
            var textModeField = new PropertyField(_textModeProp);
            var textFormatField = new PropertyField(_textFormatProp);

            textModeField.RegisterValueChangeCallback(evt =>
            {
                var mode = (ProgressBarTextMode)evt.changedProperty.enumValueIndex;
                var currentFormat = _textFormatProp.stringValue;
                
                // Only auto-fill if format is empty or matches a standard pattern (avoid overwriting custom)
                bool isStandard = string.IsNullOrEmpty(currentFormat) || 
                                  currentFormat == "{0}" || 
                                  currentFormat == "{0}%" || 
                                  currentFormat == "{0} / {1}";

                if (isStandard)
                {
                    string newFormat = mode switch
                    {
                        ProgressBarTextMode.ValueOnly => "{0}",
                        ProgressBarTextMode.Percentage => "{0}%",
                        ProgressBarTextMode.ValueSlashMax => "{0} / {1}",
                        _ => ""
                    };
                    
                    _textFormatProp.stringValue = newFormat;
                    _textFormatProp.serializedObject.ApplyModifiedProperties();
                }
            });

            root.Add(textModeField);
            root.Add(textFormatField);

            // Image type warnings
            root.Add(CreateImageTypeWarnings());

            // Preview section
            root.Add(CreatePreviewSection());
            
            // Test controls
            root.Add(CreateTestControls());

            return root;
        }

        private void CacheProperties()
        {
            _fillImageProp = serializedObject.FindProperty("_fillImage");
            _echoFillImageProp = serializedObject.FindProperty("_echoFillImage");
            _minValueProp = serializedObject.FindProperty("_minValue");
            _maxValueProp = serializedObject.FindProperty("_maxValue");
            _fillColorProp = serializedObject.FindProperty("_fillColor");
            _echoColorProp = serializedObject.FindProperty("_echoColor");
            _textModeProp = serializedObject.FindProperty("_textMode");
            _textFormatProp = serializedObject.FindProperty("_textFormat");
            _quantizationProp = serializedObject.FindProperty("_quantization");
        }

        private VisualElement CreateImageTypeWarnings()
        {
            var container = new VisualElement();
            container.schedule.Execute(() =>
            {
                container.Clear();
                CheckImageType(_fillImageProp, "Fill Image", container);
                CheckImageType(_echoFillImageProp, "Echo Image", container);
            }).Every(1000); // Check every second

            return container;
        }

        private void CheckImageType(SerializedProperty prop, string name, VisualElement container)
        {
            if (prop != null && prop.objectReferenceValue is UIImage img)
            {
                if (img.type != UIImage.Type.Filled)
                {
                    var box = new HelpBox($"{name} should be set to 'Filled' type for best results.", HelpBoxMessageType.Warning);
                    var fixBtn = new Button(() =>
                    {
                        Undo.RecordObject(img, "Fix Image Type");
                        img.type = UIImage.Type.Filled;
                        img.fillMethod = UIImage.FillMethod.Horizontal;
                        img.fillOrigin = (int)UIImage.OriginHorizontal.Left;
                        EditorUtility.SetDirty(img);
                    }) { text = "Fix Now" };
                    
                    box.Add(fixBtn);
                    container.Add(box);
                }
            }
        }
        private VisualElement CreatePreviewSection()
        {
            var section = new Foldout { text = "Preview", value = true };
            section.style.marginTop = 10;

            _previewContainer = new VisualElement
            {
                style =
                {
                    height = 24,
                    backgroundColor = new Color(0.2f, 0.2f, 0.2f),
                    borderTopLeftRadius = 4,
                    borderTopRightRadius = 4,
                    borderBottomLeftRadius = 4,
                    borderBottomRightRadius = 4,
                    marginTop = 4,
                    marginBottom = 4,
                    flexDirection = FlexDirection.Row
                }
            };

            _echoPreview = new VisualElement
            {
                style =
                {
                    position = Position.Absolute,
                    top = 0,
                    bottom = 0,
                    left = 0,
                    backgroundColor = new Color(0.5f, 0.8f, 0.5f, 0.6f),
                    borderTopLeftRadius = 4,
                    borderBottomLeftRadius = 4
                }
            };
            _previewContainer.Add(_echoPreview);

            _fillPreview = new VisualElement
            {
                style =
                {
                    position = Position.Absolute,
                    top = 0,
                    bottom = 0,
                    left = 0,
                    backgroundColor = new Color(0.3f, 0.8f, 0.3f),
                    borderTopLeftRadius = 4,
                    borderBottomLeftRadius = 4
                }
            };
            _previewContainer.Add(_fillPreview);

            section.Add(_previewContainer);

            // Value label
            _valueLabel = new Label("Value: 50 / 100 (50%)")
            {
                style = { unityTextAlign = TextAnchor.MiddleCenter, marginTop = 2 }
            };
            section.Add(_valueLabel);

            // Update preview periodically
            section.schedule.Execute(UpdatePreview).Every(50);

            return section;
        }

        private VisualElement CreateTestControls()
        {
            var section = new Foldout { text = "Test Controls (Editor Preview)", value = true };
            section.style.marginTop = 10;

            float minVal = _minValueProp?.floatValue ?? 0f;
            float maxVal = _maxValueProp?.floatValue ?? 100f;

            _testSlider = new UnityEngine.UIElements.Slider("Test Value", minVal, maxVal)
            {
                showInputField = true,
                value = _editorPreviewValue
            };
            _testSlider.RegisterValueChangedCallback(evt =>
            {
                SetTestValue(evt.newValue);
            });
            section.Add(_testSlider);

            var buttonRow = new VisualElement
            {
                style = { flexDirection = FlexDirection.Row, marginTop = 4 }
            };

            var zeroButton = new Button(() => SetTestValue(minVal)) { text = "0%", style = { flexGrow = 1 } };
            var halfButton = new Button(() => SetTestValue((minVal + maxVal) / 2f)) { text = "50%", style = { flexGrow = 1 } };
            var fullButton = new Button(() => SetTestValue(maxVal)) { text = "100%", style = { flexGrow = 1 } };
            var randomButton = new Button(() => SetTestValue(Random.Range(minVal, maxVal))) { text = "Random", style = { flexGrow = 1 } };

            buttonRow.Add(zeroButton);
            buttonRow.Add(halfButton);
            buttonRow.Add(fullButton);
            buttonRow.Add(randomButton);
            section.Add(buttonRow);

            // Info label
            var infoLabel = new Label("Changes scene fill images directly for preview")
            {
                style = { unityTextAlign = TextAnchor.MiddleCenter, marginTop = 4, color = new Color(0.6f, 0.6f, 0.6f) }
            };
            section.Add(infoLabel);

            return section;
        }

        private void SetTestValue(float value)
        {
            _editorPreviewValue = value;
            _testSlider?.SetValueWithoutNotify(value);
            
            if (Application.isPlaying && _target != null)
            {
                // In Play mode, call the actual component API
                _target.SetValue(value, true);
            }
            else
            {
                // In Edit mode, directly modify scene images for preview
                ApplyPreviewToScene();
            }
        }

        private void ApplyPreviewToScene()
        {
            if (_target == null) return;

            float minVal = _minValueProp?.floatValue ?? 0f;
            float maxVal = _maxValueProp?.floatValue ?? 100f;
            float range = maxVal - minVal;
            float normalized = range > 0f ? Mathf.Clamp01((_editorPreviewValue - minVal) / range) : 0f;

            // Apply quantization if enabled in editor
            normalized = QuantizeIfNeeded(normalized);

            // Apply to actual scene images via SerializedObject
            if (_fillImageProp?.objectReferenceValue is UIImage fillImage)
            {
                Undo.RecordObject(fillImage, "ProgressBar Preview");
                fillImage.fillAmount = normalized;
                if (_fillColorProp != null)
                {
                    fillImage.color = _fillColorProp.colorValue;
                }
                EditorUtility.SetDirty(fillImage);
            }

            if (_echoFillImageProp?.objectReferenceValue is UIImage echoImage)
            {
                Undo.RecordObject(echoImage, "ProgressBar Preview");
                echoImage.fillAmount = normalized;
                if (_echoColorProp != null)
                {
                    echoImage.color = _echoColorProp.colorValue;
                }
                EditorUtility.SetDirty(echoImage);
            }

            SceneView.RepaintAll();
        }

        private void UpdatePreview()
        {
            if (_target == null || _previewContainer == null) return;

            float containerWidth = _previewContainer.resolvedStyle.width;
            if (float.IsNaN(containerWidth) || containerWidth <= 0) return;

            float minVal = _minValueProp?.floatValue ?? 0f;
            float maxVal = _maxValueProp?.floatValue ?? 100f;
            float range = maxVal - minVal;
            
            float normalized;
            float displayValue;
            
            if (Application.isPlaying)
            {
                normalized = _target.NormalizedValue;
                displayValue = _target.CurrentValue;
            }
            else
            {
                normalized = range > 0f ? Mathf.Clamp01((_editorPreviewValue - minVal) / range) : 0f;
                // Apply quantization to preview bar too
                normalized = QuantizeIfNeeded(normalized);
                
                // For display value, we might want to show the quantized value too?
                // Let's keep displayValue as the "Raw" test value, but the visual bar is quantized.
                // Or if we want to be strict:
                // displayValue = minVal + normalized * range;
                displayValue = _editorPreviewValue;
            }

            float fillWidth = normalized * containerWidth;

            // Update preview colors from properties
            if (_fillColorProp != null)
            {
                _fillPreview.style.backgroundColor = _fillColorProp.colorValue;
            }
            if (_echoColorProp != null)
            {
                _echoPreview.style.backgroundColor = _echoColorProp.colorValue;
            }

            _fillPreview.style.width = fillWidth;
            _echoPreview.style.width = fillWidth;

            // Update label
            int percent = Mathf.RoundToInt(normalized * 100f);
            _valueLabel.text = $"Value: {displayValue:F1} / {maxVal:F1} ({percent}%)";
        }

        private float QuantizeIfNeeded(float normalized)
        {
            if (_quantizationProp == null) return normalized;
            
            var enabled = _quantizationProp.FindPropertyRelative("Enabled").boolValue;
            var steps = _quantizationProp.FindPropertyRelative("Steps").intValue;
            var snap = _quantizationProp.FindPropertyRelative("SnapToStep").boolValue;

            if (enabled && steps > 0 && snap)
            {
                return Mathf.Floor(normalized * steps) / steps;
            }
            return normalized;
        }
    }
}
