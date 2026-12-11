Shader "Sango/HanTuNomadTown"
{
    Properties
    {
        _BaseMap ("Felt, timber and earth atlas", 2D) = "white" {}
        _FlashFactor ("Selection pulse", Float) = 1
        [HideInInspector] _ZWrite ("Depth Write", Float) = 1
        [HideInInspector] _DstBlend ("Destination Blend", Float) = 0
        [HideInInspector] _SrcBlend ("Source Blend", Float) = 1
        [HideInInspector] _Ground ("Ground surface", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite [_ZWrite]
            Blend [_SrcBlend] [_DstBlend]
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
                float _FlashFactor;
                float _Ground;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 tile : TEXCOORD1;
                half4 tint : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float2 tile : TEXCOORD2;
                half fog : TEXCOORD3;
                half4 tint : COLOR;
            };
            Varyings Vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = i.uv;
                o.tile = i.tile;
                o.tint = i.tint;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float2 scale = 0.22265625;
                float2 uv = i.tile + 0.013671875 + frac(i.uv) * scale;
                half3 surface = SAMPLE_TEXTURE2D_GRAD(_BaseMap,sampler_BaseMap,
                    uv,ddx(i.uv)*scale,ddy(i.uv)*scale).rgb;
                half3 n = normalize(i.normalWS);
                Light sun = GetMainLight();
                half sunward = saturate(dot(n,sun.direction));
                half sky = saturate(n.y * 0.5h + 0.5h);
                half3 daylight = 0.47h + 0.29h * sky + sunward * sun.color * half3(0.55h,0.49h,0.43h);
                daylight = lerp(daylight, half3(0.96h,0.98h,0.94h), _Ground);
                half3 shaded = saturate(surface * daylight * i.tint.rgb * lerp(_FlashFactor,1.0h,_Ground));
                return half4(MixFog(shaded,i.fog),i.tint.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
