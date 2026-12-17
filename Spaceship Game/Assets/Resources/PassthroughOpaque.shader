// Passthrough (see SpaceWalkControls): makes the whole game image opaque (alpha 1) before the holes around the
// controllers are cut (see "Custom/Passthrough Hole"), so the real room shows only there, nowhere else (not through
// see-through effects). Only the alpha is written; the colors are untouched.
// In Resources, so it is always in the build (loaded by name).
Shader "Custom/Passthrough Opaque"
{
    SubShader
    {
        Tags { "Queue" = "Overlay+40" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        ColorMask A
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
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(0, 0, 0, 1);
            }
            ENDCG
        }
    }
}
