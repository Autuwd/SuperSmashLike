// ============================================================
// M13_StageBackdrop.shader — M13 舞台远景层专用（Built-in RP / Unlit）
// 职责：给"天穹 / 远景剪影环 / 云海 / 地面雾带"这类**远景背板**用。
//
// 【重点·为什么不用 Standard 或内置 Unlit】
//   1) Standard 吃雾（Fog）。舞台雾浓度最高 0.022（地牢），距离 150 处雾因子
//      exp(-(0.022*150)^2) ≈ 1e-5 → 远景层会被雾整片洗成雾色，剪影完全消失。
//      本 shader 显式 `Fog { Mode Off }`，远景层保持自身颜色（远=更淡靠贴图本身做）。
//   2) 内置 Unlit/* 的雾支持随版本变化（不可控），且没有 Blend/ZWrite 可切换属性。
//   3) 同一材质既要做"不透明天穹"（写深度、Geometry 队列）又要做"透明剪影环/云海"
//      （SrcAlpha/OneMinusSrcAlpha、Transparent 队列），所以 Blend/ZWrite 做成属性，
//      由向导按用途设置（见 StageVisualWizard.MakeBackdropMat）。
// 【注意】Cull Off：背板可能被从背面看到（相机在环内、以及正交感相机俯视），
//         必须双面可见，否则会出现"半边看不见"的诡异缺口。
// ============================================================
Shader "SuperSmashLike/StageBackdrop"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _SrcBlend ("Src Blend", Float) = 5
        [HideInInspector] _DstBlend ("Dst Blend", Float) = 10
        [HideInInspector] _ZWrite ("ZWrite", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Cull Off
        Lighting Off
        ZWrite [_ZWrite]
        Blend [_SrcBlend] [_DstBlend]
        Fog { Mode Off }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv) * _Color;
                return c;
            }
            ENDCG
        }
    }

    Fallback Off
}
