Shader "Sango/brush"
{
    Properties
    {
        _MainTex ("Canvas", 2D) = "white" {}
    }

    SubShader
    {
        ZTest Always Cull Off ZWrite Off Blend Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        struct Attributes { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
        struct Varyings { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; };
        Varyings vert(Attributes v)
        {
            Varyings o;
            o.vertex = TransformObjectToHClip(v.vertex.xyz);
            o.uv = v.uv;
            return o;
        }

        TEXTURE2D(_MainTex);
        TEXTURE2D(_BeforeTile);
        TEXTURE2D(_OriginalTex);
        TEXTURE2D(_BrushTex);
        SAMPLER(sampler_Point_Clamp);
        SAMPLER(sampler_Linear_Clamp);
        float4 _TileUV;
        float4 _BrushUV;
        float _BrushSize;
        half4 _BrushColor;
        float _BlendMode;
        ENDHLSL

        // 局部着色，输入是画布，输出为单块临时纹理。混合由着色器完成，不依赖目标缓冲的旧内容。
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv * _TileUV.xy + _TileUV.zw;
                float2 maskUV = (uv - _BrushUV.xy) * _BrushSize + .5;
                half4 current = SAMPLE_TEXTURE2D(_MainTex, sampler_Point_Clamp, uv);
                half alpha = SAMPLE_TEXTURE2D(_BrushTex, sampler_Linear_Clamp, maskUV).a * _BrushColor.a;
                half3 color = _BrushColor.rgb;
                if (_BlendMode > 1.5)
                    color = SAMPLE_TEXTURE2D(_OriginalTex, sampler_Linear_Clamp, uv).rgb;
                else if (_BlendMode > .5)
                    color *= SAMPLE_TEXTURE2D(_BeforeTile, sampler_Point_Clamp, i.uv).rgb;
                if (any(maskUV < 0) || any(maskUV > 1)) return current;
                return half4(lerp(current.rgb, color, saturate(alpha)), current.a);
            }
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment copyTile
            half4 copyTile(Varyings i) : SV_Target
            {
                return SAMPLE_TEXTURE2D(_MainTex, sampler_Point_Clamp, i.uv);
            }
            ENDHLSL
        }
    }
}
