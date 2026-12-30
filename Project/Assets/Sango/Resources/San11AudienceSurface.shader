Shader "Sango/San11AudienceSurface"
{
    Properties
    {
        [PerRendererData] _MainTex ("Stage", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest [unity_GUIZTestMode]
            // Actors, blackout and fire were blended into a transparent RT.
            // Its RGB already contains the alpha-weighted contributions.
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            sampler2D _MainTex;
            float4 _ClipRect;
            struct Output
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 local : TEXCOORD1;
                half4 color : COLOR;
            };
            Output Vert(float4 position : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Output o;
                o.position = UnityObjectToClipPos(position);
                o.uv = uv;
                o.local = position.xy;
                o.color = color;
                return o;
            }
            half4 Frag(Output i) : SV_Target
            {
                half opacity = i.color.a;
                #ifdef UNITY_UI_CLIP_RECT
                opacity *= UnityGet2DClipping(i.local, _ClipRect);
                #endif
                half4 col = tex2D(_MainTex, i.uv);
                col.rgb *= i.color.rgb;
                return col * opacity;
            }
            ENDCG
        }
    }
}
