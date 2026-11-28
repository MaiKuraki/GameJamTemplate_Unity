// UI/GridWipe - URP UGUI grid tile wipe shader.
//
// Renders a full-screen UGUI Image as a grid of small tiles (squares by default).
// Each tile disappears/fills individually driven by _Progress (0 = all tiles
// visible, 1 = all tiles cleared). The mapping is a pure function of
// _Progress, so driving it forward or in reverse both work.
//
// Key points:
//  - URP compatible, SRP Batcher friendly (single UnityPerMaterial CBUFFER).
//  - Standard UGUI render state (stencil, _ClipRect, unity_GUIZTestMode) so
//    sorting against other Canvases and RectMask2D clipping work correctly.
//  - Mobile friendly: unlit, single pass, one or two texture fetches, uniform
//    branches only, per-fragment cost is a handful of ALU ops + fwidth AA.
//  - Tile shape is SDF based (square / diamond / hexagon) and can be extended
//    with more shapes inside TileSDF().
Shader "UI/GridWipe"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture A (Tiles / Fill)", 2D) = "white" {}
        _TexB ("Texture B (Reveal Underneath)", 2D) = "black" {}
        [Toggle(_USE_TEXB)] _UseTexB ("Enable Texture B", Float) = 0

        _Color ("Tint", Color) = (1, 1, 1, 1)

        // UI reference resolution the full-screen Image is designed for (e.g. CanvasScaler reference resolution).
        _TargetResolution ("Target Resolution", Vector) = (1920, 1080, 0, 0)
        // Tile edge length in those reference pixels. Use a common divisor of
        // width/height (GCD(1920, 1080) = 120 -> 16 x 9 tiles) for a perfect fit.
        _TileSize ("Tile Size (Pixels)", Float) = 120

        // 0: 45 deg from bottom-left   1: 45 deg from top-left
        // 2: 45 deg from bottom-right  3: 45 deg from top-right
        // 4: left -> right             5: right -> left
        // 6: bottom -> top             7: top -> bottom
        // 8: random order
        [IntRange] _Pattern ("Wipe Pattern", Range(0, 8)) = 0
        // 0: shrink, 1: alpha fade, 2: shrink + fade
        [IntRange] _AnimMode ("Tile Anim Mode", Range(0, 2)) = 0
        // 0: square, 1: diamond (45 deg rotated square), 2: hexagon
        [IntRange] _Shape ("Tile Shape", Range(0, 2)) = 0

        // 0 = fully covered, 1 = fully cleared. Animate in either direction.
        _Progress ("Progress", Range(0, 1)) = 0
        // Fraction of the sweep in which neighbouring tiles overlap their animation.
        _Span ("Tile Overlap Span", Range(0.01, 1)) = 0.2
        // Randomizes per-tile start time a bit so edges are not perfectly straight.
        _Jitter ("Pattern Jitter", Range(0, 1)) = 0.2

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ _USE_TEXB
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_TexB);    SAMPLER(sampler_TexB);

            // Keep every material property in this single CBUFFER for SRP Batcher compatibility.
            CBUFFER_START(UnityPerMaterial)
                half4  _Color;
                float4 _TargetResolution;
                float  _TileSize;
                float  _Pattern;
                float  _AnimMode;
                float  _Shape;
                float  _Progress;
                float  _Span;
                float  _Jitter;
                float4 _MainTex_ST;
            CBUFFER_END

            // Per-renderer values pushed by the UGUI CanvasRenderer; must live outside UnityPerMaterial.
            float4 _ClipRect;

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
                float2 canvasPos  : TEXCOORD1; // canvas-space position for RectMask2D clipping
                float4 grid       : TEXCOORD2; // xy: tile count (cols, rows), zw: 1 / count
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                OUT.uv = v.uv;
                OUT.canvasPos = v.positionOS.xy;
                OUT.color = v.color * _Color;

                // Grid setup in the vertex stage (only 4 vertices for a UGUI quad).
                float tileSize = max(_TileSize, 1.0);
                float2 tileCount = max(round(_TargetResolution.xy / tileSize), float2(1.0, 1.0));
                OUT.grid = float4(tileCount, rcp(tileCount));

                return OUT;
            }

            // 1D hash in [0, 1) - Dave Hoskins style, no textures.
            float Hash12(float2 p)
            {
                float3 p3 = frac(p.xyx * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            // Regular hexagon SDF (flat-top), circumradius r. Extend new tile
            // shapes here as extra SDFs (e.g. rounded box, triangle...).
            float HexagonSDF(float2 p, float r)
            {
                const float3 k = float3(-0.866025404, 0.5, 0.577350269);
                p = abs(p);
                p -= 2.0 * min(dot(k.xy, p), 0.0) * k.xy;
                p -= float2(clamp(p.x, -k.z * r, k.z * r), r);
                return length(p) * sign(p.y);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 grid = IN.grid.xy;
                float2 invGrid = IN.grid.zw;

                // Which tile are we in, and where inside it [0..1].
                float2 gridPos = IN.uv * grid;
                float2 cell = clamp(floor(gridPos), float2(0, 0), grid - 1);
                float2 f = gridPos - cell;

                float h = Hash12(cell);

                // ------------------------------------------------------------------
                // 1. Elimination threshold for this tile. Tiles whose threshold is
                //    below _Progress are (fully or partially) eliminated.
                // ------------------------------------------------------------------
                float t0;
                int pattern = (int)(_Pattern + 0.5);
                if (pattern == 8) // random order: hash directly is the threshold
                {
                    t0 = h;
                }
                else
                {
                    float denom;
                    float fx;
                    float fy;
                    if (pattern <= 3) // 45 degree diagonals
                    {
                        denom = max(grid.x + grid.y - 2.0, 1.0);
                        fx = (pattern == 2 || pattern == 3) ? (grid.x - 1.0 - cell.x) : cell.x;
                        fy = (pattern == 1 || pattern == 3) ? (grid.y - 1.0 - cell.y) : cell.y;
                        t0 = (fx + fy) / denom;
                    }
                    else if (pattern <= 5) // horizontal sweep
                    {
                        denom = max(grid.x - 1.0, 1.0);
                        fx = (pattern == 5) ? (grid.x - 1.0 - cell.x) : cell.x;
                        t0 = fx / denom;
                    }
                    else // vertical sweep
                    {
                        denom = max(grid.y - 1.0, 1.0);
                        fy = (pattern == 7) ? (grid.y - 1.0 - cell.y) : cell.y;
                        t0 = fy / denom;
                    }

                    // Jitter start time by a few tiles for a less mechanical edge.
                    t0 += (h - 0.5) * _Jitter * 3.0 / denom;
                }

                // Clamp thresholds so jitter can never push a tile outside the sweep.
                t0 = clamp(t0, 0.0, 1.0);

                // ------------------------------------------------------------------
                // 2. Per-tile animation state: 0 = shown, 1 = gone (eased).
                //    The sweep is stretched to [0, 1 + _Span] so the slowest tile
                //    (t0 = 1) finishes its animation exactly at _Progress = 1.
                // ------------------------------------------------------------------
                float sweep = _Progress * (1.0 + max(_Span, 1e-3));
                float t = saturate((sweep - t0) / max(_Span, 1e-3));
                t = t * t * (3.0 - 2.0 * t);

                float scale = 1.0;
                float fade = 1.0;
                int animMode = (int)(_AnimMode + 0.5);
                if (animMode == 0) { scale = 1.0 - t; }
                else if (animMode == 1) { fade = 1.0 - t; }
                else { scale = 1.0 - t; fade = 1.0 - t; }
                scale = max(scale, 1e-3);

                // ------------------------------------------------------------------
                // 3. Tile shape via SDF, screen-space derivative anti-aliasing.
                //    local is expressed in unshrunk half-tile space so the shape
                //    (and its texture content) shrinks around the tile center.
                // ------------------------------------------------------------------
                float2 local = (f - 0.5) / scale;

                float d;
                int shape = (int)(_Shape + 0.5);
                if (shape == 1) // diamond (45 deg rotated square)
                {
                    d = (abs(local.x) + abs(local.y) - 0.5) * 0.70710678;
                }
                else if (shape == 2) // hexagon
                {
                    d = HexagonSDF(local, 0.5);
                }
                else // square
                {
                    float2 q = abs(local) - 0.5;
                    d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
                }

                // AA must be measured in cell space. fwidth(d) grows by 1/scale as a tile
                // shrinks, which leaves a faint half-transparent dot at the tile centre after
                // the tile is gone - visible as bright specks against the black cover.
                float pixel = max(fwidth(f.x), fwidth(f.y));
                float aa = max(pixel, 1e-5);
                float dCell = d * scale;

                // Expand the SDF by ~3/4 pixel so neighbouring tiles both stay fully opaque
                // along their shared edge. Without the bleed the seam sits at alpha 0.5 and
                // leaks the underlying scene at grid intersections.
                float bleed = aa * 0.75;
                float shapeAlpha = saturate(0.5 - (dCell - bleed) / aa);

                // A tile that has not started clearing must be perfectly opaque (Progress = 0
                // is the fully black cover); a tile that finished clearing must leave nothing.
                float coverage = lerp(1.0, shapeAlpha * fade, step(1e-5, t));
                coverage *= 1.0 - smoothstep(0.98, 1.0, t);

                #if !defined(_USE_TEXB)
                if (coverage <= 0.001) // cheap early-out: cleared area stays transparent
                {
                    return 0;
                }
                #endif

                // ------------------------------------------------------------------
                // 4. Sampling. Texture A is anchored to the tile's own cell (each
                //    tile shows its slice of the screen), texture B is anchored to
                //    the whole quad (the revealed background).
                // ------------------------------------------------------------------
                float2 texAUV = (cell + 0.5 + clamp(local, -0.5, 0.5)) * invGrid;
                half4 colA = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, texAUV) * IN.color;
                float alphaA = colA.a * coverage;

                half4 result;
                #if defined(_USE_TEXB)
                half4 colB = SAMPLE_TEXTURE2D(_TexB, sampler_TexB, IN.uv) * IN.color;
                result.a = alphaA + colB.a * (1.0 - alphaA);
                result.rgb = colA.rgb * alphaA + colB.rgb * colB.a * (1.0 - alphaA);
                #else
                result.a = alphaA;
                result.rgb = colA.rgb * alphaA;
                #endif

                // ------------------------------------------------------------------
                // 5. UGUI integration: RectMask2D clipping + optional alpha clip.
                //    Output is premultiplied; blending is One OneMinusSrcAlpha.
                // ------------------------------------------------------------------
                #if defined(UNITY_UI_CLIP_RECT)
                {
                    float2 inside = step(_ClipRect.xy, IN.canvasPos) * step(IN.canvasPos, _ClipRect.zw);
                    float clipFactor = inside.x * inside.y;
                    result.rgb *= clipFactor;
                    result.a *= clipFactor;
                }
                #endif

                #if defined(UNITY_UI_ALPHACLIP)
                clip(result.a - 0.001);
                #endif

                return result;
            }
            ENDHLSL
        }
    }

    Fallback "UI/Default"
}
