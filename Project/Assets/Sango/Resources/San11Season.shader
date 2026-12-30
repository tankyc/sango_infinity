Shader "Sango/San11Season"
{
    Properties { [PerRendererData] _MainTex ("WFTX", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            // Premultiply once. Additive particles leave destination alpha intact.
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct Varyings {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                half additive : TEXCOORD1;
            };
            Varyings vert(float4 position : POSITION, float2 uv : TEXCOORD0,
                          half4 color : COLOR, float2 mode : TEXCOORD1)
            {
                Varyings o;
                // Preserve NDC while restoring each corner's original relative W
                // for perspective-correct UVs on the projected quads.
                o.vertex = UnityObjectToClipPos(position) * mode.y;
                o.uv = uv;
                o.color = color;
                o.additive = mode.x;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half4 c = tex2D(_MainTex, i.uv) * i.color;
                // 442560 MODULATE2X applies to alpha, including the vertex fade.
                half a = saturate(c.a * 2);
                clip(a - 0.004h);
                return half4(c.rgb * a, a * (1 - i.additive));
            }
            ENDCG
        }
    }
}
