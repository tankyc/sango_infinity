Shader "HanTu/Japan/CastleMobile"
{
    Properties
    {
        _CastleFinishes ("Castle finishes", 2D) = "white" {}
        _FlashFactor ("Selection", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "CastleFinishes.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half _FlashFactor;
            CBUFFER_END
            struct Attributes
            {
                float3 position : POSITION;
                half3 normal : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 finish : TEXCOORD1;
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                half3 color : TEXCOORD0;
                half fog : TEXCOORD1;
                float3 surface : TEXCOORD2;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.position = TransformObjectToHClip(v.position);
                half3 n = TransformObjectToWorldNormal(v.normal);
                Light sun = GetMainLight();
                half3 tone = SRGBToLinear(v.color.rgb);
                half3 lighting = .61h + .25h*saturate(n.y*.5h+.5h) + .41h*sun.color*saturate(dot(n,sun.direction));
                half groundShade = lerp(.77h,1.0h,saturate((v.position.y+1.8h)*.73h));
                o.color = tone*lighting*groundShade*_FlashFactor;
                o.fog = ComputeFogFactor(o.position.z);
                o.surface = float3(v.uv, v.finish.x);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half detail = CastleFinish(i.surface.xy, i.surface.z);
                return half4(MixFog(saturate(i.color*detail),i.fog),1);
            }
            ENDHLSL
        }
    }
}
