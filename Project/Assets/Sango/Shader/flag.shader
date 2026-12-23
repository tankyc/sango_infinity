Shader "Sango/flag_urp"
{
    Properties
    {
        [MainTexture] _BaseMap("Flag Atlas (BaseMap)", 2D) = "white" {}
        _TextTex("Faction Name / Text Atlas", 2D) = "black" {}
        [MainColor] _Color("Flag Color", Color) = (1, 1, 1, 1)
        _FlagAtlasST("Flag Atlas ST (scaleXY, offsetZW)", Vector) = (0.09375, 0.0703125, 0.099609375, 0.927734375)
        _TextAtlasST("Text Atlas ST (scaleXY, offsetZW)", Vector) = (1, 1, 0, 0)
        _FlagColorScale("Flag Color Brightness", Float) = 0.6
        _Cutoff("Alpha Cutoff", Range(0, 1)) = 0.5
        _TextFactor("Text Visibility", Range(0, 1)) = 1.0
        _TextArea("Text Area (xMin, yMin, width, height)", Vector) = (0.04, 0.06, 0.72, 0.88)

        [Header(Wood Flagpole)]
        _PoleColorLight("Pole Wood Light", Color) = (0.48, 0.30, 0.16, 1)
        _PoleColorDark("Pole Wood Dark", Color) = (0.24, 0.13, 0.06, 1)
        _PoleGrainFreq("Pole Wood Grain Frequency", Float) = 2.5

        [Header(Wind Animation)]
        _WindSpeed("Wind Speed", Float) = 4.2
        _WindFreq("Wind Frequency", Float) = 6.0
        _WindAmp("Wind Amplitude", Float) = 0.045
        _WindDroop("Wind Tip Droop", Float) = 0.012

        [HideInInspector] _WindPhase("Wind Phase Offset", Float) = 0.0
        [HideInInspector] _FogClipDisabled("Fog Clip Disabled", Float) = 0.0
        [HideInInspector] _OutlineWidth("width", Float) = 3.5
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" }
        LOD 300

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

        // SRP Batcher: all members unconditional float/float4 (never half, never inside #if).
        CBUFFER_START(UnityPerMaterial)
            float4 _PoleColorLight;
            float4 _PoleColorDark;
            float _PoleGrainFreq;
            float _Cutoff;
            float _FlagColorScale;
            float4 _TextArea;
            float _WindSpeed;
            float _WindFreq;
            float _WindAmp;
            float _WindDroop;
            float _OutlineWidth;
        CBUFFER_END

        // Per-instance overrides set via MaterialPropertyBlock so all flags share ONE material
        // and render in GPU-instanced batches even with distinct colors, flag styles, and text glyphs.
        UNITY_INSTANCING_BUFFER_START(FlagProps)
            UNITY_DEFINE_INSTANCED_PROP(float4, _FlagAtlasST)
            UNITY_DEFINE_INSTANCED_PROP(float4, _TextAtlasST)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
            UNITY_DEFINE_INSTANCED_PROP(float, _TextFactor)
            UNITY_DEFINE_INSTANCED_PROP(float, _FogClipDisabled)
            UNITY_DEFINE_INSTANCED_PROP(float, _WindPhase)
        UNITY_INSTANCING_BUFFER_END(FlagProps)

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_TextTex);
        #define sampler_TextTex SamplerState_Linear_Clamp
        SAMPLER(sampler_TextTex);

        // Global war-fog uniforms written by FogSystem (matches sango_shaderLib.hlsl)
        TEXTURE2D(_FogMask);
        SAMPLER(sampler_FogMask);
        float _FogEnabled;
        float _MapWidth;
        float _MapHeight;
        float _GridSize;

        void SangoFlagFogClip(float3 worldPos, float fogClipDisabled)
        {
            if (_FogEnabled < 0.5 || fogClipDisabled > 0.5)
                return;
            float row = floor(worldPos.z / max(_GridSize, 1.0) % 2);
            float2 uv = float2(
                worldPos.z / max(_MapWidth, 1.0),
                1.0 - worldPos.x / max(_MapHeight, 1.0)
                    + row * 0.5 / max(_MapHeight / max(_GridSize, 1.0), 1.0));
            half3 fog = SAMPLE_TEXTURE2D(_FogMask, sampler_FogMask, uv).rgb;
            if (fog.r < 0.5 || (fog.g < 0.5 && fog.b < 0.5))
                discard;
        }

        // Shared vertex wind animation used identically by FORWARD, ShadowCaster, and DepthOnly.
        // Box001 mesh space: x = cloth length (pole 0 -> tip -0.445), y = wave/normal axis, z = height (up).
        // Vertex color encoding: R = clothMask (0=pole, 1=cloth), G = wind weight t [0..1], B = side (0=front, 1=back).
        void ApplyFlagWind(inout float3 posOS, inout float3 normalOS, float clothMask, float windT, float clothV, float extraPhase)
        {
            if (clothMask < 0.5)
                return;

            float3 originWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
            float phase = dot(originWS.xz, float2(0.17, 0.23)) + extraPhase;
            float weight = clothMask * pow(saturate(windT), 1.35);

            float p1 = windT * _WindFreq - _Time.y * _WindSpeed + phase;
            float p2 = windT * (_WindFreq * 1.85) + clothV * 2.4 - _Time.y * (_WindSpeed * 1.45) + phase * 1.37;

            float dispY = (sin(p1) * 0.72 + sin(p2) * 0.28) * _WindAmp * weight;
            float dispZ = (sin(p2) * 0.22 * _WindAmp - _WindDroop * windT) * weight;
            float dispX = abs(dispY) * 0.22 * weight;
            posOS += float3(dispX, dispY, dispZ);

            float slope = (cos(p1) * _WindFreq * 0.72 + cos(p2) * (_WindFreq * 1.85) * 0.28) * _WindAmp * weight * 2.2;
            float sideSign = (normalOS.y >= 0.0) ? 1.0 : -1.0;
            normalOS = normalize(normalOS + float3(slope * sideSign, 0.0, 0.0));
        }

        half3 SampleWoodGrain(float2 poleUV)
        {
            float angle = poleUV.x * 6.2831853;
            float ringWave = sin(angle * (3.0 * _PoleGrainFreq) + sin(poleUV.y * 18.0) * 1.35);
            float fineStreak = sin(angle * (11.0 * _PoleGrainFreq) + poleUV.y * 6.0);
            float knot = sin(poleUV.y * 36.0 + cos(angle * 2.0) * 1.6);
            half woodFactor = saturate(0.5h + 0.26h * (half)ringWave + 0.14h * (half)fineStreak + 0.08h * (half)knot);
            half heightGrad = lerp(0.82h, 1.06h, (half)saturate(poleUV.y));
            return lerp(_PoleColorDark.rgb, _PoleColorLight.rgb, woodFactor) * heightGrad;
        }
        ENDHLSL

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma skip_variants FOG_EXP FOG_EXP2 DIRLIGHTMAP_COMBINED
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma exclude_renderers xbox360 ps3

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS  : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float2 rawUV       : TEXCOORD1;
                float2 textUVRaw   : TEXCOORD2;
                float3 posWS       : TEXCOORD3;
                float  fogCoord    : TEXCOORD4;
                float4 shadowCoord : TEXCOORD5;
                float2 flagMeta    : TEXCOORD6; // x = clothMask, y = side (0 front, 1 back)
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                float clothMask = v.color.r;
                float windT = v.color.g;
                float side = v.color.b;
                float extraPhase = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _WindPhase);

                float3 posOS = v.positionOS.xyz;
                float3 normalOS = v.normalOS;
                ApplyFlagWind(posOS, normalOS, clothMask, windT, v.uv0.y, extraPhase);

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                VertexNormalInputs normInputs = GetVertexNormalInputs(normalOS);

                o.positionCS = posInputs.positionCS;
                o.posWS = posInputs.positionWS;
                o.normalWS = normInputs.normalWS;
                o.rawUV = v.uv0;
                o.textUVRaw = v.uv1;
                o.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                o.shadowCoord = GetShadowCoord(posInputs);
                o.flagMeta = float2(clothMask, side);
                return o;
            }

            half4 frag(Varyings i) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(i);

                float fogClipDisabled = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _FogClipDisabled);
                SangoFlagFogClip(i.posWS, fogClipDisabled);

                float clothMask = i.flagMeta.x;
                float side = i.flagMeta.y;

                Light mainLight = GetMainLight(i.shadowCoord);
                float3 normalWS = normalize(i.normalWS);
                half3 ambient = SampleSH(normalWS).rgb;
                half NdotL = saturate(dot(normalWS, mainLight.direction));
                half shadow = mainLight.shadowAttenuation;

                half3 finalRGB;
                if (clothMask < 0.5)
                {
                    // Fixed brown wood flagpole: no alpha clip, no faction tint, no text.
                    half3 woodAlbedo = SampleWoodGrain(i.rawUV);
                    half3 poleLight = mainLight.color.rgb * (NdotL * lerp(0.35h, 1.0h, shadow)) + ambient;
                    finalRGB = max(poleLight, half3(0.28h, 0.24h, 0.22h)) * woodAlbedo;
                }
                else
                {
                    float4 baseST = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _FlagAtlasST);
                    float2 flagUV = i.rawUV * baseST.xy + baseST.zw;
                    half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, flagUV);
                    clip(baseSample.a - _Cutoff);

                    float4 flagColor = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _Color);
                    half3 directDiffuse = lerp(half3(0.0h, 0.0h, 0.0h), mainLight.color.rgb, saturate(NdotL + 0.6h)) + ambient;
                    finalRGB = directDiffuse * baseSample.rgb * flagColor.rgb * (half)_FlagColorScale;

                    // Double-sided unmirrored text overlay:
                    // Uses _TextArea to keep text inside solid cloth body, and flips horizontally on back face.
                    float localU = (i.rawUV.x - _TextArea.x) / max(_TextArea.z, 1e-4);
                    localU = lerp(localU, 1.0 - localU, step(0.5, side));
                    float localV = (i.rawUV.y - _TextArea.y) / max(_TextArea.w, 1e-4);
                    float inTextBox = step(0.0, localU) * step(localU, 1.0) * step(0.0, localV) * step(localV, 1.0);
                    float textFactor = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _TextFactor);

                    if (textFactor > 0.001 && inTextBox > 0.5)
                    {
                        float4 textST = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _TextAtlasST);
                        float2 textUV = saturate(float2(localU, localV)) * textST.xy + textST.zw;
                        half4 textCol = SAMPLE_TEXTURE2D(_TextTex, sampler_TextTex, textUV);
                        finalRGB = lerp(finalRGB, textCol.rgb, saturate(textCol.a * (half)textFactor));
                    }
                }

                #if defined(FOG_LINEAR)
                    finalRGB = MixFog(finalRGB, i.fogCoord);
                #endif

                return half4(finalRGB, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex shadowVert
            #pragma fragment shadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma exclude_renderers xbox360 ps3

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float2 uv0        : TEXCOORD0;
            };

            struct ShadowVaryings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 clothUV    : TEXCOORD0;
                float  clothMask  : TEXCOORD1;
            };

            ShadowVaryings shadowVert(ShadowAttributes v)
            {
                ShadowVaryings o = (ShadowVaryings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                float clothMask = v.color.r;
                float windT = v.color.g;
                float extraPhase = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _WindPhase);

                float3 posOS = v.positionOS.xyz;
                float3 normalOS = v.normalOS;
                ApplyFlagWind(posOS, normalOS, clothMask, windT, v.uv0.y, extraPhase);

                float3 positionWS = TransformObjectToWorld(posOS);
                float3 normalWS = TransformObjectToWorldNormal(normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                float4 baseST = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _FlagAtlasST);
                o.positionCS = positionCS;
                o.clothUV = v.uv0 * baseST.xy + baseST.zw;
                o.clothMask = clothMask;
                return o;
            }

            half4 shadowFrag(ShadowVaryings i) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(i);
                if (i.clothMask >= 0.5)
                {
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.clothUV).a;
                    clip(a - _Cutoff);
                }
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex depthVert
            #pragma fragment depthFrag
            #pragma multi_compile_instancing
            #pragma exclude_renderers xbox360 ps3

            struct DepthAttributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float2 uv0        : TEXCOORD0;
            };

            struct DepthVaryings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float2 clothUV    : TEXCOORD0;
                float3 posWS      : TEXCOORD1;
                float  clothMask  : TEXCOORD2;
            };

            DepthVaryings depthVert(DepthAttributes v)
            {
                DepthVaryings o = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                float clothMask = v.color.r;
                float windT = v.color.g;
                float extraPhase = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _WindPhase);

                float3 posOS = v.positionOS.xyz;
                float3 normalOS = v.normalOS;
                ApplyFlagWind(posOS, normalOS, clothMask, windT, v.uv0.y, extraPhase);

                float4 baseST = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _FlagAtlasST);
                o.posWS = TransformObjectToWorld(posOS);
                o.positionCS = TransformWorldToHClip(o.posWS);
                o.clothUV = v.uv0 * baseST.xy + baseST.zw;
                o.clothMask = clothMask;
                return o;
            }

            half depthFrag(DepthVaryings i) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float fogClipDisabled = UNITY_ACCESS_INSTANCED_PROP(FlagProps, _FogClipDisabled);
                SangoFlagFogClip(i.posWS, fogClipDisabled);
                if (i.clothMask >= 0.5)
                {
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.clothUV).a;
                    clip(a - _Cutoff);
                }
                return i.positionCS.z;
            }
            ENDHLSL
        }
    }
}
