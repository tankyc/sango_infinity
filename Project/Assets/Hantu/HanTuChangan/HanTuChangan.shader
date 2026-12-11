Shader "Sango/FrontierHanTuChangan"
{
    Properties
    {
        _BaseMap ("Surface", 2D) = "white" {}
        _AmbientMap ("City contact shading", 2D) = "white" {}
        _DiffuseFill ("Diffuse light", Range(0.5,1.5)) = 1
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
            TEXTURE2D(_AmbientMap);
            SAMPLER(sampler_AmbientMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float _FlashFactor;
                float _DiffuseFill;
            CBUFFER_END
            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float3 cityPosition : TEXCOORD1;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half fog : TEXCOORD2;
                float3 positionOS : TEXCOORD3;
                half bakedLight : TEXCOORD4;
            };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.positionOS=input.cityPosition;
                output.bakedLight=input.color.r;
                output.fog = ComputeFogFactor(output.positionCS.z);
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half3 surface = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half3 n = normalize(input.normalWS);
                Light sun = GetMainLight();
                half direct = saturate(dot(n, sun.direction));
                half sky = saturate(n.y * 0.5h + 0.5h);
                half3 illumination = 0.65h + sky * 0.21h + direct * sun.color * 0.30h;
                half contact = SAMPLE_TEXTURE2D(_AmbientMap,sampler_AmbientMap,input.positionOS.xz/90.0+0.5).r;
                half cavity=lerp(contact,1.0h,smoothstep(1.15h,3.3h,input.positionOS.y));
                illumination *= _DiffuseFill * lerp(0.13h,1.0h,input.bakedLight) * lerp(0.18h,1.0h,cavity);
                return half4(MixFog(saturate(surface * illumination * _FlashFactor), input.fog), 1);
            }
            ENDHLSL
        }
    }
}

