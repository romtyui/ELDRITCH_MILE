using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace EldritchMile.EditorTools
{
    /// <summary>
    /// 把 UI 物件的縮放「攤平」：縮放改回 1，底下的尺寸、位置、字級照原本的倍率乘回去。
    /// **畫面上看起來完全一樣**，但之後在 Inspector 填的字級就是畫面上的大小。（2026-11-25）
    ///
    /// ────────────────────────────────────────────────────────
    /// 【為什麼需要】遭遇打牌的選項 answer_1~3 縮放 ×0.32，字級要填 64 畫面上才 20.5 ——
    /// 美術給的 pt 永遠對不上，每個人都得先猜倍率（見 Docs/Fonts.md「為什麼字級常常要設得比表上大」）。
    ///
    /// 【會一起換算的東西】（都是「像素」單位、會被縮放影響的）
    ///   · RectTransform：自己的 sizeDelta；底下每一層的 anchoredPosition、sizeDelta
    ///   · TMP：字級、自動縮放上下限、文字邊距
    ///   · LayoutGroup 的 padding／spacing、GridLayoutGroup 的格子大小、LayoutElement 的尺寸
    ///   · 九宮格／平鋪的 Image：Pixels Per Unit Multiplier 反過來除，邊框粗細不變
    ///   · Outline／Shadow 的偏移、RectMask2D 的 padding／softness
    /// 行距、字距是以字級為單位的，不用換。底下另外有自己縮放的子物件，縮放照留（它的內容一樣會乘）。
    ///
    /// 【不會處理的】程式裡寫死的像素值（例如移動幾 px 的動畫）。攤平前先確認那個物件的腳本沒有在動自己的位置或尺寸。
    /// 可以 Undo（Ctrl+Z）。
    /// </summary>
    public static class FlattenUIScale
    {
        private const string MenuPath = "Tools/Eldritch/攤平 UI 縮放（字級＝畫面大小）";

        [MenuItem(MenuPath)]
        private static void FlattenSelected()
        {
            int done = 0;
            foreach (GameObject go in Selection.gameObjects)
            {
                var rt = go.transform as RectTransform;
                if (rt == null) continue;
                if (Flatten(rt)) done++;
            }
            Debug.Log($"[攤平縮放] 處理了 {done} 個物件");
        }

        [MenuItem(MenuPath, true)]
        private static bool CanFlatten()
        {
            foreach (GameObject go in Selection.gameObjects)
                if (go.transform is RectTransform) return true;
            return false;
        }

        /// <summary>把 <paramref name="root"/> 的縮放攤平。縮放已經是 1（或不是等比）時不動，回傳 false</summary>
        public static bool Flatten(RectTransform root)
        {
            Vector3 sc = root.localScale;
            if (Mathf.Abs(sc.x - sc.y) > 0.0001f)
            {
                Debug.LogWarning($"[攤平縮放]「{root.name}」不是等比縮放（{sc}），跳過", root);
                return false;
            }
            float s = sc.x;
            if (Mathf.Abs(s - 1f) < 0.0001f || s <= 0f) return false;

            string undo = "攤平 UI 縮放";
            Undo.RecordObject(root, undo);
            root.sizeDelta *= s;
            root.localScale = new Vector3(1f, 1f, sc.z);

            ScaleComponents(root.gameObject, s, undo);

            foreach (RectTransform child in root.GetComponentsInChildren<RectTransform>(true))
            {
                if (child == root) continue;
                Undo.RecordObject(child, undo);
                child.anchoredPosition *= s;
                child.sizeDelta *= s;
                ScaleComponents(child.gameObject, s, undo);
            }

            EditorUtility.SetDirty(root);
            if (!Application.isPlaying && root.gameObject.scene.IsValid())
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.gameObject.scene);

            Debug.Log($"[攤平縮放]「{root.name}」×{s:0.###} → 1，底下的尺寸與字級已乘回去", root);
            return true;
        }

        private static void ScaleComponents(GameObject go, float s, string undo)
        {
            foreach (TMP_Text t in go.GetComponents<TMP_Text>())
            {
                Undo.RecordObject(t, undo);
                t.fontSize *= s;
                t.fontSizeMin *= s;
                t.fontSizeMax *= s;
                t.margin *= s;
                EditorUtility.SetDirty(t);
            }

            foreach (LayoutGroup lg in go.GetComponents<LayoutGroup>())
            {
                Undo.RecordObject(lg, undo);
                RectOffset p = lg.padding;
                lg.padding = new RectOffset(Mathf.RoundToInt(p.left * s), Mathf.RoundToInt(p.right * s),
                                            Mathf.RoundToInt(p.top * s), Mathf.RoundToInt(p.bottom * s));
                var hv = lg as HorizontalOrVerticalLayoutGroup;
                if (hv != null) hv.spacing *= s;
                var grid = lg as GridLayoutGroup;
                if (grid != null) { grid.cellSize *= s; grid.spacing *= s; }
                EditorUtility.SetDirty(lg);
            }

            foreach (LayoutElement le in go.GetComponents<LayoutElement>())
            {
                Undo.RecordObject(le, undo);
                if (le.minWidth > 0f) le.minWidth *= s;
                if (le.minHeight > 0f) le.minHeight *= s;
                if (le.preferredWidth > 0f) le.preferredWidth *= s;
                if (le.preferredHeight > 0f) le.preferredHeight *= s;
                EditorUtility.SetDirty(le);
            }

            foreach (Image im in go.GetComponents<Image>())
            {
                if (im.type != Image.Type.Sliced && im.type != Image.Type.Tiled) continue;
                Undo.RecordObject(im, undo);
                im.pixelsPerUnitMultiplier /= s;
                EditorUtility.SetDirty(im);
            }

            foreach (Shadow sh in go.GetComponents<Shadow>())   // Outline 也是 Shadow
            {
                Undo.RecordObject(sh, undo);
                sh.effectDistance *= s;
                EditorUtility.SetDirty(sh);
            }

            foreach (RectMask2D m in go.GetComponents<RectMask2D>())
            {
                Undo.RecordObject(m, undo);
                m.padding *= s;
                m.softness = new Vector2Int(Mathf.RoundToInt(m.softness.x * s), Mathf.RoundToInt(m.softness.y * s));
                EditorUtility.SetDirty(m);
            }
        }
    }
}
