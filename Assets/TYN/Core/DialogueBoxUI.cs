using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace EldritchMile.Core
{
    /// <summary>
    /// 全專案共用的對話框。同時負責兩種內容：
    ///
    ///   1. **角色說話** ── 有名字、立繪
    ///   2. **系統提示** ── 沒有說話者，用統一的公版格式（獲得道具、探索完成、判定結果…）
    ///
    /// 【為什麼要共用】原本探索有自己的 Popup_Panel / Loot_Panel，對話又有另一套 UI。
    /// 同一款遊戲裡兩種外觀的文字視窗會很割裂，而且每多一個 Stage 就要再做一份面板。
    /// 收斂成一個對話框之後，「獲得道具」只是系統提示的一種格式。
    /// </summary>
    public class DialogueBoxUI : MonoBehaviour
    {
        [Header("元件")]
        [Tooltip("整個對話框的開關對象（通常是 dialogbox）")]
        public GameObject root;

        [Tooltip("正文（text_box 裡的 TMP）")]
        public TextMeshProUGUI bodyText;

        [Tooltip("名字框物件。系統提示時會隱藏")]
        public GameObject nameBox;

        [Tooltip("名字文字")]
        public TextMeshProUGUI nameText;

        [Tooltip("立繪。系統提示時會隱藏。可留空")]
        public GameObject portraitRoot;
        public Image portraitImage;

        [Tooltip("選項框（option_box）。顯示純文字訊息時會自動隱藏 —— " +
                 "系統提示與一般對白都沒有選項，留著會擋住畫面也會誤導玩家")]
        public GameObject optionBox;

        [Tooltip("背景壓黑。可留空")]
        public GameObject dimmer;

        [Tooltip("點擊推進的按鈕。建議是蓋住整個對話框的透明 Button")]
        public Button advanceButton;

        [Tooltip("SKIP 鍵：跳到這一串的最後一句（2026-11-20）。要排在 Advance Button **後面**（畫在上層），\n" +
                 "不然點擊會被蓋住整個框的推進鍵吃掉。顯示與否由 PopupService 決定（後面還有句子才出現）")]
        public Button skipButton;

        [Header("打牌環節的對象大圖")]
        [Tooltip("生成在 Portrait Root 底下的對象化身 prefab。\n" +
                 "需含 Image（勾 Preserve Aspect）與機率標籤，掛 EncounterTargetView")]
        public EncounterTargetView targetViewPrefab;

        /// <summary>
        /// 打牌期間為 true —— 點擊只推進文字，**不會關閉對話框**。
        /// 因為對象大圖就在框裡，關掉的話玩家就沒有東西可以出牌了。
        /// </summary>
        public bool HoldOpen { get; set; }

        /// <summary>
        /// 選項正在顯示中 —— `Open()` 不可以把選項框關掉。
        ///
        /// 【為什麼需要】`Open()` 預設每次都關閉選項框，好讓純文字訊息不會殘留上一則的選項。
        /// 但**打牌時每出一張牌都會即時替換正文**（C18③），那也會走 `Open()` ——
        /// 結果選項在玩家出第一張牌的瞬間就整排消失，但環節還在等他選。
        ///
        /// 由 `DialogueOptionsPanel` 在顯示／收起選項時設定。
        /// </summary>
        public bool HoldOptions { get; set; }

        /// <summary>
        /// 立繪固定顯示中 —— 訊息不可以把它關掉。
        ///
        /// 【為什麼需要】`ShowSpeech` 與 `ShowSystem` 都是
        /// `portraitRoot.SetActive(圖 != null)` —— 也就是**每一句沒帶立繪的台詞
        /// 都會主動把立繪關掉**。對話節點的開場白、選項提示、判定結果全都沒帶圖，
        /// 於是角色一講話立繪就消失，掛在立繪上的點擊區也跟著死掉。
        ///
        /// 由 <see cref="SetPersistentPortrait"/> 開啟，`Hide()` 時清掉 ——
        /// 跟 <see cref="HoldOpen"/> 是同一個模式。
        /// </summary>
        public bool HoldPortrait { get; set; }

        /// <summary>
        /// 讓立繪**整段對話都留著**，不隨訊息開開關關。
        ///
        /// 傳 null 等於解除固定（立繪恢復成「有帶圖才顯示」）。
        /// </summary>
        public void SetPersistentPortrait(Sprite portrait)
        {
            HoldPortrait = portrait != null;

            if (portraitRoot != null) portraitRoot.SetActive(portrait != null);

            if (portraitImage != null)
            {
                // enabled 要一起處理，理由同 ShowSystem；設 null 時把圖也清掉，
                // 免得殘留的舊立繪在下次 portraitRoot 被打開時冒出來
                SetPortraitLayout(false);
                portraitImage.enabled = portrait != null;
                portraitImage.sprite = portrait;
            }
        }

        [Header("物件特寫（2026-11-02）")]
        [Tooltip("開箱、檢查物件時借立繪位置秀特寫圖用的框。\n" +
                 "立繪的框是直的（角色）、物件的圖是橫的，不換框的話寶箱會被拉成直的。圖本身維持比例")]
        public Vector2 closeUpSize = new Vector2(750f, 750f);

        [Tooltip("特寫的位置（相對立繪位置的中心）")]
        public Vector2 closeUpPosition = Vector2.zero;

        private Vector2 portraitHomeSize, portraitHomePos;
        private bool portraitHomeCaptured;

        /// <summary>切換立繪框：物件特寫（方框、維持比例）或角色（原本的直框）。</summary>
        private void SetPortraitLayout(bool closeUp)
        {
            if (portraitImage == null) return;
            RectTransform rt = portraitImage.rectTransform;
            if (!portraitHomeCaptured)
            {
                portraitHomeSize = rt.sizeDelta;
                portraitHomePos = rt.anchoredPosition;
                portraitHomeCaptured = true;
            }

            rt.sizeDelta = closeUp ? closeUpSize : portraitHomeSize;
            rt.anchoredPosition = closeUp ? closeUpPosition : portraitHomePos;
            portraitImage.preserveAspect = closeUp;
        }

        [Header("打字機")]
        [Tooltip("每秒顯示幾個字。設 0 = 不用打字機，直接全部顯示")]
        public float charsPerSecond = 40f;

        [Header("系統提示公版")]
        [Tooltip("系統提示時名字框顯示什麼。留空則隱藏名字框（2026-11-06 起預設留空）")]
        public string systemSpeakerName = "";

        [Tooltip("系統提示的文字顏色")]
        public Color systemTextColor = new Color(0.85f, 0.85f, 0.75f);

        [Tooltip("角色說話的文字顏色")]
        public Color speechTextColor = Color.white;

        [Header("公版格式（{0} 會被替換）")]
        [Tooltip("獲得單一道具")]
        public string itemGainedFormat = "獲得了 {0}。";

        [Tooltip("獲得多個道具時的開頭")]
        public string itemsGainedHeader = "獲得了：";

        [Tooltip("多個道具時每一行的格式")]
        public string itemLineFormat = "　· {0}";

        [Tooltip("容器是空的")]
        public string emptyContainerFormat = "{0} 裡面空空如也。";

        [Tooltip("開啟容器但有東西時的開頭")]
        public string containerOpenedFormat = "打開了 {0}。";

        public bool IsShowing { get; private set; }
        public bool IsTyping { get; private set; }

        /// 文字播完、玩家點擊推進時觸發
        public event System.Action OnAdvanced;

        private Coroutine typing;
        private Coroutine autoAdvance;

        /// <summary>
        /// 排定自動推進：文字打完後等 seconds 秒自動 Advance()。
        /// seconds <= 0 表示不自動，維持等玩家點擊。
        ///
        /// 用於「結束打牌 → 結算 → 獲得道具」這種連續播報 ——
        /// 玩家已經按了結束，不該還要再點好幾下才看得完後續。
        /// </summary>
        public void ScheduleAutoAdvance(float seconds)
        {
            CancelAutoAdvance();
            if (seconds <= 0f || !IsShowing) return;

            autoAdvance = StartCoroutine(AutoAdvanceRoutine(seconds));
        }

        private IEnumerator AutoAdvanceRoutine(float seconds)
        {
            while (IsTyping) yield return null;              // 先讓字打完
            yield return new WaitForSecondsRealtime(seconds); // 再給讀的時間

            autoAdvance = null;
            Advance();
        }

        private void CancelAutoAdvance()
        {
            if (autoAdvance != null)
            {
                StopCoroutine(autoAdvance);
                autoAdvance = null;
            }
        }

        private void Awake()
        {
            if (advanceButton != null) advanceButton.onClick.AddListener(Advance);
            HideImmediate();
        }

        // ==========================================
        // 點任意空白處推進（2026-10-25 美術要求）
        // ==========================================

        [Header("點任意空白處推進")]
        [Tooltip("對話框有內容時，點畫面上任何**空白處**都能推進，不必點在框上。\n\n" +
                 "「空白」的意思：滑鼠底下沒有會回應點擊的東西（按鈕、牌、寶箱、選項…都不算空白），\n" +
                 "而且不是蓋在對話框上面的介面（HUD、卡冊、選單、彈窗）。\n" +
                 "畫面上有選項要選時不推進 —— 不然一點就把選項跳掉了")]
        public bool advanceOnAnyClick = true;

        /// <summary>對話框是在哪一幀打開的。打開它的那一下點擊不能順便把它推進掉。</summary>
        private int openedFrame = -1;

        private static readonly List<UnityEngine.EventSystems.RaycastResult> clickHits =
            new List<UnityEngine.EventSystems.RaycastResult>();

        private void Update()
        {
            if (!advanceOnAnyClick || !IsShowing) return;

            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
            if (Time.frameCount <= openedFrame + 1) return;

            if (IsBlankClick(mouse.position.ReadValue())) Advance();
        }

        /// <summary>這一點是不是「空白」：底下沒有會回應點擊的東西、也不是蓋在對話框上面的介面、畫面上沒有選項。</summary>
        private bool IsBlankClick(Vector2 screenPos)
        {
            if (HoldOptions || (optionBox != null && optionBox.activeInHierarchy)) return false;

            DialogueOptionsPanel options = DialogueOptionsPanel.Instance;
            if (options != null && options.root != null && options.root.activeInHierarchy && options.Active.Count > 0) return false;

            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null) return true;

            var data = new UnityEngine.EventSystems.PointerEventData(es) { position = screenPos };
            clickHits.Clear();
            es.RaycastAll(data, clickHits);
            if (clickHits.Count == 0) return true;

            GameObject top = clickHits[0].gameObject;

            // ⚠️ 要排在「點在對話框自己身上」之前 —— 壓黑層跟對話框在同一個父物件底下
            // 對話框後面那層全螢幕壓黑：它身上的「點外面結束打牌」只在探索打牌時有作用 ——
            // 其他時候它就是空白，點了要推進
            if (dimmer != null && top == dimmer)
            {
                DialogueEncounterController enc = DialogueEncounterController.Instance;
                return enc == null || !enc.IsActive;
            }

            // 點在對話框自己身上 —— 推進鍵會處理，這裡再推一次就跳兩句
            if (top.transform.IsChildOf(transform)) return false;
            if (root != null && top.transform.IsChildOf(root.transform)) return false;

            // 會回應點擊的東西（按鈕、牌、寶箱…）讓它自己處理
            if (UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(top) != null) return false;
            if (UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerDownHandler>(top) != null) return false;

            // 蓋在對話框上面的介面（HUD、卡冊、選單、彈窗）上的空白不算 —— 那是別的視窗的地盤
            Canvas mine = GetComponentInParent<Canvas>();
            Canvas theirs = top.GetComponentInParent<Canvas>();
            if (mine != null && theirs != null && theirs.rootCanvas != mine.rootCanvas
                && theirs.rootCanvas.sortingOrder > mine.rootCanvas.sortingOrder) return false;

            return true;
        }

        // ==========================================
        // 對外 API
        // ==========================================

        /// <summary>
        /// 系統提示：沒有說話者，用公版樣式。
        ///
        /// closeUp 可選 —— 借立繪位置顯示互動對象的特寫圖（開箱、檢查物件時）。
        /// 這是冒險遊戲的慣例：把注意力從整個場景拉到「你正在處理的這個東西」。
        /// </summary>
        public void ShowSystem(string message, Sprite closeUp = null)
        {
            Open();

            SetName(systemSpeakerName);

            // 打牌期間立繪位置放的是對象大圖（SpawnTargetView 生成的），
            // 後續訊息不可以把它關掉，否則玩家就沒有東西可以出牌了。
            // HoldPortrait 期間不碰立繪 —— 否則每一句沒帶圖的訊息都會把它關掉
            if (spawnedTargets.Count == 0 && !HoldPortrait)
            {
                if (portraitRoot != null) portraitRoot.SetActive(closeUp != null);

                // enabled 要一起開 —— ClearTargetViews() 會把它關掉，
                // 只設 sprite 的話這張圖不會出現，而且不會有任何錯誤訊息
                if (portraitImage != null && closeUp != null)
                {
                    SetPortraitLayout(true);
                    portraitImage.sprite = closeUp;
                    portraitImage.enabled = true;
                }
            }

            if (bodyText != null) bodyText.color = systemTextColor;
            SetBody(message);
        }

        /// <summary>角色說話：有名字與立繪。</summary>
        public void ShowSpeech(string speaker, string message, Sprite portrait = null)
        {
            Open();

            SetName(speaker);

            // 同上：固定立繪期間，沒帶圖的台詞不該把角色關掉
            if (spawnedTargets.Count == 0 && !HoldPortrait)
            {
                if (portraitRoot != null) portraitRoot.SetActive(portrait != null);

                // enabled 要一起開，理由同 ShowSystem
                if (portraitImage != null && portrait != null)
                {
                    SetPortraitLayout(false);
                    portraitImage.sprite = portrait;
                    portraitImage.enabled = true;
                }
            }

            if (bodyText != null) bodyText.color = speechTextColor;
            SetBody(message);
        }

        // ==========================================
        // 系統提示公版
        // ==========================================

        /// <summary>獲得道具。單一與多個用不同格式。</summary>
        public void ShowItemsGained(IReadOnlyList<string> items)
        {
            if (items == null || items.Count == 0) return;

            if (items.Count == 1)
            {
                ShowSystem(string.Format(itemGainedFormat, items[0]));
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(itemsGainedHeader);
            for (int i = 0; i < items.Count; i++)
            {
                sb.AppendLine(string.Format(itemLineFormat, items[i]));
            }
            ShowSystem(sb.ToString().TrimEnd());
        }

        /// <summary>開啟容器。空的與有東西用不同格式。</summary>
        public void ShowContainerOpened(string containerName, IReadOnlyList<string> items)
        {
            if (items == null || items.Count == 0)
            {
                ShowSystem(string.Format(emptyContainerFormat, containerName));
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(string.Format(containerOpenedFormat, containerName));
            for (int i = 0; i < items.Count; i++)
            {
                sb.AppendLine(string.Format(itemLineFormat, items[i]));
            }
            ShowSystem(sb.ToString().TrimEnd());
        }

        // ==========================================
        // 顯示控制
        // ==========================================

        public void Hide()
        {
            StopTyping();
            CancelAutoAdvance();
            IsShowing = false;
            HoldOpen = false;
            HoldPortrait = false;
            ClearTargetViews();

            if (root != null) root.SetActive(false);
            if (dimmer != null) dimmer.SetActive(false);

            // ⚠️ 這幾個是**兄弟，不是 root 的子物件** —— 關 root 不會連帶關掉它們。
            //
            // `root` 以前指的是整塊 DialogueUI 畫布，所以關一個等於全關；
            // 但那也把氣泡、EncounterUI、RetryAskPanel 一起連坐關掉了（bark 被吞的原因）。
            // 改成只關對話框本體之後，這些就得各自點名。
            //
            // 漏掉的症狀是「立繪浮在主選單上」—— 因為沒有人關它。
            if (portraitRoot != null) portraitRoot.SetActive(false);
            if (optionBox != null) optionBox.SetActive(false);
            SetName(null);
        }

        /// <summary>
        /// 名字框（白框）與名字。沒有名字就**整個藏起來**，系統提示就是這樣（2026-11-06：
        /// 以前系統提示的名字框會顯示「※」，改成不顯示）。
        ///
        /// ⚠️ 名字文字是白框的**兄弟**，不是子物件 —— 只關白框的話字會留在畫面上，要兩個一起關。
        /// </summary>
        private void SetName(string speaker)
        {
            bool has = !string.IsNullOrEmpty(speaker);
            if (nameBox != null) nameBox.SetActive(has);
            if (nameText != null)
            {
                nameText.text = has ? speaker : "";
                nameText.gameObject.SetActive(has);
            }
        }

        public void HideImmediate() => Hide();

        /// <summary>
        /// 點擊推進：文字還在跑就跳完，跑完了就通知（由 PopupService 決定播下一則或收掉）。
        ///
        /// HoldOpen 期間不關閉 —— 打牌時對象大圖就在框裡，關掉玩家就沒東西可打了。
        /// </summary>
        /// <summary>
        /// 鎖住「點一下就關掉」。**結算那一頁用的。**
        ///
        /// 【為什麼需要】推進鍵是蓋住整個對話框的透明 Button ——
        /// 玩家在結算跳出來的當下隨手一點，就把「拿到了什麼」整頁跳掉了，
        /// 而那正好是他最需要看的一頁。鎖住之後這一頁只能由離開鍵收掉。
        ///
        /// 【為什麼不是直接停用 advanceButton】停用會連同 raycast 一起沒掉，
        /// 底下的東西就變成點得到了（專案裡踩過的坑 1）。在這裡擋掉才乾淨。
        ///
        /// ⚠️ **打字中的快轉不受影響** —— 鎖的是「關掉」不是「快轉」。
        /// 連字都不能快轉的話，讀得快的人只能乾等。
        /// </summary>
        public bool LockAdvance { get; set; }

        public void Advance()
        {
            if (!IsShowing) return;

            if (IsTyping)
            {
                SkipTyping();
                return;
            }

            if (LockAdvance) return;

            if (!HoldOpen) Hide();
            OnAdvanced?.Invoke();
        }

        /// <summary>
        /// 強制推進一格：文字還在跑就先補完，然後直接進到下一句（或關閉）。
        ///
        /// 與 Advance() 的差別：Advance() 在打字中只會「跳完文字」，
        /// 得再點一次才會推進 —— 那是給玩家點擊用的正確行為。
        /// 但「按結束」是一個明確的指令，玩家不會預期還要再點一下，
        /// 所以這裡一次做完。
        /// </summary>
        public void AdvanceImmediate()
        {
            if (!IsShowing) return;

            if (IsTyping) SkipTyping();
            Advance();
        }

        // ==========================================
        // 打牌環節的對象大圖
        // ==========================================

        /// <summary>
        /// 在立繪位置生成一個對象化身，回傳它。卡片會打在這上面。
        ///
        /// 【為什麼用生成而不是直接換 character 的圖】立繪 Image 的尺寸與比例是為人物
        /// 調好的，塞寶箱之類的圖會被拉伸。每次生成一個帶 Preserve Aspect 的新 Image，
        /// 什麼比例的圖都不會變形。
        /// </summary>
        public EncounterTargetView SpawnTargetView(IProbabilityTarget source, Sprite closeUp)
        {
            if (targetViewPrefab == null || portraitRoot == null)
            {
                Debug.LogWarning("[對話框] 沒有指定 Target View Prefab 或 Portrait Root，無法顯示對象大圖");
                return null;
            }

            ClearTargetViews();

            portraitRoot.SetActive(true);

            // ⚠️ 對象大圖與立繪**共用同一個位置**，所以要把立繪本身藏起來，
            //    否則開寶箱時角色會站在特寫圖後面。
            //    用 enabled 而不是 SetActive —— portraitImage 是 portraitRoot 的子物件，
            //    停用它整個 GameObject 會連帶影響之後想再顯示立繪時的還原。
            if (portraitImage != null) portraitImage.enabled = false;

            EncounterTargetView view = Instantiate(targetViewPrefab, portraitRoot.transform);
            view.Bind(source, closeUp);
            spawnedTargets.Add(view);

            return view;
        }

        /// <summary>
        /// 只有壓黑與對象大圖，沒有對話框（寶箱畫面，2026-11-02）。文字改由大圖上方那行字顯示。
        /// 要收掉時走一般的 Hide。
        /// </summary>
        public EncounterTargetView ShowTargetOnly(IProbabilityTarget source, Sprite closeUp)
        {
            if (root != null) root.SetActive(false);

            // 大圖要先生：SpawnTargetView 會清舊的大圖，順便把壓黑還原
            EncounterTargetView view = SpawnTargetView(source, closeUp);

            if (dimmer != null)
            {
                dimmer.SetActive(true);
                SetDimmerAlpha(closeUpDimAlpha);
            }

            return view;
        }

        [Tooltip("寶箱畫面的壓黑有多深。一般對話的壓黑是場景上 BLACK 那張圖自己的顏色，這裡只影響寶箱畫面")]
        [Range(0f, 1f)] public float closeUpDimAlpha = 0.9f;

        private float dimmerHomeAlpha = -1f;

        private void SetDimmerAlpha(float alpha)
        {
            Image img = dimmer != null ? dimmer.GetComponent<Image>() : null;
            if (img == null) return;

            if (dimmerHomeAlpha < 0f) dimmerHomeAlpha = img.color.a;

            Color c = img.color;
            c.a = alpha;
            img.color = c;
        }

        /// <summary>
        /// 收起對話框，壓黑與立繪留著（遭遇打牌，2026-11-02）。
        /// 算「沒有開著」：下一句台詞排進來就會直接把框叫回來，不必等玩家先點掉現在這一頁。
        /// </summary>
        public void Collapse()
        {
            StopTyping();
            CancelAutoAdvance();
            IsShowing = false;
            if (root != null) root.SetActive(false);
        }

        public void ClearTargetViews()
        {
            for (int i = 0; i < spawnedTargets.Count; i++)
            {
                if (spawnedTargets[i] != null) Destroy(spawnedTargets[i].gameObject);
            }
            spawnedTargets.Clear();

            if (dimmerHomeAlpha >= 0f) SetDimmerAlpha(dimmerHomeAlpha);

            // ⚠️ **不可以無條件把立繪打開。**
            //
            // 上面的 Destroy 要到這一幀結束才生效，但 enabled 是立刻的 ——
            // 中間這段時間，「上一次對話留下的角色立繪」會出現在還沒消失的近照後面。
            // 而且打牌結束後對話框常常還開著（`CloseWhenDrained()` 會等後續訊息播完），
            // 所以那不是一閃而過，是會停在畫面上。
            //
            // 正確的規則是「本來就該顯示立繪時才還原」＝ HoldPortrait。
            // 不該顯示的話連 sprite 一起清掉，免得下次有人把 portraitRoot 打開時
            // 又冒出上一個角色。
            if (portraitImage != null)
            {
                portraitImage.enabled = HoldPortrait;
                if (!HoldPortrait) portraitImage.sprite = null;
            }
        }

        private readonly List<EncounterTargetView> spawnedTargets = new List<EncounterTargetView>();

        /// <summary>
        /// 開啟對話框並回到「純文字」狀態。
        ///
        /// 選項框預設關閉 —— 只有明確要顯示選項時才由 Phase 4c 的打牌 UI 打開。
        /// 這樣不管上一則訊息留下什麼狀態，每次開啟都是乾淨的。
        /// </summary>
        private void Open()
        {
            if (!IsShowing) openedFrame = Time.frameCount;
            IsShowing = true;
            if (root != null) root.SetActive(true);
            if (dimmer != null) dimmer.SetActive(true);

            // 選項顯示中就不能關 —— 打牌時每出一張牌都會即時替換正文並走到這裡，
            // 無條件關閉的話選項會在玩家出第一張牌的瞬間整排消失
            if (optionBox != null && !HoldOptions) optionBox.SetActive(false);
        }

        /// <summary>Phase 4c：要顯示選項時由打牌 UI 呼叫。</summary>
        public void SetOptionsVisible(bool visible)
        {
            if (optionBox != null) optionBox.SetActive(visible);
        }

        private void SetBody(string message)
        {
            // 換內容就取消上一則排定的自動推進，否則新句子會被舊計時器提早跳掉
            CancelAutoAdvance();

            if (bodyText == null)
            {
                Debug.LogWarning($"[對話框] 沒有指定 Body Text，內容只能印出來：{message}");
                return;
            }

            StopTyping();

            // 停頓標籤（<停>、<停=1.2>）：換成看不見的零寬字元，打字機數到那個字就停一下（2026-11-25 文案需求）
            var pauses = new System.Collections.Generic.List<float>();
            message = EldritchMile.UI.TextFx.ExtractPauses(message, pauses, charsPerSecond > 0f ? PauseMarker : "");

            if (charsPerSecond <= 0f)
            {
                bodyText.text = message;
                bodyText.maxVisibleCharacters = int.MaxValue;
                IsTyping = false;
                return;
            }

            typing = StartCoroutine(TypeRoutine(message, pauses));
        }

        /// 停頓的位置記號。零寬空白：TMP 把它當成一個字（佔一格 characterInfo），但畫不出任何東西
        private const string PauseMarker = "\u200B";

        private IEnumerator TypeRoutine(string message, System.Collections.Generic.List<float> pauses)
        {
            IsTyping = true;

            bodyText.text = message;
            bodyText.ForceMeshUpdate();

            int total = bodyText.textInfo.characterCount;
            bodyText.maxVisibleCharacters = 0;

            // 停頓記號在第幾個字（照出現順序，跟 pauses 的秒數一一對應）
            var pauseAt = new System.Collections.Generic.List<int>();
            if (pauses != null && pauses.Count > 0)
            {
                TMP_CharacterInfo[] info = bodyText.textInfo.characterInfo;
                for (int i = 0; i < total && pauseAt.Count < pauses.Count; i++)
                    if (info[i].character == '\u200B') pauseAt.Add(i);
            }
            int nextPause = 0;

            float shown = 0f;
            while (shown < total)
            {
                shown += charsPerSecond * Time.unscaledDeltaTime;

                // 打到停頓記號：先顯示到它為止，停該停的秒數，再接著打
                if (nextPause < pauseAt.Count && shown > pauseAt[nextPause])
                {
                    shown = pauseAt[nextPause] + 1;
                    bodyText.maxVisibleCharacters = Mathf.Min(total, Mathf.FloorToInt(shown));
                    float wait = pauses[nextPause];
                    nextPause++;
                    if (wait > 0f) yield return new WaitForSecondsRealtime(wait);
                    continue;
                }

                bodyText.maxVisibleCharacters = Mathf.Min(total, Mathf.FloorToInt(shown));
                yield return null;
            }

            bodyText.maxVisibleCharacters = total;
            IsTyping = false;
            typing = null;
        }

        /// <summary>字直接打完（不推進）。SKIP 用。</summary>
        public void CompleteTyping()
        {
            if (IsTyping) SkipTyping();
        }

        public void SetSkipVisible(bool visible)
        {
            if (skipButton == null) return;
            visible &= IsShowing;
            if (skipButton.gameObject.activeSelf != visible) skipButton.gameObject.SetActive(visible);
        }

        private void SkipTyping()
        {
            StopTyping();
            if (bodyText != null) bodyText.maxVisibleCharacters = int.MaxValue;
            IsTyping = false;
        }

        private void StopTyping()
        {
            if (typing != null)
            {
                StopCoroutine(typing);
                typing = null;
            }
            IsTyping = false;
        }
    }
}
