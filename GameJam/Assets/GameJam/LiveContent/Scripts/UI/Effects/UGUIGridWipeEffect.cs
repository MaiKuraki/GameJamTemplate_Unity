using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace UnityStarter.UI
{
    public enum GridWipePattern
    {
        DiagonalBottomLeft = 0,
        DiagonalTopLeft = 1,
        DiagonalBottomRight = 2,
        DiagonalTopRight = 3,
        LeftToRight = 4,
        RightToLeft = 5,
        BottomToTop = 6,
        TopToBottom = 7,
        Random = 8,
    }

    public enum GridWipeTileAnim
    {
        Shrink = 0,
        Fade = 1,
        ShrinkAndFade = 2,
    }

    public enum GridWipeTileShape
    {
        Square = 0,
        Diamond = 1,
        Hexagon = 2,
    }

    /// <summary>
    /// Drives the "UI/GridWipe" shader on a full-screen UGUI Image.
    ///
    /// Setup: put this on a full-screen Image (Image Type = Simple), assign a
    /// material using shader "UI/GridWipe". Progress semantics: 0 = screen fully
    /// covered by tiles (Texture A), 1 = screen fully cleared. Because the wipe
    /// is a pure function of Progress it can be animated in both directions.
    ///
    /// Scene transition: capture screenshots of the two scenes (or pre-made
    /// textures), assign the incoming one, call Cover() -> swap scene content
    /// onCovered -> Reveal(). Or enable Texture B to composite the revealed
    /// image directly inside the shader.
    /// </summary>
    [RequireComponent(typeof(Image))]
    [DisallowMultipleComponent]
    public sealed class UGUIGridWipeEffect : MonoBehaviour
    {
        public const string SHADER_NAME = "UI/GridWipe";

        static readonly int ID_Color = Shader.PropertyToID("_Color");
        static readonly int ID_TargetResolution = Shader.PropertyToID("_TargetResolution");
        static readonly int ID_TileSize = Shader.PropertyToID("_TileSize");
        static readonly int ID_Pattern = Shader.PropertyToID("_Pattern");
        static readonly int ID_AnimMode = Shader.PropertyToID("_AnimMode");
        static readonly int ID_Shape = Shader.PropertyToID("_Shape");
        static readonly int ID_Progress = Shader.PropertyToID("_Progress");
        static readonly int ID_Span = Shader.PropertyToID("_Span");
        static readonly int ID_Jitter = Shader.PropertyToID("_Jitter");
        static readonly int ID_TexB = Shader.PropertyToID("_TexB");
        static readonly int ID_UseTexB = Shader.PropertyToID("_UseTexB");

        [SerializeField] private Image _image;
        [SerializeField] private Vector2Int _targetResolution = new Vector2Int(1920, 1080);
        [SerializeField] private int _tileSize = 120; // GCD(1920, 1080) = 120 -> 16 x 9 tiles.
        [SerializeField] private GridWipePattern _pattern = GridWipePattern.DiagonalBottomLeft;
        [SerializeField] private GridWipeTileAnim _tileAnim = GridWipeTileAnim.Shrink;
        [SerializeField] private GridWipeTileShape _tileShape = GridWipeTileShape.Square;
        [SerializeField, Range(0f, 1f)] private float _progress = 1f;
        [SerializeField, Range(0.01f, 1f)] private float _span = 0.2f;
        [SerializeField, Range(0f, 1f)] private float _jitter = 0.2f;
        [SerializeField] private Color _tint = Color.white;
        [SerializeField] private Texture _texB;
        [SerializeField] private bool _useTexB;

        private Material _instance;

        /// <summary>0 = fully covered, 1 = fully cleared.</summary>
        public float Progress
        {
            get => _progress;
            set
            {
                _progress = Mathf.Clamp01(value);
                Apply();
            }
        }

        public bool IsPlaying => _playRoutine != null;
        private Coroutine _playRoutine;

        private void Awake()
        {
            Apply();
        }

        private void OnEnable()
        {
            Apply();
        }

        private void OnValidate()
        {
            _targetResolution = new Vector2Int(Mathf.Max(1, _targetResolution.x), Mathf.Max(1, _targetResolution.y));
            _tileSize = Mathf.Max(1, _tileSize);
            Apply();
        }

        private void OnDestroy()
        {
            if (_image != null && _image.material == _instance)
            {
                _image.material = null;
            }

            if (_instance != null && Application.isPlaying)
            {
                Destroy(_instance);
            }

            _instance = null;
        }

        /// <summary>Pushes every serialized value into the material instance.</summary>
        public void Apply()
        {
            // Prefab editing must not create a runtime material instance: UGUI would serialize
            // that instance into the prefab and silently replace the GridWipe shader with UI/Default.
            // The editor preview comes from the assigned GridWipe material asset instead.
            if (!Application.isPlaying) return;

            EnsureMaterialInstance();
            if (_instance == null)
            {
                return;
            }

            _instance.SetColor(ID_Color, _tint);
            _instance.SetVector(ID_TargetResolution, new Vector4(_targetResolution.x, _targetResolution.y, 0f, 0f));
            _instance.SetFloat(ID_TileSize, _tileSize);
            _instance.SetFloat(ID_Pattern, (float)_pattern);
            _instance.SetFloat(ID_AnimMode, (float)_tileAnim);
            _instance.SetFloat(ID_Shape, (float)_tileShape);
            _instance.SetFloat(ID_Progress, _progress);
            _instance.SetFloat(ID_Span, _span);
            _instance.SetFloat(ID_Jitter, _jitter);
            _instance.SetTexture(ID_TexB, _texB);
            _instance.SetFloat(ID_UseTexB, (_useTexB && _texB != null) ? 1f : 0f);
        }

        /// <summary>Sets tile edge length to GCD(target width, height) so the grid fits exactly.</summary>
        [ContextMenu("Tile Size = GCD(Resolution)")]
        public void UseGcdTileSize()
        {
            _tileSize = Mathf.Max(1, GCD(_targetResolution.x, _targetResolution.y));
            Apply();
        }

        /// <summary>Runtime configuration for a transition phase.</summary>
        public void Configure(GridWipePattern pattern, GridWipeTileAnim tileAnim, GridWipeTileShape tileShape)
        {
            _pattern = pattern;
            _tileAnim = tileAnim;
            _tileShape = tileShape;
            Apply();
        }

        public void SetTextureA(Texture texture)
        {
            EnsureMaterialInstance();
            if (_instance != null)
            {
                _instance.mainTexture = texture;
            }
        }

        public void SetTextureB(Texture texture)
        {
            _texB = texture;
            Apply();
        }

        public void SetUseTextureB(bool enabled)
        {
            _useTexB = enabled;
            Apply();
        }

        /// <summary>Animates Progress from <paramref name="from"/> to <paramref name="from"/> over duration (unscaled time).</summary>
        public Coroutine Play(float from, float to, float duration)
        {
            if (_playRoutine != null)
            {
                StopCoroutine(_playRoutine);
            }

            _playRoutine = StartCoroutine(PlayRoutine(from, to, Mathf.Max(0.01f, duration)));
            return _playRoutine;
        }

        /// <summary>1 -> 0: tiles fill the screen with Texture A.</summary>
        public Coroutine Cover(float duration) => Play(1f, 0f, duration);

        /// <summary>0 -> 1: tiles clear away.</summary>
        public Coroutine Reveal(float duration) => Play(0f, 1f, duration);

        /// <summary>
        /// Full scene switch: cover with the current Texture A, invoke callback
        /// (swap scene content / textures here), then wipe away again.
        /// </summary>
        public IEnumerator CoverHoldReveal(float coverDuration, float holdDuration, float revealDuration, Action onCovered = null)
        {
            yield return PlayRoutine(1f, 0f, coverDuration);
            onCovered?.Invoke();
            if (holdDuration > 0f)
            {
                yield return new WaitForSecondsRealtime(holdDuration);
            }

            yield return PlayRoutine(0f, 1f, revealDuration);
        }

        private IEnumerator PlayRoutine(float from, float to, float duration)
        {
            float time = 0f;
            Progress = from;
            while (time < duration)
            {
                time += Time.unscaledDeltaTime;
                Progress = Mathf.Lerp(from, to, Mathf.Clamp01(time / duration));
                yield return null;
            }

            Progress = to;
            _playRoutine = null;
        }

        private void EnsureMaterialInstance()
        {
            if (_image == null)
            {
                _image = GetComponent<Image>();
            }

            if (_image == null)
            {
                return;
            }

            if (_instance != null && _image.material == _instance)
            {
                return;
            }

            Shader gridWipeShader = Shader.Find(SHADER_NAME);
            if (gridWipeShader == null)
            {
                Debug.LogError($"[{nameof(UGUIGridWipeEffect)}] Shader '{SHADER_NAME}' not found.", this);
                return;
            }

            // UGUI always returns a material (UI/Default when unassigned), so the shader must be
            // checked explicitly instead of testing for null.
            Material source = _image.material;
            if (source == null || source.shader != gridWipeShader)
            {
                source = new Material(gridWipeShader) { name = "GridWipe" };
            }

            _instance = new Material(source) { name = $"{source.name} (GridWipe Instance)" };
            _image.material = _instance;
        }

        public static int GCD(int a, int b)
        {
            a = Mathf.Abs(a);
            b = Mathf.Abs(b);
            while (b != 0)
            {
                int t = b;
                b = a % b;
                a = t;
            }

            return Mathf.Max(1, a);
        }
    }
}
