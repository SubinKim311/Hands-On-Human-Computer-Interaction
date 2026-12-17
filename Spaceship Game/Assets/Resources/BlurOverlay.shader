// Strong blur of the whole view (see BlurOverlay), for menus: drawn in front of the eyes, over everything, it shows
// the camera's image (opaque objects) blurred and slightly darkened. _Strength 0..1 fades it in and widens the blur.
// Needs the camera's opaque texture (BlurOverlay switches it on for its camera).
// In Resources, so it is always in the build (loaded by name).
Shader "Custom/Blur Overlay"
{
    Properties
    {
        _Strength ("Strength", Range(0, 1)) = 1
        _Radius ("Blur radius (part of the view height)", Float) = 0.06
        _Tint ("Tint", Color) = (0.8, 0.85, 0.95, 1)
    }

    SubShader
    {
        Tags { "Queue" = "Overlay+60" "RenderType" = "Transparent" "IgnoreProjector" = "True" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha, Zero One // The image's alpha (passthrough) is left as it is
        ZWrite On // Writes the farthest depth (see frag): what is drawn after it (the hands) is never hidden by the scenery
        ZTest Always
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Strength;
                float _Radius;
                half4 _Tint;
            CBUFFER_END

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = TransformObjectToHClip(v.vertex.xyz);
                return o;
            }

            half4 frag(v2f i, out float depth : SV_Depth) : SV_Target
            {
                // Depth reset to the far plane: the hands, drawn over the blur, are only hidden by themselves (fingers),
                // never by the blurred cockpit (a joystick between the eyes and a hand).
                #if UNITY_REVERSED_Z
                depth = 0;
                #else
                depth = 1;
                #endif
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = GetNormalizedScreenSpaceUV(i.pos);
                float radius = _Radius * (0.3 + 0.7 * _Strength);
                float2 scale = float2(radius * _ScreenParams.y / _ScreenParams.x, radius);

                // Samples on a golden-angle spiral (even disk), lighter toward the edge: a soft, wide blur. The spiral is
                // turned differently on each pixel (noise), so it shows no streaks.
                float turn = 6.2831853 * frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715))));
                const int k_Samples = 40;
                half3 sum = 0;
                half weights = 0;
                [unroll]
                for (int k = 0; k < k_Samples; k++)
                {
                    float t = (k + 0.5) / k_Samples;
                    float angle = k * 2.39996 + turn;
                    float2 offset = float2(cos(angle), sin(angle)) * sqrt(t) * scale;
                    half w = 1.0 - 0.7 * t;
                    sum += SampleSceneColor(saturate(uv + offset)) * w;
                    weights += w;
                }
                half3 color = sum / weights * _Tint.rgb;
                return half4(color, saturate(_Strength * 2.5));
            }
            ENDHLSL
        }
    }
}
