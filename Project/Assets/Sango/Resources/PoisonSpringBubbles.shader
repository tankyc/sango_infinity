Shader "Sango/PoisonSpringBubbles"
{
    Properties
    {
        [HideInInspector] _FogClipDisabled("Fog clip disabled", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+10" "DisableBatching"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex BubbleVertex
            #pragma fragment BubbleFragment
            #pragma multi_compile_fog
            #include "../Shader/sango_shaderLib.hlsl"

            struct Attributes
            {
                float3 center : POSITION;
                float2 corner : TEXCOORD0;
                float2 motion : TEXCOORD1;
            };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 center : TEXCOORD0;
                half2 corner : TEXCOORD1;
                half phase : TEXCOORD2;
                half fog : TEXCOORD3;
            };

            Varyings BubbleVertex(Attributes v)
            {
                Varyings o;
                float seed = v.motion.x;
                float size = v.motion.y;
                float3 p = v.center;
                float2 direction;
                sincos(seed * 6.283185, direction.x, direction.y);
                float2 rotated = float2(dot(v.corner, direction), dot(v.corner, float2(-direction.y, direction.x)));
                if (seed < 0)
                {
                    // 一片半透明薄雾贴着水面缓慢舒展，不为每团雾单独创建粒子。
                    float2 drift;
                    sincos(_Time.y * (.65 + .31 * frac(-seed * 5.73)) + seed * 14.1, drift.x, drift.y);
                    p.xz += size * (v.corner * (.36 + drift.x * .04) + drift * .10);
                    p.y += size * (.037 + drift.x * .013);
                    o.pos = TransformWorldToHClip(p);
                    o.corner = rotated;
                    o.phase = -.78 - .57 * drift.y;
                }
                else
                {
                    float variation = frac(seed * 7.13);
                    float age = frac(_Time.y * (.51 + .13 * variation) + seed);
                    // 固定出泡点。竖直升出水面约一个直径就破裂，留一段空档再冒泡。
                    p.xz += size * direction * (.14 + .09 * variation);
                    float rise = saturate(age / .55);
                    p.y += size * lerp(-.012, .055, rise);
                    float radius = size * (.026 + .012 * variation) * lerp(.65, 1, rise);
                    float3 view = TransformWorldToView(p);
                    view.xy += v.corner * radius * (age < .76 ? 1 : 0);
                    o.pos = mul(UNITY_MATRIX_P, float4(view, 1));
                    o.corner = age > .55 ? rotated : v.corner;
                    o.phase = age;
                }
                o.center = v.center;
                o.fog = ComputeFogFactor(o.pos.z);
                return o;
            }

            half4 BubbleFragment(Varyings i) : SV_Target
            {
                SangoFogClip(i.center);
                half2 q = i.corner;
                if (i.phase < 0)
                {
                    half2 wisp = (q - half2(.26h, -.14h)) * half2(1.6h, 2.0h);
                    half2 haze = (q + half2(.22h, -.09h)) * half2(1.37h, 1.55h);
                    half density = .16h * saturate(1 - dot(wisp, wisp)) +
                                   .20h * saturate(1 - dot(haze, haze));
                    return half4(MixFog(half3(.84h, .48h, .99h), i.fog), -i.phase * density);
                }
                half pop = saturate((i.phase - .55h) * 4.76h);
                if (pop > 0)
                {
                    // 泡膜破成几滴向外散开的亮点，沿用原气泡的四边形。
                    half spread = lerp(.28h, .78h, pop);
                    half2 a = q - half2(.93h, .16h) * spread;
                    half2 b = q - half2(-.43h, .68h) * spread;
                    half2 c = q - half2(-.3h, -.92h) * spread;
                    half d = min(dot(a,a), min(dot(b,b) * 1.5h, dot(c,c) * 1.2h));
                    half bits = 1 - smoothstep(.004h, .116h, d);
                    return half4(MixFog(half3(.96h, .73h, 1), i.fog), bits * (1 - pop));
                }
                half r2 = dot(q, q);
                half edge = clamp(fwidth(r2), .035h, .32h);
                half body = 1 - smoothstep(.81h - edge, .81h + edge, r2);
                half rim = smoothstep(.32h, .78h, r2);
                half2 light = (q - half2(-.31h, .38h)) * half2(.82h, 1.22h);
                half glint = 1 - smoothstep(.005h, .065h, dot(light, light));
                half3 color = lerp(half3(.23h, .026h, .44h), half3(.72h, .23h, 1),
                                   saturate(.34h + .35h * q.y + .53h * rim));
                color = lerp(color, half3(.98h, .81h, 1), glint);
                half opacity = body * saturate(.64h + .31h * rim + glint) * smoothstep(0, .12h, i.phase);
                return half4(MixFog(color, i.fog), opacity);
            }
            ENDHLSL
        }
    }
}
