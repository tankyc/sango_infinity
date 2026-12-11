Shader "Sango/HanTuRiverPort"
{
    Properties
    {
        _BaseMap ("Port material atlas", 2D) = "white" {}
        _FlashFactor ("Selection brightness", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="UniversalForward" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float _FlashFactor;
            CBUFFER_END

            struct Vertex
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float2 tile : TEXCOORD1;
                half4 tint : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Surface
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float2 tile : TEXCOORD3;
                half fog : TEXCOORD4;
                half3 tint : COLOR;
            };

            Surface Vert(Vertex input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Surface output;
                VertexPositionInputs position = GetVertexPositionInputs(input.position.xyz);
                output.clip = position.positionCS;
                output.world = position.positionWS;
                output.normal = TransformObjectToWorldNormal(input.normal);
                output.uv = input.uv;
                output.tile = input.tile;
                output.fog = ComputeFogFactor(output.clip.z);
                output.tint = input.tint.rgb;
                return output;
            }

            half4 Frag(Surface input) : SV_Target
            {
                float2 tiled = (input.tile + (4.0 + frac(input.uv) * 248.0) / 256.0) / 4.0;
                float2 dx = ddx(input.uv) * (248.0 / 1024.0);
                float2 dy = ddy(input.uv) * (248.0 / 1024.0);
                half3 albedo = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, tiled, dx, dy).rgb;
                half3 n = normalize(input.normal);
                Light sun = GetMainLight(TransformWorldToShadowCoord(input.world));
                half lambert = saturate(dot(n, sun.direction));
                half openSky = saturate(n.y * 0.5h + 0.5h);
                half3 light = lerp(half3(0.52, 0.54, 0.58), half3(0.78, 0.77, 0.74), openSky);
                light += sun.color * (0.30h * lambert * sun.shadowAttenuation);
                return half4(MixFog(albedo * input.tint * light * _FlashFactor, input.fog), 1);
            }
            ENDHLSL
        }
    }
}
