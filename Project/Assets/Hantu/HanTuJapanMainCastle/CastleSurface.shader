Shader "HanTu/Japan/DaimyoCastle"
{
    Properties
    {
        _CastleFinishes ("Castle finishes", 2D) = "white" {}
        _FlashFactor ("Selection", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "CastleFinishes.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _FlashFactor;
            CBUFFER_END

            struct Attributes
            {
                float3 position : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float2 finish : TEXCOORD1;
                half4 color : COLOR;
            };
            struct Varyings
            {
                float4 position : SV_POSITION;
                half3 normal : TEXCOORD0;
                float3 surface : TEXCOORD1;
                half fog : TEXCOORD2;
                half3 color : TEXCOORD3;
                float height : TEXCOORD4;
            };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.position = TransformObjectToHClip(v.position);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.surface = float3(v.uv, v.finish.x);
                o.fog = ComputeFogFactor(o.position.z);
                o.color = v.color.rgb;
                o.height = v.position.y;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half3 normal = normalize(i.normal);
                half pattern = CastleFinish(i.surface.xy, i.surface.z);
                Light sun = GetMainLight();
                half sky = saturate(normal.y*.50h+.50h);
                half direct = saturate(dot(normal,sun.direction));
                half3 light = .63h + .27h*sky + sun.color*direct*.37h;
                half groundShade = lerp(.76h,1.0h,saturate((i.height+1.8h)*.73h));
                half3 baseColor = SRGBToLinear(i.color);
                return half4(MixFog(saturate(baseColor*light*pattern*groundShade*_FlashFactor),i.fog),1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "SHADOWCASTER"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            float4 ShadowVert(float3 position : POSITION, float3 normal : NORMAL) : SV_POSITION
            {
                float4 clip = TransformWorldToHClip(ApplyShadowBias(TransformObjectToWorld(position),
                    TransformObjectToWorldNormal(normal),_LightDirection));
                #if UNITY_REVERSED_Z
                    clip.z = min(clip.z, clip.w * UNITY_NEAR_CLIP_VALUE);
                #else
                    clip.z = max(clip.z, clip.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                return clip;
            }
            half4 ShadowFrag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
