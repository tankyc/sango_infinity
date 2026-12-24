Shader "Sango/WorkshopUnit"
{
    Properties
    {
        _MainTex ("Color", 2D) = "white" {}
        _FrameRect ("Frame UV", Vector) = (0,0,1,1)
        _Base ("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma instancing_options maxcount:36 nolightprobe nolightmap
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Base, _FrameRect;
            float _Skin, _Flat, _Palette;
            float4x4 _Bones[128];
            struct Input
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 joints : TEXCOORD1;
                float4 weights : TEXCOORD2;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; half light : TEXCOORD1; half3 tint : COLOR; };
            Output vert(Input v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o;
                if (_Skin > .5)
                {
                    int4 j = int4(v.joints);
                    float4x4 skin = _Bones[j.x] * v.weights.x + _Bones[j.y] * v.weights.y +
                        _Bones[j.z] * v.weights.z + _Bones[j.w] * v.weights.w;
                    v.vertex = mul(skin, v.vertex);
                    v.normal = mul((float3x3)skin, v.normal);
                }
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = _FrameRect.xy + v.uv * _FrameRect.zw;
                o.tint = _Palette > .5 ? v.color.rgb * lerp(half3(1,1,1), _Base.rgb, v.color.a) : _Base.rgb;
                o.light = _Flat > .5 ? 1 : .62 + .38 * saturate(dot(UnityObjectToWorldNormal(v.normal), float3(.35,.84,-.4)));
                return o;
            }
            half4 frag(Output i) : SV_Target
            {
                half4 c = tex2D(_MainTex, i.uv);
                clip(c.a * _Base.a - .32);
                return half4(c.rgb * i.tint * i.light, 1);
            }
            ENDCG
        }
    }
}
