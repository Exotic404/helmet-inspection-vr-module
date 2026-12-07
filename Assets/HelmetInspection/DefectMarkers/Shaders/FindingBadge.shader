// Numbered finding tag: a rounded, dark, slightly transparent badge with a thin ring-coloured border.
// _Solid = 1 turns it into a flat colour (used for the short leader line).
// Drawn before TextMeshPro (Transparent-10) so the label always sits on top of its badge.
Shader "HelmetInspection/FindingBadge"
{
    Properties
    {
        _FillColor ("Fill", Color) = (0.03, 0.06, 0.07, 0.88)
        _BorderColor ("Border", Color) = (0.22, 1, 0.48, 1)
        _Aspect ("Width / Height", Float) = 2.0
        _Border ("Border (fraction of height)", Float) = 0.08
        _Solid ("Solid Colour", Float) = 0
        _Fade ("Fade", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Badge"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FillColor;
                half4 _BorderColor;
                float _Aspect;
                float _Border;
                float _Solid;
                half _Fade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                if (_Solid > 0.5)
                    return half4(_BorderColor.rgb, _BorderColor.a * input.color.a * _Fade);

                // Rounded-rectangle signed distance in height units.
                float2 p = (input.uv - 0.5) * float2(_Aspect, 1.0);
                float2 halfSize = float2(_Aspect * 0.5, 0.5);
                float radius = 0.45;
                float2 q = abs(p) - (halfSize - radius);
                float dist = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
                float aa = max(fwidth(dist) * 1.2, 1e-4);
                float inside = 1.0 - smoothstep(-aa, aa, dist);
                float border = 1.0 - smoothstep(-aa, aa, abs(dist + _Border * 0.5) - _Border * 0.5);
                half3 col = lerp(_FillColor.rgb, _BorderColor.rgb, border);
                half a = max(inside * _FillColor.a, border * _BorderColor.a);
                return half4(col, a * _Fade);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
