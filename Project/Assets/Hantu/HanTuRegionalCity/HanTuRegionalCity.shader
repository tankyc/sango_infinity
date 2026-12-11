Shader "Sango/HanTuRegionalCity"
{
    Properties
    {
        _BaseMap ("Surface", 2D) = "white" {}
        _FlashFactor ("Selection pulse", Float) = 1
        _Glaze ("Roof glaze", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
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
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float _FlashFactor;
                float _Glaze;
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
                float3 positionWS : TEXCOORD2;
                half2 fogAndHeight : TEXCOORD3;
            };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fogAndHeight = half2(ComputeFogFactor(output.positionCS.z), max(0,input.positionOS.y));
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half3 color = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,input.uv).rgb;
                half3 normal = normalize(input.normalWS);
                Light sun = GetMainLight();
                half direct = saturate(dot(normal,sun.direction));
                half sky = saturate(normal.y*.50h+.50h);
                half baseShade = lerp(.76h,1.0h,saturate(input.fogAndHeight.y*.52h+.34h*sky));
                half3 lighting = (.45h+.33h*sky+sun.color*.46h*direct)*baseShade;
                half3 eye = SafeNormalize(GetWorldSpaceViewDir(input.positionWS));
                half sheen = pow(saturate(dot(normal,SafeNormalize(eye+sun.direction))),20);
                half3 albedo = color*lighting+_Glaze*sheen*sun.color*.056h;
                return half4(MixFog(saturate(albedo*_FlashFactor),input.fogAndHeight.x),1);
            }
            ENDHLSL
        }
    }
}
