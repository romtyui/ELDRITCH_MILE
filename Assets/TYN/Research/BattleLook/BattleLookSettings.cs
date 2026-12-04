using UnityEngine;

namespace EldritchMile.Research
{
    /// <summary>
    /// 戰鬥畫面研究（2026-11-27）：怪物影子＋背景焦距模糊的參數。
    ///
    /// 放在 Resources，由 <see cref="BattleLookFx"/> 自己載入 —— 不用在任何 prefab 上接線，
    /// 所以重打包戰鬥（Stage_Battle_vN）也不會掉。**只有我方的 BattleRegionHook 會叫它**，
    /// Romtyui 的 SampleScene 沒有那個 hook，完全碰不到。
    ///
    /// 關掉 Enabled ＝ 整個研究不存在（戰鬥畫面回到原樣）。Play Mode 中改數值會即時生效（背景模糊要重進戰鬥）。
    /// </summary>
    [CreateAssetMenu(menuName = "ELDRITCH MILE/Research/Battle Look Settings", fileName = "BattleLookSettings")]
    public class BattleLookSettings : ScriptableObject
    {
        [Tooltip("總開關。取消勾選 = 戰鬥畫面完全不受影響")]
        public bool enabled = true;

        // ──────────────────────────────────────────
        [Header("怪物影子（剪影投影）")]
        public bool shadows = true;

        [Tooltip("影子顏色。透明度 ＝ 影子多深")]
        public Color shadowColor = new Color(0f, 0f, 0f, 0.55f);

        [Tooltip("影子相對怪物的位移（1920x1080 畫面的像素）。往右下 ＝ 光從左上來")]
        public Vector2 shadowOffsetPx = new Vector2(24f, -18f);

        [Tooltip("影子的模糊半徑（像素）。美術稿那種邊緣柔和的剪影約 6～10")]
        [Range(0f, 30f)] public float shadowBlurPx = 8f;

        [Tooltip("投影到地上：影子以「地面線」為軸往下翻、壓扁、斜一點。取消 ＝ 單純的平移剪影（美術稿那種）")]
        public bool castOnFloor = false;

        [Tooltip("地面線在畫面上的高度（0 ＝ 底、1 ＝ 頂）。Cast On Floor 才用")]
        [Range(0f, 1f)] public float groundY = 0.3f;

        [Tooltip("投影壓扁的比例（越小越扁）")]
        [Range(0.05f, 1f)] public float floorSquash = 0.3f;

        [Tooltip("投影往旁邊斜多少")]
        [Range(-2f, 2f)] public float floorSkew = 0.6f;

        [Tooltip("影子用的畫面解析度比例。影子本來就是模糊的，0.5 就夠")]
        [Range(0.25f, 1f)] public float shadowResolution = 0.5f;

        [Tooltip("哪些 layer 的東西會有影子。怪物（PSB 骨架）在 Default")]
        public LayerMask shadowLayers = 1;

        // ──────────────────────────────────────────
        [Header("背景焦距模糊（景深）")]
        public bool backgroundBlur = true;

        [Tooltip("對焦的高度（0 ＝ 背景圖底、1 ＝ 頂）—— 怪物腳下那一帶")]
        [Range(0f, 1f)] public float focusY = 0.35f;

        [Tooltip("完全清楚的帶狀範圍（上下各多少）")]
        [Range(0f, 0.5f)] public float focusBand = 0.06f;

        [Tooltip("從清楚到最模糊的過渡距離")]
        [Range(0.01f, 1f)] public float focusFalloff = 0.3f;

        [Tooltip("最遠處的模糊程度（0 ＝ 不模糊、1 ＝ 全模糊）")]
        [Range(0f, 1f)] public float maxBlur = 1f;

        [Tooltip("模糊強度：先縮小幾倍再模糊（越大越糊）")]
        [Range(1, 8)] public int blurDownsample = 4;

        [Tooltip("模糊來回幾次（越多越平滑）")]
        [Range(1, 6)] public int blurIterations = 3;

        private static BattleLookSettings cached;

        /// <summary>Resources/BattleLookSettings。找不到就當作關閉。</summary>
        public static BattleLookSettings Load()
        {
            if (cached == null) cached = Resources.Load<BattleLookSettings>("BattleLookSettings");
            return cached;
        }
    }
}
