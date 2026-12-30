Shader "Sango/San11Troop"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "white" {}
        _Frame ("Frame", Vector) = (0,0,1,1)
        _Tint ("Tint", Color) = (1,1,1,1)
        _Cutoff ("Cutoff", Float) = 0.38
        _Write ("Depth", Float) = 1
        _Src ("Source", Float) = 1
        _Dst ("Destination", Float) = 0
        [HideInInspector] _FireFade ("Fire intersection distance", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Pass
        {
            Cull Off ZWrite [_Write] Blend [_Src] [_Dst]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local_fragment _ SAN11_SOFT_FIRE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #if defined(SAN11_SOFT_FIRE)
                #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
                float FireEyeDepth(float d)
                {
                    return unity_OrthoParams.w == 0 ? LinearEyeDepth(d, _ZBufferParams) : LinearDepthToEyeDepth(d);
                }
            #endif
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                float _FireFade;
            CBUFFER_END
            UNITY_INSTANCING_BUFFER_START(Troop)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Frame)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
            UNITY_INSTANCING_BUFFER_END(Troop)

            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 tint : COLOR; };
            Output vert(Input input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Output o;
                o.pos = TransformObjectToHClip(input.vertex.xyz);
                float4 uv = UNITY_ACCESS_INSTANCED_PROP(Troop, _Frame);
                o.uv = lerp(uv.xy, uv.zw, input.uv);
                o.tint = UNITY_ACCESS_INSTANCED_PROP(Troop, _Tint);
                return o;
            }
            half4 frag(Output i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv) * i.tint;
                clip(c.a - _Cutoff);
                #if defined(SAN11_SOFT_FIRE)
                    // Only soften intersections with opaque surfaces. Keep ZTest
                    // so smoke and flames behind hills still disappear.
                    float d = SampleSceneDepth(GetNormalizedScreenSpaceUV(i.pos));
                    if (d > 0 && d < 1)
                        c.a *= smoothstep(0, _FireFade, FireEyeDepth(d) - FireEyeDepth(i.pos.z));
                #endif
                return c;
            }
            ENDHLSL
        }
    }
}
