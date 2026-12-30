Shader "Sango/San11EffectWorld"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Dst ("Destination", Float) = 10
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha [_Dst], One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex WorldVertex
            #pragma fragment EffectPixel
            #pragma multi_compile_local _ SANGO_CASCADE_FOG
            #pragma target 3.0 SANGO_CASCADE_FOG
            #include "UnityCG.cginc"
            #include "San11Effects.cginc"
            EffectVaryings WorldVertex(float4 p : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                EffectVaryings o = EffectVertex(p, uv, color);
                o.position = UnityObjectToClipPos(p);
                return o;
            }
            ENDCG
        }
    }
}
