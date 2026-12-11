Shader "Sango/FrontierHanTuSmallCity"
{
    Properties
    {
        _BaseMap ("Surface", 2D) = "white" {}
        _AmbientMap ("Fortress contact shading", 2D) = "white" {}
        _WeatherMap ("Stone staining", 2D) = "gray" {}
        _Masonry ("Stone surface", Float) = 0
        _PalaceTile ("Manor roof", Float) = 0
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
            TEXTURE2D(_AmbientMap); SAMPLER(sampler_AmbientMap);
            TEXTURE2D(_WeatherMap); SAMPLER(sampler_WeatherMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float _FlashFactor;
                float _Masonry;
                float _PalaceTile;
            CBUFFER_END
            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float3 cityPosition : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half fog : TEXCOORD2;
                float3 cityPosition : TEXCOORD3;
            };
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.cityPosition = input.cityPosition + input.normalOS * 0.31;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fog = ComputeFogFactor(output.positionCS.z);
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half3 surface = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                float3 pos = input.cityPosition;
                half3 deposit = SAMPLE_TEXTURE2D(_WeatherMap, sampler_WeatherMap,float2((pos.x+pos.z)*0.052, pos.y*0.084+(pos.x-pos.z)*0.014)).rgb;
                half cloud = saturate((deposit.r-0.34h)*3.4h);
                half damp = (1.0h-smoothstep(0.30h+cloud*0.76h,1.23h+cloud*1.90h,pos.y))*lerp(0.40h,0.94h,cloud);
                half runoff = saturate((deposit.g-0.39h)*4.2h) * smoothstep(1.1h,3.2h,pos.y) * (1.0h-smoothstep(3.9h,5.3h,pos.y));
                half patina = saturate((deposit.b-0.36h)*3.3h);
                half3 mineral = lerp(half3(0.86h,0.91h,1.01h),half3(1.06h,1.01h,0.89h),patina);
                mineral *= lerp(half3(1,1,1),half3(0.40h,0.51h,0.46h),damp);
                mineral *= 1.0h-0.14h*runoff;
                surface *= lerp(half3(1,1,1),mineral,_Masonry);
                surface *= lerp(half3(1,1,1),half3(1.065h,0.91h,0.86h),_PalaceTile*smoothstep(5.6h,6.45h,pos.y));
                half3 n = normalize(input.normalWS);
                Light sun = GetMainLight();
                half direct = saturate(dot(n, sun.direction));
                half sky = saturate(n.y * 0.5h + 0.5h);
                half3 illumination = 0.55h + sky * 0.25h + direct * sun.color * 0.43h;
                float2 planar = clamp(input.cityPosition.xz / 30.0 + 0.5, 0.5/96.0, 1.0-0.5/96.0);
                float level = saturate(input.cityPosition.y / 9.6) * 23.0;
                float slice = floor(level);
                half a = SAMPLE_TEXTURE2D(_AmbientMap,sampler_AmbientMap,float2(planar.x,(planar.y+slice)/24.0)).r;
                half b = SAMPLE_TEXTURE2D(_AmbientMap,sampler_AmbientMap,float2(planar.x,(planar.y+min(23.0,slice+1.0))/24.0)).r;
                illumination *= lerp(a,b,frac(level));
                return half4(MixFog(saturate(surface * illumination * _FlashFactor), input.fog), 1);
            }
            ENDHLSL
        }
    }
}

