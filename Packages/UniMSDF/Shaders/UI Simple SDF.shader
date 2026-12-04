// Modified from Unity built-in shader source. Copyright (c) 2016 Unity Technologies. MIT license
// And shader from MSDF fonts - Merlin, MIT license

Shader "UI/Simple SDF" {
    Properties {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)

        [Header(MSDF Settings)]
        [KeywordEnum(SDF, PSDF, MSDF, MTSDF)] _Mode ("Mode", Int) = 2
        _PixelRange ("Pixel Range", Float) = 4.0

        [Header(Stencil Settings)]
        [Enum(UnityEngine.Rendering.CompareFunction)] _StencilComp ("Comparison Mode", Int) = 8
        [IntRange] _Stencil ("ID", Range(0, 255)) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilOp ("Operation", Int) = 0
        [IntRange] _StencilWriteMask ("Write Mask", Range(0, 255)) = 255
        [IntRange] _StencilReadMask ("Read Mask", Range(0, 255)) = 255

        _ColorMask ("Color Mask", Float) = 15

        [Header(Render Pipeline Settings)]
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Int) = 0
    }

    SubShader {
        Tags {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent" 
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull [_Cull]
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass {
            Name "SDF"
            CGPROGRAM
                #pragma vertex vert
                #pragma fragment frag
                #pragma target 2.0

                #include "UnityCG.cginc"
                #include "UnityUI.cginc"

                #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
                #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
                #pragma multi_compile_local _ _MODE_SDF _MODE_PSDF _MODE_MSDF _MODE_MTSDF

                struct appdata_t {
                    float4 vertex : POSITION;
                    float4 color : COLOR;
                    float2 texcoord : TEXCOORD0;
                    UNITY_VERTEX_INPUT_INSTANCE_ID
                };

                struct v2f {
                    float4 vertex : SV_POSITION;
                    fixed4 color : COLOR;
                    float2 texcoord : TEXCOORD0;
                    float4 worldPosition : TEXCOORD1;
                    UNITY_VERTEX_OUTPUT_STEREO
                };

                sampler2D _MainTex;
                half4 _Color;
                fixed4 _TextureSampleAdd;
                float4 _ClipRect;
                float4 _MainTex_ST;
                float4 _MainTex_TexelSize;
                float _PixelRange;

                float median(float3 color) {
                    return max(min(color.r, color.g), min(max(color.r, color.g), color.b));
                }

                v2f vert(appdata_t v) {
                    v2f OUT;
                    UNITY_SETUP_INSTANCE_ID(v);
                    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                    OUT.worldPosition = v.vertex;
                    OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                    OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                    OUT.color = v.color * _Color;
                    return OUT;
                }

                half4 frag(v2f IN) : SV_Target {
                    half4 color = tex2D(_MainTex, IN.texcoord);

                    #if defined(_MODE_SDF) || defined(_MODE_PSDF) || defined(_MODE_MSDF) || defined(_MODE_MTSDF)
                        float value = -0.5;
                        #if defined(_MODE_SDF) || defined(_MODE_PSDF)
                            value += color.r;
                        #elif defined(_MODE_MSDF) || defined(_MODE_MTSDF)
                            value += median(color.rgb);
                        #endif
                        value = mad(value, max(dot(_PixelRange * _MainTex_TexelSize.xy, 0.5 / fwidth(IN.texcoord)), 1), 0.5);
                        color = half4(1, 1, 1, saturate(value));
                    #endif

                    color += _TextureSampleAdd;
                    color *= IN.color;

                    #ifdef UNITY_UI_CLIP_RECT
                        color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                    #endif

                    #ifdef UNITY_UI_ALPHACLIP
                        clip(color.a - 0.001);
                    #endif

                    return color;
                }
            ENDCG
        }
    }
}