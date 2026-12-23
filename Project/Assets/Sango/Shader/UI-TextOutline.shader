Shader "UI/TextOutline"
{
    Properties
    {
        [PerRendererData] _MainTex("Main Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1, 1, 1, 1)
        _StencilComp("Stencil Comparison", Float) = 8
        _Stencil("Stencil ID", Float) = 0
        _StencilOp("Stencil Operation", Float) = 0
        _StencilWriteMask("Stencil Write Mask", Float) = 255
        _StencilReadMask("Stencil Read Mask", Float) = 255
        _ColorMask("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip("Use Alpha Clip", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent"
               "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "OUTLINE"
            Tags { "LightMode"="SRPDefaultUnlit" }
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            half4 _Color, _TextureSampleAdd;
            float4 _ClipRect;
            float _UIMaskSoftnessX, _UIMaskSoftnessY;

            struct appdata
            {
                float4 vertex : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0; // atlas xy, width, grayscale
                float4 bounds : TEXCOORD1;
                half4 outline : TEXCOORD2;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                float4 bounds : TEXCOORD1;
                half4 outline : TEXCOORD2;
                #ifdef UNITY_UI_CLIP_RECT
                float4 mask : TEXCOORD3;
                #endif
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.bounds = v.bounds;
                o.color = v.color * _Color;
                o.outline = v.outline;
                #ifdef UNITY_UI_CLIP_RECT
                float2 pixelSize = o.vertex.w / abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
                float4 rect = clamp(_ClipRect, -2e10, 2e10);
                o.mask = float4(v.vertex.xy * 2 - rect.xy - rect.zw,
                    0.25 / (0.25 * float2(_UIMaskSoftnessX, _UIMaskSoftnessY) + abs(pixelSize)));
                #endif
                return o;
            }

            half insideGlyph(float2 uv, float4 bounds)
            {
                float2 valid = step(bounds.xy, uv) * step(uv, bounds.zw);
                return valid.x * valid.y;
            }

            half coverage(float2 uv, float4 bounds)
            {
                return (tex2D(_MainTex, uv).a + _TextureSampleAdd.a) * insideGlyph(uv, bounds);
            }

            half4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv.xy;
                half4 face = tex2D(_MainTex, uv) + _TextureSampleAdd;
                half edge = 0;
                UNITY_BRANCH
                if (i.uv.z > 0)
                {
                    face.a *= insideGlyph(uv, i.bounds);
                    float2 r = _MainTex_TexelSize.xy * i.uv.z;
                    float2 x = float2(r.x, 0), y = float2(0, r.y);
                    edge = coverage(uv+x, i.bounds) + coverage(uv-x, i.bounds)
                         + coverage(uv+y, i.bounds) + coverage(uv-y, i.bounds);
                    UNITY_BRANCH
                    if (i.uv.z > 2.0)
                    {
                        float2 a = r * float2(0.8660254, 0.5);
                        float2 b = r * float2(0.5, 0.8660254);
                        float2 c = float2(a.x, -a.y), d = float2(b.x, -b.y);
                        edge += coverage(uv+a, i.bounds) + coverage(uv-a, i.bounds)
                              + coverage(uv+b, i.bounds) + coverage(uv-b, i.bounds)
                              + coverage(uv+c, i.bounds) + coverage(uv-c, i.bounds)
                              + coverage(uv+d, i.bounds) + coverage(uv-d, i.bounds);
                    }
                    else
                    {
                        float2 d = r * 0.70710678;
                        float2 e = float2(d.x, -d.y);
                        edge += coverage(uv+d, i.bounds) + coverage(uv-d, i.bounds)
                              + coverage(uv+e, i.bounds) + coverage(uv-e, i.bounds);
                    }
                    edge = saturate(edge) * i.outline.a * (1 - face.a);
                }
                // Compose the face over the outline, then fade both exactly once.
                half3 rgb = face.rgb * i.color.rgb * face.a + i.outline.rgb * edge;
                rgb = lerp(rgb, dot(rgb, half3(0.299, 0.587, 0.114)).xxx, i.uv.w);
                half fade = i.color.a;
                #ifdef UNITY_UI_CLIP_RECT
                half2 m = saturate((_ClipRect.zw - _ClipRect.xy - abs(i.mask.xy)) * i.mask.zw);
                fade *= m.x * m.y;
                #endif
                half4 result = half4(rgb, face.a + edge) * fade;
                #ifdef UNITY_UI_ALPHACLIP
                clip(result.a - 0.001);
                #endif
                return result;
            }
            ENDCG
        }
    }
}
