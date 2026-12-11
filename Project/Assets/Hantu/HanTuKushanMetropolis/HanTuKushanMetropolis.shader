Shader "Sango/HanTuKushanMetropolis"
{
    Properties
    {
        _SurfaceMaps ("Surface layers", 2DArray) = "" {}
        _FlashFactor ("Selection pulse", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float _FlashFactor;
        CBUFFER_END
        struct DepthAttributes
        {
            float3 positionOS : POSITION;
            float3 normalOS : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        half4 WriteDepth() : SV_TARGET { return 0; }
        ENDHLSL

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D_ARRAY(_SurfaceMaps);
            SAMPLER(sampler_SurfaceMaps);
            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 textureLayer : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                half2 fogAndHeight : TEXCOORD3;
                float4 shadowCoord : TEXCOORD4;
                nointerpolation float textureLayer : TEXCOORD5;
            };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS);
                output.positionWS = positions.positionWS;
                output.positionCS = positions.positionCS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.textureLayer = input.textureLayer.x;
                output.fogAndHeight = half2(ComputeFogFactor(output.positionCS.z), input.positionOS.y);
                output.shadowCoord = GetShadowCoord(positions);
                return output;
            }
            half4 Frag(Varyings input):SV_Target
            {
                half3 albedo = SAMPLE_TEXTURE2D_ARRAY(_SurfaceMaps,sampler_SurfaceMaps,input.uv,input.textureLayer).rgb;
                half3 normal = normalize(input.normalWS);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 shadowCoord = input.shadowCoord;
                #else
                    float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #endif
                Light sun = GetMainLight(shadowCoord);
                half incident = saturate(dot(normal,sun.direction));
                half sky = saturate(normal.y*.50h+.50h);
                half contact = lerp(.83h,1.0h,saturate(.31h*input.fogAndHeight.y+.29h*sky));
                half3 light = (.54h+.23h*sky+sun.color*.44h*incident*sun.shadowAttenuation)*contact;
                return half4(MixFog(saturate(albedo*_FlashFactor*light),input.fogAndHeight.x),1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back
            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment WriteDepth
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            float4 ShadowVertex(DepthAttributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                float3 normal = TransformObjectToWorldNormal(input.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 light = normalize(_LightPosition - positionWS);
                #else
                    float3 light = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS,normal,light));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z,UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z,UNITY_NEAR_CLIP_VALUE);
                #endif
                return positionCS;
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask 0
            Cull Back
            HLSLPROGRAM
            #pragma vertex DepthVertex
            #pragma fragment WriteDepth
            #pragma multi_compile_instancing
            float4 DepthVertex(DepthAttributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return TransformObjectToHClip(input.positionOS);
            }
            ENDHLSL
        }
    }
}
