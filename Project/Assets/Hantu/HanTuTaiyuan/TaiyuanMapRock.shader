Shader "HanTu/Taiyuan/MapRock"
{
    Properties
    {
        _BaseMap("Survey slope colour",2D)="white" {}
        _SlateGrain("Map slate",2D)="gray" {}
        _CityGroundShade("Contact shade",2D)="white" {}
        _StoneSurface("Stone",Float)=1
        _FlashFactor("Selection",Float)=1
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque"}
        Pass
        {
            Name "FORWARD"
            Tags {"LightMode"="UniversalForward"}
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_SlateGrain);
            SAMPLER(sampler_SlateGrain);
            CBUFFER_START(UnityPerMaterial)
                half _FlashFactor;
            CBUFFER_END
            struct Vertex {float3 pos:POSITION; half3 normal:NORMAL; half4 pigment:COLOR; float2 uv:TEXCOORD0; float4 ao:TEXCOORD2;};
            struct Pixel {float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float3 surface:TEXCOORD1; half3 normal:TEXCOORD2; half3 light:TEXCOORD3; half3 pigment:TEXCOORD4;};
            Pixel Vert(Vertex v)
            {
                Pixel p;
                p.pos=TransformObjectToHClip(v.pos);
                p.uv=v.uv;
                p.surface=v.pos;
                p.pigment=v.pigment.rgb;
                p.normal=v.normal;
                half sun=saturate(dot(TransformObjectToWorldNormal(v.normal),GetMainLight().direction));
                p.light=half3(.90h+.16h*sun,v.ao.z,ComputeFogFactor(p.pos.z));
                return p;
            }
            half4 Frag(Pixel p):SV_Target
            {
                half3 base=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,p.uv).rgb;
                half3 w=pow(max(abs(normalize(p.normal)),.001h),3);
                w/=max(.001h,w.x+w.y+w.z);
                half grain=w.x*SAMPLE_TEXTURE2D(_SlateGrain,sampler_SlateGrain,p.surface.zy*.29).g
                          +w.y*SAMPLE_TEXTURE2D(_SlateGrain,sampler_SlateGrain,p.surface.xz*.23).g
                          +w.z*SAMPLE_TEXTURE2D(_SlateGrain,sampler_SlateGrain,p.surface.xy*.29).g;
                half3 color=SRGBToLinear(lerp(p.pigment,base,.72h))*(.90h+grain*.65h)*p.light.x*lerp(.86h,1.h,p.light.y);
                return half4(MixFog(color*_FlashFactor,p.light.z),1);
            }
            ENDHLSL
        }
        UsePass "HanTu/City/RestoredSurface/SHADOWCASTER"
    }
}
