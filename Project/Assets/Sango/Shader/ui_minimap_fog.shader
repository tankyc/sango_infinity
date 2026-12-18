Shader "Sango/UI/MinimapFog"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            sampler2D _FogSoftMask, _FogUnexploredTex;
            float4 _FogUnexploredColor, _FogExploredColor;
            float _FogUnexploredTexBlend;
            float _FogEnabled;
            float4 _ClipRect;
            half4 _Color;

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 canvasPos : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.canvasPos = v.vertex.xy;
                o.uv = v.texcoord.xy;
                o.color = v.color * _Color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // MapGrid stores inverted rows and sets bilinear clamp sampling.
                half2 fog = saturate(tex2D(_FogSoftMask, i.uv).rg);
                half3 paper = lerp(_FogUnexploredColor.rgb,
                    tex2D(_FogUnexploredTex, i.uv).rgb, saturate(_FogUnexploredTexBlend));
                half dark = fog.r * (1.0 - fog.g) * _FogExploredColor.a;
                // The second terrain lerp attenuates the first layer.
                half unknown = (1.0 - fog.r) * _FogUnexploredColor.a * (1.0 - dark);
                half alpha = unknown + dark;
                half3 rgb = (paper * unknown + _FogExploredColor.rgb * dark) / max(alpha, 0.0001);
                half4 result = half4(rgb, _FogEnabled > 0.5 ? alpha : 0.0) * i.color;
                #ifdef UNITY_UI_CLIP_RECT
                result.a *= UnityGet2DClipping(i.canvasPos,_ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(result.a-0.001);
                #endif
                return result;
            }
            ENDCG
        }
    }
    Fallback Off
}
