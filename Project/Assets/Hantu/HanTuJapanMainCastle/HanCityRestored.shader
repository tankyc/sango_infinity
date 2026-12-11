Shader "HanTu/City/RestoredSurface"
{
    Properties
    {
        _BaseMap("Original city texture",2D)="white" {}
        _Tone("Material tone",Vector)=(1,1,1,0)
        _Chroma("Pigment",Vector)=(1,1,1,0)
        _CastleFinishes("Architectural atlas",2D)="white" {}
        _CityGroundShade("Courtyard shade",2D)="white" {}
        _StoneSurface("Masonry weathering",Range(0,1))=0
        _Glaze("Tile glaze",Range(0,1))=0
        _Cutout("Alpha cutout",Range(0,1))=0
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
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma shader_feature_local _ HANTU_CITY_MOBILE
            #pragma shader_feature_local _ HANTU_CITY_MASS
            #pragma shader_feature_local _ HANTU_CITY_ATLAS
            #pragma shader_feature_local _ HANTU_GATE_PATINA
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "./CastleFinishes.hlsl"

            #ifdef HANTU_GATE_PATINA
                #include "../HanTuGateRefine/GateWeathering.hlsl"
            #endif
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_CityGroundShade);
            SAMPLER(sampler_CityGroundShade);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _Tone;
                half4 _Chroma;
                half _Glaze;
                half _Cutout;
                half _FlashFactor;
                half _StoneSurface;
            CBUFFER_END
            struct Attributes
            {
                float3 position : POSITION;
                half3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                half2 finish : TEXCOORD1;
                half4 color : COLOR;
                float4 occlusion : TEXCOORD2;
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 lightAndFog : TEXCOORD1;
                float4 shade : TEXCOORD4;
                half4 finish : TEXCOORD5;
                #ifdef HANTU_GATE_PATINA
                    float3 gatePosition : TEXCOORD6;
                #endif
                #ifndef HANTU_CITY_MOBILE
                    half3 normal : TEXCOORD2;
                    float3 world : TEXCOORD3;
                #endif
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.position=TransformObjectToHClip(v.position);
                o.uv=TRANSFORM_TEX(v.uv,_BaseMap);
                half3 normal=TransformObjectToWorldNormal(v.normal);
                Light sun=GetMainLight();
                half sky=saturate(normal.y*.50h+.50h);
                half direct=saturate(dot(normal,sun.direction));
                half baseShade=lerp(.89h,1.0h,saturate(v.position.y*.42h+sky*.33h));
                #ifdef HANTU_CITY_MASS
                    o.lightAndFog=half4((half3(.38h,.412h,.447h)+sky*.15h+direct*.62h*sun.color)*baseShade,ComputeFogFactor(o.position.z));
                #else
                    o.lightAndFog=half4((.53h+sky*.30h+direct*.32h*sun.color)*baseShade,ComputeFogFactor(o.position.z));
                #endif
                o.shade=v.occlusion;
                o.finish=half4(v.color.rgb,v.finish.x);
                #ifdef HANTU_GATE_PATINA
                    o.gatePosition=v.position;
                #endif
                #ifndef HANTU_CITY_MOBILE
                    o.normal=normal;
                    o.world=TransformObjectToWorld(v.position);
                #endif
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                #ifdef HANTU_CITY_ATLAS
                    half material=CastleFinish(i.uv,i.finish.a);
                    half4 surface=half4(SRGBToLinear(i.finish.rgb)*material,1);
                #else
                    half4 surface=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv);
                #endif
                #if defined(HANTU_GATE_PATINA) && defined(HANTU_CITY_ATLAS)
                    float3 painted=LinearToSRGB(surface.rgb);
                    if (i.finish.a < .5h || abs(i.finish.a - 3.0h) < .5h)
                        painted=GateStoneWeather(painted,i.gatePosition);
                    else if (abs(i.finish.a - 1.0h) < .5h || i.finish.a > 6.5h)
                        painted=GateTileWeather(painted,i.gatePosition);
                    else if (abs(i.finish.a - 2.0h) < .5h)
                        painted=GateWoodWeather(painted,i.gatePosition);
                    surface.rgb=SRGBToLinear(painted);
                #endif
                clip(surface.a-_Cutout);
                half value=dot(surface.rgb,half3(.2126h,.7152h,.0722h));
                half3 pigment=lerp(surface.rgb,value*_Chroma.rgb,_Chroma.a);
                half3 color=pigment*_Tone.rgb*i.lightAndFog.rgb;
                #ifdef HANTU_CITY_MASS
                    half groundShade=SAMPLE_TEXTURE2D(_CityGroundShade,sampler_CityGroundShade,i.shade.xy).r;
                    half contact=lerp(1.0h,groundShade,i.shade.w);
                    half wallFoot=1.0h-.14h*_StoneSurface*i.shade.w;
                    color*=lerp(.52h,1.0h,i.shade.z)*contact*wallFoot;
                #endif
                #ifndef HANTU_CITY_MOBILE
                    Light sun=GetMainLight();
                    half3 view=SafeNormalize(GetWorldSpaceViewDir(i.world));
                    half3 halfway=SafeNormalize(view+sun.direction);
                    half sheen=pow(saturate(dot(normalize(i.normal),halfway)),18.0h);
                    color+=sheen*_Glaze*sun.color*.042h;
                #endif
                return half4(MixFog(saturate(color*_FlashFactor),i.lightAndFog.w),1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "SHADOWCASTER"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _Tone;
                half4 _Chroma;
                half _Glaze;
                half _Cutout;
                half _FlashFactor;
                half _StoneSurface;
            CBUFFER_END
            struct ShadowVaryings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
            };
            ShadowVaryings ShadowVert(float3 position : POSITION,float3 normal : NORMAL,float2 uv : TEXCOORD0)
            {
                ShadowVaryings o;
                o.position=TransformWorldToHClip(ApplyShadowBias(TransformObjectToWorld(position),
                    TransformObjectToWorldNormal(normal),_LightDirection));
                #if UNITY_REVERSED_Z
                    o.position.z=min(o.position.z,o.position.w*UNITY_NEAR_CLIP_VALUE);
                #else
                    o.position.z=max(o.position.z,o.position.w*UNITY_NEAR_CLIP_VALUE);
                #endif
                o.uv=TRANSFORM_TEX(uv,_BaseMap);
                return o;
            }
            half4 ShadowFrag(ShadowVaryings i) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).a-_Cutout);
                return 0;
            }
            ENDHLSL
        }
    }
}
