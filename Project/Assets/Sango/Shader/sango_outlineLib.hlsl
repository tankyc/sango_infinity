#ifndef SANGO_OUTLINE_LIB
#define SANGO_OUTLINE_LIB

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.shadergraph/ShaderGraphLibrary/ShaderVariablesFunctions.hlsl"
// 【SRP Batcher】与 sango_shaderLib.hlsl 同一套约束：
//   ① 成员不能包在 #if 里（否则不同 Pass/变体的 CBUFFER 大小不同，偏移会错位）；
//   ② 成员一律用 float，不用 half（mediump 在 uniform block 里部分 Mali 驱动读成 0）。
CBUFFER_START(UnityPerMaterial)
float4 _BaseMap_ST;
float _OutlineWidth;
float _Alpha;

// 战争迷雾：是否跳过本材质的逐像素裁切（0=裁切，1=跳过）。
// 与主 sango_shaderLib.hlsl 保持同一开关，避免描边与主 pass 裁切结果不一致。
float _FogClipDisabled;

float _HorizontalAmount;
float _VerticalAmount;
float _Speed;
float _BlendHeight;
float _BlendPower;
float4 _BaseColor;
float _Cutoff;
float4 _Color;
float _FlashFactor;
float _BaseColorIntensity;
float _TreeWindAmp;
float _TreeWindSpeed;
float _TreeWindHeight;
CBUFFER_END

// 纯预处理宏，必须放在 CBUFFER 之外
#if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
#define APPLY_FOG 1            
#endif

float _Power;
float _MixBegin;
float _MixPower;
float _MixEnd;
half4 _FogColor;

TEXTURE2D_X_FLOAT(_CameraDepthTexture);
SAMPLER(sampler_CameraDepthTexture);
TEXTURE2D(_BaseMap);
#define smp SamplerState_Linear_Repeat
SAMPLER(smp);

// ---- 战争迷雾（与主 shaderLib 同源的全局 uniform）----
TEXTURE2D(_FogMask);
SAMPLER(sampler_FogMask);
float _FogEnabled;
float _MapWidth;
float _MapHeight;
float _GridSize;

/// <summary>描边 pass 的迷雾裁切：与主 sango_frag 同一套采样公式，避免树被裁掉后残留黑边。</summary>
void SangoOutlineFogClip(float3 worldPos)
{
    // 与主 pass 共用同一个跳过开关，部队模型不因描边残留黑边。
    if (_FogEnabled < 0.5 || _FogClipDisabled > 0.5)
        return;
    float row = floor(worldPos.z / max(_GridSize, 1.0) % 2);
    float2 uv = float2(worldPos.z / max(_MapWidth, 1.0),
                       1 - worldPos.x / max(_MapHeight, 1.0)
                       + row * 0.5 / max(_MapHeight / max(_GridSize, 1.0), 1.0));
    half3 fog = SAMPLE_TEXTURE2D(_FogMask, sampler_FogMask, uv).rgb;
    if (fog.r < 0.5 || (fog.g < 0.5 && fog.b < 0.5))
        discard;
}

struct VertexInput
{
	UNITY_VERTEX_INPUT_INSTANCE_ID
	float4 vertex : POSITION;
	float3 normal : NORMAL;
	float2 uv : TEXCOORD0;

};

struct VertexOutput
{
	UNITY_VERTEX_INPUT_INSTANCE_ID
	float4 pos : SV_POSITION;
	//float4 screenPos : TEXCOORD2;
	float2 uv : TEXCOORD0;
	half fogCoord: TEXCOORD1;
	float3 worldPos : TEXCOORD2;   // 战争迷雾裁切用

};

#if SANGO_TREE_WIND
// 与 sango_shaderLib.hlsl 完全一致，保证描边与树叶风动严格同步
float SangoTreeHash(float2 p)
{
	return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
}

void SangoApplyTreeWind(inout float3 posOS)
{
	if (_TreeWindAmp <= 0.0001)
		return;

	float h = saturate(max(posOS.y, 0.0) / max(_TreeWindHeight, 0.5));
	float weight = h * h;
	if (weight <= 0.0001)
		return;

	float3 originWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
	float3 posWS = TransformObjectToWorld(posOS);

	float r1 = SangoTreeHash(originWS.xz * 0.137 + float2(1.7, 3.1));
	float r2 = SangoTreeHash(originWS.xz * 0.293 + float2(7.3, 5.9));
	float r3 = SangoTreeHash(originWS.xz * 0.419 + float2(2.3, 9.7));

	float speed = _TreeWindSpeed * lerp(0.72, 1.32, r2);
	float phase = r1 * 6.2831853 + dot(posWS.xz, float2(0.06, 0.045));
	float t = _Time.y * speed + phase;

	float gust = 0.72 + 0.28 * sin(dot(originWS.xz, float2(0.015, 0.011)) - _Time.y * 0.55 + r3 * 6.2831853);
	float swayMain = sin(t) * 0.72 + sin(t * 1.73 + r3 * 4.1) * 0.28;
	float swayCross = sin(t * 0.81 + r2 * 6.2831853) * 0.35;

	float baseAngle = 0.55 + (r3 - 0.5) * 0.9;
	float2 dir = float2(cos(baseAngle), sin(baseAngle));
	float2 perp = float2(-dir.y, dir.x);
	float2 offsetXZ = (dir * swayMain + perp * swayCross) * (_TreeWindAmp * weight * gust);

	posOS += TransformWorldToObjectDir(float3(offsetXZ.x, 0.0, offsetXZ.y), false);
}
#endif

VertexOutput outline_vert(VertexInput v)
{
	UNITY_SETUP_INSTANCE_ID(v);

	VertexOutput o;

	float3 posOS = v.vertex.xyz;
#if SANGO_TREE_WIND
	SangoApplyTreeWind(posOS);
#endif

	float3 worldPos = TransformObjectToWorld(posOS);
	float camDist = distance(worldPos, _WorldSpaceCameraPos) * _OutlineWidth * 0.0006;
	float3 expandedOS = posOS + normalize(v.normal) * camDist;

	o.uv = TRANSFORM_TEX(v.uv, _BaseMap);

	// 迷雾裁切要用物体原始世界坐标（描边顶点已沿法线外扩，取未外扩的位置更贴合地格）
	o.worldPos = worldPos;
	o.pos = TransformObjectToHClip(expandedOS);
	o.fogCoord = ComputeFogFactor(o.pos.z);

	//o.screenPos = ComputeScreenPos(o.pos);
	UNITY_TRANSFER_INSTANCE_ID(v, o);

	return o;
}


half4 outline_frag(VertexOutput i) : SV_TARGET
{
	UNITY_SETUP_INSTANCE_ID(i);

	// 战争迷雾：树被主 pass 裁掉后，描边也要一起裁掉，否则残留黑边。
	SangoOutlineFogClip(i.worldPos);

	/*float2 screenPos = i.screenPos.xy / i.screenPos.w;
	float depth = SAMPLE_TEXTURE2D_X(_CameraDepthTexture, sampler_CameraDepthTexture, screenPos).r;
	float depthValue = Linear01Depth(depth, _ZBufferParams);
	float linear01Depth = pow(saturate((depthValue * 980 - _MixBegin) / (_MixEnd - _MixBegin)), _MixPower);*/

	half4 _MainTex_var = SAMPLE_TEXTURE2D(_BaseMap, smp, i.uv);

	clip(_MainTex_var.a - 0.5);

	half4 finalRGBA = 1;

	finalRGBA.rgb = MixFog(0, i.fogCoord);

	//finalRGBA.rgb = lerp(_FogColor.rgb, 0, saturate(1 - linear01Depth));//saturate(1-linear01Depth));
	//UNITY_APPLY_FOG(i.fogCoord, finalRGBA);
	return finalRGBA;
}

#endif