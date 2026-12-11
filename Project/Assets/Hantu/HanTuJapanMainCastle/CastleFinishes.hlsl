#ifndef HANTU_CASTLE_FINISHES
#define HANTU_CASTLE_FINISHES

TEXTURE2D(_CastleFinishes);
SAMPLER(sampler_CastleFinishes);

half CastleFinish(float2 uv, float slot)
{
    // Match the atlas generator's four columns, 256px cells and wrap padding.
    const float2 atlasSize = float2(1024.0, 512.0);
    slot = floor(slot + .5);
    float2 cell = float2(slot - 4.0 * floor(slot * .25), floor(slot * .25));
    float2 atlasUV = (cell * 256.0 + 24.0 + frac(uv) * 208.0) / atlasSize;
    float2 gradientX = ddx(uv) * 208.0;
    float2 gradientY = ddy(uv) * 208.0;
    float footprint = max(length(gradientX), length(gradientY));
    // Fade undersampled detail and keep filtered samples inside the wrap padding.
    float shrink = min(1.0, 16.0 / max(footprint, 1.0));
    half texel = SAMPLE_TEXTURE2D_GRAD(_CastleFinishes, sampler_CastleFinishes, atlasUV,
        gradientX * shrink / atlasSize, gradientY * shrink / atlasSize).r;
    half patterned = .47h + .81h * texel;
    return lerp(patterned, 1.0h, smoothstep(8.0, 28.0, footprint));
}

#endif
