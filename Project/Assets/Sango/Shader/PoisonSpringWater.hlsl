#ifndef SANGO_POISON_SPRING_WATER
#define SANGO_POISON_SPRING_WATER

TEXTURE2D(_PoisonSpringMask);
SAMPLER(sampler_PoisonSpringMask);
float4 _PoisonSpringUV;

// 世界 Z 对应格列，X 对应行。毒泉区域外沿用原水色，省去遮罩采样。
half3 SangoWaterTint(float3 positionWS, half3 waterColor)
{
    float2 uv = positionWS.zx * _PoisonSpringUV.xy + _PoisonSpringUV.zw;
    half poison = 0;
    UNITY_BRANCH
    if (all(uv > 0) && all(uv < 1))
        poison = SAMPLE_TEXTURE2D_LOD(_PoisonSpringMask, sampler_PoisonSpringMask, uv, 0).r;
    return lerp(waterColor, half3(.54h, .26h, .68h), poison);
}
#endif
