Shader "Sango/HanPedestrians"
{
    Properties
    {
        _BaseMap("Walk cycles", 2D) = "white" {}
        [HideInInspector] _Speed("Animation time (s)", Float) = 0
        [HideInInspector] _FogClipDisabled("Fog clip disabled", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+50" "DisableBatching"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex WalkVertex
            #pragma fragment WalkFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "../Shader/sango_shaderLib.hlsl"

            struct Walker
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float3 start : POSITION;
                float2 uv : TEXCOORD0;
                float3 destination : TEXCOORD1;
                float4 motion : TEXCOORD2; // 职业行、步速、相位、立绘或脚影
            };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 uv : TEXCOORD0;
                float3 feet : TEXCOORD1;
                float fog : TEXCOORD2;
            };

            Varyings WalkVertex(Walker v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 origin = TransformObjectToWorld(float3(0,0,0));
                float3 start = TransformObjectToWorld(v.start);
                float3 delta = TransformObjectToWorld(v.destination) - start;
                float phase = dot(origin.xz, float2(.117, .063));
                float duration = length(delta) / v.motion.y;
                float cycle = frac(_Speed / (2 * (duration + .62)) + phase + v.motion.z) * 2;
                float dir = cycle < 1 ? 1 : -1;
                float progress = saturate(frac(cycle) * (duration + .62) / max(.01,duration));
                // 每走完一个完整的八帧步态约前进 1.62 个场景单位，抵达端点后停步片刻。
                float frame = progress < 1 ? floor(frac(progress * length(delta) / 1.62) * 8) : 2;
                float t = dir > 0 ? progress : 1 - progress;
                if (v.motion.x == 7)
                {
                    // 与工房、船台的木屑同时落锤。
                    t = 0;
                    dir = 1;
                    frame = floor(frac(_Speed / 1.2 + phase) * 8);
                }
                o.feet = start + delta * t;
                if (v.motion.w < .5)
                {
                    float2 offset = (v.uv - .5) * float2(1.72,1.12);
                    o.pos = TransformWorldToHClip(o.feet + float3(offset.x,0,offset.y));
                    o.uv = float3(v.uv * 2 - 1,0);
                }
                else
                {
                    // 在视图空间展开。脚底锚点不随镜头旋转漂移，左右朝向由行进方向决定。
                    float3 view = TransformWorldToView(o.feet);
                    view.xy += float2(v.uv.x - .5, v.uv.y) * 3.62;
                    o.pos = mul(UNITY_MATRIX_P,float4(view,1));
                    float u = dot(UNITY_MATRIX_V[0].xyz,delta) * dir < 0 ? 1-v.uv.x : v.uv.x;
                    float2 cell = float2(frame,v.motion.x);
                    o.uv = float3((cell + clamp(float2(u,v.uv.y),.016,.984)) / 8, 1);
                }
                o.fog = ComputeFogFactor(o.pos.z);
                return o;
            }

            half4 WalkFragment(Varyings i) : SV_Target
            {
                SangoFogClip(i.feet);
                if (i.uv.z < .5)
                    return half4(.085,.061,.044,.67 * saturate(1 - dot(i.uv.xy,i.uv.xy)));
                half4 col = SAMPLE_TEXTURE2D(_BaseMap, smp_point_clamp, i.uv.xy);
                clip(col.a - .5h);
                return half4(MixFog(col.rgb, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
