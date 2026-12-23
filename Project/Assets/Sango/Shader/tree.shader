
Shader "Sango/tree_urp" {
	Properties{
		_BaseMap("MainTex", 2D) = "white" {}
		[HideInInspector] _FogClipDisabled("Fog Clip Disabled", Float) = 0
		_Color("Color", Color) = (1,1,1,1)
		_OutlineWidth("width", float) = 3.5
		_Cutoff("cutoff", float) = 0.5
		_BaseColorIntensity("BaseColorFactor", float) = 0.7
		_Alpha("Alpha", float) = 1
		_TreeWindAmp("Wind Amplitude", Float) = 0.35
		_TreeWindSpeed("Wind Speed", Float) = 1.5
		_TreeWindHeight("Wind Height", Float) = 8.0
		}
		SubShader{
			Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "TransparentCutout" }
			LOD 200
			
			Pass
			{
				Name "OUTLINEPASS"
				Tags {
					"LightMode" = "SRPDefaultUnlit"
				}
				Fog { Mode Off }
				ZWrite On
				Cull Front
				Blend SrcAlpha OneMinusSrcAlpha
				HLSLPROGRAM
				#define SANGO_BASE_COLOR_ADD 1
				#define SANGO_COLOR 1
				#define SANGO_FOG 1
				#define SANGO_ALPHA_TEST 1
				#define SANGO_TERRAIN_TYPE 1
				#define SANGO_TREE_WIND 1
				#include "sango_outlineLib.hlsl"
				//#pragma multi_compile_fwdbase
				#pragma multi_compile_fog
				#pragma skip_variants SHADOWS_SOFT DIRLIGHTMAP_COMBINED
				//#pragma multi_compile LIGHTMAP_OFF LIGHTMAP_ON
				#pragma multi_compile _ SANGO_EDITOR
				#pragma skip_variants FOG_EXP FOG_EXP2
				#pragma exclude_renderers xbox360 ps3 
				#pragma target 3.0
				#pragma vertex outline_vert
				#pragma fragment outline_frag
				#pragma multi_compile_instancing

				ENDHLSL
			}

			Pass {
				Name "FORWARD"
				Tags {
					"LightMode" = "UniversalForward"
				}
				Cull off
				Blend SrcAlpha OneMinusSrcAlpha
				HLSLPROGRAM
				#define SANGO_BASE_COLOR_ADD 1
				#define SANGO_COLOR 1
				#define SANGO_FOG 1
				#define SANGO_ALPHA_TEST 1
				#define SANGO_TERRAIN_TYPE 1
				#define SANGO_TREE_WIND 1
				#include "sango_shaderLib.hlsl"
			
				#pragma skip_variants DIRLIGHTMAP_COMBINED
				//#pragma multi_compile LIGHTMAP_OFF LIGHTMAP_ON
				#pragma multi_compile _ SANGO_EDITOR
				#pragma multi_compile_instancing
				#pragma multi_compile_fog
				#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
				#pragma multi_compile _ _SHADOWS_SOFT //阴影抗锯齿

				#pragma skip_variants FOG_EXP FOG_EXP2
				#pragma exclude_renderers xbox360 ps3 
				#pragma target 3.0
				#pragma vertex sango_vert
				#pragma fragment sango_frag

				ENDHLSL
			}

				Pass
				{
					Name "ShadowCaster"
					Tags{"LightMode" = "ShadowCaster"}

					ZWrite On
					ZTest LEqual
					ColorMask 0
					Cull Off

					HLSLPROGRAM
					#pragma exclude_renderers xbox360 ps3 
					#pragma target 3.0

					#define SANGO_BASE_COLOR_ADD 1
					#define SANGO_COLOR 1
					#define SANGO_FOG 1
					#define SANGO_ALPHA_TEST 1
					#define SANGO_TERRAIN_TYPE 1
					#define SANGO_TREE_WIND 1
					#define _ALPHATEST_ON
					#include "sango_shaderLib.hlsl"

					//--------------------------------------
					// GPU Instancing
					#pragma multi_compile_instancing
					#pragma multi_compile _ DOTS_INSTANCING_ON

					// This is used during shadow map generation to differentiate between directional and punctual light shadows, as they use different formulas to apply Normal Bias
					#pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

					#pragma vertex TreeShadowPassVertex
					#pragma fragment TreeShadowPassFragment

					float3 _LightDirection;
					float3 _LightPosition;

					struct TreeShadowAttributes
					{
						UNITY_VERTEX_INPUT_INSTANCE_ID
						float4 positionOS : POSITION;
						float3 normalOS : NORMAL;
						float2 uv : TEXCOORD0;
					};

					struct TreeShadowVaryings
					{
						UNITY_VERTEX_INPUT_INSTANCE_ID
						float4 positionCS : SV_POSITION;
						float2 uv : TEXCOORD0;
					};

					TreeShadowVaryings TreeShadowPassVertex(TreeShadowAttributes v)
					{
						TreeShadowVaryings o = (TreeShadowVaryings)0;
						UNITY_SETUP_INSTANCE_ID(v);
						UNITY_TRANSFER_INSTANCE_ID(v, o);

						float3 posOS = v.positionOS.xyz;
						SangoApplyTreeWind(posOS);

						float3 positionWS = TransformObjectToWorld(posOS);
						float3 normalWS = TransformObjectToWorldNormal(v.normalOS);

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

						o.positionCS = positionCS;
						o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
						return o;
					}

					half4 TreeShadowPassFragment(TreeShadowVaryings i) : SV_TARGET
					{
						UNITY_SETUP_INSTANCE_ID(i);
						half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a;
						clip(alpha - _Cutoff);
						return 0;
					}
					ENDHLSL
				}
					

			}

			//Fallback "Legacy Shaders/Diffuse"
}

