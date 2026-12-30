sampler2D _MainTex, _AudiencePaint;
float4x4 _ModelToClip, _Palette[32];
float4 _LocalLight, _Sight;
float _OutlineWidth;
half _Coverage;

struct AudienceInput
{
    float4 position : POSITION;
    float3 normal : NORMAL;
    half4 color : COLOR;
    float2 uv : TEXCOORD0;
    float4 joints : TEXCOORD1;
    float4 weights : TEXCOORD2;
};

struct AudienceOutput
{
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
    half shade : TEXCOORD1;
    half facing : TEXCOORD2;
    half4 diffuse : COLOR;
};

AudienceOutput AudienceVertex(AudienceInput v)
{
    int4 j = int4(v.joints);
    float4x4 skin = _Palette[j.x] * v.weights.x + _Palette[j.y] * v.weights.y
                  + _Palette[j.z] * v.weights.z + _Palette[j.w] * v.weights.w;
    float3 n = normalize(mul((float3x3)skin, v.normal));
    float4 p = mul(skin, v.position);
    p.xyz += n * _OutlineWidth;

    AudienceOutput o;
    o.position = mul(_ModelToClip, p);
    o.uv = v.uv;
    // 793728 writes max(dot(normal,c18),0) to the horizontal paint coordinate.
    o.shade = saturate(dot(n, _LocalLight.xyz));
    // A perspective eye is a point. An orthographic eye is a direction.
    o.facing = dot(n, p.xyz * _Sight.w - _Sight.xyz);
    // c4 = white. Mode 4 c24 is set by 40D1F0 -> 40A440 -> 44CB89.
    o.diffuse = saturate(v.color - half4(10,38,65,0)/255.0h);
    return o;
}

half4 AudiencePixel(AudienceOutput i) : SV_Target
{
    half4 col = tex2D(_MainTex, i.uv);
    col.a *= i.diffuse.a;
    half coverage = _Coverage > 0.5h ?
        saturate((col.a - 0.45h) / max(fwidth(col.a), 0.01h) + 0.5h) :
        step(0.45h, col.a);
    clip(coverage - 0.01h);
    half3 paint = tex2D(_AudiencePaint, float2(i.shade, 0.5)).rgb;
    // 44B528 MODULATE2X, then 44B5B4 MODULATE with paint.wft (LINK 4806).
    return half4(saturate(col.rgb * i.diffuse.rgb * 2.0h) * paint, coverage);
}

half4 AudienceOutline(AudienceOutput i) : SV_Target
{
    clip(i.facing);
    clip(tex2D(_MainTex, i.uv).a - 0.45h);
    return half4(0, 0, 0, 150.0h / 255.0h);
}
