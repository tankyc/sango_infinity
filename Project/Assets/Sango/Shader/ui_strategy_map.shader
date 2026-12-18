Shader "Sango/ui_strategy_map"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {} // 保留 RawImage 按渲染器设置主纹理的接口。
        _Color ("Tint", Color) = (1,1,1,1) // 与画布顶点色共同调制最终结果。
        _FactionIdMap ("Faction Id Map", 2D) = "black" {} // 按格存储辖区槽号及地形类别。
        _FactionPalette ("Faction Palette", 2D) = "black" {} // 两行分别保存颜色和势力键。
        _BgTex ("Terrain Bounds Texture", 2D) = "white" {} // 未绑定地形时使用白底。
        _FogSoftMask ("Fog Soft Mask", 2D) = "white" {} // 使用地图渲染层已平滑的双通道遮罩。
        _FactionMapSize ("Map Size (W, H, 1/W, 1/H)", Vector) = (256,256,0.00390625,0.00390625) // 同时传递格数和纹素步长。
        _FactionPaletteWidth ("Palette Width", Float) = 256 // 包含保留槽和末尾的二次幂填充。
        _FactionShowAreaBorder ("Show Area Border", Float) = 1 // 只控制同势力内部的辖区线。
        _FogEnabled ("Fog Enabled", Float) = 0 // 迷雾关闭时直接使用完整舆图。
        _HighlightForceId ("Highlight Force Key", Float) = 0 // 零表示没有高亮目标。
        // UGUI 的 Mask 通过这些属性构造模板材质。
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Stencil
        {
            Ref [_Stencil] // 由父级遮罩分配的模板引用值。
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask] // 只检查当前遮罩层级使用的位。
            WriteMask [_StencilWriteMask] // 保留其他遮罩层的模板信息。
        }
        Cull Off
        Lighting Off
        ZWrite Off // 避免透明地图遮挡后续据点与文字。
        ZTest [unity_GUIZTestMode] // 屏幕空间和世界空间画布分别选择深度测试。
        Blend SrcAlpha OneMinusSrcAlpha // 使用非预乘透明度，与默认 UI 材质一致。
        ColorMask [_ColorMask] // 遮罩写入阶段允许关闭颜色输出。

        Pass
        {
            CGPROGRAM
            #pragma target 3.0 // 显式采样第零级纹理需要相应指令支持。
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT // 矩形遮罩使用独立的本地变体。
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #define SANGO_STRATEGY_UI 1 // 共享文件在此使用传统 CG 采样器。
            #include "strategy_overlay.hlsl"

            sampler2D _BgTex, _FogSoftMask;
            float _FogEnabled;
            float4 _ClipRect; // 由 CanvasRenderer 按可见区下发。
            half4 _Color;

            // 单独保留顶点的原始位置，供 RectMask2D 在画布坐标中裁剪。
            struct Varyings
            {
                float4 pos : SV_POSITION; // 裁剪空间位置仅用于光栅化。
                float2 uv : TEXCOORD0; // 背景、索引映射与迷雾的共同输入。
                float2 canvasPos : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.canvasPos = v.vertex.xy; // 矩形裁剪需要投影前的位置。
                o.uv = v.texcoord.xy;
                o.color = v.color * _Color; // 保留 CanvasGroup 的透明度。
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // 背景及软迷雾已经按整图展开，只有辖区索引查询需要奇列修正。
                float2 p = float2(i.uv.x,1-i.uv.y) * _FactionMapSize.xy; // 把左下原点转换为左上原点。
                half3 bg = tex2D(_BgTex,i.uv).rgb; // 水体和排除地形直接显示此颜色。
                half3 rgb = SangoEvalFactionOverlay(p,i.uv,bg);
                if (_FogEnabled > 0.5)
                {
                    // 红色通道为已探索度，绿色通道为当前视野。
                    half2 fog = tex2D(_FogSoftMask,i.uv).rg;
                    half3 paper = half3(0.79,0.69,0.51); // 未探索区域使用不透明的暖色纸面。
                    rgb = lerp(paper,rgb*lerp(0.55,1.0,fog.g),fog.r); // 先压暗失去视野的领地，再覆盖未知区域。
                }
                half4 result = half4(rgb,1)*i.color;
                #ifdef UNITY_UI_CLIP_RECT
                result.a *= UnityGet2DClipping(i.canvasPos,_ClipRect); // 裁剪只改变透明度，保留原始混合颜色。
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(result.a-0.001); // 与默认 UI 材质保持相同的弃片阈值。
                #endif
                return result;
            }
            ENDCG
        }
    }
    Fallback Off
}
