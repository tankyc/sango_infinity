#ifndef SANGO_MAP_GRID_INCLUDED
#define SANGO_MAP_GRID_INCLUDED

// 世界 Z 对应列，X 对应行。地格贴图只包含完整格，余下的地图边条沿用边格。
// 点采样固定在格心，软雾则连续插值，不施加奇列半格偏移。
struct SangoGrid
{
    float2 coord;
    float halfRow;
    float2 maskUV;
    float2 softUV;
};

SangoGrid SangoGridAt(float2 worldZX, float2 worldSize, float gridSize)
{
    float stepSize = max(gridSize, 1.0);
    // 格宽为整数，含奇列半格偏移的所有边界都落在半个世界单位的整数倍处。
    // 同时将位置与跨度换成所在半开区间的中点。例如 41 → 41.25，40.99 → 40.75。
    // 取整时离最近的格线至少 0.25，倒数乘法的尾差不会把压线点分到左格。
    float4 sampleCenter = floor(float4(worldZX, worldSize) * 2.0) * 0.5 + 0.25;
    float4 units = sampleCenter / stepSize;
    float2 count = max(floor(units.zw), 1.0);
    float2 texel = rcp(count);
    SangoGrid g;
    g.coord = worldZX / stepSize;
    float col = clamp(floor(units.x), 0.0, count.x - 1.0);
    g.halfRow = frac(col * 0.5);
    float row = clamp(floor(units.y - g.halfRow), 0.0, count.y - 1.0);
    g.maskUV = (float2(col, row) + 0.5) * texel;
    g.maskUV.y = 1.0 - g.maskUV.y;
    g.softUV = g.coord * texel;
    g.softUV.y = 1.0 - g.softUV.y;
    return g;
}

#endif
