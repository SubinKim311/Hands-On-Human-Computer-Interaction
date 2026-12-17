// Soft glow around a mesh: a smoothed copy of the mesh (see ControlsTutorial), inflated by _Grow meters along its
// normals and drawn from the inside (back faces), so only the area around the real mesh shows.
// The glow is brightest against the mesh and fades out smoothly toward the outer edge of the shell.
// Max blending: where glows overlap they don't add up, so no visible seams.
Shader "Custom/Lever Glow"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1, 0.8, 0.2, 1)
        _Intensity ("Intensity", Range(0, 4)) = 1
        _Grow ("Grow (meters)", Float) = 0.015
        _Falloff ("Falloff", Range(0.5, 8)) = 2
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        BlendOp Max
        Blend One One
        ZWrite Off
        Cull Front

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            half4 _Color;
            half _Intensity;
            float _Grow;
            half _Falloff;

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

                float3 normal = normalize(UnityObjectToWorldNormal(v.normal));
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz + normal * _Grow;
                o.pos = UnityWorldToClipPos(worldPos);
                o.worldNormal = normal;
                o.worldPos = worldPos;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                // Back faces: the more the surface faces away from the eye, the closer it is to the mesh.
                // At the shell's outline it is seen edge-on, and the glow fades to nothing.
                float3 toEye = normalize(_WorldSpaceCameraPos - i.worldPos);
                half glow = pow(saturate(-dot(normalize(i.worldNormal), toEye)), _Falloff);
                return half4(_Color.rgb * _Intensity * glow, 1);
            }
            ENDCG
        }
    }
}
