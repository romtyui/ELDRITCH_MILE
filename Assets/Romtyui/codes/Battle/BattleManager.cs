using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;

public class BattleManager : MonoBehaviour
{

    [Header("Card Cost HP Payment")]
    [Tooltip("出牌費用使用 HP 支付時，是否播放玩家受傷動畫")]
    public bool playCardHpCostTriggersHurtAnimation = true;

    [Header("Test Option Menu")]
    public OptionMenuUI optionMenuUI;

    [Header("Next Battle Test")]
    public bool autoStartNextBattleOnWin = true;
    public float nextBattleDelay = 1f;


    [Header("Units")]
    public BattleUnit playerUnit;

    [Header("Enemies")]
    public EnemyUnit currentEnemy;
    public List<EnemyUnit> enemies = new();

    [Header("Player Systems")]
    public BattleDeck playerDeck;
    public EnergySystem energySystem;

    [Header("Turn Settings")]
    public int cardsPerTurn = 5;
    public float enemyActionDelay = 0.5f;

    [Header("UI")]
    public HandUIController handUIController;
    public PlayerStatusBarUI playerStatusBarUI;
    public TurnEndButtonAnimatorUI turnEndButtonAnimatorUI;
    public TurnPhaseBannerUI turnPhaseBannerUI;
    public BattleHUDUI battleHUDUI;
    //[Header("Player Bars UI")]
    //public Image hpFillImage;
    //public Image sanFillImage;
    // public EnemyStatusBarUI enemyStatusBarUI; // 之後再做

    //[Header("Damage Popup UI")]
    //public DamagePopupUI damagePopupPrefab;
    //public RectTransform damagePopupRoot;
    //public Vector2 damagePopupRandomRange = new Vector2(60f, 30f);

    //[Header("Battle Start Deck Snapshot")]
    //public BattleStartDeckSnapshot battleStartDeckSnapshot = new();

    //[Tooltip("F6 使用。重新載入場景後，是否要套用戰鬥開始前的牌組順序")]
    //public bool pendingRestoreBattleStartDeckSnapshot;

    [Header("Battle Rewards")]
    [Tooltip("戰鬥勝利後的獎勵畫面。")]
    public BattleRewardUI battleRewardUI;

    private bool waitingForBattleRewards;

    public bool VictoryUsedRewardUI { get; private set; }


    [Header("Runtime")]
    public BattlePhase currentPhase = BattlePhase.None;

    private bool isCheckingBattleEndDelayed;
    [Header("Turn Count")]
    public int battleTurnNumber = 0;

    [Header("Enemy Spawning")]
    public EnemyFormationSpawner enemyFormationSpawner;

    private bool isChangingTurn;

    [Header("Relics")]
    public RelicsRuntime relicsRuntime;

    [Header("Special Animation")]
    public CardTransformAnimationController transformAnimationController;

    [Header("God Card Corruption Animation")]
    public GodCardCorruptionAnimationController godCardCorruptionAnimationController;

    [Header("General Card Play Animation")]
    public GeneralCardPlayAnimationController generalCardPlayAnimationController;

    [Header("Card Hit Effect")]
    public CardHitEffectController cardHitEffectController;

    private bool isResolvingCard;

    public bool IsResolvingCard => isResolvingCard;

    private CardInstance pendingCancelableCard;
    private BattleUnit pendingCancelableTarget;
    private int pendingCancelableHandIndex = -1;
    private bool pendingCancelableCommitted;

    public bool IsPendingCardPlayCanceled { get; private set; }
    public bool CanCancelPendingCardPlay => isResolvingCard && pendingCancelableCard != null && !pendingCancelableCommitted && !IsPendingCardPlayCanceled;

    /*
     * 玩家回合的抽牌、回合提示等流程全部完成，
     * 正式可以開始操作時發送。
     */
    public event Action PlayerInputReady;

    //允許怪物替換的判定
    public bool CanReplaceEnemyForDebug => isActiveAndEnabled && currentPhase == BattlePhase.PlayerTurn && !isChangingTurn && !isResolvingCard && !isCheckingBattleEndDelayed && !waitingForBattleRewards && playerUnit != null && playerUnit.currentHp > 0;
    private void Start()
    {
        StartBattle();
    }

    public void StartBattle()
    {
        currentPhase = BattlePhase.None;
        isChangingTurn = false;
        isResolvingCard = false;
        battleTurnNumber = 0;

        bool restoreBattleStartDeckSnapshot =
            RunStateManager.Instance != null &&
            RunStateManager.Instance.pendingRestoreBattleStartDeckSnapshot;

        bool hasRunState =
            RunStateManager.Instance != null &&
            RunStateManager.Instance.hasSavedRunState;

        if (restoreBattleStartDeckSnapshot)
        {
            RunStateManager.Instance.ApplyBattleStartDeckSnapshot(
                playerUnit,
                energySystem,
                playerDeck
            );
        }
        else
        {
            if (hasRunState)
            {
                // 先把 F5 保存的牌組塞回 startingDeck
                RunStateManager.Instance.ApplyToBattle(
                    playerUnit,
                    energySystem,
                    playerDeck
                );
            }

            if (playerDeck != null)
                playerDeck.InitializeDeck();

            if (!hasRunState)
            {
                if (energySystem != null)
                    energySystem.ResetEnergy();
            }

            if (hasRunState)
            {
                // InitializeDeck 之後再套一次，確保 HP / SAN 不被覆蓋
                RunStateManager.Instance.ApplyToBattle(
                    playerUnit,
                    energySystem,
                    playerDeck
                );
            }

            if (RunStateManager.Instance != null)
            {
                RunStateManager.Instance.SaveBattleStartDeckSnapshot(
                    playerUnit,
                    energySystem,
                    playerDeck
                );
            }
        }

        if (battleHUDUI != null)
            battleHUDUI.Bind(playerUnit, energySystem);

        SpawnEnemiesForBattle();

        RefreshPlayerBarsUI();
        RefreshStatusUI();

        // =========================================================
        // Relics：Battle Start
        // =========================================================

        TriggerRelics(RelicsTriggerType.BattleStart);


        // =========================================================
        // 開始玩家回合
        // =========================================================

        StartPlayerTurn();


        TutorialEventBus.Raise(BattleTutorialSignals.BattleStarted);


        if (playerDeck != null)
        {
            Debug.Log($"{playerDeck.Hand.Count}");
        }
    }

    private void PayCardCost(int cost)
    {
        if (cost <= 0)
            return;

        if (energySystem == null || playerUnit == null)
            return;

        int sanPayment = Mathf.Min(energySystem.currentEnergy, cost);
        int hpPayment = cost - sanPayment;

        if (sanPayment > 0)
            energySystem.Spend(sanPayment);

        if (hpPayment > 0)
            playerUnit.PayHpCost(hpPayment, playCardHpCostTriggersHurtAnimation);

        Debug.Log($"[CardCost] Cost = {cost}, SAN 支付 = {sanPayment}, HP 支付 = {hpPayment}");
    }
    private bool CanPayCardCost(int cost)
    {
        if (cost <= 0)
            return true;

        if (energySystem == null || playerUnit == null)
            return false;

        int sanPayment = Mathf.Min(energySystem.currentEnergy, cost);
        int hpPayment = cost - sanPayment;

        return playerUnit.currentHp >= hpPayment;
    }


    private void TriggerRelics(RelicsTriggerType triggerType,CardInstance playedCard = null)
    {
        if (relicsRuntime == null)
            return;


        RelicsUseContext context = new RelicsUseContext(this,playerUnit,triggerType,playedCard);


        relicsRuntime.Trigger(triggerType,context);


        // 遺物可能造成回血、護盾、狀態等變化。
        RefreshPlayerBarsUI();
        RefreshStatusUI();
    }
    private void SpawnEnemiesForBattle()
    {
        if (enemyFormationSpawner != null)
        {
            enemyFormationSpawner.battleManager = this;
            enemyFormationSpawner.SpawnRandomFormation();
        }
        else
        {
            AutoCollectEnemies();
        }

        currentEnemy = GetFirstAliveEnemy();
    }

    [ContextMenu("Auto Collect Enemies")]
    public void AutoCollectEnemies()
    {
        if (enemies == null)
            enemies = new List<EnemyUnit>();

        enemies.Clear();

        EnemyUnit[] foundEnemies = FindObjectsByType<EnemyUnit>(FindObjectsSortMode.None);

        foreach (EnemyUnit enemy in foundEnemies)
        {
            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            if (!enemies.Contains(enemy))
                enemies.Add(enemy);
        }

        currentEnemy = GetFirstAliveEnemy();

        Debug.Log($"[BattleManager] �۰ʧ�� {enemies.Count} ���Ǫ��A�ثe�ؼСG{(currentEnemy != null ? currentEnemy.unitName : "null")}");
    }

    public void StartPlayerTurn()
    {
        if (currentPhase == BattlePhase.BattleEnded)
            return;

        StartCoroutine(StartPlayerTurnRoutine());
    }

    private IEnumerator StartPlayerTurnRoutine()
    {
        currentPhase = BattlePhase.PlayerTurn;
        isChangingTurn = false;

        battleTurnNumber++;

        if (turnEndButtonAnimatorUI != null) turnEndButtonAnimatorUI.SetPlayerTurnIdle();

        if (turnPhaseBannerUI != null)
        {
            yield return turnPhaseBannerUI.ShowPlayerTurn(battleTurnNumber);
        }

        if (playerUnit != null)
        {
            // =====================================================
            // 原本玩家回合開始 Status
            // =====================================================

            playerUnit.ResetBlock();
            playerUnit.OnTurnStart();

            // =====================================================
            // Relics：Player Turn Start
            //
            // 放在 ResetBlock / OnTurnStart 後面。
            //
            // 例如：
            // 每回合開始獲得 5 Block
            //
            // 就不會剛獲得馬上被 ResetBlock 清掉。
            // =====================================================

            TriggerRelics(RelicsTriggerType.PlayerTurnStart);

            // =====================================================
            // 原本 UI
            // =====================================================

            RefreshPlayerBarsUI();
            RefreshStatusUI();

            // =====================================================
            // 原本死亡判定
            // =====================================================

            if (playerUnit.currentHp <= 0)
            {
                EndBattle(false);
                yield break;
            }
        }

        Debug.Log($"玩家回合開始，第 {battleTurnNumber} 回合");

        if (handUIController != null)
        {
            yield return handUIController.DrawCardsAnimatedWithBag(playerDeck, cardsPerTurn);
        }
        else if (playerDeck != null)
        {
            playerDeck.DrawCards(cardsPerTurn);
        }

        // 抽牌完成後，結算下回合開始隨機捨棄手牌的狀態。
        if (playerUnit != null && playerDeck != null)
        {
            int actualDiscarded = playerUnit.ResolveHandDiscardAtNextTurnStart(playerDeck);

            if (actualDiscarded > 0) RefreshHandUI();

            RefreshStatusUI();

            if (actualDiscarded > 0)
            {
                EnsureEnemiesRegistered();

                if (enemies != null)
                {
                    for (int i = 0; i < enemies.Count; i++)
                    {
                        EnemyUnit enemy = enemies[i];

                        if (enemy == null) continue;
                        if (!enemy.gameObject.activeInHierarchy) continue;
                        if (enemy.currentHp <= 0) continue;

                        enemy.RefreshAllUI();
                    }
                }
            }
        }

        TutorialEventBus.Raise(BattleTutorialSignals.PlayerTurnStarted);

        if (turnPhaseBannerUI != null)
        {
            yield return turnPhaseBannerUI.Hide();
        }

        /*
         * 抽牌動畫完成、玩家回合提示關閉後，
         * 此刻才視為玩家正式可以操作。
         */
        PlayerInputReady?.Invoke();

        Debug.Log($"[BattleManager] 玩家已可操作，第 {battleTurnNumber} 回合");
    }
    public void EndPlayerTurn()
    {
        TutorialEventBus.Raise("Battle_EndTurnPressed");
        if (currentPhase != BattlePhase.PlayerTurn)
            return;

        if (isChangingTurn)
            return;

        if (isResolvingCard)
        {
            Debug.Log("[BattleManager] 卡牌或神牌動畫仍在結算中，不能切換到敵方回合");
            return;
        }
        TutorialEventBus.Raise(BattleTutorialSignals.TurnEndButtonPressed);
        StartCoroutine(EndPlayerTurnRoutine());


        //if (currentPhase != BattlePhase.PlayerTurn)
        //    return;

        //if (isChangingTurn)
        //    return;

        //isChangingTurn = true;

        //if (turnEndButtonAnimatorUI != null)
        //    turnEndButtonAnimatorUI.SetEnemyTurnIdle();

        //// ���a�^�X�������A����A�Ҧp Weak / Vulnerable / Frail �h�� -1
        //if (playerUnit != null)
        //{
        //    playerUnit.OnTurnEnd();

        //    RefreshPlayerBarsUI();


        //    RefreshStatusUI();

        //    if (playerUnit.currentHp <= 0)
        //    {
        //        EndBattle(false);
        //        return;
        //    }
        //}

        //if (playerDeck != null)
        //    playerDeck.DiscardHandAtEndTurn();

        //RefreshHandUI();

        //Debug.Log("���a�^�X����");

        //StartCoroutine(EnemyTurnRoutine());
    }
    private IEnumerator EndPlayerTurnRoutine()
    {
        isChangingTurn = true;

        if (turnEndButtonAnimatorUI != null)
        {
            turnEndButtonAnimatorUI.SetEnemyTurnIdle();
        }


        // =========================================================
        // Relics：Player Turn End
        // =========================================================
        //
        // 先觸發遺物的回合結束效果。
        //
        // 例如：
        // 回合結束回血
        // 回合結束加盾
        // 回合結束造成傷害
        //
        // =========================================================

        TriggerRelics(RelicsTriggerType.PlayerTurnEnd);

        // =========================================================
        // 原本玩家 Status 回合結束
        // =========================================================

        if (playerUnit != null)
        {
            playerUnit.OnTurnEnd();

            RefreshPlayerBarsUI();
            RefreshStatusUI();

            if (playerUnit.currentHp <= 0)
            {
                EndBattle(false);
                yield break;
            }
        }

        // =========================================================
        // 原本棄牌
        // =========================================================

        if (playerDeck != null)
        {
            playerDeck.DiscardHandAtEndTurn();
        }

        RefreshHandUI();

        Debug.Log("玩家回合結束");

        // =========================================================
        // 你原本後面的 Tutorial / EnemyTurn 流程
        // 請全部保留
        // =========================================================

        TutorialEventBus.Raise(BattleTutorialSignals.TurnEnded);

        // 玩家回合結束效果完成後，讓敵人狀態選擇本次意圖。
        // 此時尚未進入 StartEnemyTurn，也尚未執行敵人護盾重置。
        if (currentPhase == BattlePhase.BattleEnded) yield break;

        EnsureEnemiesRegistered();

        if (enemies != null)
        {
            for (int i = 0; i < enemies.Count; i++)
            {
                EnemyUnit enemy = enemies[i];

                if (enemy == null) continue;
                if (!enemy.gameObject.activeInHierarchy) continue;
                if (enemy.currentHp <= 0) continue;

                enemy.ClearStatusCompletely(StatusType.Lurking);
                enemy.OnPlayerTurnEnd();
            }
        }

        RefreshStatusUI();

        if (turnPhaseBannerUI != null)
        {
            yield return turnPhaseBannerUI.ShowEnemyTurn();
        }

        yield return EnemyTurnRoutine();
    }
    private IEnumerator EnemyTurnRoutine()
    {
        EnsureEnemiesRegistered();

        List<KeyValuePair<EnemyUnit, int>> actionOrder = new List<KeyValuePair<EnemyUnit, int>>();

        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyUnit enemy = enemies[i];

            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            actionOrder.Add(new KeyValuePair<EnemyUnit, int>(enemy, enemy.SpawnVersion));
        }

        StartEnemyTurn();

        if (currentPhase == BattlePhase.BattleEnded) yield break;

        yield return new WaitForSeconds(enemyActionDelay);

        if (enemies == null || enemies.Count == 0)
        {
            Debug.LogWarning("[EnemyTurnRoutine] 沒有怪物可以行動。");
            EndEnemyTurn();
            yield break;
        }

        for (int i = 0; i < actionOrder.Count; i++)
        {
            EnemyUnit enemy = actionOrder[i].Key;
            int spawnVersion = actionOrder[i].Value;

            if (enemy == null) continue;
            if (enemy.SpawnVersion != spawnVersion) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;
            if (currentPhase == BattlePhase.BattleEnded) yield break;

            Debug.Log($"[EnemyTurnRoutine] 怪物行動：{enemy.unitName}");

            currentEnemy = enemy;

            EnemyIntentData additionalIntent = enemy.AdditionalIntent;

            if (additionalIntent != null && enemy.CanSwitchStatusPhase)
            {
                yield return enemy.PlayActionAnimation(additionalIntent.animationType);

                if (currentPhase == BattlePhase.BattleEnded) yield break;

                if (enemy.SpawnVersion == spawnVersion && enemy.gameObject.activeInHierarchy && enemy.currentHp > 0)
                {
                    enemy.ExecuteAdditionalIntent(additionalIntent, playerUnit, this);
                }

                RefreshPlayerBarsUI();
                RefreshStatusUI();

                if (playerUnit != null && playerUnit.currentHp <= 0)
                {
                    EndBattle(false);
                    yield break;
                }

                yield return new WaitForSeconds(enemyActionDelay);
            }

            if (currentPhase == BattlePhase.BattleEnded) yield break;
            if (enemy == null || enemy.SpawnVersion != spawnVersion) continue;
            if (!enemy.gameObject.activeInHierarchy || enemy.currentHp <= 0) continue;

            EnemyAnimationType animationType = enemy.GetCurrentIntentAnimationType();

            yield return enemy.PlayActionAnimation(animationType);

            if (currentPhase == BattlePhase.BattleEnded) yield break;
            if (enemy == null || enemy.SpawnVersion != spawnVersion) continue;
            if (!enemy.gameObject.activeInHierarchy || enemy.currentHp <= 0) continue;

            enemy.ExecuteTurn(playerUnit, this);

            RefreshPlayerBarsUI();
            RefreshStatusUI();

            yield return new WaitForSeconds(enemyActionDelay);

            if (playerUnit != null && playerUnit.currentHp <= 0)
            {
                EndBattle(false);
                yield break;
            }
        }

        currentEnemy = GetFirstAliveEnemy();

        EndEnemyTurn();
    }
    private void EnsureEnemiesRegistered()
    {
        if (enemies == null)
            enemies = new List<EnemyUnit>();

        enemies.RemoveAll(enemy => enemy == null);

        if (enemies.Count == 0)
        {
            AutoCollectEnemies();
        }

        NormalizeEnemyList();

        if (currentEnemy == null)
            currentEnemy = GetFirstAliveEnemy();

        Debug.Log($"[EnsureEnemiesRegistered] enemies.Count = {enemies.Count}, currentEnemy = {(currentEnemy != null ? currentEnemy.unitName : "null")}");
    }
    private void NormalizeEnemyList()
    {
        if (enemies == null)
            enemies = new List<EnemyUnit>();

        List<EnemyUnit> uniqueEnemies = new List<EnemyUnit>();

        foreach (EnemyUnit enemy in enemies)
        {
            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            if (!uniqueEnemies.Contains(enemy))
                uniqueEnemies.Add(enemy);
        }

        enemies = uniqueEnemies;
    }

    public void StartEnemyTurn()
    {
        if (currentPhase == BattlePhase.BattleEnded) return;

        currentPhase = BattlePhase.EnemyTurn;

        TutorialEventBus.Raise(BattleTutorialSignals.EnemyTurnStarted);

        EnsureEnemiesRegistered();

        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyUnit enemy = enemies[i];

            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            enemy.ResetBlock();
            enemy.OnTurnStart();
        }

        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyUnit enemy = enemies[i];

            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            enemy.PrepareEnemyRoundAbilities();
        }

        RefreshStatusUI();
        RequestCheckBattleEnd();

        Debug.Log("敵方回合開始");
    }
    public void EndEnemyTurn()
    {
        if (currentPhase == BattlePhase.BattleEnded) return;

        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyUnit enemy = enemies[i];

            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            enemy.OnTurnEnd();
        }

        List<EnemyUnit> roundEndEnemies = new List<EnemyUnit>(enemies);

        for (int i = 0; i < roundEndEnemies.Count; i++)
        {
            EnemyUnit enemy = roundEndEnemies[i];

            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            enemy.ResolveEnemyRoundEndAbilities();
        }

        RefreshPlayerBarsUI();
        RefreshStatusUI();
        RequestCheckBattleEnd();

        if (currentPhase == BattlePhase.BattleEnded) return;

        Debug.Log("敵方回合結束");

        StartPlayerTurn();
    }

    public bool TryPlayCard(CardInstance card, BattleUnit target, CardViewUI playedCardView, Vector3? releaseWorldPosition = null)
    {
        if (isResolvingCard)
        {
            Debug.Log("卡牌正在結算中");
            return false;
        }

        if (currentPhase != BattlePhase.PlayerTurn)
        {
            Debug.Log("現在不是玩家回合，不能出牌");
            return false;
        }

        if (card == null || card.data == null)
        {
            Debug.LogWarning("[TryPlayCard] card 或 card.data 是 null");
            return false;
        }

        BattleUnit finalTarget = ResolveTarget(card.data.targetType, target);

        if (card.data.targetType == TargetType.SingleEnemy && finalTarget == null)
        {
            Debug.Log("沒有指定敵人");
            return false;
        }

        if (card.data.targetType == TargetType.RandomEnemy && finalTarget == null)
        {
            Debug.Log("沒有可用的隨機敵人");
            return false;
        }

        if (card.data.targetType == TargetType.AllEnemies && GetAliveEnemies().Count == 0)
        {
            Debug.Log("沒有存活敵人可以攻擊");
            return false;
        }

        if (energySystem == null)
        {
            Debug.LogWarning("[TryPlayCard] energySystem 沒有指定");
            return false;
        }

        if (playerUnit == null)
        {
            Debug.LogWarning("[TryPlayCard] playerUnit 沒有指定");
            return false;
        }

        if (!CanPayCardCost(card.currentCost))
        {
            Debug.Log("SAN + HP 不足，無法支付卡牌費用");
            return false;
        }

        int exchangeEffectIndex = GetCancelableExchangeEffectIndex(card);

        if (exchangeEffectIndex >= 0)
        {
            if (!CanStartCancelableExchange(playedCardView))
            {
                Debug.LogWarning("[TryPlayCard] 可取消換手所需的展示或手牌參考尚未設定完整。");
                return false;
            }

            StartCoroutine(PlayCancelableExchangeCardRoutine(card, finalTarget, playedCardView, releaseWorldPosition, exchangeEffectIndex));
        }
        else
        {
            StartCoroutine(PlayCardRoutine(card, finalTarget, playedCardView, releaseWorldPosition));
        }

        return true;
    }

    private IEnumerator PlayCancelableExchangeCardRoutine(CardInstance card, BattleUnit finalTarget, CardViewUI playedCardView, Vector3? releaseWorldPosition, int exchangeEffectIndex)
    {
        isResolvingCard = true;

        pendingCancelableCard = card;
        pendingCancelableTarget = finalTarget;
        pendingCancelableHandIndex = -1;
        pendingCancelableCommitted = false;
        IsPendingCardPlayCanceled = false;

        HandUIController handUI = handUIController;
        BattleDeck deck = playerDeck;

        bool cardTaken = false;
        bool canceledViewReturned = false;

        handUI.PendingCardPlayOwner = this;

        try
        {
            if (!deck.TryTakeCardForPendingPlay(card, out pendingCancelableHandIndex))
            {
                Debug.LogWarning("[BattleManager] 無法暫存準備出牌的卡片。");
                yield break;
            }

            cardTaken = true;

            // 先播放原本的一般出牌動畫，尚未扣費與登記正式出牌。
            handUI.DetachCardViewForPlay(card, generalCardPlayAnimationController.AnimationRoot);

            if (card.data.targetType == TargetType.SingleEnemy)
            {
                yield return generalCardPlayAnimationController.PlayIntro(playedCardView);
            }
            else if (releaseWorldPosition.HasValue)
            {
                yield return generalCardPlayAnimationController.PlayIntroAtWorldPosition(playedCardView, releaseWorldPosition.Value);
            }
            else
            {
                yield return generalCardPlayAnimationController.PlayIntro(playedCardView);
            }

            handUI.RefreshHandUI();

            CardResolveContext context = new CardResolveContext(playerUnit, finalTarget, card, this);
            CardEffectData exchangeEffect = card.data.effects[exchangeEffectIndex];

            // 換手效果會開啟黑底展示，等待玩家確定或取消。
            yield return exchangeEffect.ExecuteRoutine(context);

            if (!pendingCancelableCommitted && !IsPendingCardPlayCanceled)
            {
                if (!handUI.isActiveAndEnabled || currentPhase != BattlePhase.PlayerTurn)
                {
                    RequestCancelPendingCardPlay();
                }
                else
                {
                    // 沒有其他手牌可換時，沿用原本跳過換手、繼續出牌的規則。
                    TryCommitPendingCardPlay();
                }
            }

            if (IsPendingCardPlayCanceled || !pendingCancelableCommitted)
            {
                if (handUI.exchangePresentation != null) handUI.exchangePresentation.EndImmediate();

                deck.RestorePendingCardToHand(card, pendingCancelableHandIndex);
                cardTaken = false;

                yield return handUI.ReturnCanceledPlayedCardRoutine(card, playedCardView, pendingCancelableHandIndex);

                canceledViewReturned = true;

                Debug.Log($"取消出牌: {card.data.cardName}");

                yield break;
            }

            // 正式確定並完成換手後，才播放攻擊命中特效與後續效果。
            if (card.data.hitEffect != null && cardHitEffectController != null)
            {
                yield return cardHitEffectController.PlayOnTarget(card.data.hitEffect, finalTarget);
            }

            for (int i = exchangeEffectIndex + 1; i < card.data.effects.Count; i++)
            {
                CardEffectData effect = card.data.effects[i];

                if (effect == null) continue;

                if (effect is TransformRandomCardByPoolEffectData transformEffect)
                {
                    yield return ResolveTransformCardEffect(transformEffect, context, playedCardView);
                }
                else
                {
                    yield return effect.ExecuteRoutine(context);
                }
            }

            // 完成出牌後，保留原本的一般卡 Outro。
            if (playedCardView != null)
            {
                if (generalCardPlayAnimationController != null)
                {
                    yield return generalCardPlayAnimationController.PlayOutro(playedCardView);
                }

                if (playedCardView != null) Destroy(playedCardView.gameObject);
            }

            RefreshPlayerBarsUI();
            RefreshStatusUI();

            // 正式完成出牌，才觸發遺物與成功出牌訊號。
            TriggerRelics(RelicsTriggerType.CardPlayed, card);
            RequestCheckBattleEnd();

            TutorialEventBus.Raise(BattleTutorialSignals.CardPlayed);
            TutorialEventBus.Raise("Battle_CardPlayed");
        }
        finally
        {
            if (!pendingCancelableCommitted)
            {
                if (handUI != null && handUI.exchangePresentation != null) handUI.exchangePresentation.EndImmediate();

                if (cardTaken && deck != null) deck.RestorePendingCardToHand(card, pendingCancelableHandIndex);

                // 流程意外中止時，以重新建立手牌介面確保原卡不會遺失。
                if (!canceledViewReturned)
                {
                    if (playedCardView != null) Destroy(playedCardView.gameObject);
                    if (handUI != null && handUI.isActiveAndEnabled) handUI.RefreshHandUI();
                }
            }

            if (handUI != null && handUI.PendingCardPlayOwner == this) handUI.PendingCardPlayOwner = null;

            pendingCancelableCard = null;
            pendingCancelableTarget = null;
            pendingCancelableHandIndex = -1;
            pendingCancelableCommitted = false;
            IsPendingCardPlayCanceled = false;

            isResolvingCard = false;
        }
    }


    private IEnumerator PlayCardRoutine(CardInstance card, BattleUnit finalTarget, CardViewUI playedCardView, Vector3? releaseWorldPosition)
    {
        /*
         * =========================================================
         * 開始結算卡牌
         * =========================================================
         */

        isResolvingCard = true;

        if (card == null || card.data == null)
        {
            isResolvingCard = false;
            yield break;
        }

        /*
         * =========================================================
         * 扣除卡牌費用
         * =========================================================
         */

        PayCardCost(card.currentCost);

        RefreshPlayerBarsUI();

        /*
         * =========================================================
         * 判斷是不是神牌 / 轉化牌
         * =========================================================
         */

        bool isTransformCard = HasTransformEffect(card);

        /*
         * =========================================================
         * 成功打出的 CardView
         * 先從手牌 UI 脫離
         * =========================================================
         *
         * 注意：
         *
         * 一般卡和神牌都一定會進來。
         *
         * 差別只有它們要被移到哪個 AnimationRoot。
         * =========================================================
         */

        if (playedCardView != null && handUIController != null)
        {
            Transform parent = null;
            bool keepGodCardInSourceCanvas = false;
            Vector3 scaleBeforeDetach = playedCardView.transform.localScale;

            /*
             * -----------------------------------------------------
             * 神牌 / 轉化牌
             * -----------------------------------------------------
             */

            if (isTransformCard)
            {
                GodCardAnimationData animationData = null;

                if (card != null && card.data != null)
                {
                    animationData = card.data.godCardAnimation;
                }

                /*
                 * 有神牌專屬污染動畫。
                 */

                if (animationData != null && godCardCorruptionAnimationController != null)
                {
                    // 神牌先留在原 Canvas，移動與震動完成後才交給 Card Root。
                    parent = playedCardView.transform.parent;
                    keepGodCardInSourceCanvas = true;
                }

                /*
                 * 沒有專屬神牌動畫，
                 * 使用原本的轉化動畫 Root。
                 */

                else if (transformAnimationController != null)
                {
                    parent = transformAnimationController.AnimationRoot;
                }
            }

            /*
             * -----------------------------------------------------
             * 一般卡
             * -----------------------------------------------------
             */

            else
            {
                if (generalCardPlayAnimationController != null)
                {
                    parent = generalCardPlayAnimationController.AnimationRoot;
                }
            }

            /*
             * -----------------------------------------------------
             * 不論一般卡還是神牌，
             * 都必須先離開 HandUI。
             * -----------------------------------------------------
             */

            handUIController.DetachCardViewForPlay(card, parent);

            if (keepGodCardInSourceCanvas && playedCardView != null)
            {
                playedCardView.transform.localScale = scaleBeforeDetach;
                Debug.Log($"[GodCardAnimation] Detach 後 Parent = {playedCardView.transform.parent?.name}，localScale = {playedCardView.transform.localScale}");
            }
        }

        /*
         * =========================================================
         * 原本牌組邏輯
         * =========================================================
         *
         * 從 hand 移除，
         * 並依卡牌規則進入棄牌 / 消耗區。
         * =========================================================
         */

        if (playerDeck != null)
        {
            playerDeck.OnCardPlayed(card);
        }

        Debug.Log($"打出卡牌: {card.data.cardName}");

        /*
         * =========================================================
         * 一般卡成功出牌 Intro
         * =========================================================
         *
         * 神牌 / 轉化牌不會播放這個。
         *
         * 一般卡：
         *
         * 飛到展示位置
         * → 放大
         * → Punch
         * → 停留
         * =========================================================
         */

        if (!isTransformCard && playedCardView != null && generalCardPlayAnimationController != null)
        {
            /*
             * SingleEnemy：
             * 完全照舊，使用 Inspector 固定的 playedCardPosition。
             */

            if (card.data.targetType == TargetType.SingleEnemy)
            {
                yield return generalCardPlayAnimationController.PlayIntro(playedCardView);
            }

            /*
             * Direct Drag：
             * 使用玩家放開牌時的位置。
             */

            else if (releaseWorldPosition.HasValue)
            {
                yield return generalCardPlayAnimationController.PlayIntroAtWorldPosition(playedCardView, releaseWorldPosition.Value);
            }

            /*
             * 保底：
             * 如果不是從 CardDragUI 出牌，
             * 沒有 Release Position，
             * 就照原本固定位置。
             */

            else
            {
                yield return generalCardPlayAnimationController.PlayIntro(playedCardView);
            }
        }

        /*
         * =========================================================
         * 更新剩餘手牌
         * =========================================================
         *
         * 原本 RefreshHandUI 功能保留。
         *
         * 但是改成一般卡 Intro 播完後才執行。
         *
         * 避免正在播放動畫的 CardView
         * 被手牌刷新提前處理掉。
         * =========================================================
         */

        if (!isTransformCard)
        {
            RefreshHandUI();
        }

        /*
         * =========================================================
         * 卡牌 Effects 結算
         * =========================================================
         */

        /*
         * ---------------------------------------------------------
         * AllEnemies
         * ---------------------------------------------------------
         *
         * 依照 Effects 清單順序結算。
         *
         * 自身與整張卡的效果只執行一次。
         * 對敵人的效果則對每隻存活敵人執行。
         * ---------------------------------------------------------
         */

        if (card.data.targetType == TargetType.AllEnemies)
        {
            List<EnemyUnit> aliveEnemies = GetAliveEnemies();

            /*
             * =========================================================
             * AllEnemies 命中特效
             * =========================================================
             *
             * 所有敵人同時生成特效。
             * =========================================================
             */

            if (card.data.hitEffect != null && cardHitEffectController != null)
            {
                bool hitSoundPlayed = false;

                for (int effectTargetIndex = 0; effectTargetIndex < aliveEnemies.Count; effectTargetIndex++)
                {
                    EnemyUnit effectTarget = aliveEnemies[effectTargetIndex];

                    if (effectTarget == null) continue;
                    if (!effectTarget.gameObject.activeInHierarchy) continue;
                    if (effectTarget.currentHp <= 0) continue;

                    /*
                     * 第一個有效敵人播放：
                     *
                     * VFX + SFX
                     *
                     * 其他敵人只播放：
                     *
                     * VFX
                     */

                    cardHitEffectController.SpawnEffectOnTarget(card.data.hitEffect, effectTarget, !hitSoundPlayed);

                    hitSoundPlayed = true;
                }

                /*
                 * 所有 VFX 都生成後，
                 * 統一等待命中時間。
                 */

                yield return cardHitEffectController.WaitForImpact(card.data.hitEffect);
            }

            /*
             * 自身與整張卡的效果不綁定敵人。
             * ApplyStatusEffectData 的 Source 模式會自行取得出牌者。
             */

            CardResolveContext onceContext = new CardResolveContext(playerUnit, null, card, this);

            /*
             * 先取出效果，再依效果類型決定執行範圍。
             *
             * 例如：
             * 先獲得力量 → 再對所有敵人造成傷害。
             *
             * 不會因為敵人數量增加而重複獲得力量、護盾或反擊。
             */

            for (int effectIndex = 0; effectIndex < card.data.effects.Count; effectIndex++)
            {
                CardEffectData effect = card.data.effects[effectIndex];

                if (effect == null) continue;

                if (ShouldExecuteOnceForAllEnemies(effect))
                {
                    yield return effect.ExecuteRoutine(onceContext);
                    continue;
                }

                /*
                 * 對敵人的效果逐個結算。
                 * 每項效果執行前重新確認敵人是否仍存活及啟用。
                 */

                for (int enemyIndex = 0; enemyIndex < aliveEnemies.Count; enemyIndex++)
                {
                    EnemyUnit enemy = aliveEnemies[enemyIndex];

                    if (enemy == null) continue;
                    if (!enemy.gameObject.activeInHierarchy) continue;
                    if (enemy.currentHp <= 0) continue;

                    CardResolveContext enemyContext = new CardResolveContext(playerUnit, enemy, card, this);

                    yield return effect.ExecuteRoutine(enemyContext);
                }
            }
        }

        /*
         * ---------------------------------------------------------
         * 其他 TargetType
         * ---------------------------------------------------------
         */

        else
        {
            /*
             * =========================================================
             * 卡牌命中特效
             * =========================================================
             *
             * SingleEnemy
             * RandomEnemy
             * Self
             *
             * 都已經有 finalTarget。
             *
             * None 則沒有角色目標，
             * 改播在畫面中央。
             * =========================================================
             */

            if (card.data.hitEffect != null && cardHitEffectController != null)
            {
                if (card.data.targetType == TargetType.None)
                {
                    yield return cardHitEffectController.PlayAtCenter(card.data.hitEffect);
                }
                else if (card.data.targetType == TargetType.SingleEnemy || card.data.targetType == TargetType.RandomEnemy || card.data.targetType == TargetType.Self)
                {
                    yield return cardHitEffectController.PlayOnTarget(card.data.hitEffect, finalTarget);
                }
            }

            /*
             * 原本 CardResolveContext 保留。
             */

            CardResolveContext context = new CardResolveContext(playerUnit, finalTarget, card, this);

            for (int i = 0; i < card.data.effects.Count; i++)
            {
                CardEffectData effect = card.data.effects[i];

                if (effect == null) continue;

                /*
                 * -------------------------------------------------
                 * 神牌 / 卡牌轉化效果
                 * -------------------------------------------------
                 *
                 * 保留你原本需要等待動畫完成的流程。
                 * -------------------------------------------------
                 */

                if (effect is TransformRandomCardByPoolEffectData transformEffect)
                {
                    yield return ResolveTransformCardEffect(transformEffect, context, playedCardView);
                }

                /*
                 * -------------------------------------------------
                 * 普通 CardEffect
                 * -------------------------------------------------
                 */

                else
                {
                    yield return effect.ExecuteRoutine(context);
                }
            }
        }

        /*
         * =========================================================
         * 一般卡 Outro
         * =========================================================
         *
         * 神牌 / 轉化牌使用自己原本的收尾。
         *
         * 一般卡：
         *
         * Effects 完成
         * → 縮小
         * → 淡出
         * → Destroy
         * =========================================================
         */

        if (!isTransformCard && playedCardView != null)
        {
            /*
             * 有一般卡動畫 Controller。
             */

            if (generalCardPlayAnimationController != null)
            {
                yield return generalCardPlayAnimationController.PlayOutro(playedCardView);
            }

            /*
             * 原本 Destroy 功能保留。
             *
             * 只是從「直接 Destroy」
             * 改成「Outro 播完再 Destroy」。
             */

            if (playedCardView != null)
            {
                Destroy(playedCardView.gameObject);
            }
        }

        /*
         * =========================================================
         * 卡牌結算完成後 UI
         * =========================================================
         */

        RefreshPlayerBarsUI();

        RefreshStatusUI();

        // =========================================================
        // Relics：Card Played
        //
        // 整張牌的效果與動畫都已經處理完後，
        // 才算真正的 CardPlayed。
        // =========================================================

        TriggerRelics(RelicsTriggerType.CardPlayed, card);

        /*
         * =========================================================
         * 勝負判定
         * =========================================================
         */

        RequestCheckBattleEnd();

        /*
         * =========================================================
         * 新手教學 Signal
         * =========================================================
         *
         * 你原本兩個 Signal 全部保留。
         * =========================================================
         */

        TutorialEventBus.Raise(BattleTutorialSignals.CardPlayed);

        TutorialEventBus.Raise("Battle_CardPlayed");

        /*
         * =========================================================
         * 最重要：
         * 卡牌完整結算結束
         * =========================================================
         *
         * 這個現在已經不會被
         *
         * playedCardView != null
         * handUIController != null
         *
         * 等 UI 條件包住。
         * =========================================================
         */

        isResolvingCard = false;

        yield break;
    }
    private EnemyUnit GetRandomAliveEnemy()
    {
        List<EnemyUnit> aliveEnemies = new List<EnemyUnit>();

        if (enemies == null)
            return null;

        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyUnit enemy = enemies[i];

            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            aliveEnemies.Add(enemy);
        }

        if (aliveEnemies.Count == 0)
            return null;

        int randomIndex = Random.Range(0, aliveEnemies.Count);
        return aliveEnemies[randomIndex];
    }
    public BattleUnit GetRandomAliveEnemyPublic()
    {
        return GetRandomAliveEnemy();
    }

    private List<EnemyUnit> GetAliveEnemies()
    {
        List<EnemyUnit> aliveEnemies = new List<EnemyUnit>();

        if (enemies == null)
            return aliveEnemies;

        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyUnit enemy = enemies[i];

            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            aliveEnemies.Add(enemy);
        }

        return aliveEnemies;
    }

    private bool HasTransformEffect(CardInstance card)
    {
        if (card == null || card.data == null || card.data.effects == null)
            return false;

        for (int i = 0; i < card.data.effects.Count; i++)
        {
            if (card.data.effects[i] is TransformRandomCardByPoolEffectData)
                return true;
        }

        return false;
    }
    private IEnumerator ResolveTransformCardEffect(
    TransformRandomCardByPoolEffectData transformEffect,
    CardResolveContext context,
    CardViewUI playedCardView
)
    {
        if (transformEffect == null)
            yield break;

        GodCardAnimationData animationData = null;

        if (context != null && context.card != null && context.card.data != null)
            animationData = context.card.data.godCardAnimation;

        // 有專屬動畫：走新的 IK 專屬動畫流程
        if (animationData != null && godCardCorruptionAnimationController != null)
        {
            yield return godCardCorruptionAnimationController.PlayGodCorruptionSequence(
                playedCardView,
                transformEffect,
                context,
                animationData
            );

            yield break;
        }

        // 沒有專屬動畫：走舊預設包包動畫流程
        yield return ResolveDefaultCorruptionAnimation(
            transformEffect,
            context,
            playedCardView
        );
    }
    private IEnumerator ResolveDefaultCorruptionAnimation(
    TransformRandomCardByPoolEffectData transformEffect,
    CardResolveContext context,
    CardViewUI playedCardView
)
    {
        if (transformAnimationController != null)
        {
            yield return transformAnimationController.MovePlayedCardToCenterAndWait(playedCardView);
        }
        else
        {
            yield return new WaitForSeconds(1f);
        }

        CardTransformResult result = transformEffect.ExecuteTransform(context);

        if (transformAnimationController != null)
        {
            yield return transformAnimationController.PlayBagTransformAnimation(result);
            yield return transformAnimationController.FinishPlayedTransformCard(playedCardView);
        }
        else
        {
            if (playedCardView != null)
                Destroy(playedCardView.gameObject);
        }
    }
    private BattleUnit ResolveTarget(TargetType targetType, BattleUnit selectedTarget)
    {
        switch (targetType)
        {
            case TargetType.Self:
                return playerUnit;

            case TargetType.SingleEnemy:
                if (!(selectedTarget is EnemyUnit)) return null;

                if (!BattleTargetUI.CanDirectlyTarget(selectedTarget))
                {
                    Debug.Log("指定目標無效，怪物可能正在潛伏、已死亡或未啟用。");
                    return null;
                }

                return selectedTarget;

            case TargetType.RandomEnemy:
                return GetRandomAliveEnemy();

            case TargetType.AllEnemies:
                return null;

            case TargetType.None:
            default:
                return null;
        }
    }

    private EnemyUnit GetFirstAliveEnemy()
    {
        if (enemies == null)
            return null;

        foreach (EnemyUnit enemy in enemies)
        {
            if (enemy == null) continue;
            if (!enemy.gameObject.activeInHierarchy) continue;
            if (enemy.currentHp <= 0) continue;

            return enemy;
        }

        return null;
    }



    public void PlayerDrawCards(int amount)
    {
        if (amount <= 0)
            return;

        StartCoroutine(PlayerDrawCardsRoutine(amount));
    }

    private IEnumerator PlayerDrawCardsRoutine(int amount)
    {
        if (handUIController != null)
        {
            yield return handUIController.DrawCardsAnimatedWithBag(playerDeck, amount);
        }
        else
        {
            playerDeck.DrawCards(amount);
            RefreshHandUI();
        }
    }

    public void GainEnergy(int amount)
    {
        if (energySystem != null)
            energySystem.GainEnergy(amount);
        RefreshPlayerBarsUI();
    }

    private void RefreshHandUI()
    {
        if (handUIController != null)
            handUIController.RefreshHandUI();
    }

    private void RefreshPlayerBarsUI()
    {
        if (battleHUDUI != null)
            battleHUDUI.Refresh();
    }
    //private void RefreshPlayerBarsUI()
    //{
    //    RefreshHpBarUI();
    //    RefreshSanBarUI();
    //}

    //private void RefreshHpBarUI()
    //{
    //    if (hpFillImage == null)
    //        return;

    //    if (playerUnit == null)
    //    {
    //        hpFillImage.fillAmount = 0f;
    //        return;
    //    }

    //    float maxHp = Mathf.Max(1, playerUnit.maxHp);
    //    hpFillImage.fillAmount = Mathf.Clamp01(playerUnit.currentHp / maxHp);
    //}

    //private void RefreshSanBarUI()
    //{
    //    if (sanFillImage == null)
    //        return;

    //    if (energySystem == null)
    //    {
    //        sanFillImage.fillAmount = 0f;
    //        return;
    //    }

    //    float maxSan = Mathf.Max(1, energySystem.maxEnergy);
    //    sanFillImage.fillAmount = Mathf.Clamp01(energySystem.currentEnergy / maxSan);
    //}
    public void RefreshStatusUI()
    {
        if (playerStatusBarUI != null)
            playerStatusBarUI.Refresh();

        if (handUIController != null)
            handUIController.RefreshCardDescriptionsOnly();
    }
    public void RequestCheckBattleEnd()
    {
        if (currentPhase == BattlePhase.BattleEnded)
            return;

        if (isCheckingBattleEndDelayed)
            return;

        StartCoroutine(CheckBattleEndDelayedRoutine());
    }

    private IEnumerator CheckBattleEndDelayedRoutine()
    {
        isCheckingBattleEndDelayed = true;

        yield return null;

        isCheckingBattleEndDelayed = false;

        CheckBattleEnd();
    }
    private void CheckBattleEnd()
    {
        if (currentPhase == BattlePhase.BattleEnded)
            return;

        if (playerUnit != null && playerUnit.currentHp <= 0)
        {
            EndBattle(false);
            return;
        }

        if (enemies == null)
            enemies = new List<EnemyUnit>();

        enemies.RemoveAll(enemy => enemy == null);

        if (enemies.Count == 0)
        {
            AutoCollectEnemies();
        }

        if (enemies.Count == 0)
        {
            Debug.LogWarning("[CheckBattleEnd] enemies 清單是空的，無法判斷戰鬥勝利。請把 EnemyUnit 加到 BattleManager.enemies。");
            return;
        }

        bool hasAliveEnemy = false;
        bool hasDeathAnimationPlaying = false;

        for (int i = 0; i < enemies.Count; i++)
        {
            EnemyUnit enemy = enemies[i];

            if (enemy == null)
                continue;

            if (enemy.gameObject.activeInHierarchy && enemy.currentHp > 0)
            {
                hasAliveEnemy = true;
                break;
            }

            if (enemy.IsDeathAnimationPlaying)
            {
                hasDeathAnimationPlaying = true;
            }
        }

        if (hasAliveEnemy)
        {
            currentEnemy = GetFirstAliveEnemy();
            return;
        }

        if (hasDeathAnimationPlaying)
        {
            Debug.Log("[CheckBattleEnd] 所有怪物 HP 已歸 0，但仍有死亡動畫播放中，延後勝利檢查");
            RequestCheckBattleEnd();
            return;
        }

        EndBattle(true);
    }
    private void EndBattle(bool playerWin)
    {
        if (currentPhase == BattlePhase.BattleEnded && isChangingTurn) return;

        currentPhase = BattlePhase.BattleEnded;
        isChangingTurn = true;
        isResolvingCard = false;
        isCheckingBattleEndDelayed = false;
        battleTurnNumber = 0;

        RefreshHandUI();
        RefreshPlayerBarsUI();
        RefreshStatusUI();

        if (playerWin)
        {
            Debug.Log("戰鬥勝利");

            EnemyFormationData rewardFormation = enemyFormationSpawner != null ? enemyFormationSpawner.CurrentFormation : null;

            CommitCurrentFormation();

            Debug.Log("[BattleManager] 戰鬥勝利");

            if (RunStateManager.Instance != null)
            {
                RunStateManager.Instance.SaveFromBattle(playerUnit, energySystem, playerDeck);
                RunStateManager.Instance.ClearReservedFormation();

                Debug.Log("[BattleManager] 戰鬥勝利：已保存玩家進度，並清除保留怪物組");
            }

            waitingForBattleRewards = true;
            VictoryUsedRewardUI = false;

            if (battleRewardUI != null && battleRewardUI.Show(this, rewardFormation, CompleteBattleVictoryAfterRewards))
            {
                VictoryUsedRewardUI = true;
                return;
            }

            Debug.LogWarning("[BattleManager] 獎勵畫面未啟動，沿用原本勝利流程。");
            CompleteBattleVictoryAfterRewards();
        }
        else
        {
            Debug.Log("戰鬥失敗");

            if (optionMenuUI != null) optionMenuUI.OpenDeathMenu();

            TutorialEventBus.Raise("BattleLost");
        }
    }

    public void CompleteBattleVictoryAfterRewards()
    {
        if (!waitingForBattleRewards) return;

        waitingForBattleRewards = false;

        if (RunStateManager.Instance != null)
        {
            RunStateManager.Instance.SaveFromBattle(playerUnit, energySystem, playerDeck);
            RunStateManager.Instance.ClearReservedFormation();
        }

        if (autoStartNextBattleOnWin)
        {
            StartCoroutine(StartNextBattleAfterDelay());
        }
        else
        {
            Debug.Log("[BattleManager] 獎勵結算完成，關閉 BattleManager 物件");
            gameObject.SetActive(false);
        }

        TutorialEventBus.Raise(TutorialSignals.BattleWon);
    }
    private void CommitCurrentFormation()
    {
        if (RunStateManager.Instance != null)
        {
            RunStateManager.Instance.ClearReservedFormation();
            Debug.Log("[BattleManager] 戰鬥勝利，清除保留怪物組，下次會重新抽怪");
        }
    }
    private IEnumerator StartNextBattleAfterDelay()
    {
        yield return new WaitForSeconds(nextBattleDelay);

        StartNextBattleKeepStateAndDeck();
    }
    public void StartNextBattleKeepStateAndDeck()
    {
        Debug.Log("[BattleManager] �}�l�U�@���԰��G�O�d���a���A�P�P��");

        StopAllCoroutines();

        currentPhase = BattlePhase.None;
        isChangingTurn = false;
        isResolvingCard = false;
        battleTurnNumber = 0;

        if (playerDeck != null)
            playerDeck.PrepareForNextBattleKeepDeck();

        if (energySystem != null)
            energySystem.ResetEnergy();

        SpawnEnemiesForBattle();

        RefreshPlayerBarsUI();

        RefreshHandUI();

        RefreshStatusUI();

        StartPlayerTurn();
    }

    public void StartNextBattleKeepHpSanAndDeck()
    {
        Debug.Log("[BattleManager] 重新開啟後開始下一場戰鬥：保留 HP / SAN / 牌組");

        StopAllCoroutines();

        currentPhase = BattlePhase.None;
        isChangingTurn = false;
        isResolvingCard = false;

        if (playerDeck != null)
            playerDeck.PrepareForNextBattleKeepDeck();

        // 注意：這裡不要 ResetEnergy
        // 因為你要求 SAN 值不重製
        // if (energySystem != null)
        //     energySystem.ResetEnergy();

        SpawnEnemiesForBattle();

        RefreshPlayerBarsUI();
        RefreshHandUI();
        RefreshStatusUI();

        StartPlayerTurn();
    }
    public void RestartNewGame()
    {
        Debug.Log("[BattleManager] 重新開始新遊戲");

        StopAllCoroutines();

        if (battleRewardUI != null) battleRewardUI.CancelWithoutCompletion();

        waitingForBattleRewards = false;
        VictoryUsedRewardUI = false;

        currentPhase = BattlePhase.None;
        isChangingTurn = false;
        isResolvingCard = false;
        battleTurnNumber = 0;

        if (playerUnit != null) playerUnit.FullResetUnit();

        if (energySystem != null) energySystem.ResetEnergy();

        if (playerDeck != null) playerDeck.ResetForNewGame();

        SpawnEnemiesForBattle();

        RefreshPlayerBarsUI();

        RefreshHandUI();

        RefreshStatusUI();

        StartPlayerTurn();
    }
    //public void ShowDamagePopup(int damage, RectTransform targetRect, Vector2 offset)
    //{
    //    if (damage <= 0)
    //        return;

    //    if (damagePopupPrefab == null)
    //    {
    //        Debug.LogWarning("[DamagePopup] damagePopupPrefab 沒有指定");
    //        return;
    //    }

    //    if (damagePopupRoot == null)
    //    {
    //        Debug.LogWarning("[DamagePopup] damagePopupRoot 沒有指定");
    //        return;
    //    }

    //    if (targetRect == null)
    //    {
    //        Debug.LogWarning("[DamagePopup] targetRect 是 null");
    //        return;
    //    }

    //    if (!damagePopupRoot.gameObject.scene.IsValid())
    //    {
    //        Debug.LogError("[DamagePopup] damagePopupRoot 不是場景中的物件，請拖 Hierarchy 裡 Canvas 底下的 DamagePopupRoot。");
    //        return;
    //    }

    //    Canvas rootCanvas = damagePopupRoot.GetComponentInParent<Canvas>();

    //    Camera uiCamera = null;

    //    if (rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
    //        uiCamera = rootCanvas.worldCamera;

    //    Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(
    //        uiCamera,
    //        targetRect.position
    //    );

    //    screenPos += offset;

    //    Vector2 randomOffset = new Vector2(
    //        Random.Range(-damagePopupRandomRange.x, damagePopupRandomRange.x),
    //        Random.Range(-damagePopupRandomRange.y, damagePopupRandomRange.y)
    //    );

    //    screenPos += randomOffset;

    //    DamagePopupUI popup = Instantiate(damagePopupPrefab, damagePopupRoot);
    //    popup.Setup(damage, screenPos);
    //}
    public void AddCardToHand(CardData cardData)
    {
        if (playerDeck == null)
            return;

        playerDeck.AddCardToHand(cardData);
        RefreshHandUI();
    }

    public int GetUsedTokenCount(string tokenId)
    {
        if (playerDeck == null)
            return 0;

        return playerDeck.GetUsedTokenCount(tokenId);
    }

    public int CountTokenInHand(string tokenId)
    {
        if (playerDeck == null)
            return 0;

        return playerDeck.CountTokenInHand(tokenId);
    }



    private bool ShouldExecuteOnceForAllEnemies(CardEffectData effect)
    {
        if (effect == null) return false;

        // 對自己施加狀態只執行一次，對敵人施加狀態則逐個執行。
        if (effect is ApplyStatusEffectData statusEffect) return statusEffect.applyTarget == ApplyStatusTargetMode.Source;

        // 自身獲得的效果只執行一次。
        if (effect is GainBlockEffectData) return true;
        if (effect is GrantCounterEffectData) return true;
        if (effect is UsedTokenScaledBlockEffectData) return true;

        // 修改這張卡後續傷害數值的效果只執行一次。
        if (effect is UsedTokenScaledDamageEffectData) return true;

        // 對整份手牌或牌組操作的效果只執行一次。
        if (effect is GrantIgnoreBlockToHandCardsEffectData) return true;
        if (effect is GrantBreakBlockToHandCardsEffectData) return true;
        if (effect is TransformRandomCardByPoolEffectData) return true;
        if (effect is ExchangeHandEffectData) return true;

        // 其他效果保留逐個敵人執行的方式。
        return false;
    }

    private int GetCancelableExchangeEffectIndex(CardInstance card)
    {
        if (card == null || card.data == null || card.data.effects == null) return -1;
        if (card.data.targetType != TargetType.SingleEnemy && card.data.targetType != TargetType.RandomEnemy) return -1;
        if (HasTransformEffect(card)) return -1;

        for (int i = 0; i < card.data.effects.Count; i++)
        {
            CardEffectData effect = card.data.effects[i];

            if (effect == null) continue;

            return effect is ExchangeHandEffectData ? i : -1;
        }

        return -1;
    }

    private bool CanStartCancelableExchange(CardViewUI playedCardView)
    {
        if (playerDeck == null || handUIController == null || playedCardView == null || generalCardPlayAnimationController == null) return false;
        if (!handUIController.isActiveAndEnabled || handUIController.battleDeck != playerDeck) return false;
        if (handUIController.cardPrefab == null || handUIController.handRoot == null || handUIController.handFanLayout == null) return false;
        if (handUIController.discardAnimationRoot == null || handUIController.discardTargetPoint == null) return false;

        ExchangePresentationUI presentation = handUIController.exchangePresentation;

        if (presentation == null || !presentation.isActiveAndEnabled || presentation.IsRunning) return false;
        if (presentation.overlayRoot == null || presentation.overlayCanvas == null || presentation.blackBackground == null) return false;
        if (presentation.cardDisplayRoot == null || presentation.sourceCardPoint == null || presentation.exchangeCardPoint == null || presentation.confirmButton == null) return false;
        if (handUIController.discardAnimationRoot == presentation.cardDisplayRoot) return false;
        if (presentation.cardDisplayRoot.IsChildOf(handUIController.discardAnimationRoot)) return false;

        return true;
    }

    public void RequestCancelPendingCardPlay()
    {
        if (!CanCancelPendingCardPlay) return;

        IsPendingCardPlayCanceled = true;
    }

    public bool TryCommitPendingCardPlay()
    {
        if (IsPendingCardPlayCanceled) return false;
        if (pendingCancelableCommitted) return true;
        if (pendingCancelableCard == null || playerDeck == null) return false;

        if (currentPhase != BattlePhase.PlayerTurn || playerUnit == null || playerUnit.currentHp <= 0 || !CanPayCardCost(pendingCancelableCard.currentCost))
        {
            RequestCancelPendingCardPlay();
            return false;
        }

        if (pendingCancelableTarget == null || !pendingCancelableTarget.gameObject.activeInHierarchy || pendingCancelableTarget.currentHp <= 0)
        {
            RequestCancelPendingCardPlay();
            return false;
        }

        if (!playerDeck.CommitPendingCardPlay(pendingCancelableCard, pendingCancelableHandIndex))
        {
            RequestCancelPendingCardPlay();
            return false;
        }

        // 從這裡開始已正式出牌，不再接受取消。
        pendingCancelableCommitted = true;

        PayCardCost(pendingCancelableCard.currentCost);
        RefreshPlayerBarsUI();

        Debug.Log($"打出卡牌: {pendingCancelableCard.data.cardName}");

        return true;
    }
}