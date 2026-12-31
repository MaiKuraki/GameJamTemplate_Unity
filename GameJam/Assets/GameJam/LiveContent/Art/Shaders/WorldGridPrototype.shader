// WorldGrid/Prototype - world-space projected prototype grid material.
//
// Why world space:
//   UVs come from world position instead of mesh UVs. Scaling a Cube (even
//   non-uniformly) changes the object, NOT the grid density. A 1m cell stays
//   1m anywhere in the level, and adjacent objects line up automatically.
//
// Performance / batching:
//   - Default path = dominant-axis projection, ONE texture fetch per pixel.
//   - _TRIPLANAR keyword   = 3 fetches + blend, for rotated / angled surfaces.
//   - _LIGHTING keyword    = main-light lambert with shadow attenuation + SH ambient.
//   - All material values live in ONE UnityPerMaterial CBUFFER, identical in
//     every pass, so URP SRP Batcher can batch objects per material.
//   - GPU instancing enabled; fog enabled; no additional-light loop.
//
// Units:
//   worldMetersPerTexture = _CellSize * _CellsPerTexture
//   e.g. an 8x8 grid texture; with _CellSize=1 the image covers
//        8m, so every printed cell = 1m. A 2x2 checker texture with
//        _CellSize=1 covers 2m, each checker tile = 1m.
//
// Property tips (ShaderLab has no tooltip attribute - read these instead):
//   _MainTex          Grid texture. UV comes from world position, not mesh UVs.
//   _Tint             Color multiplier on top of the texture.
//   _CellSize         World size of one printed cell in meters (1 = 1m, 0.5 = 0.5m).
//   _CellsPerTexture  Cells along one axis of the image. 8 for an 8x8 grid,
//                     2 for a 2x2 checker. CellSize x this = meters per image.
//   _GridOffset       Shifts the world grid in meters to align with level geometry.
//   _Triplanar        OFF = 1 sample on dominant axis (mobile friendly).
//                     ON  = 3 samples blended by normal, for slopes and curved surfaces.
//   _BlendSharpness   Only active when _Triplanar is ON. Low = smooth but ghosting,
//                     high = crisp grid but harder transitions. Recommended 4-8.
//   _Lighting         Adds main light with shadow attenuation + ambient shading. OFF = flat prototype look.
Shader "WorldGrid/Prototype"
{
    Properties
    {
        [Header(Texture)]
        [NoScaleOffset] _MainTex ("Grid Texture", 2D) = "white" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)

        [Header(Grid Scale)]
        _CellSize ("Cell Size (meters)", Float) = 1
        _CellsPerTexture ("Cells Per Texture (axis)", Float) = 8
        _GridOffset ("Grid Offset (meters)", Vector) = (0, 0, 0, 0)

        [Header(Advanced)]
        [Toggle(_TRIPLANAR)] _Triplanar ("Triplanar (3 taps)", Float) = 0
        _BlendSharpness ("Triplanar Sharpness", Range(1, 8)) = 4
        [Toggle(_LIGHTING)] _Lighting ("Receive Lighting & Shadows", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }
        LOD 100

        // ------------------------------------------------------------------
        // Forward pass
        // ------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _TRIPLANAR
            #pragma shader_feature_local _LIGHTING
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #if defined(_LIGHTING)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #endif

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            // Keep exactly this layout in EVERY pass for SRP Batcher.
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _CellSize;
                float _CellsPerTexture;
                float4 _GridOffset;
                float _Triplanar;
                float _BlendSharpness;
                float _Lighting;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half fogFactor : TEXCOORD2;
            #if defined(_LIGHTING) && defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                float4 shadowCoord : TEXCOORD3;
            #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs positionInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = positionInputs.positionCS;
                OUT.positionWS = positionInputs.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
            #if defined(_LIGHTING) && defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                OUT.shadowCoord = GetShadowCoord(positionInputs);
            #endif
                return OUT;
            }

            half4 SampleGrid(float3 positionWS, half3 normalWS)
            {
                float cellsPerAxis = max(_CellsPerTexture, 1.0);
                float cellSize = max(_CellSize, 0.001);
                float metersPerTexture = cellSize * cellsPerAxis;
                float3 p = (positionWS + _GridOffset.xyz) / metersPerTexture;

                #if defined(_TRIPLANAR)
                    half3 w = pow(abs(normalWS), half3(_BlendSharpness, _BlendSharpness, _BlendSharpness));
                    w /= max(dot(w, half3(1, 1, 1)), 1e-4h);
                    half4 cx = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p.zy);
                    half4 cy = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p.xz);
                    half4 cz = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p.xy);
                    return cx * w.x + cy * w.y + cz * w.z;
                #else
                    half3 an = abs(normalWS);
                    float2 uv;
                    if (an.y >= an.x && an.y >= an.z)      uv = p.xz; // floor / ceiling
                    else if (an.x >= an.z)                  uv = p.zy; // +/-X wall
                    else                                    uv = p.xy; // +/-Z wall
                    return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
                #endif
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                half3 normalWS = normalize(IN.normalWS);

                half4 texel = SampleGrid(IN.positionWS, normalWS);
                half4 color = texel * _Tint;

                #if defined(_LIGHTING)
                    // Shadow coord follows URP Lit: per-pixel cascade lookup on most platforms (interpolating
                    // cascade-specific coords across large floor quads corrupts coordinates across splits).
                    #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                        float4 shadowCoord = IN.shadowCoord;
                    #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                        float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                    #else
                        float4 shadowCoord = float4(0, 0, 0, 0);
                    #endif

                    // Main directional light with shadow attenuation (incl. distance fade) + SH ambient.
                    Light mainLight = GetMainLight(shadowCoord, IN.positionWS, half4(1, 0, 0, 0));
                    half ndl = saturate(dot(normalWS, mainLight.direction));
                    half3 ambient = SampleSH(normalWS);
                    color.rgb *= ambient + mainLight.color * ndl * mainLight.shadowAttenuation;
                #endif

                color.rgb = MixFog(color.rgb, IN.fogFactor);
                return color;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Shadow caster: so grid walls / floors cast shadows like normal cubes.
        // CBUFFER is identical to the forward pass (SRP Batcher requirement).
        // ------------------------------------------------------------------
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _CellSize;
                float _CellsPerTexture;
                float4 _GridOffset;
                float _Triplanar;
                float _BlendSharpness;
                float _Lighting;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings ShadowPassVertex(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                half3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                OUT.positionCS = positionCS;
                return OUT;
            }

            half4 ShadowPassFragment(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Unlit"
}
