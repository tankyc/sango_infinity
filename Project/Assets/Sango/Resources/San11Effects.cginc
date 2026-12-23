float4x4 _ModelToClip;
sampler2D _MainTex;
half4 _Tint;
float4 _Frame;
struct EffectVaryings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; half4 color : TEXCOORD1; };
EffectVaryings EffectVertex(float4 p : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
{
    EffectVaryings o;
    o.position = mul(_ModelToClip,p);
    o.uv = lerp(_Frame.xy, _Frame.zw, uv);
    o.color = color;
    return o;
}
half4 EffectPixel(EffectVaryings input) : SV_Target
{
    half4 c = tex2D(_MainTex,input.uv)*_Tint*input.color;
    c.a = saturate(c.a*2);
    clip(c.a - 0.004h);
    return c;
}
