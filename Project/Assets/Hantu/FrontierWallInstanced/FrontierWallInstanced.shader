Shader "Sango/FrontierWallInstanced"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _StoneAtlas ("Masonry atlas", 2D) = "white" {}
        _WallMaterial ("Great Wall material", Float) = 0
        _AmbientFloor ("Ambient light", Range(0,1)) = 0.66
        _VertexShade ("Baked vertex shade", Range(0,1)) = 0.4
        _FlashFactor ("Selection pulse", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="UniversalForward" }
            ZWrite On
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_StoneAtlas);
            SAMPLER(sampler_StoneAtlas);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float _FlashFactor;
                float _WallMaterial;
                half _AmbientFloor;
                half _VertexShade;
            CBUFFER_END

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half fog : TEXCOORD3;
                float3 positionOS : TEXCOORD4;
                half3 normalOS : TEXCOORD5;
                half4 color : COLOR;
            };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.positionWS = pos.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fog = ComputeFogFactor(pos.positionCS.z);
                output.color = input.color;
                output.positionOS = input.positionOS.xyz;
                output.normalOS = input.normalOS;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half4 texel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                if (_WallMaterial > 0.5)
                {
                    // Map the original wall geometry onto the masonry strip in
                    // the supplied city atlas. The shared atlas adds fine detail.
                    bool sideX = abs(input.normalOS.x) > abs(input.normalOS.z);
                    float2 planarUV = abs(input.normalOS.y) > 0.55
                        ? input.positionOS.xz
                        : float2(sideX ? input.positionOS.z : input.positionOS.x, input.positionOS.y);
                    float2 stoneUV = float2(0.075, 0.522)
                        + frac(planarUV * float2(0.16, 0.34)) * float2(0.36, 0.084);
                    half3 stone = SAMPLE_TEXTURE2D(_StoneAtlas, sampler_StoneAtlas, stoneUV).rgb;
                    half detail = dot(texel.rgb, half3(0.30, 0.59, 0.11));
                    texel.rgb = stone * lerp(0.83, 1.12, detail);
                }
                else
                {
                    clip(texel.a * input.color.a - 0.33);
                }
                half3 normal = normalize(input.normalWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half diffuse = saturate(dot(normal, light.direction));
                half3 lighting = _AmbientFloor
                    + (1 - _AmbientFloor) * diffuse * light.shadowAttenuation * light.color;
                half3 tint = lerp(half3(1, 1, 1), input.color.rgb, _VertexShade);
                return half4(MixFog(texel.rgb * lighting * tint * _FlashFactor, input.fog), 1);
            }
            ENDHLSL
        }
    }
}

