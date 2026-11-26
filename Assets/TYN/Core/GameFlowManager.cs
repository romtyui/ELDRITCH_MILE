using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EldritchMile.Core
{
    /// <summary>
    /// 唯一的流程總管。
    ///
    /// 【兩個正交的軸】(設計文件 §4.1)
    ///   Stage      ── 互斥，同時只有一個（Menu / Explore / Battle / Shop…）
    ///   MapOverlay ── 常駐覆蓋層，只有「下拉 / 收起」兩態
    ///
    /// 整條流程恆為：
    ///   Stage 結束 → 地圖下拉(自動) → 玩家選節點 → 地圖收起 → 載入新 Stage
    ///
    /// 戰鬥線與事件線走的是**同一個** pattern，戰鬥只是 Stage 的一種。
    ///
    /// 【鐵則】
    ///   1. 任何 Stage 切換與地圖開合都必須經過本類別。Stage 內不得有 SceneManager。
    ///   2. Stage 結束是自動回報（NotifyStageComplete），不是玩家按返回鈕。
    /// </summary>
    public class GameFlowManager : MonoBehaviour
    {
        public static GameFlowManager Instance { get; private set; }

        [Header("組件")]
        public StageHost stageHost;
        public MapOverlayController mapOverlay;

        [Header("地圖生成")]
        [Tooltip("地圖生成參數。留空會產生一張最小地圖並警告")]
        public MapGenerationSettings mapSettings;

        [Header("地區（2026-10-18）")]
        [Tooltip("一場 run 從哪一區開始。留空 = 沒有地區概念，照上面的 mapSettings／encounterPool 跑（舊行為）。\n\n" +
                 "地區自己沒填的欄位（地圖設定、敵人池…）一樣退回這裡的那一格。")]
        public RegionData startingRegion;

        [Tooltip("其他地區。**從起始地區的出口清單連得到的不用再列**，會自己找到 ——\n" +
                 "這一格是給「只靠劇情傳送、沒有通道連過去」的地區用的")]
        public List<RegionData> extraRegions = new List<RegionData>();

        [Tooltip("走進「還沒做好」的通道時播的系統提示（RegionData.travelReady = false）。\n" +
                 "一行一句、依序播。名字框顯示的是 DialogueBoxUI 的「系統提示公版」那個符號。\n" +
                 "{0} = 目標地區名（沒填就是 id）")]
        [TextArea(1, 3)]
        public List<string> gateUnfinishedLines = new List<string>
        {
            "通道的另一頭一片漆黑，什麼也看不清。",
            "（通往「{0}」的通道尚未完成，請繼續原本的路。）",
        };

        [Header("道具")]
        [Tooltip("道具資料庫（id → 顯示名／圖示）。\n" +
                 "掛在這裡是因為背包本身（RunContext.inventory）就由本類別持有。\n" +
                 "留空不會壞，只是玩家會看到 id（例如「lockpick」）而不是「撬棍」")]
        public ItemDatabase itemDatabase;

        [Header("事件")]
        [Tooltip("**打完 Boss 之後演的那一段**（第一輪體驗結束的獨白）。\n\n" +
                 "留空 = 打完 Boss 直接回主選單（舊行為）。\n\n" +
                 "【為什麼借用事件模組】它已經有的東西正好是這一段需要的：\n" +
                 "一句一句播、名字框、結果文字、專屬的結束鍵。\n" +
                 "另外寫一個「結局 Stage」等於把那些再做一次。\n\n" +
                 "⚠️ 這一筆的 `weight` 要是 **0** —— 不然它會跑進隨機事件池，\n" +
                 "玩家在第三站就會看到結局獨白。它只由這裡指名播放。")]
        public EventData runFinishedEvent;

        [Tooltip("**中途死掉**時演的那一段。留空 = 沿用上面那一筆。\n\n" +
                 "【為什麼可以共用】《文本.md》那段獨白本來就寫得兩邊都成立 ——\n" +
                 "「恭喜你，決定了世界的末路／恭喜你，迎向了人生的終點」\n" +
                 "說的既是通關也是死亡，而「再一次...開始你的旅途吧」正是輪迴的入口。\n\n" +
                 "要讓死亡有自己的說法時再另外填一筆，程式不用動。\n\n" +
                 "⚠️ 兩筆的 `weight` 都要是 0，理由同上。")]
        public EventData runFailedEvent;

        [Tooltip("隨機事件庫。留空則永遠不會觸發事件（不會壞，只是沒有事件）")]
        public EventLibrary eventLibrary;

        [Tooltip("這一區的戰鬥節點會遇到誰。留空 = 每一場都交給戰鬥組自己抽怪。\n\n" +
                 "在開新 run、地圖生成之後套用一次（見 EncounterPlanner）")]
        public EncounterPool encounterPool;

        [Header("角色")]
        [Tooltip("角色資料庫（id → 名字／立繪／寒暄）。\n" +
                 "留空不會壞，只是氣泡與對話框會顯示 id 而不是「時藏」")]
        public CharacterDatabase characterDatabase;

        [Header("啟動")]
        [Tooltip("遊戲啟動後要進入的第一個 Stage。\n" +
                 "填 Menu 而且 StageHost 有登記 Hall 時，會改進大廳的標題畫面（見 TitleStage）")]
        public StageType bootStage = StageType.Menu;

        [Tooltip("一輪結束（死亡或通關，結局演完）之後：\n" +
                 "勾 = 直接站在大廳（不再看一次標題）；不勾 = 回標題畫面。\n" +
                 "沒有登記 Hall 時一律回舊的主選單。（2026-11-23 暫定勾，待團隊確認）")]
        public bool runEndReturnsToHall = true;

        [Tooltip("開局身上的錢。**佔位值** —— 經濟還沒設計，這只是為了讓商店能測。\n" +
                 "定案後這個值多半會改由遺產或難度決定，不會留在這裡")]
        [Min(0)] public int startingMoney = 0;

        [Tooltip("食物欄幾格。食物同種類不疊加、一個佔一格，滿了再拿到會跳選擇視窗（吃掉舊的或丟掉一個）。\n"
                 + "要跟快捷欄的格子數一致（美術排的是 3 格）")]
        [Min(1)] public int foodSlots = 3;

        [Tooltip("開局的戰鬥牌組。大綱裡是坎貝爾幫你準備的那一套。\n\n" +
                 "⚠️ **沒有這個，Starting Max Hp 填了也不會生效** ——\n" +
                 "空牌組進戰鬥是打不動的，所以 PlayerVitals 會擋住並退回舊行為。\n" +
                 "見 StartingDeckData 的說明")]
        public StartingDeckData startingDeck;

        [Tooltip("開局的 HP 上限。**0 = 不初始化**（維持舊行為：等第一場戰鬥打完才有值）。\n\n" +
                 "⚠️ 填了非 0 之後，戰鬥開始也會套用這條血條而不是戰鬥自己的預設值 ——\n" +
                 "那正是「run 開始就初始化」的用意，但要跟戰鬥組確認數值對得上")]
        [Min(0)] public int startingMaxHp = 0;

        [Tooltip("開局的 SAN 上限。**在戰鬥那邊叫 Energy**（見 PlayerVitals 的說明）。\n" +
                 "0 = 沿用戰鬥端原本的值")]
        [Min(0)] public int startingMaxSan = 0;

        [Header("休息節點（2026-10-25）")]
        [Tooltip("走進休息節點時播的事件：回復 HP 或回復 SAN 二選一。\n" +
                 "用事件模組是因為它已經有「一段文字＋選項＋效果」，休息就是那個形狀。\n" +
                 "⚠️ 這一筆的 weight 要是 0，不然它會跑進隨機事件池")]
        public EventData restEvent;

        [Header("隊伍（2026-11-02）")]
        [Tooltip("每一輪開始就在隊伍裡的角色 id。\n" +
                 "（測試階段）坎貝爾預設在隊伍裡 —— 大綱沒有招募他的協助者事件，《魔術秀》又要他在隊伍內。\n" +
                 "大廳的常駐成員會再加上去")]
        public List<string> startingParty = new List<string> { "campbell" };

        [Header("對話節點")]
        [Tooltip("地圖上的**對話節點**要走哪一個 Stage。專案裡有兩套刻意並存的對話：\n\n" +
                 "· ProbabilityDialogue —— 資料驅動（一個事件一個資產），\n" +
                 "  出完牌才選回答、失敗就移掉那個回答。附件《對話》的兩段寫在這一套。\n" +
                 "· Dialogue —— 把牌打在選項上、逐次衰減、可以蓄意失敗。\n" +
                 "  內容寫死在 Stage_Dialogue prefab 上，一次只能有一段。\n\n" +
                 "⚠️ 改這一格就能整套換回去，不必改程式。")]
        public StageType dialogueNodeStage = StageType.ProbabilityDialogue;

        [Header("狀態 (唯讀)")]
        [SerializeField] private StageType currentStage = StageType.None;

        public StageType CurrentStage => currentStage;
        public bool IsMapOpen => mapOverlay != null && mapOverlay.IsOpen;
        public bool IsTransitioning { get; private set; }

        /// 單場 run。死亡或通關時整個丟棄重建。
        public RunContext Run { get; private set; }

        /// <summary>
        /// 正在插播的事件。**Event Stage 靠它知道自己該演哪一個。**
        ///
        /// 【為什麼要有這個中繼】事件不是節點，是「進節點之前插播的一段」。
        /// Stage prefab 沒辦法在 Inspector 指定「這次要演哪個事件」——
        /// 那是執行時才決定的，所以由總管放在這裡讓 Stage 來拿。
        /// </summary>
        public EventData PendingEvent { get; private set; }

        /// <summary>事件播完後要接著進的那個節點的 Stage。</summary>
        private StageType stageAfterEvent = StageType.None;

        /// <summary>
        /// 戰鬥打完後要接著進的 Stage。**只有事件把玩家拉進戰鬥時才會設**
        /// （見 <see cref="InsertBattleBeforeNextStage"/>）。
        ///
        /// 一般從地圖走到戰鬥節點時這裡是 None，打完照常回地圖。
        /// </summary>
        private StageType stageAfterBattle = StageType.None;

        /// 跨輪迴保存。遺產機制的載體，死亡不會清空。
        public MetaProgressData Meta { get; private set; }

        /// <summary>
        /// 道具 id → 玩家看得懂的名字。
        ///
        /// 【為什麼放這裡】背包（`Run.inventory`）由本類別持有，翻譯表放在旁邊最好找。
        /// 做成 static 是因為呼叫端多半只想要一個字串，不想每次都寫三層 null 檢查。
        ///
        /// 查不到（沒有資料庫、或資料庫裡沒這筆）就回傳 id 本身 ——
        /// 醜，但比空白好查。
        /// </summary>
        public static string ItemName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";

            ItemDatabase db = Instance != null ? Instance.itemDatabase : null;
            return db != null ? db.DisplayNameOf(id) : id;
        }

        /// <summary>道具 id → 資料本體。查不到回 null。商店要圖示與價格時用這支。</summary>
        public static ItemData Item(string id)
        {
            ItemDatabase db = Instance != null ? Instance.itemDatabase : null;
            return db != null ? db.GetById(id) : null;
        }

        /// <summary>角色 id → 資料本體。查不到回 null。</summary>
        public static CharacterData Character(string id)
        {
            CharacterDatabase db = Instance != null ? Instance.characterDatabase : null;
            return db != null ? db.GetById(id) : null;
        }

        [Header("地圖的進出（2026-11-02）")]
        [Tooltip("地圖不滑動：進節點是「鏡頭推近 → 黑」，回地圖是「黑 → 從那一站拉遠」。\n" +
                 "取消勾選 = 回到地圖從上方滑下來的舊做法")]
        public bool mapFadeTransition = true;

        [Tooltip("回地圖時鏡頭從節點拉遠花幾秒。比淡入（fadeInSeconds）長一點，亮起來時鏡頭還在動才有「回到地圖」的感覺")]
        [Min(0f)] public float mapPullBackSeconds = 1.1f;

        [Header("轉場節奏")]
        [Tooltip("淡出（畫面 → 黑）幾秒。\n\n" +
                 "**比淡入短是刻意的** —— 電影剪接的慣例：離開快、進入慢。\n" +
                 "兩邊一樣長的話，轉場會像「畫面閃了一下」而不是「換了一個地方」。")]
        [Min(0f)] public float fadeOutSeconds = 0.3f;

        [Tooltip("淡入（黑 → 畫面）幾秒。比淡出長，讓新畫面有「浮出來」的感覺")]
        [Min(0f)] public float fadeInSeconds = 0.55f;

        [Tooltip("**黑幕停留幾秒**（一般的轉場）。\n\n" +
                 "0 就是切完立刻淡入 —— 那正是「突兀」的來源：\n" +
                 "大腦需要一小段全黑才會把前後讀成「兩個地方」，\n" +
                 "沒有那一拍就只是同一個畫面閃了一下。\n\n" +
                 "⚠️ 太長會變成卡頓。0.2~0.4 之間是舒服的區間。")]
        [Min(0f)] public float holdBlackSeconds = 0.25f;

        [Tooltip("**接續型轉場**的黑幕停留幾秒（事件 → 節點、事件安排的戰鬥 → 節點）。\n\n" +
                 "這一種比一般轉場更需要停頓 —— 玩家沒有按任何「前往」的動作，\n" +
                 "畫面卻換了地方。停久一點才讀得出「剛才那件事結束了，現在是別的地方」。\n\n" +
                 "⚠️ 這只解決**時間感**。「我現在在哪」是另一件事 ——\n" +
                 "那要靠地點卡（`MapBannerUI` 已經有這個能力）或事件收尾的文案去接。")]
        [Min(0f)] public float holdBlackAfterEventSeconds = 0.5f;

        [Header("事件")]
        [Tooltip("**開場那一站（第 0 層）保證會有事件**，不受 `EventLibrary.globalChance` 影響。\n\n" +
                 "【為什麼需要這一格】`globalChance` 調低（0.35）之後，\n" +
                 "《暴食之深淵》那種**開場介紹**有 65% 的機率不會在開場出現 ——\n" +
                 "它的 `priority = 100` 保證的是「輪到事件時它先出」，\n" +
                 "但**保證不了「這一站有沒有事件」**，那一關在更前面。\n\n" +
                 "兩件事各管各的：\n" +
                 "　· globalChance　　　這一站到底要不要有事件\n" +
                 "　· priority　　　　　要有的話先輪到誰\n" +
                 "少了這一格，介紹會晃到第三、四站才冒出來，那就不是介紹了。\n\n" +
                 "⚠️ 只跳過「要不要有事件」那一關 ——\n" +
                 "條件、優先序、事件自己的機率**全部照跑**。\n" +
                 "所以第 0 層沒有任何合格的事件時，它就是安靜地不觸發，不會卡住。")]
        public bool guaranteeEventOnFirstNode = true;

        [Tooltip("隨機事件要不要**插在其他節點前面**（舊行為：連戰鬥、商店之前都可能先跳一段事件）。\n\n" +
                 "2026-11-27 討論改成「事件有自己的節點」（MapNodeKind.StoryEvent），所以預設關掉。\n" +
                 "第 0 層的開場介紹（上面那一格）照舊會插 —— 那是刻意安排的，不是隨機事件")]
        public bool insertEventsBeforeNodes = false;

        [Header("地點卡（轉場時在黑幕上打出地名）")]
        [Tooltip("顯示地點卡的橫幅。**必須是排序在黑幕之上的那一個** ——\n" +
                 "黑幕是 order 9000，卡片要蓋在黑幕上才看得見。\n\n" +
                 "⚠️ 不要指到地圖那一顆（`[MAP_OVERLAY]/MapPanel/MapBanner`）——\n" +
                 "它跟著地圖一起滑出畫面，轉場時根本不在畫面上。\n\n" +
                 "留空 = 不顯示地點卡，退回單純的黑幕停頓")]
        public MapBannerUI titleBanner;

        [Tooltip("總開關。取消勾選就回到只有黑幕停頓的版本。\n" +
                 "節點名稱（戰鬥、遭遇…）與事件名稱（無人的小船…）都由這一格管。\n" +
                 "（2026-09-14 文案要求先關掉）")]
        public bool showTitleCards = true;

        [Header("輪迴")]
        [Tooltip("新的一輪要不要帶入遺產道具（MetaProgressData.legacyItemIds）。\n\n" +
                 "**預設不帶** —— 目前體驗以單輪為主，遺物、道具、數值都不延續到下一輪。\n" +
                 "遺產機制設計好之後再打開。統計與遊玩紀錄不受這一格影響，一律保留")]
        public bool inheritLegacyItems = false;

        [Header("通知")]
        [Tooltip("事件結果裡要不要顯示「【深淵】的侵蝕度 +5%」這類提示。\n\n" +
                 "**關掉只是不講，侵蝕度照樣會累積**，條件判斷也照常。\n" +
                 "（2026-09-14 文案要求先不要顯示）")]
        public bool showCorruptionNotices = false;

        [Serializable]
        public class NodeTitle
        {
            public MapNodeKind kind = MapNodeKind.Event;

            [Tooltip("進這種節點時打在黑幕上的字。留空 = 這一種不顯示卡片")]
            public string text = "";
        }

        [Tooltip("每一種節點的地點卡文案。\n\n" +
                 "⚠️ 預設值是**沿用地圖 tooltip 既有的用詞**（環境／敵人／首領…），\n" +
                 "那是佔位不是定案 —— 地點卡是玩家每一站都會看到的東西，\n" +
                 "值得給它真正的地名（「漁村・空屋」那種）。改這一格就好，不用動程式。\n\n" +
                 "支援 TMP 的 rich text，所以可以像 `mapEnterText` 那樣上色。")]
        public List<NodeTitle> nodeTitles = new List<NodeTitle>
        {
            new NodeTitle { kind = MapNodeKind.Event,        text = "環境" },
            new NodeTitle { kind = MapNodeKind.Combat,       text = "敵人" },
            new NodeTitle { kind = MapNodeKind.Boss,         text = "首領" },
            new NodeTitle { kind = MapNodeKind.Shop,         text = "商店" },
            new NodeTitle { kind = MapNodeKind.SpecialEvent, text = "特殊" },
            new NodeTitle { kind = MapNodeKind.Dialogue,     text = "遭遇" },
            new NodeTitle { kind = MapNodeKind.Rest,         text = "休息" },
        };

        [Tooltip("事件插播時的卡片文案。{0} = 事件標題。\n\n" +
                 "【為什麼事件也要一張】事件是**插在節點前面**的，\n" +
                 "所以玩家會連續換兩次畫面。給事件一張自己的卡，\n" +
                 "那兩次就從「莫名其妙跳了兩下」變成「一段插曲，然後才到目的地」。\n\n" +
                 "留空 = 事件不顯示卡片")]
        public string eventTitleFormat = "《{0}》";

        public event Action<StageType, StageType> OnStageChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            // 只有一個場景，不需要 DontDestroyOnLoad
            Meta = MetaProgressData.Load();
        }

        private void Start()
        {
            StageType boot = bootStage;
            if (boot == StageType.Menu)
            {
                HallStageController.OpenAtTitle = true;
                boot = TitleStage;
            }
            StartCoroutine(SwitchStage(boot));
        }

        /// <summary>
        /// 標題畫面是哪一站：有登記大廳就是大廳（它自帶標題），沒有就是舊的主選單。
        /// （2026-11-23 Romtyui 的大廳接進來）
        /// </summary>
        public StageType TitleStage
        {
            get { return stageHost != null && stageHost.Has(StageType.Hall) ? StageType.Hall : StageType.Menu; }
        }

        /// <summary>一輪結束之後回哪一站。順便把大廳要不要從標題開始設好</summary>
        private StageType StageAfterRun()
        {
            StageType s = TitleStage;
            if (s == StageType.Hall) HallStageController.OpenAtTitle = !runEndReturnsToHall;
            return s;
        }

        private static bool IsTitleOrHall(StageType s)
        {
            return s == StageType.Menu || s == StageType.Hall;
        }

        // ==========================================
        // 流程入口 —— Stage prefab 只呼叫這些
        // ==========================================

        public void GoToMenu()
        {
            if (IsTransitioning) return;
            StartCoroutine(GoToMenuRoutine());
        }

        /// <summary>
        /// 開新的一場 run。
        /// 【遺產切分點】新 run 從 Meta 繼承什麼，由 RunContext.CreateNew 決定。
        /// </summary>
        public void StartNewRun()
        {
            StartNewRun(null);
        }

        /// <summary>
        /// 開新的一場 run，身上先帶著 <paramref name="startingItems"/>（道具 id）。
        /// 大廳整備室的出發鍵走這一支：選好的食物／遺物在地圖生成前逐一 <see cref="RunContext.AddItem"/>。
        ///
        /// ⚠️ 這是「玩家手動選、有格數上限」的那條路，跟 <see cref="inheritLegacyItems"/>
        ///    （自動繼承上一輪）無關 —— 那一格照舊關著（2026-09-15 定案）。
        /// </summary>
        public void StartNewRun(IList<string> startingItems)
        {
            if (IsTransitioning) return;
            StartCoroutine(StartNewRunRoutine(startingItems));
        }

        /// <summary>
        /// 玩家在地圖上選了節點。收起地圖 → 依節點類型載入對應 Stage。
        /// </summary>
        public void EnterNode(RunNodeData node)
        {
            if (IsTransitioning || node == null) return;
            StartCoroutine(EnterNodeRoutine(node));
        }

        /// <summary>
        /// C2：Stage 完成的自動回報。由總管決定下一步（通常是地圖下拉）。
        /// </summary>
        public void NotifyStageComplete(StageResult result)
        {
            if (IsTransitioning) return;
            StartCoroutine(StageCompleteRoutine(result));
        }

        // ==========================================
        // 流程實作
        // ==========================================

        private IEnumerator GoToMenuRoutine()
        {
            IsTransitioning = true;

            yield return FadeOut();

            if (mapOverlay != null) mapOverlay.SetOpenImmediate(false);

            HallStageController.OpenAtTitle = true;
            yield return SwitchStageInternal(TitleStage);

            yield return FadeIn();

            IsTransitioning = false;
        }

        private IEnumerator StartNewRunRoutine(IList<string> startingItems)
        {
            IsTransitioning = true;

            // ⚠️ 上一輪的東西要先全部清掉（2026-09-14 試玩回報「新一輪沿用舊的 HP／SAN／牌組」）
            ResetRunLevelState();

            // 遺產道具預設**不繼承**（2026-09-15：遺物與道具不能帶到新一輪）。
            // Meta 本身照樣保留 —— 統計與遊玩紀錄都在裡面
            Run = RunContext.CreateNew(inheritLegacyItems ? Meta : null);
            Run.AddMoney(startingMoney);

            for (int i = 0; i < startingParty.Count; i++) Run.JoinParty(startingParty[i]);
            if (Meta != null) for (int i = 0; i < Meta.lobby.Count; i++) Run.JoinParty(Meta.lobby[i]);

            // HP／SAN 不存在 RunContext 裡 —— 它們歸 RunStateManager（戰鬥端）持有，
            // 我方只負責「run 開始時把它設好」。見 PlayerVitals 的說明。
            if (startingMaxHp > 0)
            {
                PlayerVitals.EnsureInitialized(
                    startingMaxHp, startingMaxSan,
                    startingDeck != null ? startingDeck.Resolve() : null);
            }

            // 大廳整備室選的開局道具。放在 PlayerVitals 初始化之後 —— 武器類道具是直接進牌組的
            if (startingItems != null)
            {
                for (int i = 0; i < startingItems.Count; i++)
                {
                    if (!string.IsNullOrEmpty(startingItems[i])) Run.AddItem(startingItems[i]);
                }
            }

            // 地圖在此一次生成，之後整場 run 都用同一份 —— 地圖 UI 反覆下拉收起不會重生成
            // （穿越到別的地區才會換一張，見 TravelRoutine）
            Run.EnterRegion(startingRegion != null ? startingRegion.regionId : "");
            Run.mapData = BuildRegionMap(startingRegion, Run.runSeed);

            // 遊玩紀錄從這裡開始（地圖與敵人都排好了，種子與節點數才是最終的）
            RunRecorder.BeginRun(Run, Meta);

            Debug.Log(
                $"[Flow] 開始新的一場 run（seed {Run.runSeed}）：" +
                $"{Run.mapData.allNodes.Count} 個節點、{Run.mapData.MaxLayer + 1} 層"
            );

            yield return FadeOut();

            // C9：新手介紹由 Romtyui 製作。若尚未提供 prefab 就直接跳過。
            if (stageHost != null && stageHost.Has(StageType.Intro))
            {
                yield return SwitchStageInternal(StageType.Intro);
                yield return FadeIn();
                IsTransitioning = false;
                yield break;
            }

            yield return SwitchStageInternal(StageType.None);
            yield return RevealMapRoutine();
        }

        /// <summary>
        /// 把「活得比一場 run 久」的東西歸零。**開新的一輪之前呼叫。**
        ///
        /// ────────────────────────────────────────────────────────
        /// 【為什麼會漏】
        ///   · `RunStateManager` 是 **DontDestroyOnLoad**，HP／SAN／牌組／戰鬥快照都存在它身上
        ///   · 而 `PlayerVitals.EnsureInitialized` 的規則是「**已經有值就不覆蓋**」
        ///     （為了讀檔續玩）—— 兩個加起來，新的一輪會直接沿用上一輪的血量與牌組
        ///   · 下面幾個 static 與佇列欄位同理：Stage 會卸載，static 不會
        ///
        /// ⚠️ **遺產（Meta）不在這裡清** —— 那是刻意留給下一輪的（見 RunContext.CreateNew）。
        /// </summary>
        private void ResetRunLevelState()
        {
            if (RunStateManager.Instance != null)
            {
                RunStateManager.Instance.ClearAllRunData();
                RunStateManager.Instance.ClearReservedEncounter();
            }

            PendingEvent = null;
            stageAfterEvent = StageType.None;
            stageAfterBattle = StageType.None;
            stageAfterAltar = StageType.None;
            eventReturnsToMap = false;
            altarReturnsToMap = false;
            teleportRequested = false;
            altarRequested = false;

            BattleStageController.PendingEnemyId = null;
            ProbabilityDialogueStageController.PendingDialogue = null;
        }

        private IEnumerator EnterNodeRoutine(RunNodeData node)
        {
            IsTransitioning = true;

            // 通道沒有自己的 Stage —— 走進去就是轉場（或「還沒做好」的提示）
            if (node.kind == MapNodeKind.Gate)
            {
                yield return GateRoutine(node);
                yield break;
            }

            Run.mapData.MoveTo(node.nodeId);
            Run.pendingNode = node;

            yield return CloseMapRoutine();

            // ── 事件的前置檢查（大綱：「每當前進到下一張地圖…就會有概率觸發事件」）──
            //
            // 只在**這一個點**檢查，不要散在各 Stage 裡。
            // 有事件就先演事件，演完再由 StageCompleteRoutine 接回原本的節點 ——
            // 前置，不覆蓋。玩家不會因為運氣好觸發了事件反而少玩到一間房。
            StageType nodeStage = StageTypeForNode(node);

            // 休息節點本身就是一段事件（restEvent）—— 前面不再插隨機事件，
            // 不然「事件 → 接回節點」那條路會接到一個沒有指定內容的事件 Stage
            // 2026-11-27：事件有自己的節點（StoryEvent），其他節點前面不再插 ——
            // 只剩第 0 層的開場介紹照插（guaranteeEventOnFirstNode），或 insertEventsBeforeNodes 打開時
            EventData ev = null;
            if (node.kind == MapNodeKind.StoryEvent)
            {
                ev = PickEventForNode(true);
                if (ev != null) eventReturnsToMap = true;     // 這一站就是事件，演完回地圖
                else
                {
                    Debug.LogWarning("[Flow] 故事事件節點抽不到符合條件的事件 —— 改成探索房");
                    nodeStage = StageType.Explore;
                }
            }
            else if (node.kind != MapNodeKind.Rest)
            {
                bool firstNode = guaranteeEventOnFirstNode && node.layer == 0;
                if (insertEventsBeforeNodes || firstNode) ev = PickEventForNode();
            }

            if (node.kind == MapNodeKind.Rest)
            {
                PendingEvent = restEvent;
                if (restEvent == null)
                {
                    Debug.LogWarning("[Flow] 走進休息節點，但 GameFlowManager.restEvent 沒有指定 —— 直接回地圖");
                    nodeStage = StageType.None;
                }
            }
            RunRecorder.NodeEntered(Run, node, ev);

            string card;

            if (ev != null)
            {
                PendingEvent = ev;
                stageAfterEvent = eventReturnsToMap ? StageType.None : nodeStage;
                yield return SwitchStageInternal(StageType.Event);

                // 事件先報自己的名號；節點的卡片等事件演完再打
                card = TitleForEvent();
            }
            else
            {
                yield return SwitchStageInternal(nodeStage);
                card = TitleForNode();
            }

            yield return HoldBlackOrTitle(holdBlackSeconds, card);
            yield return FadeIn();

            IsTransitioning = false;
        }

        // ==========================================
        // 地區與通道（2026-10-18，設計見 Docs/Design_RegionTravel.md）
        // ==========================================

        /// <summary>現在所在的地區。沒有地區概念（startingRegion 留空）時是 null。</summary>
        public RegionData CurrentRegion => Region(Run != null ? Run.currentRegionId : null);

        /// <summary>
        /// 地區 id → 資料。從起始地區沿著出口清單找，再看 extraRegions。找不到回 null。
        /// </summary>
        public RegionData Region(string regionId)
        {
            if (string.IsNullOrEmpty(regionId)) return null;

            var seen = new HashSet<RegionData>();
            var queue = new Queue<RegionData>();
            if (startingRegion != null) queue.Enqueue(startingRegion);
            for (int i = 0; i < extraRegions.Count; i++) if (extraRegions[i] != null) queue.Enqueue(extraRegions[i]);

            while (queue.Count > 0)
            {
                RegionData r = queue.Dequeue();
                if (r == null || !seen.Add(r)) continue;
                if (r.regionId == regionId) return r;

                if (r.nextRegion != null) queue.Enqueue(r.nextRegion);
                if (r.exits == null) continue;
                for (int i = 0; i < r.exits.Count; i++)
                    if (r.exits[i] != null && r.exits[i].target != null) queue.Enqueue(r.exits[i].target);
            }
            return null;
        }

        /// <summary>
        /// 生成一區的地圖：地形 → 通道 → 每個戰鬥節點打誰。地區沒填的欄位退回本類別上的那一格。
        /// </summary>
        private MapData BuildRegionMap(RegionData region, int seed)
        {
            MapGenerationSettings settings = region != null && region.mapSettings != null ? region.mapSettings : mapSettings;
            EncounterPool pool = region != null && region.encounterPool != null ? region.encounterPool : encounterPool;

            MapData map = MapGenerator.Generate(settings, seed);

            // 通道要在排敵人**之前**放 —— 通道不該被排到敵人。
            // 種子錯開（^ 2），理由同下
            MapGenerator.PlaceGates(map, region, new System.Random(seed ^ 2));

            // 每個戰鬥節點要打誰，也在這裡一次安排好（保證項先佔位，剩下的抽）。
            // ⚠️ 種子跟地圖**錯開**（^ 1）—— 用同一個的話，敵人的抽選會跟
            //    地圖形狀綁在一起，兩張長得像的地圖會配到一樣的怪
            //
            // 地區有指定戰鬥組的怪物池時只排級別（一般／菁英／首領），「打哪一組」交給他的池子 ——
            // 見 BattleRegionHook.ReserveFromPool
            bool tierOnly = region != null && region.battleEncounterPool != null;
            EncounterPlanner.AssignEnemies(map, pool, Run, new System.Random(seed ^ 1), itemDatabase, tierOnly);
            return map;
        }

        /// <summary>
        /// 走進通道。目標地區做好了就穿越過去；沒做好就播一段系統提示，回地圖從這裡繼續走
        /// （通道保留原本往前的連線，所以不會卡死 —— 見 MapGenerator.PlaceGates）。
        /// </summary>
        private IEnumerator GateRoutine(RunNodeData gate)
        {
            RegionData target = Region(gate.targetRegionId);

            Run.mapData.MoveTo(gate.nodeId);
            Run.pendingNode = gate;
            RunRecorder.NodeEntered(Run, gate, null);

            yield return CloseMapRoutine();

            if (target == null || !target.travelReady)
            {
                string name = target != null && !string.IsNullOrEmpty(target.displayName)
                    ? target.displayName : gate.targetRegionId;
                Debug.Log($"[Flow] 通道 → 「{gate.targetRegionId}」還沒做好" + (target == null ? "（找不到這個地區）" : ""));

                yield return FadeIn();
                yield return PlaySystemLines(gateUnfinishedLines, name);
                yield return FadeOut();
                yield return RevealMapRoutine();
                yield break;
            }

            yield return TravelRoutine(target, gate);
        }

        /// <summary>
        /// 穿越到 <paramref name="target"/>：換一張新地區的地圖，HP／SAN／牌組／背包全部保留
        /// （那些是 run 的，不是地圖的）。落點是新地圖上「對應的位置」—— 見 MapGenerator.FindArrival。
        /// <paramref name="gate"/> 是 null（打倒首領過來的）就從新地圖的起點開始走。
        /// 呼叫時地圖已經收起來了。
        /// </summary>
        private IEnumerator TravelRoutine(RegionData target, RunNodeData gate)
        {
            RegionData from = CurrentRegion;
            MapData oldMap = Run.mapData;
            Vector2Int dir = target.DirectionFrom(from);

            yield return FadeOut();

            Run.EnterRegion(target.regionId);
            Run.mapData = BuildRegionMap(target, Run.runSeed ^ StableHash(target.regionId));
            Run.pendingNode = null;

            RunNodeData arrival = MapGenerator.FindArrival(Run.mapData, gate, oldMap, dir);
            if (arrival != null) Run.mapData.MoveTo(arrival.nodeId);

            Debug.Log($"[Flow] 穿越：「{(from != null ? from.regionId : "?")}」→「{target.regionId}」（方向 {dir}），" +
                      $"落在 {(arrival != null ? arrival.nodeId : "起點")}；新地圖 {Run.mapData.allNodes.Count} 個節點");

            yield return HoldBlackOrTitle(holdBlackAfterEventSeconds, target.displayName);
            yield return RevealMapRoutine();
        }

        /// <summary>依序播幾句系統提示（名字框是系統符號），播完收掉對話框。</summary>
        private IEnumerator PlaySystemLines(List<string> lines, string arg)
        {
            PopupService popup = PopupService.Instance;
            if (popup == null || lines == null || lines.Count == 0) yield break;

            for (int i = 0; i < lines.Count; i++)
                if (!string.IsNullOrEmpty(lines[i])) popup.ShowText(string.Format(lines[i], arg));
            popup.CloseWhenDrained();

            // 等玩家點完最後一句、對話框收起來
            while (popup.IsAnyOpen || popup.HasPending) yield return null;
        }

        /// <summary>
        /// 跨執行環境不變的字串雜湊（FNV-1a）。地區的地圖種子用它 ——
        /// `string.GetHashCode` 在某些執行環境每次啟動都不一樣，存檔重進會換一張地圖。
        /// </summary>
        private static int StableHash(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                if (s != null) for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 16777619; }
                return (int)h;
            }
        }

        // ==========================================
        // 事件要求的流程跳轉（2026-10-29《常駐事件》《祭壇事件》）
        // ==========================================

        private bool teleportRequested;
        private bool altarRequested;
        private int altarRefuseSan;
        private StageType stageAfterAltar = StageType.None;

        /// 這一段事件**就是**這一站（故事事件節點）—— 演完回地圖，不是接回某個 Stage
        private bool eventReturnsToMap;

        /// 祭壇是故事事件節點叫出來的 —— 祭壇後面的結尾演完也回地圖
        private bool altarReturnsToMap;

        /// <summary>《任意門》：這個事件演完之後，傳送到同一張地圖任一個沒去過的節點並直接進入。</summary>
        public void RequestTeleport() { teleportRequested = true; }

        /// <summary>《未知的祭壇》：這個事件演完之後切到祭壇畫面；拒絕的話恢復 <paramref name="refuseSan"/> 點 SAN。</summary>
        public void RequestAltar(int refuseSan) { altarRequested = true; altarRefuseSan = refuseSan; }

        /// <summary>沒去過、不是首領也不是通道、不是現在這一站的節點，隨機挑一個。</summary>
        private RunNodeData PickTeleportTarget()
        {
            if (Run == null || Run.mapData == null) return null;
            var pool = new List<RunNodeData>();
            RunNodeData cur = Run.mapData.CurrentNode;
            for (int i = 0; i < Run.mapData.allNodes.Count; i++)
            {
                RunNodeData n = Run.mapData.allNodes[i];
                if (n == null || n.visited || n == cur) continue;
                if (n.kind == MapNodeKind.Boss || n.kind == MapNodeKind.Gate || n.kind == MapNodeKind.StoryEvent) continue;
                pool.Add(n);
            }
            return pool.Count > 0 ? pool[UnityEngine.Random.Range(0, pool.Count)] : null;
        }

        /// <summary>
        /// 把一場戰鬥**插在**事件與原本那個節點之間。由事件效果
        /// `EventEffect.Kind.StartBattle`（《好餓好餓的貪吃鬼》選項 B）呼叫。
        ///
        /// 【為什麼是「插入」不是「取代」】跟事件本身同一個原則 ——
        /// 「前置，不覆蓋。玩家不會因為運氣好觸發了事件反而少玩到一間房。」
        /// 直接把 stageAfterEvent 改成 Battle 的話，這一站的房間就被吃掉了。
        /// 所以先把原本要去的地方存進 stageAfterBattle，打完再接回去。
        ///
        /// ⚠️ 只有在事件流程中呼叫才有意義。不在事件裡呼叫會發警告並忽略 ——
        /// 沒有東西可以「接回去」的話，戰鬥打完玩家會被丟回地圖，
        /// 那跟呼叫方預期的「打完繼續」不一樣，而且不會有任何錯誤訊息。
        /// </summary>
        /// <param name="enemyId">要打誰。留空則交給戰鬥組自己抽怪。</param>
        public void InsertBattleBeforeNextStage(string enemyId = null)
        {
            // 故事事件節點：這一站本身就是事件 —— 戰鬥打完直接回地圖（2026-11-27）
            if (currentStage == StageType.Event && stageAfterEvent == StageType.None && eventReturnsToMap)
            {
                eventReturnsToMap = false;
                stageAfterBattle = StageType.None;
                stageAfterEvent = StageType.Battle;
                BattleStageController.PendingEnemyId = string.IsNullOrEmpty(enemyId) ? null : enemyId;
                Debug.Log("[Flow] 故事事件安排了一場戰鬥，打完回地圖");
                return;
            }

            if (currentStage != StageType.Event || stageAfterEvent == StageType.None)
            {
                Debug.LogWarning(
                    "[Flow] InsertBattleBeforeNextStage 只能在事件流程中呼叫 —— " +
                    $"現在是 {currentStage}、stageAfterEvent = {stageAfterEvent}。這次忽略。");
                return;
            }

            if (stageAfterEvent == StageType.Battle)
            {
                Debug.LogWarning("[Flow] 這個事件已經安排過一場戰鬥了，不重複插入");
                return;
            }

            stageAfterBattle = stageAfterEvent;
            stageAfterEvent = StageType.Battle;

            BattleStageController.PendingEnemyId = string.IsNullOrEmpty(enemyId) ? null : enemyId;

            Debug.Log(
                $"[Flow] 事件安排了一場戰鬥（對手：{(string.IsNullOrEmpty(enemyId) ? "交給戰鬥組抽" : enemyId)}），" +
                $"打完接回 {stageAfterBattle}");
        }

        /// <summary>
        /// **除錯用**：直接切到某個 Stage，跳過地圖與節點。
        ///
        /// 新做好的 Stage 常常還沒有地圖入口，那時要驗畫面就得先想辦法走到它。
        /// 這一支讓「看一眼」變成一秒的事。
        ///
        /// ⚠️ 跳過去的 Stage 結束後**照常回報完成、地圖照常下拉**，
        /// 所以不會把流程弄壞 —— 只是少了「從節點進來」那一段。
        ///
        /// `#if` 包起來：**正式包裡整個方法會消失**，不會變成可以被誤用的後門。
        /// </summary>
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        [System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        public void DebugJumpToStage(StageType type)
        {
            if (IsTransitioning)
            {
                Debug.LogWarning("[Flow] 轉場中，這次跳轉忽略");
                return;
            }

            StartCoroutine(DebugJumpRoutine(type));
        }

        private IEnumerator DebugJumpRoutine(StageType type)
        {
            IsTransitioning = true;

            if (mapOverlay != null) yield return mapOverlay.SlideUp();
            yield return FadeOut();
            yield return SwitchStageInternal(type);
            yield return FadeIn();

            IsTransitioning = false;
        }

        /// <summary>
        /// 這一站要不要插播事件。抽不到就回 null。
        ///
        /// 亂數綁 run 種子 + 節點 id —— 同一場 run 的同一個節點，
        /// 重進不會重骰出不同的事件。
        /// </summary>
        /// <param name="force">故事事件節點：這一站本來就是事件，不擲「要不要有事件」那一關</param>
        private EventData PickEventForNode(bool force = false)
        {
            if (eventLibrary == null || Run == null) return null;

            RunNodeData node = Run.pendingNode;
            int seed = Run.runSeed ^ (node != null && !string.IsNullOrEmpty(node.nodeId)
                ? node.nodeId.GetHashCode() : 0);

            // 開場那一站不擲「要不要有事件」—— 見 guaranteeEventOnFirstNode
            bool first = guaranteeEventOnFirstNode && node != null && node.layer == 0;

            return eventLibrary.Pick(Run, new System.Random(seed), itemDatabase, first || force);
        }

        private IEnumerator StageCompleteRoutine(StageResult result)
        {
            IsTransitioning = true;

            Debug.Log($"[Flow] {currentStage} 完成：{result}");
            RunRecorder.StageCompleted(Run, currentStage, result);

            // ── 事件播完 → 接回原本那個節點，而不是收工回地圖 ──
            if (currentStage == StageType.Event && (stageAfterEvent != StageType.None || eventReturnsToMap))
            {
                // 標記成觸發過**是在這裡**，不是選到的時候 ——
                // 玩家中途離開的話，那個事件應該還能再出現
                // 祭壇結尾那種臨時事件沒有 id，不記（不然「上一個事件是誰」會被洗掉）
                if (PendingEvent != null && !string.IsNullOrEmpty(PendingEvent.id)) EventLibrary.MarkTriggered(PendingEvent, Run);
                PendingEvent = null;

                StageType next = stageAfterEvent;
                stageAfterEvent = StageType.None;

                // 故事事件節點（或祭壇結尾那段）：沒有要接回的 Stage，演完回地圖 —— 除非下面的傳送／祭壇改了去向
                bool toMap = eventReturnsToMap;
                eventReturnsToMap = false;

                // 《任意門》：不回原本那一站，直接傳送到一個沒去過的節點並進入它
                if (teleportRequested)
                {
                    teleportRequested = false;
                    RunNodeData target = PickTeleportTarget();
                    if (target != null)
                    {
                        Debug.Log($"[Flow] 任意門：傳送到 {target.nodeId}（{target.kind}）");
                        Run.mapData.MoveTo(target.nodeId);
                        Run.pendingNode = target;
                        next = StageTypeForNode(target);
                        if (target.kind == MapNodeKind.Rest) PendingEvent = restEvent;
                        toMap = false;
                    }
                }

                // 《未知的祭壇》：先切到有雙手的祭壇，演完再接回原本那一站
                if (altarRequested)
                {
                    altarRequested = false;
                    stageAfterAltar = next;
                    altarReturnsToMap = toMap;
                    SpecialEventStageController.PendingRefuseSan = altarRefuseSan;
                    next = StageType.SpecialEvent;
                    toMap = false;
                }

                if (!toMap)
                {
                    // 接回主選單 ＝ 這場 run 結束了（結局那一段演完就是這條路）。
                    // ⚠️ 遺產結算（ContributeToMeta）在進結局事件**之前**就做過了，
                    //    這裡只負責把 run 丟掉
                    if (IsTitleOrHall(next)) Run = null;

                    yield return FadeOut();
                    yield return SwitchStageInternal(next);

                    // ⚠️ **這一跳最需要交代。** 玩家沒有按任何「前往」的動作，
                    //    畫面卻換了地方 —— 打一張地點卡出來，那一跳就從
                    //    「怎麼突然跳掉了」變成「插曲結束，到目的地了」。
                    //    祭壇與祭壇後的結尾是同一段事件的延續，只黑一下、不打地點卡（文案：【短暫黑屏】）
                    if (next == StageType.SpecialEvent || next == StageType.Event)
                        yield return HoldBlack(holdBlackAfterEventSeconds);
                    else
                        yield return HoldBlackOrTitle(holdBlackAfterEventSeconds, TitleForNode());

                    yield return FadeIn();

                    IsTransitioning = false;
                    yield break;
                }
                // toMap：往下走一般的「回地圖」
            }

            // ── 事件安排的戰鬥打完 → 接回原本那個節點 ──
            //
            // ⚠️ 只在「玩家還活著」時接回去。戰死的話要走下面的遺產結算，
            //    硬接回房間會變成死了還能繼續探索。
            if (currentStage == StageType.Battle
                && stageAfterBattle != StageType.None
                && result == StageResult.Completed)
            {
                StageType next = stageAfterBattle;
                stageAfterBattle = StageType.None;

                Debug.Log($"[Flow] 事件安排的戰鬥結束，接回 {next}");

                yield return FadeOut();
                yield return SwitchStageInternal(next);
                yield return HoldBlackOrTitle(holdBlackAfterEventSeconds, TitleForNode());
                yield return FadeIn();

                IsTransitioning = false;
                yield break;
            }

            // ── 事件安排的祭壇演完 → 接回原本那個節點 ──
            if (currentStage == StageType.SpecialEvent && (stageAfterAltar != StageType.None || altarReturnsToMap))
            {
                StageType next = stageAfterAltar;
                stageAfterAltar = StageType.None;
                bool toMap = altarReturnsToMap;
                altarReturnsToMap = false;

                // 文案《未知的祭壇》：選完 →【短暫黑屏】【切換場景：當前所在的區域背景】→ 結尾那三段 → 才回到原本的路。
                // 結尾用事件畫面（區域背景）播：臨時做一段沒有選項的事件，播完照事件那條路接回原本那一站／回地圖。
                // （2026-11-23 曾改成在祭壇背景播，11-27 文案定稿改回區域背景）
                List<string> ending = EventStageController.TakeArrivalPages();
                if (ending.Count > 0)
                {
                    EventData narration = ScriptableObject.CreateInstance<EventData>();
                    narration.name = "AltarEnding (runtime)";
                    narration.bodyText = string.Join("\n\n", ending.ToArray());
                    PendingEvent = narration;
                    stageAfterEvent = next;
                    eventReturnsToMap = toMap;
                    next = StageType.Event;
                    toMap = false;
                }

                if (!toMap)
                {
                    yield return FadeOut();
                    yield return SwitchStageInternal(next);
                    if (next == StageType.Event) yield return HoldBlack(holdBlackAfterEventSeconds);
                    else yield return HoldBlackOrTitle(holdBlackAfterEventSeconds, TitleForNode());
                    yield return FadeIn();

                    IsTransitioning = false;
                    yield break;
                }
            }

            // 走到這裡代表不會再接回去了（打輸、或本來就沒安排）——
            // 留著的話下一場從地圖進的戰鬥打完會被莫名其妙送去某個房間
            stageAfterBattle = StageType.None;

            // ── 遺產結算點 ──
            if (result == StageResult.PlayerDied || result == StageResult.RunFinished)
            {
                Run?.ContributeToMeta(Meta, result);
                RunRecorder.EndRun(Run, Meta, result);

                // ── 結局：打完 Boss 或中途死掉，都先演一段再回主選單 ──
                //
                // ⚠️ `currentStage != Event` 是防無限迴圈的 ——
                //    結局本身就是一個事件 Stage，它演完也會回報結束，
                //    不擋的話會一直重播自己。
                EventData ending = result == StageResult.RunFinished
                    ? runFinishedEvent
                    : (runFailedEvent != null ? runFailedEvent : runFinishedEvent);

                if (ending != null && currentStage != StageType.Event)
                {
                    PendingEvent = ending;
                    stageAfterEvent = StageAfterRun();   // 演完接回主選單／大廳（走事件那條既有的路）

                    yield return FadeOut();
                    yield return SwitchStageInternal(StageType.Event);
                    yield return HoldBlackOrTitle(holdBlackAfterEventSeconds, TitleForEvent());
                    yield return FadeIn();

                    IsTransitioning = false;
                    yield break;
                }

                yield return FadeOut();
                yield return SwitchStageInternal(StageAfterRun());

                Run = null;   // A4：死亡 → 這場 run 整個丟棄，下個輪迴重來

                yield return FadeIn();

                IsTransitioning = false;
                yield break;
            }

            // 打完 Boss：這一區有下一區（RegionData.nextRegion）就換地圖過去，沒有才算 run 結束
            // （2026-11-18：通道先拿掉，港口 → 漁村改成打倒首領才過去）
            RunNodeData current = Run?.CurrentNode;
            if (current != null && Run.mapData.IsFinalLayer(current))
            {
                RegionData nextRegion = CurrentRegion != null ? CurrentRegion.nextRegion : null;
                if (nextRegion != null && nextRegion.travelReady)
                {
                    yield return FadeOut();
                    yield return SwitchStageInternal(StageType.None);
                    yield return TravelRoutine(nextRegion, null);
                    yield break;
                }

                yield return StageCompleteRoutine(StageResult.RunFinished);
                yield break;
            }

            // 一般情況：卸掉 Stage，回到地圖（C1/C2）
            yield return FadeOut();
            yield return SwitchStageInternal(StageType.None);
            yield return HoldBlack(holdBlackSeconds);
            yield return RevealMapRoutine();
        }

        /// <summary>
        /// 離開地圖。結束時畫面是**全黑**的、地圖已經收走。
        /// 不滑動的版本：直接淡到黑（鏡頭已經推近那一站），黑了才把地圖收走。
        /// </summary>
        private IEnumerator CloseMapRoutine()
        {
            if (mapOverlay != null && !mapFadeTransition) yield return mapOverlay.SlideUp();

            yield return FadeOut();

            if (mapOverlay != null && mapFadeTransition) mapOverlay.HideForFade();
        }

        /// <summary>
        /// 回到地圖。**呼叫時畫面要是全黑的**，結束時地圖已經可以操作（IsTransitioning 也放開了）。
        ///
        /// 【為什麼不滑了】（2026-11-02 組員回報）舊流程是「黑 → 亮起來一片空 → 地圖從上方掉下來」，
        /// 是兩個分開的動作、中間還有一段空畫面。現在趁全黑把地圖擺好，亮起來時地圖就在那裡，
        /// 鏡頭停在剛才那一站、邊亮邊拉遠 —— 跟進節點的推近是同一條路的反方向。
        /// </summary>
        private IEnumerator RevealMapRoutine()
        {
            if (mapOverlay == null)
            {
                Debug.LogWarning("[Flow] 沒有指定 MapOverlay，沒有地圖可以開");
                yield return FadeIn();
                IsTransitioning = false;
                yield break;
            }

            if (!mapFadeTransition)
            {
                yield return FadeIn();
                IsTransitioning = false;
                mapOverlay.ResetEnterFocus();
                mapOverlay.Refresh(Run);
                yield return mapOverlay.SlideDown();
                yield return mapOverlay.OnOpened();
                yield break;
            }

            mapOverlay.Refresh(Run);
            mapOverlay.ShowForReveal();

            Coroutine pullBack = StartCoroutine(mapOverlay.OnRevealing(mapPullBackSeconds));
            yield return FadeIn();
            yield return pullBack;

            mapOverlay.FinishReveal();
            IsTransitioning = false;
            yield return mapOverlay.OnOpened();
        }

        // ==========================================
        // Stage 切換
        // ==========================================

        private IEnumerator SwitchStage(StageType next)
        {
            IsTransitioning = true;

            yield return SwitchStageInternal(next);
            yield return HoldBlack(holdBlackSeconds);
            yield return FadeIn();

            IsTransitioning = false;
        }

        /// 假設呼叫時畫面已經是黑的。不負責淡入淡出。
        private IEnumerator SwitchStageInternal(StageType next)
        {
            StageType previous = currentStage;

            // 換環節時把訊息佇列清乾淨。放在這裡而不是各 Stage 的 OnStageExit ——
            // 否則每新增一個 Stage 就要記得再寫一次，遲早會有人漏掉。
            PopupService.Instance?.CloseAll();

            // 手牌區（含「結束」鍵）同理。**它是場景常駐的，沒有人主動收就會一直留著。**
            //
            // 以前不需要這一行，是因為對話框的 root 指的是整塊 DialogueUI 畫布，
            // 關對話框等於把畫布底下所有東西連坐關掉 —— 手牌區剛好在裡面。
            // 那個連坐後來被拆掉了（它同時也把氣泡吞掉，見 DialogueBoxUI.Hide），
            // 於是「從主選單進地圖，背景浮著一顆結束鍵」就跑出來了。
            EldritchMile.Explore.ExploreHandUI.Instance?.Hide();

            // 對話立繪上的點擊區（場景常駐的 Speaker_Hitbox）**換站時把角色清掉**。
            //
            // （2026-10-19 評圖：探索裡點某些位置會一直冒出角色的對話氣泡）
            // 它掛在對話框的立繪位置底下，遭遇（對話）節點把它設成那個角色之後就沒有人清。
            // 探索開箱、檢查物件時會借同一個立繪位置秀特寫圖 → 點擊區跟著出現，
            // 一點就講上一個遭遇角色的閒聊。對話環節進場時會自己再設回來（SetCharacter）
            EldritchMile.UI.CharacterHitbox.SceneSpeaker?.SetCharacter("");

            // 氣泡也是同一批「畫布連坐關掉」的受害者，只是還沒有人回報 ——
            // 換環節時正好有一句話在播，它會被帶到下一個畫面上。
            // 用 Immediate：這一刻要卸載了，播收合動畫會來不及，殘影反而更糟。
            //
            // ⚠️ 這行在**新環節載入之前**，所以不會蓋掉新環節自己的招呼（例如商店的寒暄）
            EldritchMile.UI.SpeechBubbleUI.Instance?.HideImmediate();

            if (stageHost != null && stageHost.Current != null)
            {
                yield return stageHost.Current.OnStageExit();
                stageHost.Unload();
            }

            currentStage = next;

            // ⚠️ **每次換站都把對話框的推進鎖解開。**
            //
            // 結算那一頁會鎖住點擊推進（見 DialogueBoxUI.LockAdvance），
            // 讓玩家只能用離開鍵收掉。但只要有任何一條離場路徑忘了解鎖，
            // 下一站的對話就會整個點不動 —— 而那看起來像「遊戲當掉」，
            // 幾乎不可能聯想到是上一站沒收乾淨。
            //
            // 與其在每個 Stage 控制器的每個出口各補一次（漏一個就出事），
            // 在這個唯一的換站點統一收。各控制器自己那份解鎖留著沒關係，
            // 那是早一點解、這裡是保底。
            // 取消「再點一下就離開」的武裝並解鎖推進。
            // 殘留的訂閱會打到下一站 —— 玩家在新對話框點第一下就被上一站的
            // 離開邏輯吃掉，而那完全不會報錯
            PopupService.Instance?.CancelDismiss();

            if (next != StageType.None && stageHost != null)
            {
                StageController controller = stageHost.Load(next);

                if (controller != null)
                {
                    controller.OnStageEnter(Run);
                }
            }

            // 統一套用這個環節該有的 UI 狀態：該開的開、上個環節殘留的關掉。
            // 放在 Stage 載入之後，新 prefab 裡的面板才掃得到。
            UIDirector.Instance?.ApplyStage(next);

            // 事件選項的「換了畫面之後才播」（《任意門》傳送後的那一句）。
            // 祭壇這一站不在這裡播：《未知的祭壇》那幾句在祭壇演完時才拿走，
            // 換回區域背景、用一段臨時事件播完（2026-11-27 文案定稿，見上面「事件安排的祭壇演完」）
            if (next != StageType.Event && next != StageType.SpecialEvent && next != StageType.None && !IsTitleOrHall(next))
                EventStageController.PlayArrivalText();

            OnStageChanged?.Invoke(previous, next);
        }

        /// Stage 進場動畫在黑幕淡出後才播
        private IEnumerator FadeIn()
        {
            if (ScreenFader.Instance != null)
            {
                yield return ScreenFader.Instance.FadeFromBlack(fadeInSeconds);
            }

            if (stageHost != null && stageHost.Current != null)
            {
                yield return stageHost.Current.OnStageReady();
            }
        }

        private IEnumerator FadeOut()
        {
            if (ScreenFader.Instance != null)
            {
                yield return ScreenFader.Instance.FadeToBlack(fadeOutSeconds);
            }
        }

        /// <summary>
        /// 在全黑的狀態下停一拍。
        ///
        /// ────────────────────────────────────────────────────────
        /// 【為什麼需要這一拍】原本是「淡出 0.4 → 立刻切 → 淡入 0.4」，
        /// 中間**一格全黑都沒有**。人眼會把那讀成「同一個畫面閃了一下」，
        /// 而不是「換了一個地方」—— 那正是「突兀」的來源，
        /// 跟資產、跟載入速度都無關，純粹是剪接節奏。
        ///
        /// 這是電影剪接的老規矩：**淡出快、黑幕停一拍、淡入慢**。
        /// 停頓的長短就是「這兩個場景之間隔了多遠」。
        ///
        /// 【為什麼用 unscaled】轉場期間有可能 `Time.timeScale = 0`
        /// （暫停、或戰鬥端把時間停住）。用 scaled 的話會整個卡在黑幕裡。
        /// </summary>
        /// <summary>
        /// 在黑幕上打出地點卡，然後才淡入。**卡片本身就是那一拍停頓**，
        /// 所以有卡片時不再另外 `HoldBlack`（不然會停兩次）。
        ///
        /// ────────────────────────────────────────────────────────
        /// 【為什麼要有卡片】黑幕停頓只解決「時間感」（有沒有隔一段）；
        /// **「我現在在哪」是另一件事**。業界的標準答案是 Title In ——
        /// 淡入之前先在黑幕上打出地名，玩家才會有「到了某個地方」的感覺，
        /// 而不是「畫面換掉了，我被放在一個新的地方」。
        ///
        /// 【為什麼卡片要在黑幕之上】黑幕是 order 9000。卡片排在它底下的話
        /// 會被整片黑蓋掉 —— 而且不會有任何錯誤訊息，只是看不見。
        /// </summary>
        private IEnumerator HoldBlackOrTitle(float hold, string title)
        {
            if (showTitleCards && titleBanner != null && !string.IsNullOrEmpty(title))
            {
                yield return titleBanner.ShowMapTitle(title);
                yield break;
            }

            yield return HoldBlack(hold);
        }

        /// <summary>這一站的地點卡要寫什麼。查不到就回空字串（＝不顯示卡片）。</summary>
        private string TitleForNode()
        {
            RunNodeData node = Run != null ? Run.pendingNode : null;
            if (node == null || nodeTitles == null) return "";

            for (int i = 0; i < nodeTitles.Count; i++)
            {
                if (nodeTitles[i] != null && nodeTitles[i].kind == node.kind) return nodeTitles[i].text;
            }
            return "";
        }

        /// <summary>插播事件的卡片。用事件自己的標題 —— 那是現成的、而且本來就是給玩家看的。</summary>
        private string TitleForEvent()
        {
            if (PendingEvent == null || string.IsNullOrEmpty(PendingEvent.title)) return "";
            if (string.IsNullOrEmpty(eventTitleFormat)) return "";

            return string.Format(eventTitleFormat, PendingEvent.title);
        }

        private static IEnumerator HoldBlack(float seconds)
        {
            if (seconds <= 0f) yield break;

            float t = 0f;
            while (t < seconds)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        private StageType StageTypeForNode(RunNodeData node)
        {
            switch (node.kind)
            {
                case MapNodeKind.Combat:
                case MapNodeKind.Boss:
                    return StageType.Battle;

                case MapNodeKind.Shop:
                    return StageType.Shop;

                case MapNodeKind.SpecialEvent:
                    return StageType.SpecialEvent;

                case MapNodeKind.Dialogue:
                    return dialogueNodeStage;

                case MapNodeKind.Rest:
                    return StageType.Event;   // 內容是 restEvent，見 EnterNodeRoutine

                case MapNodeKind.StoryEvent:
                    return StageType.Event;   // 內容在 EnterNodeRoutine 抽（抽不到改探索房）

                case MapNodeKind.Event:
                default:
                    return StageType.Explore;
            }
        }
    }
}
