# 戰鬥畫面研究：怪物影子＋背景焦距模糊（2026-11-27 起）

## 隔離方式（不干擾 Romtyui）

- 全部放在 `Assets/TYN/Research/BattleLook/`，**不改** `Assets/Romtyui` 的任何檔案、prefab、場景。
- 唯一的接點：我方的 `BattleRegionHook.Apply()` 最後一行呼叫 `BattleLookFx.Apply(this)`。
  Romtyui 在 SampleScene 測戰鬥時沒有這個 hook，所以完全不會看到效果。
- 重打包戰鬥（Stage_Battle_vN）不需要多做任何事：設定檔放在 `Resources/`，是執行期才掛上來的。
- 總開關：`Resources/BattleLookSettings.asset` → `Enabled`。取消勾選後，戰鬥畫面回到原樣。

## 怪物影子

- 怪物是 PSB 骨架（SpriteRenderer＋SpriteSkin，Default layer），不能複製一份來染黑，因為複製品不會跟著骨架動。
- 做法：
  1. 多兩台相機，跟戰鬥的 Main Camera 同位置，**只拍怪物**到半解析度的 RT。
  2. 用全螢幕 RawImage（放在 SceneCanvas 最上層，在背景之上、怪物畫布之下）畫成黑色剪影。
- 為什麼要兩台（黑底、白底）：戰鬥的 Renderer 上有一道全螢幕 pass，會把 alpha 寫成 1，只拍一張讀不到透明度。
  兩張相減就能得到覆蓋率：`a = 1 − (白底 − 黑底)`。
- 兩種樣式：
  - **Cast On Floor 打勾（目前預設）**：以地面線 `Ground Y` 為軸往下翻、壓扁、斜一點，像投影在路面上。
  - **Cast On Floor 不勾**：單純平移＋模糊的剪影，跟之前 `Explore/Art/EnemyShape` 手繪影子的樣子相同，
    但每隻怪自動都有，不用一隻畫一張。
- 已知限制：
  - 地面線目前是**全畫面同一條**。同一排怪的腳差不多高，所以還可以；如果之後有飛行怪或站位高低差大的陣型，
    要改成每隻怪各自的地面線。
  - SAN 故障的全螢幕 pass 也會套到影子相機上，SAN 低時影子可能跟著故障。這可能剛好合適，要看實際效果。
  - 成本：兩台相機只拍怪物（半解析度），很便宜。

## 背景焦距模糊（景深）

- URP 的景深靠深度，戰鬥全是 UI（不寫深度），所以用不了。
- 做法：進戰鬥時把背景圖烘一張「對焦帶清楚、上下越遠越糊」的版本換上去。
  只換**圖**，不換材質，因為他的背景掛著溶解材質（MAT_MonsterLightDissolve），換材質會壞。
  同一張圖只烘一次，有快取。
- 背景其實是**亮、暗兩張疊在一起**：`Background`（亮）和 `Background (1)`（暗）。
  怪物的燈光顯現（`PSBMonsterLightReveal`）會改共用材質 `MAT_MonsterLightDissolve` 的 `_FormBlend`／`_RevealLightIntensity`，
  背景用的是同一份材質，所以也一起被溶出來。
  兩張都要模糊，不然光照到和沒照到的地方清晰度會不一樣（2026-11-27 修正：第一版只糊了亮的那張）。
- 參數：`Focus Y`（對焦高度）、`Focus Band`（清楚的範圍）、`Focus Falloff`（過渡距離）、
  `Max Blur`（最遠處的模糊程度）、`Blur Downsample`／`Iterations`（模糊強度）。
- 調參數後要重進戰鬥，或在 BattleLookFx 元件上按右鍵選「重烘背景模糊」。

## 下一步（待決定）

- 美術確認影子樣式（投影 vs 剪影）、深淺、方向；對焦帶的高度。
- 若要正式採用：
  - 兩個 shader 要加進 Always Included Shaders（或改成材質資產引用），不然打包後 `Shader.Find` 找不到。
  - 跟 Romtyui 說一聲：他自己的 SampleScene 不會有這些效果，畫面會跟我們的流程版不同。
