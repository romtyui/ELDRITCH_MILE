// 戰鬥背景「焦距模糊」用的烘焙 shader（Graphics.Blit 用，不畫在畫面上）。
// Pass 0：分離式高斯模糊（方向由 _Dir 決定，跑兩次 ＝ 橫＋直）
// Pass 1：合成 —— 依高度在清楚原圖與模糊圖之間混合（對焦帶以外越遠越糊）
Shader "Hidden/EldritchMile/BattleLookBlur"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _SharpTex ("Sharp", 2D) = "white" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex; float4 _MainTex_TexelSize;
        sampler2D _SharpTex;
        float2 _Dir;
        float _FocusY, _FocusBand, _FocusFalloff, _MaxBlur;

        struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
        v2f vert (appdata_img v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag (v2f i) : SV_Target
            {
                float2 d = _Dir * _MainTex_TexelSize.xy;
                // 9-tap 高斯（權重 1 8 28 56 70 56 28 8 1 /256 合併成 5 次取樣）
                fixed4 c = tex2D(_MainTex, i.uv) * 0.2270270270;
                c += tex2D(_MainTex, i.uv + d * 1.3846153846) * 0.3162162162;
                c += tex2D(_MainTex, i.uv - d * 1.3846153846) * 0.3162162162;
                c += tex2D(_MainTex, i.uv + d * 3.2307692308) * 0.0702702703;
                c += tex2D(_MainTex, i.uv - d * 3.2307692308) * 0.0702702703;
                return c;
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 sharp = tex2D(_SharpTex, i.uv);
                fixed4 blur = tex2D(_MainTex, i.uv);
                float dist = abs(i.uv.y - _FocusY);
                float t = saturate((dist - _FocusBand) / max(_FocusFalloff, 0.0001));
                t = t * t * (3.0 - 2.0 * t);
                return lerp(sharp, blur, t * _MaxBlur);
            }
            ENDCG
        }
    }
}
