using System.Collections;
using UnityEngine;

[CreateAssetMenu(menuName = "CardGame/Effects/Hand/Exchange Hand")]
public class ExchangeHandEffectData : CardEffectData
{
    [Header("Exchange")]
    [Min(1)] public int amount = 1;

    public override void Execute(CardResolveContext context)
    {
        Debug.LogError("[ExchangeHandEffectData] 換手需要等待玩家選牌，請透過 ExecuteRoutine 結算。");
    }

    public override IEnumerator ExecuteRoutine(CardResolveContext context)
    {
        if (context == null || context.battleManager == null) yield break;

        BattleManager battleManager = context.battleManager;
        BattleDeck deck = battleManager.playerDeck;
        HandUIController handUI = battleManager.handUIController;

        if (deck == null || handUI == null)
        {
            Debug.LogWarning("[ExchangeHandEffectData] 缺少 BattleDeck 或 HandUIController，無法執行換手。");
            yield break;
        }

        if (!handUI.isActiveAndEnabled || handUI.battleDeck != deck)
        {
            Debug.LogWarning("[ExchangeHandEffectData] 手牌介面未啟用，或使用的 BattleDeck 與 BattleManager 不一致。");
            yield break;
        }

        if (handUI.cardPrefab == null || handUI.handRoot == null || handUI.handFanLayout == null)
        {
            Debug.LogWarning("[ExchangeHandEffectData] 手牌介面的 Card Prefab、Hand Root 或 Hand Fan Layout 尚未指定。");
            yield break;
        }

        if (amount <= 0) yield break;

        ExchangePresentationUI presentation = handUI.exchangePresentation;
        GeneralCardPlayAnimationController generalAnimation = battleManager.generalCardPlayAnimationController;
        CardViewUI sourceCard = generalAnimation != null ? generalAnimation.CurrentPlayedCard : null;

        bool ownsPresentation = presentation != null && !presentation.IsRunning && sourceCard != null && sourceCard.CardInstance == context.card;

        try
        {
            if (ownsPresentation)
            {
                yield return presentation.BeginRoutine(handUI, sourceCard);
            }

            int actualDiscardCount = 0;

            yield return handUI.SelectAndDiscardCardsRoutine(amount, count => actualDiscardCount = count);

            if (actualDiscardCount > 0 && handUI != null && handUI.isActiveAndEnabled)
            {
                yield return handUI.DrawCardsAnimatedWithBag(deck, actualDiscardCount);
            }

            if (ownsPresentation && presentation != null && presentation.IsRunning)
            {
                yield return presentation.EndRoutine();
            }
        }
        finally
        {
            if (ownsPresentation && presentation != null) presentation.EndImmediate();
        }
    }
}