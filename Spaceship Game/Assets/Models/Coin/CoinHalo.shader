// Soft glow around a coin: a quad that always faces the camera, with a radial gradient
// from a bright yellow center to an orange edge. Additive, so it only adds light.
Shader "Custom/Coin Halo"
{
    Properties
    {
        [HDR] _InnerColor ("Inner Color", Color) = (1.4, 1.0, 0.35, 1)
        [HDR] _OuterColor ("Outer Color", Color) = (1.0, 0.3, 0.03, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0.8
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            half4 _InnerColor;
            half4 _OuterColor;
            half _Intensity;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Billboard: keep the object's position and size, ignore its rotation, face the camera.
                float scale = length(float3(unity_ObjectToWorld._m00, unity_ObjectToWorld._m10, unity_ObjectToWorld._m20));
                float3 center = UnityObjectToViewPos(float3(0, 0, 0));
                o.pos = mul(UNITY_MATRIX_P, float4(center + float3(v.vertex.xy * scale, 0), 1));
                o.uv = v.uv;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float distance = saturate(length(i.uv - 0.5) * 2); // 0 at the center, 1 at the edge
                float glow = 1 - distance;
                glow *= glow;                                       // Soft falloff
                half3 color = lerp(_OuterColor.rgb, _InnerColor.rgb, glow * glow) * glow * _Intensity;
                return half4(color, 1);
            }
            ENDCG
        }
    }
}
