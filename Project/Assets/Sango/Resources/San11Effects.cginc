float4x4 _ModelToClip;
sampler2D _MainTex;
half4 _Tint;
float4 _Frame;
#if defined(SANGO_CASCADE_FOG)
#include "../Shader/map_grid.hlsl"
sampler2D _FogMask;
float _MapWidth, _MapHeight, _GridSize, _FogEnabled;
#endif

struct EffectVaryings
{
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
    half4 color : TEXCOORD1;
#if defined(SANGO_CASCADE_FOG)
    float2 worldZX : TEXCOORD2;
#endif
};
EffectVaryings EffectVertex(float4 p : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
{
    EffectVaryings o;
    o.position = mul(_ModelToClip,p);
    o.uv = lerp(_Frame.xy, _Frame.zw, uv);
    o.color = color;
#if defined(SANGO_CASCADE_FOG)
    o.worldZX = mul(unity_ObjectToWorld, p).zx;
#endif
    return o;
}
half4 EffectPixel(EffectVaryings input) : SV_Target
{
    half4 c = tex2D(_MainTex,input.uv)*_Tint*input.color;
    c.a = saturate(c.a*2);
    clip(c.a - 0.004h);
#if defined(SANGO_CASCADE_FOG)
    // 与锚点的当前视野判定一致，已探索但已失去视野的水带和水花也不显示。
    if (_FogEnabled > 0.5)
    {
        SangoGrid grid = SangoGridAt(input.worldZX, float2(_MapWidth, _MapHeight), _GridSize);
        clip(tex2Dlod(_FogMask, float4(grid.maskUV, 0, 0)).g - 0.5);
    }
#endif
    return c;
}
