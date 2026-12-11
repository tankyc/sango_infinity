#ifndef HANTU_GATE_WEATHERING_INCLUDED
#define HANTU_GATE_WEATHERING_INCLUDED

float GateWeatherHash(float2 cell)
{
    float3 p = frac(cell.xyx * float3(.1031, .11369, .13787));
    p += dot(p, p.yzx + 19.19);
    return frac((p.x + p.y) * p.z);
}

float GateWeatherNoise(float2 uv)
{
    float2 cell = floor(uv);
    float2 fraction = frac(uv);
    fraction = fraction * fraction * (3 - 2 * fraction);
    return lerp(lerp(GateWeatherHash(cell), GateWeatherHash(cell + float2(1, 0)), fraction.x),
                lerp(GateWeatherHash(cell + float2(0, 1)), GateWeatherHash(cell + float2(1, 1)), fraction.x),
                fraction.y);
}

float3 GateStonePalette(float warmth, float footWeight)
{
    float3 wall = lerp(float3(.498,.503,.481), float3(.600,.519,.419), warmth);
    float3 foot = lerp(float3(.352,.366,.369), float3(.452,.411,.344), warmth);
    return lerp(wall, foot, footWeight);
}

float3 GateStoneWeather(float3 stone, float3 position)
{
    float3 normal = abs(normalize(cross(ddx(position), ddy(position))));
    float vertical = 1 - smoothstep(.30, .82, normal.y);
    float along = normal.x >= normal.z ? position.z : position.x;
    along += (position.x >= 0 ? 1 : -1) * 2.37 + (normal.z >= normal.x ? 21.41 : 0);
    float height = position.y;

    float broad = GateWeatherNoise(float2(along * .23, height * .44));
    float fine = GateWeatherNoise(float2(along * 2.29, height * 2.77));
    float stain = GateWeatherNoise(float2(along * .85 + .42 * fine, height * .27));
    float streak = smoothstep(.58, .82, stain) * smoothstep(1.45, 6.5, height) * vertical;
    float shoulderHeight = GateWeatherNoise(float2(along * .37, 3.17));
    float damp = 1 - smoothstep(.25, 1.03 + shoulderHeight * 1.65, height);
    float dampPatch = damp * lerp(.36, 1, broad);

    float salt = smoothstep(.61, .85, broad + .19 * (fine - .5));
    salt *= smoothstep(.23, 1.05, height) * (1 - smoothstep(1.70, 3.30, height)) * vertical;
    float lichen = smoothstep(.47, .72, broad * .62 + fine * .38);
    float lichenHorizon = max(damp * .87, .28 * smoothstep(6.5, 9.4, height));
    float3 patina = stone * float3(.68, .76, .68) + float3(.022, .029, .009);
    stone = lerp(stone, patina, lichen * lichenHorizon);
    stone -= float3(.072, .063, .062) * streak + float3(.048, .052, .043) * dampPatch;
    stone += float3(.110, .105, .086) * salt;
    stone += (broad - .5) * .067;
    return saturate(stone);
}

float3 GateTileWeather(float3 tile, float3 position)
{
    float2 plan = position.xz;
    float fading = GateWeatherNoise(plan * float2(.71, .47));
    float mottling = GateWeatherNoise(plan * 2.09);
    float firedTiles = smoothstep(.24, .82, fading * .71 + mottling * .29);
    float3 bleached = tile * float3(1.02, 1.04, 1.02) + float3(.105, .107, .089);
    float3 soot = tile * float3(.80, .85, .84);
    return lerp(soot, bleached, firedTiles);
}

float3 GateWoodWeather(float3 timber, float3 position)
{
    float run = position.z + position.x * .54;
    float scrub = GateWeatherNoise(float2(run * 2.72, position.y * .54));
    float loss = smoothstep(.54, .87, scrub);
    float shade = saturate(position.y * .35);
    float gray = dot(timber, float3(.33, .48, .19));
    float3 exposed = lerp(timber, gray * float3(1.05, .98, .83), .54) + float3(.040, .031, .020);
    return lerp(timber * lerp(.79, 1, shade), exposed, loss * .52);
}

#endif
