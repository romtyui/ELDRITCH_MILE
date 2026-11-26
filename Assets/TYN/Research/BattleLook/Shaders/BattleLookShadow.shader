// 戰鬥怪物影子：讀「只拍怪物」那台相機的畫面（RawImage 的貼圖），取 alpha 當剪影，
// 平移＋模糊後畫成黑色。畫在背景之上、怪物之下（RawImage 放在 SceneCanvas 裡）。
// 勾 _CastOnFloor 時改成以地面線為軸往下翻、壓扁、斜一點（投影在地上的樣子）。
Shader "UI/EldritchMile/BattleLookShadow"
{
    Properties
    {
        [PerRendererData] _MainTex ("Silhouette (black bg)", 2D) = "black" {}
        _WhiteTex ("Silhouette (white bg)", 2D) = "black" {}
        _Color ("Shadow Color", Color) = (0,0,0,0.55)
        _OffsetUV ("Offset (UV)", Vector) = (0.0125, -0.0167, 0, 0)
        _BlurUV ("Blur radius (UV)", Vector) = (0.004, 0.007, 0, 0)
        _CastOnFloor ("Cast On Floor", Float) = 0
        _GroundY ("Ground Y", Float) = 0.3
        _Squash ("Squash", Float) = 0.3
        _Skew ("Skew", Float) = 0.6

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _WhiteTex;
            fixed4 _Color;
            float4 _OffsetUV, _BlurUV;
            float _CastOnFloor, _GroundY, _Squash, _Skew;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };

            v2f vert (appdata v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.uv; o.color = v.color; return o; }

            float Alpha(float2 uv)
            {
                if (uv.x < 0 || uv.x > 1 || uv.y < 0 || uv.y > 1) return 0;
                // 戰鬥的 Renderer 有一道全螢幕 pass 會把 alpha 寫成 1，透明度讀不到 ——
                // 改成同一個畫面拍兩次（黑底、白底）：沒有東西的地方兩張差 1，完全不透明的地方兩張一樣。
                // 覆蓋率 a ＝ 1 −（白底 − 黑底）
                float3 d = tex2D(_WhiteTex, uv).rgb - tex2D(_MainTex, uv).rgb;
                return saturate(1.0 - (d.r + d.g + d.b) / 3.0);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 src = i.uv - _OffsetUV.xy;

                if (_CastOnFloor > 0.5)
                {
                    // 地面線以下：往上找「被翻下來」的那一點；地面線以上沒有影子
                    float below = _GroundY - i.uv.y;
                    if (below < 0) return 0;
                    float h = below / max(_Squash, 0.01);
                    src = float2(i.uv.x - _Skew * below - _OffsetUV.x, _GroundY + h);
                }

                // 3x3 帳篷濾波 —— 影子的邊不需要很精準，九次取樣就很柔
                float2 b = _BlurUV.xy;
                float a = Alpha(src) * 4;
                a += (Alpha(src + float2(b.x, 0)) + Alpha(src - float2(b.x, 0)) + Alpha(src + float2(0, b.y)) + Alpha(src - float2(0, b.y))) * 2;
                a += Alpha(src + b) + Alpha(src - b) + Alpha(src + float2(b.x, -b.y)) + Alpha(src + float2(-b.x, b.y));
                a /= 16;

                fixed4 c = _Color * i.color;
                c.a *= a;
                return c;
            }
            ENDCG
        }
    }
}
