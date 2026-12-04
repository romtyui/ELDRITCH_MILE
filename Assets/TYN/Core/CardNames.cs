using System.Collections.Generic;

namespace EldritchMile.Core
{
    /// <summary>
    /// 戰鬥牌給玩家看的名字。2026-11-27 討論：「失去／獲得卡牌」顯示的是設定名（goat_dagger）。
    ///
    /// 【為什麼寫在這裡】戰鬥牌（Romtyui 的 CardData）的 cardName 是內部 id，
    /// 而那份資料是戰鬥組的，我方不改。這裡照 cardName 的「信仰_武器」命名規則翻成中文。
    ///
    /// ⚠️ **暫定**：信仰的中文名只有祭壇文案出現過的【深淵】（ocean）與【豐饒】（goat），
    ///    其餘照推測；文案定名後改下面兩張表就好。
    /// </summary>
    public static class CardNames
    {
        /// <summary>cardName 的前綴 → 信仰名。human ＝ 沒有信仰（一般武器）。</summary>
        public static readonly Dictionary<string, string> Faiths = new Dictionary<string, string>
        {
            { "human",   "" },
            { "ocean",   "深淵" },
            { "octopus", "深淵" },
            { "goat",    "豐饒" },
        };

        /// <summary>cardName 的後綴 → 武器名（跟道具 ItemData 的 Label 同一套）。</summary>
        public static readonly Dictionary<string, string> Weapons = new Dictionary<string, string>
        {
            { "sword",    "劍" },
            { "dagger",   "匕首" },
            { "bow",      "弓" },
            { "crossbow", "弩" },
            { "axe",      "斧頭" },
            { "stick",    "棍棒" },
            { "shield",   "盾" },
            { "mao",      "矛" },
            { "hammer",   "錘" },
            { "whip",     "鞭" },
        };

        /// <summary>
        /// 「劍」「【深淵】劍」「【深淵】的信仰」。認不出來的照舊回傳 cardName ——
        /// 寧可露出 id 被回報，也不要顯示空白。
        /// </summary>
        public static string Of(CardData card)
        {
            if (card == null) return "";
            string id = card.cardName ?? "";
            int cut = id.IndexOf('_');
            if (cut <= 0 || cut >= id.Length - 1) return id;

            string faithKey = id.Substring(0, cut);
            string rest = id.Substring(cut + 1);

            string faith;
            Faiths.TryGetValue(faithKey, out faith);

            if (card.isGodCard || rest == "god")
                return string.IsNullOrEmpty(faith) ? id : $"【{faith}】的信仰";

            string weapon;
            if (!Weapons.TryGetValue(rest, out weapon)) return id;

            return string.IsNullOrEmpty(faith) ? weapon : $"【{faith}】{weapon}";
        }

        /// <summary>信仰名（「深淵」）。不是信仰牌或認不出來就回空字串。</summary>
        public static string FaithOf(CardData card)
        {
            if (card == null || string.IsNullOrEmpty(card.cardName)) return "";
            int cut = card.cardName.IndexOf('_');
            if (cut <= 0) return "";
            string faith;
            return Faiths.TryGetValue(card.cardName.Substring(0, cut), out faith) ? faith : "";
        }
    }
}
