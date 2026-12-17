// Menu panels and buttons (see OverlayPanel): a rounded rectangle with a thin border, drawn over everything (and over
// the blur, see "Custom/Blur Overlay"), so a menu is never hidden inside the cockpit.
// In Resources, so it is always in the build (loaded by name).
Shader "Custom/Overlay Panel"
{
    Properties
    {
        _Color ("Color", Color) = (0.02, 0.05, 0.1, 0.85)
        _BorderColor ("Border color", Color) = (1, 0.8, 0.2, 1)
        _Size ("Size in meters (x, y)", Vector) = (0.5, 0.3, 0, 0)
        _Corner ("Corner radius, in meters", Float) = 0.02
        _Border ("Border width, in meters", Float) = 0.003
        _MainTex ("Picture (e.g. a video), tinted by Color", 2D) = "white" {}
        _Arc ("Part shown, clockwise from the top (a progress ring); 1: all", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Overlay+70" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha, Zero One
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

            half4 _Color;
            half4 _BorderColor;
            float4 _Size;
            float _Corner;
            float _Border;
            sampler2D _MainTex;
            float _Arc;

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
                o.uv = v.uv;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Signed distance to the rounded rectangle's edge, in meters (negative inside).
                float2 p = (i.uv - 0.5) * _Size.xy;
                float2 q = abs(p) - (_Size.xy * 0.5 - _Corner);
                float d = length(max(q, 0)) + min(max(q.x, q.y), 0) - _Corner;
                float aa = max(fwidth(d), 1e-5);
                half inside = 1 - smoothstep(-aa, aa, d);
                half border = smoothstep(-_Border - aa, -_Border + aa, d);
                half4 color = lerp(_Color * tex2D(_MainTex, i.uv), _BorderColor, border);
                // Progress ring: only the part from the top, clockwise, up to Arc.
                float turn = atan2(p.x, p.y) / (2 * UNITY_PI);
                half shown = _Arc >= 1 ? 1 : (_Arc <= 0 ? 0 : step(frac(turn + 1), _Arc));
                return half4(color.rgb, color.a * inside * shown);
            }
            ENDCG
        }
    }
}
