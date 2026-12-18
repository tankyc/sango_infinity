#ifndef SANGO_STRATEGY_OVERLAY
#define SANGO_STRATEGY_OVERLAY
// 地表使用 URP 独立采样器，UGUI 使用纹理本身的 Point/Clamp 设置。
// 两条路径均固定第零级，避免动态分支和邻格循环内的隐式导数。
#ifdef SANGO_STRATEGY_UI
sampler2D _FactionIdMap, _FactionPalette;
float _HighlightForceId; // 零值代表没有悬停目标。
#define STRATEGY_READ(tex,uv) tex2Dlod(tex,float4(uv,0,0))
#else
TEXTURE2D(_FactionIdMap);
TEXTURE2D(_FactionPalette);
float4 _FactionCaptureInfo; // 中心 UV、当前半径、波前强度。
half4 _FactionCaptureColor; // 记录失守一方的旧旗色。
#define STRATEGY_READ(tex,uv) SAMPLE_TEXTURE2D_LOD(tex,SamplerState_Point_Clamp,uv,0)
#endif
float4 _FactionMapSize; // 前两项为列数和行数，后两项为单格纹理步长。
float _FactionPaletteWidth, _FactionShowAreaBorder;

// 横纵中心距分别归一化为一格。奇列下移半格，超过斜边时改用相邻列。
// 正六边形的横向中心距为纵向的 sqrt(3)/2，故距离平方的横向权重为 3/4。
float2 StrategyCenter(float2 p)
{
    float oddOffset = frac(floor(p.x) * 0.5); // 整数列乘半取小数，偶列为零、奇列为半格。
    float2 c = float2(floor(p.x), floor(p.y - oddOffset) + oddOffset) + 0.5; // 先找包含该点的错列矩形中心。
    float2 d = p - c; // 保留符号，用于确定斜邻居所在象限。
    if (dot(abs(d), float2(0.75,0.5)) > 0.5)
        c += sign(d) * float2(1,0.5); // 角落归属同时跨一列与半行。
    return c;
}

// 逻辑坐标向下，纹理坐标向上。越界视作空白，不能用 Clamp 复制边缘城池。
float4 StrategyId(float2 c)
{
    float2 cell = float2(c.x, c.y - frac(floor(c.x)*0.5)); // 剥离半格错位，回到索引纹理的像素中心。
    if (any(cell < 0) || any(cell >= _FactionMapSize.xy)) return 0;
    float2 uv = cell * _FactionMapSize.zw;
    uv.y = 1 - uv.y; // 配合 CPU 上传时的行翻转。
    return STRATEGY_READ(_FactionIdMap,uv);
}

// 保持 float 精度，先还原字节再合成完整的 16 位编号。
float StrategyKey(float4 data)
{
    return dot(round(data.rg * 255.0), float2(1,256));
}

float StrategyOwner(float slot)
{
    float2 uv = float2((slot+0.5)/_FactionPaletteWidth,0.75); // 第二行中心存放势力编号与外交分类。
    return StrategyKey(STRATEGY_READ(_FactionPalette,uv));
}

// 两种地表及预览共用完全相同的六条边。预览传入连续格坐标，地表从世界坐标换算。
inline half3 StrategyPaint(float2 worldXZ, float2 gridUV, half3 terrainDiffuse)
{
#ifdef SANGO_STRATEGY_UI
    float2 p = worldXZ; // 窗口已完成从 UV 到连续格坐标的变换。
    float alpha = 1; // 预览独立于三维叠加开关。
#else
    float2 p = worldXZ.yx / _GridSize; // 世界 Z 对应列，X 对应行。
    float alpha = _FactionMapAlpha;
#endif
    // 在连续坐标上取导数，避免格界处中心跳变导致线条忽粗忽细。
    float aa = clamp(max(fwidth(p.x),fwidth(p.y))*0.5,0.004,0.18);
    float2 c = StrategyCenter(p);
    float4 id = StrategyId(c);
    // 排除地格在任何配色、悬停、攻陷特效之前返回。山体边缘也不涂黑。
    if (id.a < 0.1 || id.b < 0.1 || (id.b > 0.4 && id.b < 0.6)) return terrainDiffuse;
    float slot = StrategyKey(id); // 零槽保留给无城池归属的荒野。
    float2 palUV = float2((slot+0.5)/_FactionPaletteWidth,0.25); // 采样第一行的中心，避免落到行分界处。
    half3 rgb = STRATEGY_READ(_FactionPalette,palUV).rgb;
#ifndef UNITY_COLORSPACE_GAMMA
    // 数据图关闭了自动解码，仅颜色行需要转回线性空间。
    rgb = pow(max(rgb,0.0),2.2);
#endif
    float owner = StrategyOwner(slot); // 国界按归属键判定，与实际显示颜色无关。
    float2 localHex = p-c;
    float country = 1, area = 1, coast = 1; // 分别记录到三类边界的最小距离。
    // 斜边邻格中心距在连续空间固定，转纹理时再扣回奇列偏移。
    [unroll] for (int k=0; k<6; k++)
    {
        float2 dir = float2(k<2 ? 0 : (k<4 ? -1 : 1), (k%2==0 ? -1 : 1)*(k<2 ? 1.0 : 0.5)); // 前两次查上下，其余四次查斜邻居。
        float dist = 0.5-dot(localHex*float2(0.75,1),dir); // 片元到该边垂直平分线的投影距离。
        if (dist > 0.34+aa) continue; // 超过发光范围的边不再读取邻居。
        float4 nextId = StrategyId(c+dir);
        // 海岸只在陆地侧略微提亮，不把海面当成无主国土。
        if (nextId.a < 0.1 || nextId.b < 0.1)
        {
            coast = min(coast,dist);
            continue;
        }
        if (nextId.b > 0.4 && nextId.b < 0.6) continue; // 山地边缘不参与国界判定。
        float nextSlot = StrategyKey(nextId);
        if (slot == nextSlot) continue; // 同一辖区无需再查询邻格调色板。
        if (StrategyOwner(nextSlot) != owner)
            country = min(country,dist);
        else if (owner > 0 && _FactionShowAreaBorder > 0.5)
            area = min(area,dist);
    }
    // 双侧各绘制一半宽度，内晕由界线向领地内部衰减。
    float ink = 1-smoothstep(0.075-aa,0.075+aa,country); // 国界两侧合计约占格距的百分之十五。
    float thin = 1-smoothstep(0.03-aa,0.03+aa,area); // 地域线宽为国界的四成。
    float glow = 1-smoothstep(0,0.32,country);
    glow = max(glow,0.18*(1-smoothstep(0,0.2,coast))); // 海岸光晕只保留低强度的陆地内缘。
    half luma = dot(terrainDiffuse,half3(0.299h,0.587h,0.114h)); // 用原始地表亮度保留山脊与阴影。
    half3 tinted = lerp(rgb,rgb*saturate(luma*1.65h+0.22h),0.65h);
    half3 stroke = half3(0.06h,0.05h,0.05h);
#ifdef SANGO_STRATEGY_UI
    float fill = owner > 0 ? lerp(0.65,0.94,glow) : 0.14; // 预览加强领地色，荒野仍然透出底图。
    if (_HighlightForceId > 0.5 && owner > 0)
    {
        if (owner == _HighlightForceId)
        {
            tinted = saturate(tinted*1.22+0.1);
            stroke = half3(1,0.9,0.53); // 选中势力的轮廓改用暖金色。
        }
        else tinted = lerp(tinted,dot(tinted,half3(0.299,0.587,0.114)).xxx,0.6)*0.56;
    }
#else
    float fill = owner > 0 ? lerp(0.45,0.75,glow) : 0.09; // 近边界逐渐加深，内部保留地形。
    // 波前混入旧旗色和柔光，进度完全由 CPU 控制，暂停时仍可自然消退。
    if (_FactionCaptureInfo.w > 0.001)
    {
        float2 delta = (gridUV-_FactionCaptureInfo.xy)*float2(_FactionMapSize.x/_FactionMapSize.y,1); // 按地图宽高比校正，避免波前被拉成椭圆。
        float band = (1-smoothstep(0,0.012,abs(length(delta)-_FactionCaptureInfo.z)))*_FactionCaptureInfo.w;
        tinted = lerp(tinted,_FactionCaptureColor.rgb,band*0.7)+band*0.28;
        fill = max(fill,band*0.8); // 保证波峰经过低透明度区域时仍然可见。
    }
#endif
    half3 result = lerp(terrainDiffuse,tinted,fill*alpha); // 最后绘制墨线，避免被涟漪覆盖。
    return lerp(result,stroke,max(ink,thin*0.36)*alpha);
}
// 在外层选择兼容路径，旧材质完全不访问未绑定的索引图。
inline half3 SangoEvalFactionOverlay(float2 worldXZ, float2 gridUV, half3 terrainDiffuse)
{
#ifndef SANGO_STRATEGY_UI
    if (_FactionPaletteWidth <= 0.5)
    {
        half4 old = STRATEGY_READ(_FactionMap,gridUV);
        return lerp(terrainDiffuse,old.rgb,saturate(old.a*_FactionMapAlpha*0.4));
    }
    else
#endif
        return StrategyPaint(worldXZ,gridUV,terrainDiffuse);
}
#undef STRATEGY_READ
#endif
