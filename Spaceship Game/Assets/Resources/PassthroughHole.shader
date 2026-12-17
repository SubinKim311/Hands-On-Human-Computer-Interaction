// Passthrough window (see SpaceWalkControls): with Meta passthrough on, the headset shows the real room wherever the
// game's image is transparent (alpha 0). Drawn on a mesh around each real controller, after everything else and over
// everything (ZTest Always): the image there fades to transparent black toward the middle, so the real controller
// shows through, with a soft edge. Everywhere else the image stays opaque (see "Custom/Passthrough Opaque").
// In Resources, so it is always in the build (loaded by name).
Shader "Custom/Passthrough Hole"
{
    Properties
    {
        _Softness ("Edge softness", Range(0.5, 8)) = 2
    }

    SubShader
    {
        Tags { "Queue" = "Overlay+50" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        // Color: darkened by the hole's opacity (black in the middle). Alpha: the lowest of the two (holes never close).
        BlendOp Add, Min
        Blend Zero SrcAlpha, One One
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            half _Softness;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldNormal : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Seen face-on (middle of the shape): 0 = fully transparent. Seen edge-on (outline): 1 = opaque.
                float3 toEye = normalize(_WorldSpaceCameraPos - i.worldPos);
                half facing = abs(dot(normalize(i.worldNormal), toEye));
                half opacity = 1 - pow(facing, 1 / _Softness);
                return half4(0, 0, 0, saturate(opacity * 1.5));
            }
            ENDCG
        }
    }
}
