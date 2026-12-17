// Light added on top of what is behind (repair halos, the hull piece's welding seam, the hot edge of a hole): a texture
// (white by default) tinted by _Color, whose alpha is the strength. Hidden behind the ship like any object.
// In Resources, so it is always in the build (loaded by name).
Shader "Custom/Repair Glow"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Color (alpha: strength)", Color) = (1, 0.8, 0.2, 1)
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth test (Always: drawn over everything)", Float) = 4
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha One, Zero One // Added light; the image's alpha (passthrough) is left as it is
        ZWrite Off
        ZTest [_ZTest]
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half4 _Color;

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
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                half4 tex = tex2D(_MainTex, i.uv);
                return half4(_Color.rgb * tex.rgb, _Color.a * tex.a);
            }
            ENDCG
        }
    }
}
