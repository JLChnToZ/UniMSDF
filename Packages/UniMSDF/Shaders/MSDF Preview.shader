Shader "Unlit/MSDF Preview" {
    Properties {
        [NoScaleOffset] _MainTex ("Main Texture", 2D) = "white" {}
        _Color ("Color", Color) = (1 ,1, 1, 1)
        _Threshold ("Threshold", Range(0, 1)) = 0.5
        _Smoothness ("Smoothness", Range(0, 1)) = 0.1
        [KeywordEnum(SDF, PSDF, MSDF, MTSDF)] _Mode ("Mode", Int) = 2
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ _MODE_SDF _MODE_PSDF _MODE_MSDF _MODE_MTSDF

            #include "UnityCG.cginc"

            struct appdata {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            sampler2D _MainTex;
            float4 _Color;
            float _Threshold;
            float _Smoothness;

            float median(float3 color) {
                return max(min(color.r, color.g), min(max(color.r, color.g), color.b));
            }

            v2f vert (appdata v) {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target {
                float value = 0;
                #if defined(_MODE_SDF) || defined(_MODE_PSDF)
                    value = tex2D(_MainTex, i.uv).r;
                #elif defined(_MODE_MSDF) || defined(_MODE_MTSDF)
                    value = median(tex2D(_MainTex, i.uv).rgb);
                #endif
                return _Color * smoothstep(_Threshold - _Smoothness, _Threshold + _Smoothness, value);
            }
            ENDCG
        }
    }
}