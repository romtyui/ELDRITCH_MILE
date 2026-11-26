using System.Collections.Generic;
using UnityEngine;
using EldritchMile.Core;

/// <summary>
/// 特殊事件 Stage（C16：授予神牌）。
///
/// 開場白 → 攤出幾張牌 → 玩家挑一張 → 進牌組 → 收尾 → 回地圖。
///
/// 【✅ 2026-08-27：戰鬥接上了，現在可以真的給神牌】
/// 原本只能給探索牌，因為戰鬥牌組（`RunStateManager.savedDeck`）當時還碰不到。
/// 現在 `PlayerVitals.AddCardToDeck()` 通了，所以 `Offer` 同時支援兩種：
///   · `battleCard`（`CardData`）→ 進**戰鬥牌庫**。神牌走這一支
///   · `card`（`CardDataExplore`）→ 進探索牌組
/// 兩個都填的話**兩個都給**（一次事件同時影響兩副牌組是合法的設計）。
///
/// 劇情大綱裡小說家／克拉夫特的「杜撰故事 — 抽取 1 張神牌」就落在這個系統上。
/// </summary>
public class SpecialEventStageController : ChoiceStageController
{
    public override StageType Stage => StageType.SpecialEvent;

    /// <summary>
    /// 《未知的祭壇》（事件叫出來的祭壇）：右手（拒絕）不給獎勵，改成恢復這麼多點 SAN。
    /// -1 = 一般的祭壇（首排那個），右手照舊是獎勵畫面。GameFlowManager 進場前設、這裡讀完歸 -1。2026-10-29
    /// </summary>
    public static int PendingRefuseSan = -1;

    [System.Serializable]
    public class Offer
    {
        [Tooltip("進**戰鬥牌庫**的卡（Romtyui 的 CardData）。神牌走這一支。\n" +
                 "會加進 RunStateManager.savedDeck，下一場戰鬥就抽得到")]
        public CardData battleCard;

        [Tooltip("進**探索牌組**的卡。留空就只給上面那張戰鬥牌")]
        public CardDataExplore card;

        [Tooltip("選項上顯示的文字。留空則用卡名")]
        public string label = "";

        [Tooltip("選了之後說的話。留空則用預設格式")]
        [TextArea(2, 3)] public string takenText = "";

        [Tooltip("這張牌是哪一種【信仰】（深淵、豐饒…）。《未知的祭壇》的結算句「【{0}】的【信仰】進入了你的牌庫。」用這個。\n" +
                 "留空 = 用卡名")]
        public string faithType = "";

        [Tooltip("《未知的祭壇》祈禱後、牌出現之前，這種信仰專屬的那一句（文案：「此處根據抽到的信仰類型放出該信仰對應的句子」）。\n" +
                 "留空 = 不播")]
        [TextArea(2, 3)] public string faithLine = "";
    }

    [Header("《未知的祭壇》文案（事件叫出來的祭壇才用；2026-11-27 文案定稿）")]
    [Tooltip("祭壇房一進來、手伸出來之前播的幾句（一個元素一頁）。\n" +
             "首排那個祭壇不用這些 —— 它照 Skip Intro Lines 的設定")]
    [TextArea(2, 4)]
    public List<string> eventAltarIntro = new List<string>
    {
        "當你重新張開雙眼，\n就已經置身在熟悉又陌生的房間當中。",
        "沉重的空氣，以及褻瀆般的粗糙祭壇出現在你的面前。\n你感受到某種粘稠···期待的目光，令人不寒而慄。",
    };

    [Tooltip("兩隻手伸出來之後的問句")]
    public string eventAltarPrompt = "要向未知的神明祈禱嗎？";

    [Tooltip("選「祈禱」之後、牌出現之前播的幾頁。接著會播該信仰的 Faith Line（有填的話）")]
    [TextArea(2, 4)]
    public List<string> eventAltarBelieve = new List<string>
    {
        "無數道非人的怪異呢喃瞬間湧入你的腦海中，\n那些聲音爭先恐後地在你的腦中發出瘋狂的迴響，",
        "忽然，一道不可名狀的帷幕驟然降臨，\n包裹著你的肉體、你的生命···乃至靈魂深處。",
        "結果已經注定，腦內彷彿響起讚嘆般的喝彩，\n來自不可視深域的外來之物成為了你的力量。",
    };

    [Tooltip("收下牌之後的結算。{0} = Offer 的 Faith Type")]
    public string eventAltarBelieveSettlement = "【{0}】的【信仰】進入了你的牌庫。";

    [Tooltip("選「拒絕」之後播的幾頁，播完才出 SAN 那句")]
    [TextArea(2, 4)]
    public List<string> eventAltarRefuse = new List<string>
    {
        "你僅存的理性如刀刃般割斷了那令人不安的目光。\n在那一瞬間，房間內的壓迫感彷彿驟然消散。",
        "儘管或許微不足道，\n但你依舊堅信自己手中所掌握的力量。",
    };

    [Tooltip("拒絕的 SAN 結算。{0} = 恢復的 SAN")]
    public string eventAltarRefuseSan = "你恢復了{0}點SAN。";

    /// <summary>這一次是《未知的祭壇》（事件叫出來的）。OnPrepare 讀 PendingRefuseSan 決定。</summary>
    private bool eventAltar;

    [Header("祭壇演出（2026-10-13 改版：YES 左手給神牌、NO 右手給獎勵）")]
    [Tooltip("接上去就改用祭壇的兩隻手來選，不再用對話框的三個選項。"
             + "留空 = 回到舊的對話框選單（其他特殊事件還是用得到）。"
             + "YES／左手 = offers[0] 那張牌；NO／右手 = 祭壇上的 Rewards（Romtyui 的獎勵畫面），offers[1] 不再使用")]
    public EldritchMile.UI.AltarEventView altarView;

    [Tooltip("跳過節點的環境敘述，進來就直接問「你願意相信嗎?」。"
             + "取消勾選 = 照舊先播 Intro Lines 再問。"
             + "⚠️ 敘述是用對話框播的，而對話框後面那層全螢幕壓黑會吃掉所有點擊 —— "
             + "敘述還開著的時候 YES / NO 是按不到的，這也是為什麼預設跳過")]
    public bool skipIntroLines = true;

    [Header("可挑的牌")]
    [Tooltip("最多三張 —— 對話框只有三個選項槽")]
    public List<Offer> offers = new List<Offer>();

    [Tooltip("取得後的預設台詞。{0} = 卡名")]
    [TextArea(2, 3)]
    public string defaultTakenFormat = "「{0}」進了你的牌組。";

    [Tooltip("把 Taken Text 的**最後一段**當成結算，挪到收尾台詞之後才播。\n\n" +
             "「獲得了什麼」應該是玩家離開前看到的**最後一件事**，不是夾在中間。\n" +
             "順序會變成：\n" +
             "　你跪了下來…（劇情）→ 祭壇仍然是塌的（收尾）→ 牌進了牌庫（結算）\n\n" +
             "【怎麼切】**空行 ＝ 分段**，跟對話框的分頁規則同一套 ——\n" +
             "所以文案照原本那樣寫就好，不必為了這個功能改成兩欄。\n\n" +
             "整段沒有空行時，整段都當結算（那通常就是 Default Taken Format 那種一句話）。\n\n" +
             "取消勾選 = 回到舊行為（整段在選完的當下一次播完）")]
    public bool settlementLast = true;

    private RunContext run;

    protected override void OnPrepare(RunContext context)
    {
        run = context;

        // 《未知的祭壇》：文案有自己的開場（「當你重新張開雙眼…」），播完才伸手。
        // 開場白由基底類別用對話框播、播完才叫 ShowOptions —— 那時框已經關了，不會擋到 YES / NO
        eventAltar = altarView != null && PendingRefuseSan >= 0;
        if (eventAltar)
        {
            introLines = new List<Line>();
            foreach (string s in eventAltarIntro)
                if (!string.IsNullOrEmpty(s)) introLines.Add(new Line { text = s });
            return;
        }

        // 換一份空的，不要去動原本那個 List —— 這是 prefab 實例，
        // 但清掉共用的 List 還是容易在編輯器裡造成「我明明填了卻不見了」的困惑
        if (skipIntroLines && introLines != null && introLines.Count > 0)
            introLines = new System.Collections.Generic.List<Line>();
    }

    protected override void ShowOptions(RunContext context)
    {
        if (context != null) run = context;

        // ── 祭壇：兩隻手伸出來 → 問「你願意相信嗎?」→ 相信才能點手 ──
        if (altarView != null)
        {
            if (offers.Count == 0)
            {
                Debug.LogWarning("[特殊事件] 祭壇沒有設定任何可給的牌，直接離開");
                BeginOutro();
                return;
            }

            altarView.OnFinished -= HandleAltarFinished;
            altarView.OnFinished += HandleAltarFinished;

            // 祭壇完全不用對話框 —— 基底類別為了「選項是對話框的子物件」
            // 會強制把框撐開並 HoldOpen。這裡要把它收掉，不然：
            //   · 畫面下方會一直掛著一個空的對話框
            //   · 框後面那層全螢幕壓黑（DialogueUI = 101）會吃掉所有點擊，
            //     手跟 YES / NO 都按不到
            if (Box != null)
            {
                Box.HoldOpen = false;
                Box.Hide();
            }
            Options?.HideAll();

            // 左手（YES）拿的是 offers[0] 那張牌的卡面
            Offer gift = offers[0];
            CardVisualData visual = gift != null && gift.battleCard != null ? gift.battleCard.visualData : null;
            altarView.refuseRestoresSan = PendingRefuseSan;
            PendingRefuseSan = -1;
            if (eventAltar)
            {
                altarView.promptOverride = eventAltarPrompt;
                var believe = new List<string>(eventAltarBelieve);
                if (gift != null && !string.IsNullOrEmpty(gift.faithLine)) believe.Add(gift.faithLine);
                altarView.believePages = believe;
                altarView.refusePages = new List<string>(eventAltarRefuse);
                altarView.refuseSanLineOverride = eventAltarRefuseSan;
            }
            altarView.Begin(visual, run);
            return;
        }

        if (Options == null) { BeginOutro(); return; }

        var texts = new List<string>();

        for (int i = 0; i < offers.Count && i < Options.SlotCount; i++)
        {
            Offer o = offers[i];
            if (o == null || (o.card == null && o.battleCard == null)) continue;

            texts.Add(!string.IsNullOrEmpty(o.label) ? o.label : CardNameOf(o));
        }

        if (texts.Count == 0)
        {
            Debug.LogWarning("[特殊事件] 沒有設定任何可挑的牌，直接離開");
            BeginOutro();
            return;
        }

        Options.OnOptionClicked -= HandleChosen;
        Options.OnOptionClicked += HandleChosen;

        Options.Show(texts, null, DialogueOptionUI.Mode.PlainChoice);
    }

    protected override void Unsubscribe()
    {
        if (Options != null) Options.OnOptionClicked -= HandleChosen;

        if (altarView != null) altarView.OnFinished -= HandleAltarFinished;
    }

    /// <summary>
    /// 祭壇演完了。（2026-10-13 改版）
    ///   · YES／左手：玩家收下了神牌 → 這裡真的發 offers[0]
    ///   · NO／右手：Romtyui 的獎勵畫面已經結束，獎勵是那個畫面自己發的 → 這裡只收尾
    /// 改版前 NO 是「什麼都不給直接走」，現在右手也會給東西。
    /// </summary>
    /// <summary>祭壇演過一次就立這面旗。《未知的祭壇》要「新手教學（首排祭壇）結束後」才會出現。2026-10-29</summary>
    public const string AltarSeenFlag = "altar_seen";

    private void HandleAltarFinished(EldritchMile.UI.AltarEventView.Choice choice)
    {
        EldritchMile.Core.GameFlowManager gfm = EldritchMile.Core.GameFlowManager.Instance;
        if (gfm != null && gfm.Run != null) gfm.Run.SetFlag(AltarSeenFlag);

        if (choice == EldritchMile.UI.AltarEventView.Choice.Believe)
        {
            GrantOffer(0);
            return;
        }

        Debug.Log("[特殊事件] 玩家沒有相信祭壇，從右手挑了獎勵");
        outroTailLines.Clear();
        BeginOutro();
    }

    private void HandleChosen(DialogueOptionUI option)
    {
        if (option == null) return;
        GrantOffer(option.Index);
    }

    /// <summary>
    /// 真的把牌發出去並接上收尾。對話框選單與祭壇兩條路共用這一支 ——
    /// 發牌的規則只能有一份。
    /// </summary>
    private void GrantOffer(int index)
    {
        if (index < 0 || index >= offers.Count) return;

        Offer o = offers[index];
        if (o == null || (o.card == null && o.battleCard == null)) return;

        // ── 戰鬥牌庫（神牌走這一支）──
        if (o.battleCard != null)
        {
            if (PlayerVitals.AddCardToDeck(o.battleCard))
            {
                Debug.Log($"[特殊事件] 神牌「{o.battleCard.cardName}」進了戰鬥牌庫" +
                          $"（現在 {PlayerVitals.DeckCount} 張）");
            }
            else
            {
                // AddCardToDeck 自己會說明原因（通常是這場 run 還沒初始化牌組）。
                // 這裡不再重複吵，但要讓玩家知道「沒拿到」而不是靜靜地少一張
                Debug.LogWarning($"[特殊事件] 神牌「{o.battleCard.cardName}」加不進戰鬥牌庫");
            }
        }

        // ── 探索牌組（跨房間保存，下一個探索房間就抽得到）──
        if (o.card != null)
        {
            run?.exploreDeck.Add(o.card);
            Debug.Log($"[特殊事件] 探索牌「{o.card.cardName}」進了探索牌組" +
                      $"（現在 {run?.exploreDeck.Count} 張）");
        }

        // 《未知的祭壇》：劇情在牌出現之前就播完了（AltarEventView.believePages），這裡只剩結算那一句
        string text = eventAltar
            ? string.Format(eventAltarBelieveSettlement, FaithNameOf(o))
            : !string.IsNullOrEmpty(o.takenText)
                ? o.takenText
                : string.Format(defaultTakenFormat, CardNameOf(o));

        string body, settlement;
        SplitSettlement(text, out body, out settlement);

        // ⚠️ 前半段要用 ShowInstant，不可以排隊。
        //    這一刻對話框還開著（正顯示那個問句），排進去的東西會卡在佇列裡，
        //    玩家要再點一下才看得到 —— 事件那邊踩過同一個坑
        if (!string.IsNullOrEmpty(body)) PopupService.Instance?.ShowInstant(body);

        outroTailLines.Clear();
        if (!string.IsNullOrEmpty(settlement))
        {
            // 沒有前半段的話（整段都是結算），收尾之前總得先講一句，
            // 不然玩家點下去會有一拍完全沒有反應
            if (string.IsNullOrEmpty(body)) PopupService.Instance?.ShowInstant(settlement);
            else outroTailLines.Add(new Line { text = settlement });
        }

        BeginOutro();
    }

    /// <summary>
    /// 把「劇情」與「結算」拆開。**空行 ＝ 分段**，跟對話框的分頁規則同一套。
    ///
    /// 最後一段當結算（「【深淵】的牌進了你的牌庫。」），前面全部是劇情。
    /// 整段沒有空行時 body 是空的、整段都是結算 ——
    /// 那通常就是 `defaultTakenFormat` 那種一句話的情況。
    ///
    /// `settlementLast` 取消勾選就整段都當劇情，回到舊行為。
    /// </summary>
    private void SplitSettlement(string text, out string body, out string settlement)
    {
        body = text;
        settlement = "";

        if (!settlementLast || string.IsNullOrEmpty(text)) return;

        string norm = text.Replace("\r\n", "\n");
        int cut = norm.LastIndexOf("\n\n");

        if (cut < 0)
        {
            // 沒有空行 —— 整段都是結算
            body = "";
            settlement = norm.Trim();
            return;
        }

        body = norm.Substring(0, cut).Trim();
        settlement = norm.Substring(cut + 2).Trim();
    }

    /// <summary>結算句的信仰名：Offer 有填 Faith Type 就用它，沒有就照卡名推（ocean_god → 深淵）。</summary>
    private static string FaithNameOf(Offer o)
    {
        if (o == null) return "";
        if (!string.IsNullOrEmpty(o.faithType)) return o.faithType;
        string f = CardNames.FaithOf(o.battleCard);
        return !string.IsNullOrEmpty(f) ? f : CardNameOf(o);
    }

    /// <summary>選項上顯示的卡名。戰鬥牌優先 —— 神牌事件給的就是它。</summary>
    private static string CardNameOf(Offer o)
    {
        if (o == null) return "";
        if (o.battleCard != null) return CardNames.Of(o.battleCard);
        return o.card != null ? o.card.cardName : "";
    }
}
