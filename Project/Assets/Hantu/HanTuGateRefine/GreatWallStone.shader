Shader "HanTu/GreatWall/WeatheredStone"
{
    Properties
    {
        _FlashFactor("Selection", Float) = 1
        [Normal] _StoneNormal("Weathered stone normal", 2D) = "bump" {}
        _StoneNormalStrength("Stone relief", Range(0,2)) = 0.95
        _StoneNormalTiling("Stone relief tiling", Float) = 0.78
        _MasonryWarmth("Masonry warmth", Range(0,1)) = 0.15
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "./GateWeathering.hlsl"

            TEXTURE2D(_StoneNormal);
            SAMPLER(sampler_StoneNormal);
            CBUFFER_START(UnityPerMaterial)
                float _FlashFactor;
                float _StoneNormalStrength;
                float _StoneNormalTiling;
                float _MasonryWarmth;
            CBUFFER_END

            struct Attributes
            {
                float3 position : POSITION;
                half3 normal : NORMAL;
                half4 color : COLOR;
                float2 dressed : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 clipPosition : SV_POSITION;
                float3 local : TEXCOORD0;
                half3 localNormal : TEXCOORD1;
                half4 tone : TEXCOORD2;
                half fog : TEXCOORD3;
                float patchShift : TEXCOORD4;
                float deck : TEXCOORD5;
                float3 world : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_TRANSFER_INSTANCE_ID(v,o);
                o.clipPosition = TransformObjectToHClip(v.position);
                o.local = v.position;
                o.localNormal = v.normal;
                o.world = TransformObjectToWorld(v.position);
                o.tone = half4(v.color.rgb, v.dressed.x);
                o.fog = ComputeFogFactor(o.clipPosition.z);
                o.patchShift = GateWeatherHash(floor(TransformObjectToWorld(float3(0, 0, 0)).xz * .12));
                o.deck = v.dressed.y;
                return o;
            }

            float3 WallStone(float3 pos, float shift, float deck)
            {
                float3 normal = abs(normalize(cross(ddx(pos), ddy(pos))));
                float along = normal.x > normal.z ? pos.z : pos.x;
                float2 face = float2(along, pos.y);
                float vertical = 1 - smoothstep(.30, .86, normal.y);
                float tallCourse = 1 - smoothstep(1.06, 1.52, pos.y);
                float rowStep = pos.y < 1.30 ? .68 : .57;
                float rowHeight = pos.y < 1.30 ? pos.y : pos.y - 1.30;
                float row = floor(rowHeight / rowStep);
                float stretch = lerp(1.27, 1.83, GateWeatherHash(float2(row, shift + .38)));
                float2 tile = float2(along / stretch + .50 * fmod(row, 2) + .13 * shift, rowHeight / rowStep);
                tile += .043 * (GateWeatherNoise(face * float2(3.15, 4.27)) - .5);
                float2 distance = min(frac(tile), 1 - frac(tile));
                float2 feather = clamp(fwidth(tile), .014, .26);
                float joint = 1 - min(smoothstep(.012, .026 + feather.x, distance.x),
                                      smoothstep(.018, .027 + feather.y, distance.y));
                joint *= 1 - smoothstep(.16, .46, max(feather.x, feather.y));

                float weather = GateWeatherNoise(face * float2(.41, .56) + shift * 2.19);
                float block = GateWeatherHash(floor(tile) + shift * 17.3);
                float repair = smoothstep(.71, .89, weather) * smoothstep(.65, .88, block);
                float3 stone = GateStonePalette(_MasonryWarmth, tallCourse * .89);
                stone += (shift - .50) * .027;
                stone += (block-.5)*.064 + (weather-.5)*.091 + repair * float3(.051,.038,.013);
                stone *= 1 - vertical * joint * lerp(.11, .27, weather);
                stone += .026 * (1 - smoothstep(.05, .12, distance.y)) * (1 - joint) * vertical;
                float sill = 1 - smoothstep(.05,.12,abs(pos.y - (deck - .47)));
                stone += .036 * sill * vertical;
                float underSill = 1 - smoothstep(.035,.11,abs(pos.y - (deck - .57)));
                stone -= .039 * underSill * vertical;

                float isTower = step(9.8, deck);
                float atEdge = smoothstep(2.64, 3.09, abs(along + (normal.x > normal.z ? .44 : -.14)));
                stone += .027 * atEdge * vertical * isTower * lerp(.25, 1, abs(fmod(row, 2)));
                float windowAlong = abs(abs(along + (normal.x > normal.z ? .44 : -.14)) - 1.03);
                float windowHeight = abs(pos.y - (deck - 1.48));
                float recess = (1 - smoothstep(.075, .135, windowAlong)) * (1 - smoothstep(.32, .39, windowHeight));
                stone = lerp(stone, float3(.17,.169,.152), recess * vertical * isTower * .63);
                float3 tread = GateStonePalette(_MasonryWarmth, .32) * float3(.93,.94,.90) + (weather-.5) * .074;
                return lerp(tread, stone, vertical);
            }

            float3 WallReliefNormal(float3 position, float3 surfaceNormal, float shift)
            {
                float3 normal = normalize(surfaceNormal);
                float3 blend = pow(abs(normal), 5.0);
                blend /= max(dot(blend, float3(1, 1, 1)), .001);
                float3 uv = position * _StoneNormalTiling + shift * float3(.37, .51, .29);
                float2 onX = UnpackNormalScale(SAMPLE_TEXTURE2D(_StoneNormal, sampler_StoneNormal, uv.zy), _StoneNormalStrength).xy;
                float2 onY = UnpackNormalScale(SAMPLE_TEXTURE2D(_StoneNormal, sampler_StoneNormal, uv.xz), _StoneNormalStrength).xy;
                float2 onZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_StoneNormal, sampler_StoneNormal, uv.xy), _StoneNormalStrength).xy;
                float3 slope = float3(0, onX.y, onX.x) * blend.x +
                               float3(onY.x, 0, onY.y) * blend.y +
                               float3(onZ.x, onZ.y, 0) * blend.z;
                slope -= normal * dot(slope, normal);
                return TransformObjectToWorldNormal(normalize(normal + slope));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float3 rough = WallStone(i.local, i.patchShift, i.deck);
                float3 normal = abs(normalize(cross(ddx(i.local), ddy(i.local))));
                float upward = smoothstep(.34, .86, normal.y);
                float3 oldStone = rough * lerp(float3(.90,.90,.90), float3(.72,.70,.64), upward);
                float3 dressedStone = i.tone.rgb * lerp(float3(.88,.87,.84), float3(.61,.59,.52), upward);
                float3 painted = lerp(oldStone, dressedStone, saturate(i.tone.a));
                float2 gritUV = normal.y > .52 ? i.local.xz :
                    float2(normal.x > normal.z ? i.local.z : i.local.x, i.local.y);
                float pixelPitch = max(fwidth(gritUV.x), fwidth(gritUV.y));
                float fineStone = GateWeatherHash(floor(gritUV * 24.0));
                float chips = GateWeatherNoise(gritUV * 7.4);
                float pore = 1 - smoothstep(.02, .20, fineStone);
                painted += (chips - .5) * .058 * (1 - smoothstep(.067, .19, pixelPitch));
                painted -= pore * .067 * (1 - smoothstep(.024, .064, pixelPitch));
                float3 stone = GateStoneWeather(painted, i.local);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    stone = SRGBToLinear(stone);
                #endif
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half3 relieved = WallReliefNormal(i.local, i.localNormal, i.patchShift);
                half diffuse = saturate(dot(relieved, sun.direction));
                half3 day = .78h + .28h * diffuse * max(.32h, sun.shadowAttenuation) * sun.color;
                return half4(MixFog(stone * day * _FlashFactor, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
