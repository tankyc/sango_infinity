Shader "Sango/HanTuGateMasonry"
{
    Properties
    {
        _MasonryWarmth ("Masonry warmth",Range(0,1)) = 0
        _BaseMap ("Finished city albedo", 2D) = "white" {}
        _WallFinish ("Great Wall rammed earth", Float) = 0
        _GateFinish ("Rammed-earth facade on the terrace gate", Float) = 0
        _LinkedWall ("Hide linked wall in map editor", Float) = 0
        _CapStart ("Upper earthen rim", Float) = 1000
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
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ SANGO_EDITOR
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "./GateWeathering.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float _WallFinish;
                float _GateFinish;
                float _MasonryWarmth;
                float _LinkedWall;
                float _CapStart;
                float _FlashFactor;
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
                float3 positionOS : TEXCOORD3;
                half fog : TEXCOORD5;
                half alpha : TEXCOORD6;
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
                output.positionOS = input.positionOS.xyz;
                output.fog = ComputeFogFactor(pos.positionCS.z);
                output.alpha = input.color.a;
                return output;
            }

            float Variation(float2 grid)
            {
                return frac(sin(dot(grid, float2(27.219, 83.287))) * 14328.433);
            }

            float EarthNoise(float2 value)
            {
                float2 cell = floor(value);
                float2 f = frac(value);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Variation(cell), Variation(cell + float2(1, 0)), f.x),
                            lerp(Variation(cell + float2(0, 1)), Variation(cell + float2(1, 1)), f.x), f.y);
            }

            half3 CompactedEarth(float2 face, float height, float coping, float liftVisibility)
            {
                float rolling = EarthNoise(face * float2(0.42, 0.62));
                float brokenEdge = EarthNoise(face * float2(1.03, 0.59));
                float granularCluster = EarthNoise(face * float2(4.10, 5.85));
                float lift = (face.y + 0.24 * rolling + 0.185 * brokenEdge + 0.075 * granularCluster) / 1.02;
                float liftId = floor(lift);
                float course = frac(lift);
                float liftRate = fwidth(lift);
                float nearDetail = 1.0 - smoothstep(0.08, 0.57, liftRate);
                float baseOfLift = 1.0 - smoothstep(0.022, 0.077 + 0.35 * liftRate, course);
                float tampedLayer = smoothstep(0.48, 0.86, course) * (1.0 - smoothstep(0.88, 0.99, course));
                float dryVein = (Variation(float2(liftId, 2.2)) - 0.50) * 0.077;
                float packed = (dryVein - lerp(0.049, 0.100, brokenEdge) * baseOfLift + 0.039 * tampedLayer) * liftVisibility * nearDetail;

                float2 gritCoordinates = face * float2(14.6, 17.3);
                float gritLod = max(fwidth(gritCoordinates.x), fwidth(gritCoordinates.y));
                float fineMask = 1.0 - smoothstep(0.58, 1.65, gritLod);
                float grit = Variation(floor(gritCoordinates));
                float sharpGrit = (smoothstep(0.78, 0.94, grit) * 0.082 - smoothstep(0.89, 0.99, 1 - grit) * 0.097) * fineMask;
                float weather = 0.082 * (rolling - 0.50) + 0.057 * (brokenEdge - 0.50) + 0.056 * (granularCluster - 0.50);
                float runoff = smoothstep(0.60, 0.88, EarthNoise(face * float2(1.52, 0.22)));
                float damp = (1.0 - smoothstep(0.02, 2.25 + 0.85 * rolling, height)) * (0.41 + 0.25 * brokenEdge);

                half3 dryEarth = half3(0.665, 0.560, 0.415)
                    + (packed + weather + sharpGrit - runoff * 0.052);
                half3 dampEarth = half3(0.355, 0.289, 0.206) + (0.031 * brokenEdge + sharpGrit * 0.38);
                half3 capEarth = half3(0.442, 0.382, 0.288) + 0.57 * weather + 0.58 * sharpGrit;
                return lerp(lerp(dryEarth, dampEarth, damp), capEarth, coping);
            }

            half3 Earth(float3 pos)
            {
                float3 faceNormal = abs(normalize(cross(ddx(pos), ddy(pos))));
                float3 blend = pow(faceNormal, 5.0);
                blend /= max(dot(blend, float3(1, 1, 1)), 0.0001);
                half upperRim = smoothstep(_CapStart - 0.17, _CapStart + 0.48, pos.y);
                half coping = 0.45 * upperRim;
                half3 earth = blend.x * CompactedEarth(pos.zy, pos.y, coping, 1.0)
                            + blend.y * CompactedEarth(pos.xz, pos.y, max(0.46, upperRim), 0.0)
                            + blend.z * CompactedEarth(pos.xy, pos.y, coping, 1.0);
                #if defined(UNITY_COLORSPACE_GAMMA)
                return earth;
                #else
                return SRGBToLinear(earth);
                #endif
            }

            half3 GateAlbedo(half3 atlas, float2 uv, float3 pos)
            {
                // Facades are steep faces below the gatehouse eaves. The doorway retains the wood atlas.
                float up = abs(normalize(cross(ddx(pos), ddy(pos))).y);
                float facade = (1 - smoothstep(0.51, 0.82, up)) * (1 - smoothstep(9.9, 11.2, pos.y));
                float door = (1 - smoothstep(2.7, 3.05, abs(pos.z)))
                    * (1 - smoothstep(6.2, 6.7, pos.y)) * (1 - step(0.76, uv.y));
                float towerDeck = smoothstep(21.3, 22.4, abs(pos.z)) * smoothstep(8.75, 9.22, pos.y);
                float roofLine = smoothstep(10.05, 12.0, pos.y);
                float roofSlope = smoothstep(0.26, 0.84, up);
                float luma = dot(atlas, half3(0.2126, 0.7152, 0.0722));
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    luma = LinearToSRGB(luma);
                #endif
                float3 faceNormal = abs(normalize(cross(ddx(pos), ddy(pos))));
                float2 face = float2(faceNormal.x > faceNormal.z ? pos.z : pos.x, pos.y);
                float plinth = 1 - smoothstep(1.30, 1.53, face.y);
                float rowHeight = (face.y < 1.45) ? .73 : .62;
                float courseHeight = (face.y < 1.45) ? face.y : face.y - 1.45;
                float strata = floor(courseHeight / rowHeight);
                float jointWear = EarthNoise(face * float2(2.8, 5.4));
                float stretch = lerp(1.58, 2.32, Variation(float2(strata + plinth * 39, .31)));
                float2 blocks = float2(
                    face.x / stretch + .49 * fmod(strata, 2) + .24 * Variation(float2(strata, .81)),
                    courseHeight / rowHeight);
                blocks += (jointWear - .5) * float2(.046, .034);
                float2 seam = min(frac(blocks), 1 - frac(blocks));
                float2 feather = clamp(fwidth(blocks), .013, .24);
                float mortar = 1 - min(smoothstep(.014, .014 + feather.x, seam.x),
                                       smoothstep(.021, .023 + feather.y, seam.y));
                mortar *= 1 - smoothstep(.24, .86, max(feather.x, feather.y) * 2);
                float weather = EarthNoise(face * float2(.47, .59)) - .5;
                float runoff = smoothstep(.56, .91, EarthNoise(face * float2(1.71, .22)));
                float lightWear = smoothstep(.49, .79, EarthNoise(face * float2(.78, 1.18)));
                float grit = Variation(floor(face * 20.0));
                float gritLod = max(fwidth(face.x), fwidth(face.y));
                float grain = (grit - .5) * .036 * (1 - smoothstep(.022, .072, gritLod));
                float stoneVariation = (Variation(floor(blocks)) - .5) * .083 + weather * .13 + grain;
                float damp = (1 - smoothstep(-.04, 1.11, pos.y)) * (.55 + weather * .29);
                half3 stone = GateStonePalette(_MasonryWarmth, plinth * .91);
                stone += stoneVariation - .073 * damp - .048 * runoff + .041 * lightWear;
                stone *= 1 - mortar * .26;
                stone += .031 * smoothstep(.028, .057, seam.y) * (1 - smoothstep(.065, .110, seam.y));
                float blockRepair = Variation(floor(blocks) + float2(pos.x > 0 ? 3.0 : -3.0, 23.19));
                float repairPatch = smoothstep(.58, .79, EarthNoise(face * float2(.21, .49)));
                float repointed = smoothstep(.70, .93, blockRepair) * repairPatch * (1 - plinth);
                stone = lerp(stone, stone * float3(1.06, 1.01, .94) + .030, repointed * (1 - mortar * .85));
                stone = GateStoneWeather(stone, pos);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                stone = SRGBToLinear(stone);
                #endif
                half3 wall = stone;
                half3 roof = half3(0.273, 0.266, 0.235) + (luma - 0.34) * 0.38;
                half3 trim = half3(0.267, 0.222, 0.167) + (luma - 0.30) * 0.52;
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    roof = SRGBToLinear(roof);
                    trim = SRGBToLinear(trim);
                #endif
                trim = lerp(atlas * 0.94, trim, 0.58);
                wall *= lerp(0.90, 1.08, saturate((luma - 0.11) * 2.1));
                half3 treatment = lerp(trim, roof, roofLine * roofSlope);
                return lerp(treatment, wall, facade * (1 - max(door, towerDeck)) * 0.96);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                #if defined(SANGO_EDITOR)
                if (_LinkedWall > 0.5)
                    clip(-1);
                #endif
                half3 albedo;
                if (_WallFinish > 0.5)
                    albedo = Earth(input.positionOS);
                else
                {
                    half4 texel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                    clip(texel.a * input.alpha - 0.33);
                    albedo = _GateFinish > 0.5 ? GateAlbedo(texel.rgb, input.uv, input.positionOS) : texel.rgb;
                }

                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half diffuse = saturate(dot(normalize(input.normalWS), sun.direction));
                half3 daylight = 0.78 + 0.28 * diffuse * max(0.32, sun.shadowAttenuation) * sun.color;
                return half4(MixFog(albedo * daylight * _FlashFactor, input.fog), 1);
            }
            ENDHLSL
        }
    }
}


