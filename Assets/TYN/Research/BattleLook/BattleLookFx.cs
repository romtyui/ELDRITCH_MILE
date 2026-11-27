using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace EldritchMile.Research
{
    /// <summary>
    /// 戰鬥畫面研究（2026-11-27）：怪物影子＋背景焦距模糊。設定在 <see cref="BattleLookSettings"/>。
    ///
    /// ────────────────────────────────────────────────────────
    /// 【不干擾 Romtyui 的做法】
    ///   · 只由我方的 <see cref="BattleRegionHook"/> 在進戰鬥時叫 <see cref="Apply"/>，執行期才掛上來 ——
    ///     不改他的任何檔案、prefab、場景，他在 SampleScene 測戰鬥完全不會看到。
    ///   · 背景只換**圖**（模糊版），不換材質 —— 他的背景掛著溶解材質（MAT_MonsterLightDissolve），換材質會壞。
    ///   · 影子用自己的相機與 RenderTexture，不動他的四台相機。
    ///
    /// 【影子怎麼做】怪物是 PSB 骨架（SpriteRenderer＋SpriteSkin，Default layer），沒辦法複製一份來染黑 ——
    /// 複製品不會跟著骨架動。所以多一台相機**只拍怪物**到一張小 RT，再用全螢幕 RawImage 把那張圖的
    /// 透明度當剪影、平移＋模糊畫成黑色，放在背景之上、怪物之下。每一隻怪、每一幀的動作都自動有影子，
    /// 不用替每隻怪畫影子圖（先前 Explore/Art/EnemyShape 的手繪影子要一隻一張）。
    ///
    /// 【背景怎麼做】URP 的景深要深度，但戰鬥全是 UI（不寫深度）→ 用不了。
    /// 改成進戰鬥時把背景圖烘一張「對焦帶清楚、上下越遠越糊」的版本換上去（同一張圖只烘一次）。
    /// </summary>
    public class BattleLookFx : MonoBehaviour
    {
        /// <summary>進戰鬥時呼叫（BattleRegionHook.Apply 之後）。設定關掉時會把自己收乾淨。</summary>
        public static void Apply(BattleRegionHook hook)
        {
            if (hook == null) return;
            BattleLookSettings s = BattleLookSettings.Load();
            BattleLookFx fx = hook.GetComponent<BattleLookFx>();

            if (s == null || !s.enabled)
            {
                if (fx != null) fx.Teardown();
                return;
            }

            if (fx == null) fx = hook.gameObject.AddComponent<BattleLookFx>();
            fx.Setup(hook, s);
        }

        private BattleLookSettings settings;
        private BattleRegionHook hook;

        // 背景
        private readonly Dictionary<Image, Sprite> bgSources = new Dictionary<Image, Sprite>();   // 每一層的原圖
        private static readonly HashSet<Sprite> blurredSprites = new HashSet<Sprite>();
        private static readonly Dictionary<Sprite, Sprite> blurCache = new Dictionary<Sprite, Sprite>();
        private static Material blurMat;

        // 影子
        private Camera mainCam, shadowCam, shadowCamWhite;
        private RenderTexture shadowRT, shadowRTWhite;
        private RawImage shadowImage;
        private Material shadowMat;

        private void Setup(BattleRegionHook h, BattleLookSettings s)
        {
            hook = h;
            settings = s;
            enabled = true;

            ApplyBackground();
            EnsureShadow();
        }

        // ==========================================
        // 背景焦距模糊
        // ==========================================

        private void ApplyBackground()
        {
            foreach (Image img in BackgroundLayers())
            {
                // BattleRegionHook 每次進戰鬥都會換上這一區的原圖；換上的若已經是我們的模糊版就不動
                if (img.sprite != null && !blurredSprites.Contains(img.sprite)) bgSources[img] = img.sprite;

                Sprite src;
                if (!bgSources.TryGetValue(img, out src) || src == null) continue;

                if (!settings.backgroundBlur) { img.sprite = src; continue; }

                Sprite blurred;
                if (!blurCache.TryGetValue(src, out blurred) || blurred == null)
                {
                    blurred = BakeBlur(src, settings);
                    if (blurred == null) continue;
                    blurCache[src] = blurred;
                    blurredSprites.Add(blurred);
                }
                img.sprite = blurred;
            }
        }

        /// <summary>
        /// 要模糊的背景層。**不只 hook.background 那一張** ——
        /// 他的背景是「亮、暗」兩張疊在一起（Background ＝ 亮、Background (1) ＝ 暗），
        /// 怪物的燈光顯現（PSBMonsterLightReveal）透過共用材質在光照到的地方溶出亮的那張。
        /// 只糊一張的話，光照到和沒照到的地方清晰度會不一樣。
        /// 認法：跟 background 同一層、同樣大小、有圖的 Image。
        /// </summary>
        private List<Image> BackgroundLayers()
        {
            var list = new List<Image>();
            Image bg = hook != null ? hook.background : null;
            if (bg == null) return list;
            list.Add(bg);

            Transform parent = bg.transform.parent;
            if (parent == null) return list;
            Vector2 size = bg.rectTransform.rect.size;
            foreach (Transform t in parent)
            {
                if (t == bg.transform) continue;
                Image img = t.GetComponent<Image>();
                if (img == null || img.sprite == null) continue;
                if ((img.rectTransform.rect.size - size).sqrMagnitude > 1f) continue;
                list.Add(img);
            }
            return list;
        }

        /// <summary>重烘目前的背景（Play Mode 調參數後用；右鍵元件選單也可以）。</summary>
        [ContextMenu("重烘背景模糊")]
        public void RebakeBackground()
        {
            foreach (var kv in bgSources)
            {
                blurCache.Remove(kv.Value);
                if (kv.Key != null) kv.Key.sprite = kv.Value;
            }
            ApplyBackground();
        }

        private static Sprite BakeBlur(Sprite src, BattleLookSettings s)
        {
            if (blurMat == null)
            {
                Shader sh = Shader.Find("Hidden/EldritchMile/BattleLookBlur");
                if (sh == null) { Debug.LogWarning("[戰鬥研究] 找不到 BattleLookBlur shader"); return null; }
                blurMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            }

            Texture2D tex = src.texture;
            Rect r = src.textureRect;
            int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
            var scale = new Vector2(r.width / tex.width, r.height / tex.height);
            var offset = new Vector2(r.x / tex.width, r.y / tex.height);

            var sharp = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(tex, sharp, scale, offset);

            int ds = Mathf.Max(1, s.blurDownsample);
            int bw = Mathf.Max(8, w / ds), bh = Mathf.Max(8, h / ds);
            var a = RenderTexture.GetTemporary(bw, bh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var b = RenderTexture.GetTemporary(bw, bh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            a.filterMode = b.filterMode = FilterMode.Bilinear;
            Graphics.Blit(sharp, a);
            for (int i = 0; i < s.blurIterations; i++)
            {
                blurMat.SetVector("_Dir", new Vector2(1f, 0f)); Graphics.Blit(a, b, blurMat, 0);
                blurMat.SetVector("_Dir", new Vector2(0f, 1f)); Graphics.Blit(b, a, blurMat, 0);
            }

            var outRT = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            blurMat.SetTexture("_SharpTex", sharp);
            blurMat.SetFloat("_FocusY", s.focusY);
            blurMat.SetFloat("_FocusBand", s.focusBand);
            blurMat.SetFloat("_FocusFalloff", s.focusFalloff);
            blurMat.SetFloat("_MaxBlur", s.maxBlur);
            Graphics.Blit(a, outRT, blurMat, 1);

            var result = new Texture2D(w, h, TextureFormat.RGBA32, false, false) { name = src.name + " (焦距模糊)", wrapMode = TextureWrapMode.Clamp };
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = outRT;
            result.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            result.Apply(false, true);
            RenderTexture.active = prev;

            RenderTexture.ReleaseTemporary(sharp);
            RenderTexture.ReleaseTemporary(a);
            RenderTexture.ReleaseTemporary(b);
            RenderTexture.ReleaseTemporary(outRT);

            Vector2 pivot = new Vector2(src.pivot.x / src.rect.width, src.pivot.y / src.rect.height);
            Sprite sp = Sprite.Create(result, new Rect(0, 0, w, h), pivot, src.pixelsPerUnit, 0, SpriteMeshType.FullRect, src.border);
            sp.name = result.name;
            return sp;
        }

        // ==========================================
        // 怪物影子
        // ==========================================

        private void EnsureShadow()
        {
            if (!settings.shadows) { DestroyShadow(); return; }

            if (mainCam == null)
            {
                foreach (Camera c in hook.GetComponentsInChildren<Camera>(true))
                    if (c.name == "Main Camera") { mainCam = c; break; }
            }
            Image bg = hook.background;
            if (mainCam == null || bg == null || bg.canvas == null)
            {
                Debug.LogWarning("[戰鬥研究] 找不到戰鬥的 Main Camera 或背景畫布，影子先不做");
                return;
            }

            RenderTexture target = mainCam.targetTexture;
            int w = Mathf.Max(64, Mathf.RoundToInt((target != null ? target.width : Screen.width) * settings.shadowResolution));
            int h = Mathf.Max(64, Mathf.RoundToInt((target != null ? target.height : Screen.height) * settings.shadowResolution));

            // 拍兩次（黑底、白底）—— 戰鬥的 Renderer 有一道全螢幕 pass 會把 alpha 寫成 1，
            // 只拍一張讀不到透明度（實測整張 RT 都是不透明）。兩張相減才得到剪影，見 BattleLookShadow.shader
            shadowRT = EnsureRT(shadowRT, w, h, "BattleLook_ShadowRT_Black");
            shadowRTWhite = EnsureRT(shadowRTWhite, w, h, "BattleLook_ShadowRT_White");
            shadowCam = EnsureShadowCam(shadowCam, "BattleLook_ShadowCamera", Color.black, shadowRT);
            shadowCamWhite = EnsureShadowCam(shadowCamWhite, "BattleLook_ShadowCamera_White", Color.white, shadowRTWhite);

            if (shadowImage == null)
            {
                // 放在背景畫布的最上層（SceneRoot 之後）：背景之上；怪物在另一張排序更高的畫布（monsterCanvas），所以在影子之上。
                // 全螢幕撐滿、不放進 SceneRoot —— SceneRoot 會晃（震動、推近），影子要跟相機畫面一比一對齊
                var go = new GameObject("BattleLook_Shadows", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
                go.layer = bg.canvas.gameObject.layer;
                var rt = (RectTransform)go.transform;
                rt.SetParent(bg.canvas.transform, false);
                rt.SetAsLastSibling();
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
                shadowImage = go.GetComponent<RawImage>();
                shadowImage.raycastTarget = false;
            }

            if (shadowMat == null)
            {
                Shader sh = Shader.Find("UI/EldritchMile/BattleLookShadow");
                if (sh == null) { Debug.LogWarning("[戰鬥研究] 找不到 BattleLookShadow shader"); return; }
                shadowMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            }
            shadowImage.material = shadowMat;
            shadowImage.texture = shadowRT;
            shadowMat.SetTexture("_WhiteTex", shadowRTWhite);
            shadowImage.gameObject.SetActive(true);
            UpdateShadowParams();
        }

        private void UpdateShadowParams()
        {
            if (shadowMat == null || settings == null) return;
            shadowMat.SetColor("_Color", settings.shadowColor);
            shadowMat.SetVector("_OffsetUV", new Vector4(settings.shadowOffsetPx.x / 1920f, settings.shadowOffsetPx.y / 1080f, 0f, 0f));
            shadowMat.SetVector("_BlurUV", new Vector4(settings.shadowBlurPx / 1920f, settings.shadowBlurPx / 1080f, 0f, 0f));
            shadowMat.SetFloat("_CastOnFloor", settings.castOnFloor ? 1f : 0f);
            shadowMat.SetFloat("_GroundY", settings.groundY);
            shadowMat.SetFloat("_Squash", settings.floorSquash);
            shadowMat.SetFloat("_Skew", settings.floorSkew);
            if (shadowCam != null) shadowCam.cullingMask = settings.shadowLayers;
            if (shadowCamWhite != null) shadowCamWhite.cullingMask = settings.shadowLayers;
        }

        private static RenderTexture EnsureRT(RenderTexture rt, int w, int h, string name)
        {
            if (rt != null && rt.width == w && rt.height == h) return rt;
            if (rt != null) { rt.Release(); Destroy(rt); }
            return new RenderTexture(w, h, 16, RenderTextureFormat.ARGB32) { name = name };
        }

        private Camera EnsureShadowCam(Camera cam, string name, Color clear, RenderTexture rt)
        {
            if (cam == null)
            {
                var go = new GameObject(name);
                go.transform.SetParent(mainCam.transform, false);
                cam = go.AddComponent<Camera>();
            }
            cam.CopyFrom(mainCam);
            cam.transform.localPosition = Vector3.zero;
            cam.transform.localRotation = Quaternion.identity;
            cam.cullingMask = settings.shadowLayers;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = clear;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.targetTexture = rt;
            cam.depth = mainCam.depth - 1f;   // 先拍，Main Camera 畫 RawImage 時 RT 已經是這一幀的
            cam.enabled = true;
            var urp = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (urp == null) urp = cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            urp.renderType = UnityEngine.Rendering.Universal.CameraRenderType.Base;
            urp.renderPostProcessing = false;
            urp.renderShadows = false;
            return cam;
        }

        private void LateUpdate()
        {
            if (settings == null) return;
            if (!settings.enabled) { Teardown(); return; }

            // 參數即時生效（Play Mode 調 BattleLookSettings 用）
            if (settings.shadows && shadowImage == null) EnsureShadow();
            else if (!settings.shadows && shadowImage != null) DestroyShadow();
            UpdateShadowParams();

            // 戰鬥相機的視野可能被他的演出改動（推近、神牌）—— 每幀跟上
            if (mainCam != null)
                foreach (Camera c in new[] { shadowCam, shadowCamWhite })
                {
                    if (c == null) continue;
                    c.fieldOfView = mainCam.fieldOfView;
                    c.orthographic = mainCam.orthographic;
                    c.orthographicSize = mainCam.orthographicSize;
                    c.enabled = mainCam.isActiveAndEnabled;
                }
        }

        private void DestroyShadow()
        {
            if (shadowCam != null) Destroy(shadowCam.gameObject);
            if (shadowCamWhite != null) Destroy(shadowCamWhite.gameObject);
            if (shadowImage != null) Destroy(shadowImage.gameObject);
            if (shadowRT != null) { shadowRT.Release(); Destroy(shadowRT); }
            if (shadowRTWhite != null) { shadowRTWhite.Release(); Destroy(shadowRTWhite); }
            shadowCam = null; shadowCamWhite = null; shadowImage = null; shadowRT = null; shadowRTWhite = null;
        }

        /// <summary>全部收回去：背景換回原圖、影子拿掉。</summary>
        public void Teardown()
        {
            DestroyShadow();
            foreach (var kv in bgSources)
                if (kv.Key != null && blurredSprites.Contains(kv.Key.sprite)) kv.Key.sprite = kv.Value;
            enabled = false;
        }

        private void OnDisable()
        {
            if (shadowCam != null) shadowCam.enabled = false;
            if (shadowCamWhite != null) shadowCamWhite.enabled = false;
        }

        private void OnDestroy()
        {
            DestroyShadow();
            if (shadowMat != null) Destroy(shadowMat);
        }
    }
}
