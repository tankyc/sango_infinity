Shader "Sango/San11Performance"
{
    Properties
    {
        _MainTex ("WFTX", 2D) = "white" {}
        [HideInInspector] _AudiencePaint ("Paint", 2D) = "white" {}
        [HideInInspector] _Coverage ("MSAA cutouts", Float) = 0
    }
    SubShader
    {
        Cull Off
        Pass
        {
            ZWrite On
            ZTest LEqual
            AlphaToMask [_Coverage]
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            sampler2D _MainTex;
            float4x4 _ModelToClip, _Palette[32];
            float4 _LocalLight;
            half3 _StageLightColor;
            half4 _Tint;
            half _Coverage;

            struct Input
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 joints : TEXCOORD1;
                float4 weights : TEXCOORD2;
            };

            struct Output
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 light : TEXCOORD1;
            };

            Output Vert(Input v)
            {
                int4 j = int4(v.joints);
                float4x4 skin = _Palette[j.x] * v.weights.x + _Palette[j.y] * v.weights.y
                              + _Palette[j.z] * v.weights.z + _Palette[j.w] * v.weights.w;
                Output o;
                o.position = mul(_ModelToClip, mul(skin, v.position));
                o.uv = v.uv;
                float3 n = normalize(mul((float3x3)skin, v.normal));
                o.light = 0.74h + _StageLightColor * (0.44h * saturate(dot(n, _LocalLight.xyz)));
                return o;
            }

            half4 Frag(Output i) : SV_Target
            {
                half4 col = tex2D(_MainTex, i.uv);
                // Multisampling geometry alone leaves hard edges on the mane,
                // tail and foliage, which are all alpha-tested WFTX cards.
                half coverage = _Coverage > 0.5h ?
                    saturate((col.a - 0.45h) / max(fwidth(col.a), 0.01h) + 0.5h) :
                    step(0.45h, col.a);
                clip(coverage - 0.01h);
                return half4(col.rgb * i.light * _Tint.rgb + _Tint.a, coverage);
            }
            ENDHLSL
        }

        Pass
        {
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4x4 _ModelToClip;
            struct Output { float4 position : SV_POSITION; float2 offset : TEXCOORD0; };
            Output Vert(float4 vertex : POSITION)
            {
                Output o;
                o.position = mul(_ModelToClip, vertex);
                o.offset = vertex.xy;
                return o;
            }
            half4 Frag(Output i) : SV_Target
            {
                half falloff = saturate(1 - dot(i.offset, i.offset));
                return half4(0, 0, 0, 0.6h * falloff * falloff);
            }
            ENDHLSL
        }

        Pass
        {
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex EffectVertex
            #pragma fragment EffectPixel
            #include "San11Effects.cginc"
            ENDHLSL
        }
        Pass
        {
            ZWrite Off
            Blend SrcAlpha One, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex EffectVertex
            #pragma fragment EffectPixel
            #include "San11Effects.cginc"
            ENDHLSL
        }

        Pass
        {
            ZWrite On
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4x4 _ModelToClip;
            sampler2D _MainTex;
            struct Output { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
            Output Vert(float4 vertex : POSITION)
            {
                Output o;
                o.position = mul(_ModelToClip, vertex);
                o.uv = vertex.xy * 0.5 + 0.5;
                return o;
            }
            half4 Frag(Output i) : SV_Target
            {
                return half4(0, 0, 0, saturate(tex2D(_MainTex, i.uv).a * 2.0h));
            }
            ENDHLSL
        }

        Pass
        {
            ZWrite On
            ZTest LEqual
            AlphaToMask [_Coverage]
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex AudienceVertex
            #pragma fragment AudiencePixel
            #include "San11Audience.cginc"
            ENDHLSL
        }

        Pass
        {
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex AudienceVertex
            #pragma fragment AudienceOutline
            #include "San11Audience.cginc"
            ENDHLSL
        }

        Pass
        {
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 _Tint;
            float4 Vert(float4 vertex : POSITION) : SV_POSITION { return vertex; }
            half4 Frag() : SV_Target { return _Tint; }
            ENDHLSL
        }

        Pass
        {
            // The audience is composited onto a separate WFTX plate.
            // An additive glow contributes light without hiding the plate.
            ZWrite Off
            Blend SrcAlpha One, Zero One
            HLSLPROGRAM
            #pragma vertex EffectVertex
            #pragma fragment EffectPixel
            #include "San11Effects.cginc"
            ENDHLSL
        }
    }
}
