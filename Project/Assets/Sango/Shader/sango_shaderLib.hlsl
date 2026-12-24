#ifndef SANGO_SHADER_LIB
#define SANGO_SHADER_LIB

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#if SANGO_WATER
    #include "PoisonSpringWater.hlsl"
#endif
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceData.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
half4 SampleAlbedoAlpha(float2 uv, TEXTURE2D_PARAM(albedoAlphaMap, sampler_albedoAlphaMap))
{
	return SAMPLE_TEXTURE2D(albedoAlphaMap, sampler_albedoAlphaMap, uv);
}

///////////////////////////////////////////////////////////////////////////////
//                      Material Property Helpers                            //
///////////////////////////////////////////////////////////////////////////////
half Alpha(half albedoAlpha, half4 color, half cutoff)
{
#if !defined(_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A) && !defined(_GLOSSINESS_FROM_BASE_ALPHA)
	half alpha = albedoAlpha * color.a;
#else
	half alpha = color.a;
#endif
#if defined(_ALPHATEST_ON)
	clip(albedoAlpha - 0.5);
#endif

	return alpha;
}
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.shadergraph/ShaderGraphLibrary/ShaderVariablesFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

// ============================================================================
// UnityPerMaterial —— SRP Batcher 的 per-material 常量缓冲。
//
// 【三条硬性约束，违反任意一条都会在"启用 SRP Batcher 的设备"上出问题：
//  属性读不到 → 几何整体变黑；而 GLES3.0 设备会自动回退普通路径，看起来正常，
//  于是表现为"只有小部分机型黑"。】
//
//   ① 成员**不能包在 #if 里**：同一 shader 的不同 Pass / 不同变体若 CBUFFER 大小不同，
//      SRP Batcher 的 per-material 布局就会错位，属性按错误偏移读取；
//   ② 成员**一律用 float，不用 half**：half 在 GLES 上是 mediump，
//      写进 uniform block 后部分 Mali 驱动会按 16 位对齐解释，值直接变 0；
//   ③ 凡是 C# 里用 material.SetFloat/SetColor 设置过的属性，都必须在这里。
//
// 不用这些属性的 shader 多声明几个成员没有实际开销（未使用会被裁掉）。
// ============================================================================
CBUFFER_START(UnityPerMaterial)
float4 _BaseMap_ST;
float _OutlineWidth;
float _Alpha;

// 战争迷雾：是否跳过本材质的逐像素裁切（0=裁切，1=跳过）。
// 部队由 CPU 的 MapObject.fogHidden 按逻辑格统一隐藏，避免移动插值时被逐像素裁掉。
float _FogClipDisabled;

// 地形法线贴图参数（仅 SANGO_TERRAIN_LIT 使用）。
// 本项目是 Gamma 颜色空间（ProjectSettings 的 m_ActiveColorSpace = 0），
// 运行时纹理不会被 sRGB 解码，采样值就是法线原始编码值，可直接 *2-1；
// 只有 Linear 空间下才需要还原，见 SangoSampledNormalValue。
float4 _BumpMap_ST;
float _NormalScale;
float _NormalFlipY;

// 水面 / 高度混合 / 着色（原先是 #if 分支，现统一无条件声明）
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

// 旗面文字强度。原先声明在 CBUFFER 之外（见下方 SANGO_TEXT 分支），
// 导致 flag_urp 被判定为 "SRP Batcher 不兼容"——即使材质完全相同也无法合批，
// 全场每面旗各一次 SetPass。挪进 UnityPerMaterial 后，同材质的旗帜才能进同一批。
float _TextFactor;

// 文字图集的 scale/offset（Unity 会随材质的 SetTextureScale/Offset("_TextTex") 自动维护）。
// 同样必须在 CBUFFER 内，否则又会把 flag_urp 踢出 SRP Batcher。
float4 _TextTex_ST;

// 植被微风摆动参数（仅 SANGO_TREE_WIND 使用，无条件声明保证 SRP Batcher CBUFFER 布局一致）
float _TreeWindAmp;
float _TreeWindSpeed;
float _TreeWindHeight;
CBUFFER_END

// 雾效开关（纯预处理宏，与 CBUFFER 无关，必须放在 CBUFFER 之外）
#if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
#define APPLY_FOG 1            
#endif


// 阴影颜色（全局 uniform，用 float4 而非 half4：mediump 在部分 Mali 驱动上会被当成 16 位读取）
float4 _ShadowColor;
TEXTURE2D(_BaseMap);
float _MapWidth;
float _MapHeight;

float _GridSize;

// ---- 战争迷雾（全局 uniform，C# 侧 FogSystem 写入）----
// _FogMask: R=已探索, G=当前可见, B=城池标记；_FogEnabled=0 时整段逻辑跳过。
TEXTURE2D(_FogMask);
SAMPLER(sampler_FogMask);
float _FogEnabled;

/// <summary>
/// 战争迷雾裁切：按世界坐标采样迷雾纹理，丢弃不该看到的物件像素。
/// · 未探索(R=0)：全部物件丢弃（地形本身由地形 shader 画羊皮纸）；
/// · 已探索无视野(R=1,G=0)：丢弃普通物件，仅城池(B=1)保留。
/// 采样 UV 与地形遮罩（sango_shaderLib 地格段 :373/:431）用同一套 odd-q 半格偏移公式，
/// 保证物件脚下的格与地形格严格对齐。
/// </summary>
void SangoFogClip(float3 worldPos)
{
    // 部队模型关闭逐像素裁切：显隐完全交给 CPU 的逻辑格判定。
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

// 地格显示（全局 uniform，统一用 float）
#if SANGO_GRID_COLOR
float _GridFlag;
float _DarkFlag;
#endif

// fog
#if SANGO_FOG
float _FogFlag;
float4 _FogColor = float4(0,0,0,0);
float _MixBegin;
float _MixPower = 0;
float _MixEnd;
#endif

// 编辑器

#if defined(SANGO_EDITOR)

#if SANGO_BRUSH
// 笔刷
float _BrushType;
float4 _Brush;
float4 _BrushUV;
float _BrushSize;
float4 _BrushColor;
TEXTURE2D(_BrushTex);
#endif

// 地格信息显示
#if SANGO_TERRAIN_TYPE
float _terrainTypeMaskCol;
float _terrainTypeMaskRow;
float _terrainTypeAlpha;
float _TerrainTypeShowFlag;
TEXTURE2D(_TerrainTypeTex);
TEXTURE2D(_TerrainTypeMaskTex);
#if defined(SANGO_EDITOR)
TEXTURE2D(_TerrainOverlayTex);
float _TerrainOverlayShowFlag;
#endif
#endif

#define smp_clamp SamplerState_Linear_Clamp
SAMPLER(smp_clamp);
#endif


#if SANGO_BASE_COLOR || SANGO_BASE_COLOR_ADD
TEXTURE2D(_BaseTex);
#endif

// 地形法线贴图（Sango/terrain_urp_lit 使用，对应 MapLayer.LayerData.isLit == true）
#if SANGO_TERRAIN_LIT
TEXTURE2D(_BumpMap);
#endif

#if SANGO_GRID_COLOR
TEXTURE2D(_GridTex);
TEXTURE2D(_GridMask);
TEXTURE2D(_RangeMask);
TEXTURE2D(_DarkMask);
#endif

// 战略地图：逐格势力归属贴图（RGB = 势力色/边界色，A = 有无归属）
#if SANGO_FACTION_MAP
TEXTURE2D(_FactionMap);
float _FactionMapAlpha;
#endif

#if SANGO_TEXT
// 纹理不参与 CBUFFER；_TextFactor 已上移到 UnityPerMaterial（见 49~80 行）
TEXTURE2D(_TextTex);
#endif

TEXTURE2D_X_FLOAT(_CameraDepthTexture);
SAMPLER(sampler_CameraDepthTexture);

//为了方便操作 定义预定义
#define sampler_BaseMap SamplerState_Linear_Repeat
#define smpPoint SamplerState_Point_Repeat
#define smp_point_clamp SamplerState_Point_Clamp
// SAMPLER(sampler_BaseMap); 默认采样器
SAMPLER(sampler_BaseMap);
SAMPLER(smpPoint);
SAMPLER(smp_point_clamp);
#if SANGO_FACTION_MAP
#include "strategy_overlay.hlsl"
#endif

struct SangoVertexInput
{
	UNITY_VERTEX_INPUT_INSTANCE_ID
	float4 vertex : POSITION;
	float3 normal : NORMAL;
	float4 vertColor : COLOR;
	float2 uv : TEXCOORD0;
};

struct SangoVertexOutput
{
	UNITY_VERTEX_INPUT_INSTANCE_ID
	float4 pos : SV_POSITION;
	// 【跨平台】COLOR / NORMAL 只能当**顶点输入**语义用；
	// 作为顶点输出→像素输入的插值器时，D3D11 会自动分配寄存器，
	// 但 GLES3 / Vulkan 的交叉编译要求插值器一律是 TEXCOORDn，
	// 否则 varying 绑定失败、像素端拿到的插值数据（含 uv）全为 0 ——
	// 表现就是"除 UI 外所有 3D 物体全黑，换 URP/Lit 就正常"。
	float4 vertColor : TEXCOORD0;
	float3 normal : TEXCOORD1;
	float2 uv : TEXCOORD2;
	float3 posWorld		: TEXCOORD3;
	float fogCoord : TEXCOORD4;
	float4 screenPos : TEXCOORD5;
	float4 shadowCoord : TEXCOORD6;
#if SANGO_BLEND_HEIGHT
	float3 posObject	: TEXCOORD7;
#endif
#if SANGO_TEXT
	float2 ouv : TEXCOORD8;
#endif
};

float2 SangoWaterTransofromUV(SangoVertexOutput i)
{
#if SANGO_WATER
	float c_add = floor((i.posWorld.z + i.posWorld.x)/ (120) % 225);
	float time = floor(_Speed * _Time.y + c_add);
	//time = time - floor(time / 18) * 18;  
	float row = floor(time / _HorizontalAmount);    // /运算获取当前行
	float column = floor(time - row * _HorizontalAmount);  // %运算获取当前列

	//首先把原纹理坐标i.uv按行数和列数进行等分，然后使用当前的行列进行偏移
	float2 uv = i.uv + half2(column, -row);
	uv.x /= _HorizontalAmount;
	uv.y /= _VerticalAmount;
	return uv;
#else
	return i.uv;
#endif
}


#if SANGO_TREE_WIND
// 确定性哈希：由世界坐标生成 [0,1) 伪随机数，使每棵树拥有独立相位、速度与方向微扰
float SangoTreeHash(float2 p)
{
	return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
}

// 植被微风摆动：根部 (y <= 0) 完全锁定，上部按高度平方递增；
// 结合实例世界位置随机相位、速度倍率与慢速阵风，避免整片树林同步摇晃。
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

SangoVertexOutput sango_vert(SangoVertexInput v) 
{
	UNITY_SETUP_INSTANCE_ID(v);

	SangoVertexOutput o = (SangoVertexOutput)0;
	o.uv = TRANSFORM_TEX(v.uv,_BaseMap);
#if SANGO_TEXT
	// 【旗帜合批】文字贴图改为"全场共享文字图集"，每面旗只需用 _TextTex_ST
	// 指明自己那个字占据图集的哪一格（scale = 1/格数，offset = 格偏移）。
	// 未设置 _TextTex_ST 时它默认是 (1,1,0,0)，与旧行为（整张字图铺满旗面）完全一致。
	o.ouv = TRANSFORM_TEX(v.uv, _TextTex);
#endif
	float3 posOS = v.vertex.xyz;
#if SANGO_TREE_WIND
	SangoApplyTreeWind(posOS);
#endif
	VertexNormalInputs vertexNormalInput = GetVertexNormalInputs(v.normal);
	o.normal = vertexNormalInput.normalWS;

	VertexPositionInputs vertexInput = GetVertexPositionInputs(posOS);
	o.pos = vertexInput.positionCS;
	o.posWorld = vertexInput.positionWS;

	#if SANGO_BLEND_HEIGHT
	o.posObject = posOS;
	#endif

	o.vertColor = v.vertColor;

	o.fogCoord = ComputeFogFactor(vertexInput.positionCS.z);

	o.shadowCoord = GetShadowCoord(vertexInput);
	//o.screenPos = ComputeScreenPos(o.pos);
	UNITY_TRANSFER_INSTANCE_ID(v, o);
	return o;
}

// ---------------------------------------------------------------------------
// 地形法线贴图：切线空间法线 -> 世界空间法线
//
// 地形顶点不携带 TANGENT，但地表 UV 是"平面映射"：
//   MapData.VertexUV(vx, vy) = (vx/vertex_width, vy/vertex_height)
//   MapData.VertexPosition    = (vy*quadSize, height*0.5, vx*quadSize)
// 即 u 沿世界 +Z、v 沿世界 -X（MapLayer 的 textureScale.y 为负）。
// 因此切线基可直接取 T=(0,0,1)、B=(-1,0,0)，再用几何法线正交化，
// 无需给 mesh 增加切线流。
// ---------------------------------------------------------------------------
#if SANGO_TERRAIN_LIT
// 取出贴图里 0~1 的法线编码值。
//
// Gamma 空间（本项目）：GPU 不对 sRGB 纹理解码，采样到的就是贴图原始编码值，原样返回。
// Linear 空间：运行时纹理由 TextureLoader 以 new Texture2D(2,2)（linear=false）创建，
//             会被当成 sRGB 解码，此时必须反向编码还原，否则整个法线场会偏亮、方向错乱。
half3 SangoSampledNormalValue(half3 c)
{
#if defined(UNITY_COLORSPACE_GAMMA)
	return c;
#else
	half3 lo = c * 12.92;
	half3 hi = 1.055 * pow(max(c, 1e-4), 1.0 / 2.4) - 0.055;
	return half3(c.r < 0.0031308 ? lo.r : hi.r,
	             c.g < 0.0031308 ? lo.g : hi.g,
	             c.b < 0.0031308 ? lo.b : hi.b);
#endif
}

float3 SangoTerrainNormalWS(SangoVertexOutput i)
{
	float3 N = normalize(i.normal);

	half3 n = SAMPLE_TEXTURE2D(_BumpMap, sampler_BaseMap, i.uv).rgb;
	n = SangoSampledNormalValue(n);             // Gamma 空间下原样返回
	n.g = lerp(n.g, 1.0h - n.g, _NormalFlipY);  // DirectX(Y-) 风格法线贴图可置 1 翻转

	half3 nTS = n * 2.0h - 1.0h;
	nTS.xy *= max(_NormalScale, 0.0h);

	const float3 T0 = float3(0, 0, 1);
	const float3 B0 = float3(-1, 0, 0);

	float3 T = T0 - N * dot(N, T0);
	T = normalize(T + 1e-5 * B0);               // 退化保护（N 与 T0 平行时）
	float3 B = normalize(cross(T, N));

	return normalize(T * nTS.x + B * nTS.y + N * nTS.z);
}
#endif

// 【跨平台】fragment 输出统一用 SV_TARGET：SM4+ 管线（URP / GLES3 / Vulkan）下
// 旧式的 `: COLOR` 语义在部分后端不会映射到 SV_Target0，结果是像素被丢弃（全黑）。
float4 sango_frag(SangoVertexOutput i) : SV_TARGET
{
	UNITY_SETUP_INSTANCE_ID(i);

	// 战争迷雾：先裁掉不该看到的物件像素，后续光照 / 采样全部省掉。
	// 地形本身（SANGO_TERRAIN）不能被裁掉：它要留下显示羊皮纸 / 黑雾底图。
	#if !SANGO_TERRAIN
	SangoFogClip(i.posWorld);
	#endif

	#if SANGO_WATER
	i.uv = SangoWaterTransofromUV(i);
	#endif

	half4 _BaseMap_var = SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv);

	#if SANGO_ALPHA_TEST 
	clip(_BaseMap_var.a - 0.5);
	#endif

	Light mainLight = GetMainLight(i.shadowCoord);
#if SANGO_TERRAIN_LIT
	// 有法线贴图时用扰动后的世界法线参与漫反射，地形才有立体凹凸感
	float3 normalWS = SangoTerrainNormalWS(i);
#else
	float3 normalWS = normalize(i.normal);
#endif
	float3 lightDirection = mainLight.direction;
	half3 ambient = SampleSH(normalWS).rgb;

    #if SANGO_AMBIENT_NO_LIGHT
	//阴影数据
	half shadow = mainLight.shadowAttenuation;
	// 计算漫反射颜色
	half NdotL = saturate(dot(normalWS, lightDirection));
	half3 directDiffuse = lerp(0, ((mainLight.color.rgb)), saturate(NdotL+0.6)) + ambient;
	half3 diffuse = directDiffuse * _BaseMap_var.rgb;
	#else
	//阴影数据
	half shadow = mainLight.shadowAttenuation;
	// 计算漫反射颜色
	half NdotL = saturate(dot(normalWS, lightDirection));
	// 【兜底】_ShadowColor 没有在 Properties 里声明、也没有任何材质设置它，默认就是 (0,0,0,0)。
	// 部分驱动（Mali 老驱动在 _MAIN_LIGHT_SHADOWS 变体上）会让 shadowAttenuation 返回 0，
	// 此时 lerp 的第一项是纯黑，整片几何会直接变黑 —— 表现就是"只有小部分机型全黑，
	// 换 URP/Lit 就正常"（Lit 不使用 _ShadowColor）。
	// 这里给一个可见的暗色下限，保证阴影再黑也不会落到 0。
	half3 shadowColor = max(_ShadowColor.rgb, half3(0.20h, 0.22h, 0.26h));
	half3 directDiffuse = lerp(shadowColor, ((mainLight.color.rgb)), NdotL * shadow)  + ambient * saturate(shadow+0.5);
	half3 diffuse = directDiffuse * _BaseMap_var.rgb;
	#endif

	// 计算BASE遮罩
	#if SANGO_BASE_COLOR
	float2 baseUV = float2(i.posWorld.z / (_MapWidth), 1 - i.posWorld.x / (_MapHeight));
	half4 baseColor = SAMPLE_TEXTURE2D(_BaseTex, sampler_BaseMap, baseUV);
	//baseColor.rgb = LinearToSRGB(baseColor.rgb);
	//baseColor.rgb = SRGBToLinear(baseColor.rgb);
	half3 baseDiffuse = lerp(diffuse, baseColor.rgb*diffuse,  _BaseColorIntensity);
	diffuse = baseDiffuse;
	#endif

	#if SANGO_BASE_COLOR_ADD
	float2 baseUV = float2(i.posWorld.z / (_MapWidth), 1 - i.posWorld.x / (_MapHeight));
	half4 baseColor = SAMPLE_TEXTURE2D(_BaseTex, sampler_BaseMap, baseUV);
	half3 baseDiffuse = lerp(diffuse, baseColor.rgb * diffuse, _BaseColorIntensity);
	half3 baseDiffuse_add = baseColor.rgb * diffuse * _Alpha;
	diffuse = baseDiffuse + baseDiffuse_add;


	//float2 baseUV = float2(i.posWorld.z / (_MapWidth), 1 - i.posWorld.x / (_MapHeight));
	//half4 baseColor = SAMPLE_TEXTURE2D(_BaseTex, sampler_BaseMap, baseUV);
	////half gray = 0.299 * diffuse.r + 0.587 * diffuse.g + 0.114 * diffuse.b;
	////half3 baseDiffuse = lerp(diffuse, gray * baseColor.rgb , _BaseColorIntensity);
	////diffuse = baseDiffuse;
	//half3 saveColor = diffuse;
	//diffuse.r = max(baseColor.r, diffuse.r);
	//diffuse.b = max(baseColor.b, diffuse.b);
	//diffuse.g = max(baseColor.g, diffuse.g);

	//half3 baseDiffuse = lerp(diffuse, saveColor * diffuse, _BaseColorIntensity);
	//diffuse = baseDiffuse;

	#endif


	#if SANGO_TERRAIN_TYPE
#if defined(SANGO_EDITOR)
	float  terrainTyperow = floor(i.posWorld.z / (_GridSize) % 2);    // /运算获取当前行
	float2 terrainTypegridUV = float2(i.posWorld.z / (_GridSize), 1 - i.posWorld.x / (_GridSize)+terrainTyperow * 0.5);
	float2 terrainTypebaseUV = float2(i.posWorld.z / (_MapWidth), 1 - i.posWorld.x / (_MapHeight));
	float2 terrainTypegridMaskUV = float2(terrainTypebaseUV.x, terrainTypebaseUV.y + terrainTyperow * 0.5 / (_MapHeight / _GridSize));
	float4 terrainTypeShowUV = SAMPLE_TEXTURE2D(_TerrainTypeMaskTex, smpPoint, terrainTypegridMaskUV);
	//float3 gammaToLinear8 = LinearToSRGB(terrainTypeShowUV.rgb);
	float3 gammaToLinear8 = terrainTypeShowUV.rgb;
					
	float2 tyUV = float2(terrainTypegridUV.x - floor(terrainTypegridUV.x), terrainTypegridUV.y - floor(terrainTypegridUV.y));
	float2 ttUV = gammaToLinear8.xy + float2(tyUV.x / _terrainTypeMaskCol, tyUV.y / _terrainTypeMaskRow);

	half4 tarrainTypeColor = SAMPLE_TEXTURE2D(_TerrainTypeTex, smpPoint, ttUV);

	diffuse = lerp(diffuse, diffuse * 0.5 + tarrainTypeColor.rbg, _TerrainTypeShowFlag * _terrainTypeAlpha);
	//diffuse = diffuse + tarrainTypeColor * _TerrainTypeShowFlag * _terrainTypeAlpha;
#if SANGO_BASE_COLOR
	half4 overColor = SAMPLE_TEXTURE2D(_TerrainOverlayTex, sampler_BaseMap, baseUV);
	diffuse = lerp(diffuse, overColor.rgb, _TerrainOverlayShowFlag);
#endif

#endif
	#endif

#if SANGO_GRID_COLOR
	float row = floor(i.posWorld.z / (_GridSize) % 2);    // /运算获取当前行
	float2 gridUV = float2(i.posWorld.z / (_GridSize), 1 - i.posWorld.x / (_GridSize)+row * 0.5);
	half4 gridColor = SAMPLE_TEXTURE2D(_GridTex, sampler_BaseMap, gridUV);
	float2 gridMaskUV = float2(baseUV.x, baseUV.y + row * 0.5 / (_MapHeight / _GridSize));
	half4 gridMaskColor = SAMPLE_TEXTURE2D(_GridMask, smpPoint, gridMaskUV);
	half4 rangeMaskColor = SAMPLE_TEXTURE2D(_RangeMask, smpPoint, gridMaskUV);

	half f_GridFlag = max(_GridFlag, gridMaskColor.g);
	f_GridFlag = max(f_GridFlag, gridMaskColor.b);
	f_GridFlag = max(f_GridFlag, gridMaskColor.r);

	half flag = saturate(gridColor.a * 1.8 * f_GridFlag);
	half4 darkMaskColor = SAMPLE_TEXTURE2D(_DarkMask, smpPoint, gridMaskUV);

	diffuse = lerp(diffuse, gridColor.rgb, gridColor.a * f_GridFlag * gridMaskColor.a);
	diffuse = lerp(diffuse, half3(0, 1, 0), flag * gridMaskColor.g);
	diffuse = lerp(diffuse, half3(0, 0, 1), flag * gridMaskColor.b);
	diffuse = lerp(diffuse, half3(1, 0, 0), flag * gridMaskColor.r);
	diffuse = lerp(diffuse, diffuse * half3(0.5, 0.5, 0.5), saturate(_DarkFlag * (1 - darkMaskColor.a)));
	diffuse = lerp(diffuse, diffuse * rangeMaskColor.rgb, rangeMaskColor.a);
#endif

#if SANGO_FACTION_MAP
	// 战略地图：关闭时（_FactionMapAlpha == 0）跳过采样与混合；
	// 开启时优先复用 SANGO_GRID_COLOR 已计算的 gridMaskUV，避免重复除法与取模。
	UNITY_BRANCH if (_FactionMapAlpha > 0.001)
	{
	#if SANGO_GRID_COLOR
		float2 factionUV = gridMaskUV;
	#else
		float factionRow = floor(i.posWorld.z / (_GridSize) % 2);
		float2 factionBaseUV = float2(i.posWorld.z / (_MapWidth), 1 - i.posWorld.x / (_MapHeight));
		float2 factionUV = float2(factionBaseUV.x, factionBaseUV.y + factionRow * 0.5 / (_MapHeight / _GridSize));
	#endif
		diffuse = SangoEvalFactionOverlay(i.posWorld.xz, factionUV, diffuse);
	}
#endif

	#if SANGO_BRUSH
	#if defined(SANGO_EDITOR)
	if(_BrushType > 0)
	{
		float size = _BrushSize;
		float2 uv = baseUV + (0.5f/size);
		uv = uv - _BrushUV.xy;
		uv *= size;
		half4 col = SAMPLE_TEXTURE2D(_BrushTex, smp_point_clamp,uv);
		// Keep the preview inside the same footprint as brush.shader, including the white fallback.
		if (any(uv < 0) || any(uv > 1)) col.a = 0;
		col.rgb = 1;
		col *= _BrushColor;
		/*float3 gammaToLinear8 = SRGBToLinear(col.rgb);
		col.rgb = gammaToLinear8;*/

		diffuse = lerp(diffuse, baseColor.rgb, _BrushUV.z);
		diffuse = lerp(diffuse, col.rgb, col.a);
	}
	else if (_Brush.w > 0)
	{
		float3 brushCenter = _Brush.xyz;
		float3 pixsPos = i.posWorld;
		brushCenter.y = 0;
		pixsPos.y = 0;
		float d = saturate(distance(brushCenter, pixsPos) / _Brush.w + 0.34);
		diffuse = lerp(half3(0, 0.9, 0), diffuse, d);
	}
	#endif
	#endif

#if SANGO_FLAG
	diffuse = diffuse * _Color.rgb * 0.6;
#else
	#if SANGO_WATER
		diffuse *= SangoWaterTint(i.posWorld, _Color.rgb);
	#elif SANGO_COLOR
		diffuse = diffuse * _Color.rgb;
	#endif
#endif

#if SANGO_FLASH
	diffuse = diffuse * _FlashFactor;
#endif
	//
	// light
	// 雾效处理
	#if SANGO_WATER
		half4 finalRGBA = half4(diffuse, _Alpha * _BaseMap_var.a * saturate(i.vertColor.a));
	#elif SANGO_TERRAIN
		half4 finalRGBA = half4(diffuse, _Alpha * saturate(i.vertColor.a));
	#else
		half4 finalRGBA = half4(diffuse,  saturate(i.vertColor.a));
	#endif

	#if SANGO_TEXT
		half4 col = SAMPLE_TEXTURE2D(_TextTex, sampler_BaseMap, i.ouv);
		finalRGBA.rgb = lerp(finalRGBA.rgb, col.rgb,  col.a);
	#endif

	#if SANGO_BLEND_HEIGHT
		finalRGBA.a = finalRGBA.a * saturate(pow( abs(i.posObject.y - _BlendHeight), _BlendPower));
	#endif

	#if SANGO_FOG && APPLY_FOG
		finalRGBA.rgb = MixFog(finalRGBA.rgb, i.fogCoord);

		/*float2 screenPos= i.screenPos .xy / i.screenPos .w;
		float depth = SAMPLE_TEXTURE2D_X(_CameraDepthTexture, sampler_CameraDepthTexture, screenPos).r;
		float depthValue = LinearEyeDepth(depth, _ZBufferParams);
		float linear01Depth = pow(saturate((depthValue - _MixBegin) / (_MixEnd - _MixBegin)), _MixPower);
		finalRGBA = lerp(finalRGBA, _FogColor, linear01Depth * _FogColor.a);*/
		//finalRGBA = float4(depthValue,depthValue,depthValue,1);
	#endif

	return finalRGBA;
}

#endif
