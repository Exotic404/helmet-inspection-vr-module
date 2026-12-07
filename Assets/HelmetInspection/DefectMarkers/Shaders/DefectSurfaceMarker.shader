// Confirmed-defect marker painted on a patch cut from the helmet's own surface.
// UV0 = position in the defect's tangent plane, scaled so the ring sits at radius 1.
// UV1.x = ring width in the same units (keeps a constant ~2.5 mm line on every defect).
// _BaseColor comes from DefectHotspot's MaterialPropertyBlock (green when found).
// _RevealStart (Time.timeSinceLevelLoad) drives a short draw-in sweep and one soft ripple;
// after ~0.6 s the marker is completely static (no blinking, comfortable in VR).
Shader "HelmetInspection/DefectSurfaceMarker"
{
    Properties
    {
        _BaseColor ("Ring Color", Color) = (0.22, 1, 0.48, 0.92)
        _OutlineColor ("Outline Color", Color) = (0.01, 0.04, 0.03, 0.8)
        _FillAlpha ("Inner Tint Alpha", Range(0, 0.5)) = 0.16
        _RevealStart ("Reveal Start Time", Float) = -100
        _RevealDuration ("Reveal Duration", Float) = 0.45
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "DefectMarker"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -2

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _OutlineColor;
                half _FillAlpha;
                float _RevealStart;
                float _RevealDuration;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float width : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.width = max(input.uv1.x, 0.05);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.uv;
                float r = length(uv);
                float aa = max(fwidth(r) * 1.2, 1e-4);
                float elapsed = _Time.y - _RevealStart;
                float t = saturate(elapsed / max(_RevealDuration, 0.01));
                float ease = 1.0 - pow(1.0 - t, 3.0);

                // Clockwise draw-in sweep from 12 o'clock.
                float angle = frac(0.25 - atan2(uv.y, uv.x) / (2.0 * PI));
                float sweep = saturate((ease * 1.02 - angle) / max(aa / max(r, 0.2), 0.004));

                float half_w = input.width * 0.5;
                float d = abs(r - 1.0);
                float core = 1.0 - smoothstep(half_w - aa, half_w + aa, d);
                float outline = 1.0 - smoothstep(half_w * 2.1 - aa, half_w * 2.1 + aa, d);
                float fill = (1.0 - smoothstep(1.0 - half_w - aa, 1.0 - half_w + aa, r)) * _FillAlpha * ease;

                // One soft ripple that expands outward and fades (0.6 s), then nothing moves.
                float rp = saturate(elapsed / 0.6);
                float rippleR = 1.0 + rp * 0.55;
                float ripple = (1.0 - smoothstep(0.0, half_w * 1.5 + aa, abs(r - rippleR))) * (1.0 - rp) * step(0.0, elapsed) * 0.7;

                half3 ringColor = _BaseColor.rgb;
                half alphaOutline = outline * sweep * _OutlineColor.a;
                half3 col = lerp(_OutlineColor.rgb, ringColor, core);
                half a = max(alphaOutline, core * sweep * _BaseColor.a);
                // inner tint and ripple in the ring colour
                col = lerp(ringColor, col, saturate(a / max(a + fill + ripple, 1e-4)));
                a = saturate(a + fill + ripple);
                return half4(col, a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
