// INS-01 laser light: additive, unlit, soft-edged strips (laser sheets, projected laser lines,
// the centre glow and the faint aiming guide). Single-pass-instanced stereo safe for Quest.
// TEXCOORD0: x = along the strip (0..1), y = across (0..1), z = falloff sharpness along x (0 = none),
// w = falloff sharpness across (0 = _Sharpness). Vertex colour carries tint and strength (alpha).
Shader "HelmetInspection/Scanner Laser"
{
    Properties
    {
        [HDR] _Color ("Laser Colour", Color) = (0.35, 0.65, 1, 1)
        _Intensity ("Intensity", Range(0, 8)) = 2
        _Sharpness ("Default Edge Sharpness", Range(0.5, 40)) = 8
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Laser"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity;
                half _Sharpness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                o.color = input.color;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float across = i.uv.y * 2.0 - 1.0;
                float sharpY = i.uv.w > 0.0 ? i.uv.w : _Sharpness;
                float f = exp(-sharpY * across * across);
                if (i.uv.z > 0.0)
                {
                    float along = i.uv.x * 2.0 - 1.0;
                    f *= exp(-i.uv.z * along * along);
                }
                // bright white-hot core on sharp strips, coloured halo around it
                half3 core = lerp(_Color.rgb, half3(1, 1, 1), saturate(f * f * f) * saturate(sharpY / 20.0));
                half3 c = core * i.color.rgb * (i.color.a * f * _Intensity);
                return half4(c, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
