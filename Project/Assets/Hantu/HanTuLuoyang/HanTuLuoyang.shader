Shader "Sango/FrontierHanTuLuoyang"
{
    Properties
    {
        _BaseMap ("Surface", 2D) = "white" {}
        _ReliefMap ("Architectural heights", 2D) = "black" {}
        _FlashFactor ("Selection pulse", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_ReliefMap);
            SAMPLER(sampler_ReliefMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float _FlashFactor;
            CBUFFER_END
            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half fog : TEXCOORD2;
                float3 positionOS : TEXCOORD3;
                half3 sunOS : TEXCOORD4;
            };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.positionOS=input.positionOS;
                output.sunOS=TransformWorldToObjectDir(GetMainLight().direction);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fog = ComputeFogFactor(output.positionCS.z);
                return output;
            }
            half Relief(float2 positionXZ)
            {
                return SAMPLE_TEXTURE2D(_ReliefMap,sampler_ReliefMap,(positionXZ+44.0)/88.0).r*24.0h;
            }

            half NearbyCover(float3 pointOS,float3 directionOS,float travel)
            {
                float3 probe=pointOS+directionOS*travel;
                return saturate((Relief(probe.xz)-probe.y-0.42h)*0.75h);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 surface = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half3 n = normalize(input.normalWS);
                Light sun = GetMainLight();
                half direct = saturate(dot(n, sun.direction));
                half sky = saturate(n.y * 0.5h + 0.5h);
                float3 sunOS=input.sunOS;
                float3 pointOS=input.positionOS;
                // The roof overhang and nearby masonry soften the light reaching walls, columns and alleys.
                half overhead=saturate((Relief(pointOS.xz)-pointOS.y-0.38h)*0.43h);
                half contact=NearbyCover(pointOS,sunOS,1.15h)*0.43h+
                    NearbyCover(pointOS,sunOS,3.20h)*0.34h+NearbyCover(pointOS,sunOS,6.10h)*0.23h;
                half3 illumination = (0.51h+sky*0.31h)*(1.0h-overhead*0.24h-contact*0.14h)+
                    direct*sun.color*0.47h*(1.0h-contact*0.85h);
                return half4(MixFog(saturate(surface * illumination * _FlashFactor), input.fog), 1);
            }
            ENDHLSL
        }
    }
}


