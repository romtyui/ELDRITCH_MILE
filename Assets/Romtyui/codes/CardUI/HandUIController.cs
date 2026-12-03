using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class HandUIController : MonoBehaviour
{
    [Header("Refs")]
    public BattleDeck battleDeck;
    public CardViewUI cardPrefab;
    public RectTransform handRoot;
    public HandFanLayout handFanLayout;

    //[Header("Draw Pre Animation")]
    //public Animator drawAnimator;
    //public string drawAnimationTrigger = "Open";
    //public float drawEventTimeout = 2f;
    [Header("Draw Pre Animation")]
    public BagDrawAnimationController bagDrawAnimationController;

    private bool drawAnimationEventReceived;

    [Header("Draw Animation")]
    public RectTransform drawStartPoint;
    public float drawDuration = 0.35f;
    public float delayBetweenCards = 0.08f;
    public float arcHeight = 220f;
    public float startScale = 0.45f;

    private readonly Dictionary<CardInstance, CardViewUI> cardViews = new();

    [Header("Discard Animation")]
    public RectTransform discardAnimationRoot;
    public RectTransform discardTargetPoint;
    [Min(0.01f)] public float discardDuration = 0.3f;
    [Min(0f)] public float discardDelayBetweenCards = 0.05f;
    [Range(0f, 1f)] public float discardEndScale = 0.15f;
    public float discardArcHeight = 80f;

    private readonly List<CardViewUI> discardingViews = new();

    private Canvas rootCanvas;
    private Camera canvasCamera;

    [Header("Discard Selection")]
    public TMPro.TMP_Text discardSelectionText;

    private bool isSelectingDiscard;
    private bool acceptingDiscardSelection;
    private CardInstance pendingDiscardSelection;
    private int remainingDiscardSelectionCount;

    [Header("Discard Selection Animation")]
    [Min(0.01f)] public float discardSelectionPromptFadeDuration = 0.22f;
    [Min(0.01f)] public float discardConfirmDuration = 0.16f;
    [Range(0f, 0.5f)] public float discardConfirmScaleAmount = 0.08f;

    private bool discardSelectionPresentationVisible;

    [Header("Exchange Presentation")]
    public ExchangePresentationUI exchangePresentation;
    public bool IsSelectingDiscard => isSelectingDiscard;

    public BattleManager PendingCardPlayOwner { get; set; }

    public bool IsPendingCardPlayCanceled => PendingCardPlayOwner != null && PendingCardPlayOwner.IsPendingCardPlayCanceled;

    private void Awake()
    {
        rootCanvas = GetComponentInParent<Canvas>();

        if (rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            canvasCamera = rootCanvas.worldCamera;
        else
            canvasCamera = null;
    }

    public void RefreshHandUI()
    {
        if (battleDeck == null)
        {
            ClearHandViews();
            Debug.LogWarning("[HandUIController] battleDeck 沒有指定");
            return;
        }

        AnimateDiscardedHandViews();

        if (isSelectingDiscard)
        {
            HashSet<CardInstance> currentHand = new HashSet<CardInstance>(battleDeck.Hand);
            List<CardInstance> removedCards = new List<CardInstance>();

            foreach (var pair in cardViews)
            {
                if (currentHand.Contains(pair.Key) && pair.Value != null) continue;

                if (pair.Value != null)
                {
                    RectTransform rect = pair.Value.GetComponent<RectTransform>();

                    if (handFanLayout != null && rect != null) handFanLayout.cards.Remove(rect);

                    Destroy(pair.Value.gameObject);
                }

                removedCards.Add(pair.Key);
            }

            for (int i = 0; i < removedCards.Count; i++)
            {
                cardViews.Remove(removedCards[i]);
            }

            foreach (CardInstance card in battleDeck.Hand)
            {
                if (card == null) continue;

                if (!cardViews.TryGetValue(card, out CardViewUI view) || view == null)
                {
                    CreateCardView(card);
                }
            }

            if (handFanLayout != null) handFanLayout.RefreshLayout();

            return;
        }

        ClearHandViews();

        foreach (CardInstance card in battleDeck.Hand)
        {
            CreateCardView(card);
        }

        if (handFanLayout != null) handFanLayout.RefreshLayout();
    }
    public void RefreshCardDescriptionsOnly()
    {
        foreach (var pair in cardViews)
        {
            CardViewUI view = pair.Value;

            if (view == null)
                continue;

            view.RefreshRuntimeDescription();
        }
    }
    private void AnimateDiscardedHandViews()
    {
        if (battleDeck == null) return;
        if (discardAnimationRoot == null || discardTargetPoint == null) return;
        if (!isActiveAndEnabled) return;

        HashSet<CardInstance> currentHand = new HashSet<CardInstance>(battleDeck.Hand);
        HashSet<CardInstance> currentDiscardPile = new HashSet<CardInstance>(battleDeck.DiscardPile);
        List<CardInstance> discardedCards = new List<CardInstance>();

        foreach (var pair in cardViews)
        {
            if (pair.Key == null || pair.Value == null) continue;
            if (currentHand.Contains(pair.Key)) continue;
            if (!currentDiscardPile.Contains(pair.Key)) continue;

            discardedCards.Add(pair.Key);
        }

        // 依照原本手牌的畫面順序播放。
        discardedCards.Sort((a, b) => cardViews[a].transform.GetSiblingIndex().CompareTo(cardViews[b].transform.GetSiblingIndex()));

        for (int i = 0; i < discardedCards.Count; i++)
        {
            CardInstance card = discardedCards[i];
            CardViewUI view = cardViews[card];
            RectTransform rect = view.GetComponent<RectTransform>();

            if (rect == null) continue;

            // 先解除手牌管理，避免 RefreshHandUI 把動畫中的卡片銷毀。
            cardViews.Remove(card);

            if (handFanLayout != null) handFanLayout.cards.Remove(rect);

            CardDragUI dragUI = view.GetComponent<CardDragUI>();
            CardHoverUI hoverUI = view.GetComponent<CardHoverUI>();

            if (dragUI != null) dragUI.enabled = false;
            if (hoverUI != null) hoverUI.enabled = false;

            // 停止卡片上的 Animator，避免動畫持續覆寫位置或縮放。
            Animator[] animators = view.GetComponentsInChildren<Animator>(true);

            for (int j = 0; j < animators.Length; j++)
            {
                animators[j].enabled = false;
            }

            rect.SetParent(discardAnimationRoot, true);
            rect.SetAsLastSibling();

            CanvasGroup group = view.GetComponent<CanvasGroup>();

            if (group == null) group = view.gameObject.AddComponent<CanvasGroup>();

            group.interactable = false;
            group.blocksRaycasts = false;

            discardingViews.Add(view);
            StartCoroutine(AnimateCardToDiscard(view, rect, group, i * Mathf.Max(0f, discardDelayBetweenCards)));
        }
    }

    private IEnumerator AnimateCardToDiscard(CardViewUI view, RectTransform rect, CanvasGroup group, float delay)
    {
        if (delay > 0f) yield return new WaitForSecondsRealtime(delay);

        if (view == null || rect == null || group == null)
        {
            discardingViews.Remove(view);
            yield break;
        }

        if (discardAnimationRoot == null || discardTargetPoint == null)
        {
            discardingViews.Remove(view);
            Destroy(view.gameObject);
            yield break;
        }

        Vector3 initialPosition = rect.localPosition;
        Vector3 initialScale = rect.localScale;
        Quaternion initialRotation = rect.localRotation;
        float initialAlpha = group.alpha;
        float duration = Mathf.Max(0.01f, discardDuration);
        float timer = 0f;

        while (timer < duration)
        {
            if (view == null || rect == null || group == null) break;
            if (discardAnimationRoot == null || discardTargetPoint == null) break;

            timer += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(timer / duration);
            float smoothT = Smooth01(t);

            Vector3 targetPosition = discardAnimationRoot.InverseTransformPoint(discardTargetPoint.position);
            Vector3 position = Vector3.Lerp(initialPosition, targetPosition, smoothT);
            position.y += Mathf.Sin(Mathf.PI * smoothT) * discardArcHeight;

            rect.localPosition = position;
            rect.localScale = Vector3.Lerp(initialScale, initialScale * discardEndScale, smoothT);
            rect.localRotation = Quaternion.Slerp(initialRotation, Quaternion.identity, smoothT);

            // 前半段保留卡片，接近棄牌堆時再淡出。
            float fadeT = Mathf.InverseLerp(0.5f, 1f, t);
            group.alpha = Mathf.Lerp(initialAlpha, 0f, fadeT);

            yield return null;
        }

        discardingViews.Remove(view);

        if (view != null) Destroy(view.gameObject);
    }

    private void OnDisable()
    {
        if (PendingCardPlayOwner != null) PendingCardPlayOwner.RequestCancelPendingCardPlay();

        isSelectingDiscard = false;
        acceptingDiscardSelection = false;
        pendingDiscardSelection = null;
        remainingDiscardSelectionCount = 0;
        discardSelectionPresentationVisible = false;

        if (exchangePresentation != null) exchangePresentation.EndImmediate();
        if (handFanLayout != null) handFanLayout.ResetDiscardSelectionLayout();
        if (discardSelectionText != null) discardSelectionText.alpha = 1f;

        RefreshDiscardSelectionPrompt();

        for (int i = discardingViews.Count - 1; i >= 0; i--)
        {
            CardViewUI view = discardingViews[i];

            if (view != null) Destroy(view.gameObject);
        }

        discardingViews.Clear();
    }

    public IEnumerator DrawCardsAnimated(BattleDeck deck, int amount)
    {
        if (deck == null)
        {
            Debug.LogWarning("[HandUIController] DrawCardsAnimated deck 是 null");
            yield break;
        }

        if (cardPrefab == null)
        {
            Debug.LogWarning("[HandUIController] cardPrefab 沒有指定");
            yield break;
        }

        if (handRoot == null)
        {
            Debug.LogWarning("[HandUIController] handRoot 沒有指定");
            yield break;
        }

        if (handFanLayout == null)
        {
            Debug.LogWarning("[HandUIController] handFanLayout 沒有指定");
            yield break;
        }

        for (int i = 0; i < amount; i++)
        {
            CardInstance drawnCard = deck.DrawOneCard();

            if (drawnCard == null) yield break;

            CardViewUI cardView = CreateCardView(drawnCard);

            if (exchangePresentation != null && exchangePresentation.IsRunning)
            {
                yield return exchangePresentation.PresentDrawnCardRoutine(cardView);
            }
            else
            {
                RectTransform cardRect = cardView.GetComponent<RectTransform>();

                handFanLayout.RefreshLayout();

                Vector2 targetPos = cardRect.anchoredPosition;
                Vector3 targetScale = cardRect.localScale;
                Quaternion targetRotation = cardRect.localRotation;

                Vector2 startPos = GetDrawStartLocalPosition();

                cardRect.anchoredPosition = startPos;
                cardRect.localScale = Vector3.one * startScale;
                cardRect.localRotation = Quaternion.identity;

                yield return AnimateCardToHand(cardRect, startPos, targetPos, targetScale, targetRotation);

                handFanLayout.RefreshLayout();
            }

            if (delayBetweenCards > 0f) yield return new WaitForSeconds(delayBetweenCards);
        }
    }

    private CardViewUI CreateCardView(CardInstance card)
    {
        if (card == null)
            return null;

        CardViewUI view = Instantiate(cardPrefab, handRoot);
        view.Bind(card);

        RectTransform rect = view.GetComponent<RectTransform>();

        if (handFanLayout != null && !handFanLayout.cards.Contains(rect))
            handFanLayout.cards.Add(rect);

        if (!cardViews.ContainsKey(card))
            cardViews.Add(card, view);

        return view;
    }

    private void ClearHandViews()
    {
        foreach (var pair in cardViews)
        {
            if (pair.Value != null)
                Destroy(pair.Value.gameObject);
        }

        cardViews.Clear();

        if (handFanLayout != null)
            handFanLayout.cards.Clear();
    }

    private Vector2 GetDrawStartLocalPosition()
    {
        if (drawStartPoint == null)
            return Vector2.zero;

        Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(canvasCamera, drawStartPoint.position);

        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            handRoot,
            screenPoint,
            canvasCamera,
            out Vector2 localPoint
        );

        return localPoint;
    }

    private IEnumerator AnimateCardToHand(
        RectTransform cardRect,
        Vector2 startPos,
        Vector2 targetPos,
        Vector3 targetScale,
        Quaternion targetRotation
    )
    {
        float timer = 0f;

        while (timer < drawDuration)
        {
            timer += Time.deltaTime;

            float t = Mathf.Clamp01(timer / drawDuration);
            float smoothT = Smooth01(t);

            Vector2 pos = GetBezierPoint(startPos, targetPos, smoothT);

            cardRect.anchoredPosition = pos;
            cardRect.localScale = Vector3.Lerp(Vector3.one * startScale, targetScale, smoothT);
            cardRect.localRotation = Quaternion.Lerp(Quaternion.identity, targetRotation, smoothT);

            yield return null;
        }

        cardRect.anchoredPosition = targetPos;
        cardRect.localScale = targetScale;
        cardRect.localRotation = targetRotation;
    }
    public void DetachCardViewForPlay(CardInstance card, Transform newParent)
    {
        if (card == null)
            return;

        if (!cardViews.TryGetValue(card, out CardViewUI view))
            return;

        RectTransform rect = view.GetComponent<RectTransform>();

        if (handFanLayout != null && rect != null)
        {
            handFanLayout.cards.Remove(rect);
        }

        cardViews.Remove(card);

        if (rect != null && newParent != null)
        {
            rect.SetParent(newParent, true);
        }

        if (handFanLayout != null)
            handFanLayout.RefreshLayout();
    }
    private Vector2 GetBezierPoint(Vector2 start, Vector2 end, float t)
    {
        Vector2 middle = (start + end) * 0.5f;
        middle.y += arcHeight;

        Vector2 a = Vector2.Lerp(start, middle, t);
        Vector2 b = Vector2.Lerp(middle, end, t);

        return Vector2.Lerp(a, b, t);
    }

    private float Smooth01(float t)
    {
        return t * t * (3f - 2f * t);
    }

    public IEnumerator DrawCardsAnimatedWithBag(BattleDeck deck, int amount)
    {
        if (amount <= 0)
            yield break;

        if (bagDrawAnimationController != null)
        {
            yield return bagDrawAnimationController.PlayAndWaitForDraw(
                () => DrawCardsAnimated(deck, amount)
            );
        }
        else
        {
            yield return DrawCardsAnimated(deck, amount);
        }
    }

    private int CountValidHandCards()
    {
        if (battleDeck == null) return 0;

        int count = 0;

        for (int i = 0; i < battleDeck.Hand.Count; i++)
        {
            CardInstance card = battleDeck.Hand[i];

            if (card == null || card.data == null) continue;

            count++;
        }

        return count;
    }

    private void RefreshDiscardSelectionPrompt()
    {
        if (discardSelectionText == null) return;

        bool showPrompt = isSelectingDiscard && (remainingDiscardSelectionCount > 0 || discardSelectionPresentationVisible);

        discardSelectionText.raycastTarget = false;
        discardSelectionText.gameObject.SetActive(showPrompt);

        if (showPrompt && remainingDiscardSelectionCount > 0) discardSelectionText.text = $"請選擇捨棄 {remainingDiscardSelectionCount} 張手牌";
    }

    private IEnumerator AnimateDiscardSelectionPresentationRoutine(bool entering)
    {
        if (entering)
        {
            discardSelectionPresentationVisible = true;

            if (discardSelectionText != null) discardSelectionText.alpha = 0f;

            RefreshDiscardSelectionPrompt();
        }

        if (handFanLayout != null) handFanLayout.SetDiscardSelectionMode(entering);

        float duration = Mathf.Max(0.01f, discardSelectionPromptFadeDuration);
        float startAlpha = discardSelectionText != null ? discardSelectionText.alpha : 0f;
        float targetAlpha = entering ? 1f : 0f;
        float timer = 0f;

        while (timer < duration)
        {
            if (!isSelectingDiscard || !isActiveAndEnabled) yield break;

            timer += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(timer / duration);
            float smoothT = Smooth01(t);

            if (discardSelectionText != null) discardSelectionText.alpha = Mathf.Lerp(startAlpha, targetAlpha, smoothT);

            yield return null;
        }

        if (discardSelectionText != null) discardSelectionText.alpha = targetAlpha;

        if (!entering)
        {
            while (handFanLayout != null && handFanLayout.IsDiscardLayoutAnimating && isSelectingDiscard && isActiveAndEnabled)
            {
                yield return null;
            }

            discardSelectionPresentationVisible = false;

            if (discardSelectionText != null) discardSelectionText.gameObject.SetActive(false);
        }
    }

    private IEnumerator AnimateDiscardConfirmRoutine(CardInstance card)
    {
        if (card == null) yield break;
        if (!cardViews.TryGetValue(card, out CardViewUI view) || view == null) yield break;

        RectTransform rect = view.GetComponent<RectTransform>();

        if (rect == null) yield break;

        Vector3 initialScale = rect.localScale;
        float duration = Mathf.Max(0.01f, discardConfirmDuration);
        float timer = 0f;

        if (handFanLayout != null) handFanLayout.SetDiscardConfirmCard(rect);

        rect.SetAsLastSibling();

        try
        {
            while (timer < duration)
            {
                if (rect == null || !isSelectingDiscard || !isActiveAndEnabled) yield break;

                timer += Time.unscaledDeltaTime;

                float t = Mathf.Clamp01(timer / duration);
                float pulse = Mathf.Sin(t * Mathf.PI);

                rect.localScale = initialScale * (1f + pulse * discardConfirmScaleAmount);

                yield return null;
            }
        }
        finally
        {
            if (rect != null) rect.localScale = initialScale;

            if (handFanLayout != null) handFanLayout.SetDiscardConfirmCard(null);
        }
    }

    public bool TrySelectCardForDiscard(CardInstance card)
    {
        if (!isSelectingDiscard || !acceptingDiscardSelection) return false;
        if (pendingDiscardSelection != null) return false;
        if (battleDeck == null || card == null || card.data == null) return false;
        if (!cardViews.TryGetValue(card, out CardViewUI view) || view == null) return false;

        for (int i = 0; i < battleDeck.Hand.Count; i++)
        {
            if (battleDeck.Hand[i] != card) continue;

            pendingDiscardSelection = card;
            acceptingDiscardSelection = false;

            return true;
        }

        return false;
    }

    public IEnumerator SelectAndDiscardCardsRoutine(int amount, System.Action<int> onCompleted)
    {
        if (isSelectingDiscard)
        {
            Debug.LogWarning("[HandUIController] 已有選擇棄牌流程正在進行。");
            onCompleted?.Invoke(0);
            yield break;
        }

        if (battleDeck == null || !isActiveAndEnabled || amount <= 0 || IsPendingCardPlayCanceled)
        {
            onCompleted?.Invoke(0);
            yield break;
        }

        int targetCount = Mathf.Min(amount, CountValidHandCards());

        if (targetCount <= 0)
        {
            onCompleted?.Invoke(0);
            yield break;
        }

        int actualDiscardCount = 0;

        isSelectingDiscard = true;
        acceptingDiscardSelection = false;
        pendingDiscardSelection = null;
        remainingDiscardSelectionCount = targetCount;

        bool useConfirmation = exchangePresentation != null && exchangePresentation.IsRunning;

        try
        {
            yield return AnimateDiscardSelectionPresentationRoutine(true);

            while (actualDiscardCount < targetCount)
            {
                if (!isActiveAndEnabled || !isSelectingDiscard || battleDeck == null || IsPendingCardPlayCanceled) break;
                if (CountValidHandCards() <= 0) break;

                pendingDiscardSelection = null;
                remainingDiscardSelectionCount = targetCount - actualDiscardCount;
                acceptingDiscardSelection = true;

                RefreshDiscardSelectionPrompt();

                CardInstance selectedCard = null;

                if (useConfirmation)
                {
                    exchangePresentation.ResetConfirmation();

                    // 等待玩家點選手牌，不會自動挑選或隨機棄牌。
                    while (isSelectingDiscard && isActiveAndEnabled && exchangePresentation.IsRunning && !exchangePresentation.IsConfirmed)
                    {
                        if (CountValidHandCards() <= 0) break;

                        if (exchangePresentation.IsCancellationRequested || IsPendingCardPlayCanceled)
                        {
                            acceptingDiscardSelection = false;
                            pendingDiscardSelection = null;

                            yield return exchangePresentation.CancelSelectionRoutine();

                            break;
                        }

                        if (pendingDiscardSelection != null)
                        {
                            CardInstance candidate = pendingDiscardSelection;
                            pendingDiscardSelection = null;
                            acceptingDiscardSelection = false;

                            if (cardViews.TryGetValue(candidate, out CardViewUI candidateView) && candidateView != null)
                            {
                                yield return exchangePresentation.ShowSelectionRoutine(candidateView);
                            }

                            acceptingDiscardSelection = isSelectingDiscard && isActiveAndEnabled && exchangePresentation.IsRunning && !IsPendingCardPlayCanceled;
                        }

                        yield return null;
                    }

                    acceptingDiscardSelection = false;

                    if (IsPendingCardPlayCanceled || exchangePresentation.IsCancellationRequested) break;
                    if (!isSelectingDiscard || !isActiveAndEnabled || !exchangePresentation.IsRunning) break;
                    if (!exchangePresentation.IsConfirmed) break;

                    selectedCard = exchangePresentation.SelectedCard;
                }
                else
                {
                    // 等待玩家點選手牌，不會自動挑選或隨機棄牌。
                    while (pendingDiscardSelection == null && isSelectingDiscard && isActiveAndEnabled && CountValidHandCards() > 0 && !IsPendingCardPlayCanceled)
                    {
                        yield return null;
                    }

                    acceptingDiscardSelection = false;

                    if (!isSelectingDiscard || !isActiveAndEnabled || battleDeck == null || IsPendingCardPlayCanceled) break;

                    selectedCard = pendingDiscardSelection;
                    pendingDiscardSelection = null;
                }

                if (selectedCard == null) break;

                yield return AnimateDiscardConfirmRoutine(selectedCard);

                if (!isSelectingDiscard || !isActiveAndEnabled || battleDeck == null || IsPendingCardPlayCanceled) break;
                if (!battleDeck.TryDiscardCardFromHand(selectedCard)) continue;

                if (useConfirmation) exchangePresentation.ReleaseDiscardedPreview();

                actualDiscardCount++;
                remainingDiscardSelectionCount = targetCount - actualDiscardCount;

                RefreshDiscardSelectionPrompt();

                if (handFanLayout != null) handFanLayout.ClearAllSelection();

                // 沿用現有刷新流程，讓離開手牌且進入棄牌堆的卡片播放棄牌動畫。
                RefreshHandUI();

                // 棄牌動畫完成後，才允許選下一張或返回後續抽牌流程。
                while (discardingViews.Count > 0 && isSelectingDiscard && isActiveAndEnabled)
                {
                    yield return null;
                }
            }

            if (useConfirmation) exchangePresentation.HideConfirmation();

            if (isSelectingDiscard && isActiveAndEnabled)
            {
                yield return AnimateDiscardSelectionPresentationRoutine(false);
            }
        }
        finally
        {
            if (useConfirmation && exchangePresentation != null)
            {
                exchangePresentation.RestoreUnconfirmedPreviewImmediate();
                exchangePresentation.HideConfirmation();
            }

            isSelectingDiscard = false;
            acceptingDiscardSelection = false;
            pendingDiscardSelection = null;
            remainingDiscardSelectionCount = 0;
            discardSelectionPresentationVisible = false;

            if (handFanLayout != null) handFanLayout.ResetDiscardSelectionLayout();
            if (discardSelectionText != null) discardSelectionText.alpha = 1f;

            RefreshDiscardSelectionPrompt();
        }

        onCompleted?.Invoke(actualDiscardCount);
    }
    public IEnumerator ReturnCanceledPlayedCardRoutine(CardInstance card, CardViewUI view, int originalHandIndex)
    {
        if (card == null) yield break;

        if (view == null || handRoot == null || handFanLayout == null || cardPrefab == null)
        {
            RefreshHandUI();
            yield break;
        }

        RectTransform rect = view.GetComponent<RectTransform>();
        RectTransform prefabRect = cardPrefab.GetComponent<RectTransform>();

        if (rect == null || prefabRect == null)
        {
            Destroy(view.gameObject);
            RefreshHandUI();
            yield break;
        }

        Vector2 previousSize = rect.rect.size;

        rect.SetParent(handRoot, true);

        Vector3 initialPosition = rect.localPosition;
        Vector3 initialScale = rect.localScale;
        Quaternion initialRotation = rect.localRotation;

        // 恢復手牌原本的 RectTransform 設定。
        rect.anchorMin = prefabRect.anchorMin;
        rect.anchorMax = prefabRect.anchorMax;
        rect.pivot = prefabRect.pivot;
        rect.sizeDelta = prefabRect.sizeDelta;
        rect.localPosition = initialPosition;

        Vector2 restoredSize = rect.rect.size;

        if (restoredSize.x > 0f) initialScale.x *= previousSize.x / restoredSize.x;
        if (restoredSize.y > 0f) initialScale.y *= previousSize.y / restoredSize.y;

        cardViews[card] = view;

        if (!handFanLayout.cards.Contains(rect)) handFanLayout.cards.Insert(Mathf.Clamp(originalHandIndex, 0, handFanLayout.cards.Count), rect);

        handFanLayout.ResetDiscardSelectionLayout();

        Vector3 targetPosition = rect.localPosition;
        Vector3 targetScale = rect.localScale;
        Quaternion targetRotation = rect.localRotation;

        // 返回動畫期間，避免懸停排列覆寫這張牌的位置。
        handFanLayout.SetDiscardConfirmCard(rect);

        rect.localPosition = initialPosition;
        rect.localScale = initialScale;
        rect.localRotation = initialRotation;
        rect.SetAsLastSibling();

        CanvasGroup group = view.GetComponent<CanvasGroup>();

        if (group != null)
        {
            group.alpha = 1f;
            group.interactable = true;
            group.blocksRaycasts = true;
        }

        float duration = Mathf.Max(0.01f, drawDuration);
        float timer = 0f;

        try
        {
            while (timer < duration)
            {
                if (rect == null || !isActiveAndEnabled) yield break;

                timer += Time.unscaledDeltaTime;

                float t = Mathf.Clamp01(timer / duration);
                float smoothT = Smooth01(t);

                Vector3 position = Vector3.Lerp(initialPosition, targetPosition, smoothT);
                position.y += Mathf.Sin(Mathf.PI * smoothT) * discardArcHeight;

                rect.localPosition = position;
                rect.localScale = Vector3.Lerp(initialScale, targetScale, smoothT);
                rect.localRotation = Quaternion.Slerp(initialRotation, targetRotation, smoothT);

                yield return null;
            }
        }
        finally
        {
            if (handFanLayout != null)
            {
                handFanLayout.SetDiscardConfirmCard(null);
                handFanLayout.RefreshLayout();
            }
        }
    }
    //public IEnumerator DrawCardsAnimatedAfterEvent(BattleDeck deck, int amount)
    //{
    //    if (amount <= 0)
    //        yield break;

    //    drawAnimationEventReceived = false;

    //    if (drawAnimator != null)
    //    {
    //        drawAnimator.SetTrigger(drawAnimationTrigger);

    //        float timer = 0f;

    //        while (!drawAnimationEventReceived)
    //        {
    //            timer += Time.deltaTime;

    //            if (timer >= drawEventTimeout)
    //            {
    //                Debug.LogWarning("[HandUIController] 等待抽牌動畫事件逾時，直接開始抽牌");
    //                break;
    //            }

    //            yield return null;
    //        }
    //    }
    //    else
    //    {
    //        Debug.LogWarning("[HandUIController] drawAnimator 沒有指定，直接開始抽牌");
    //    }

    //    yield return DrawCardsAnimated(deck, amount);
    //}

    //public void OnDrawAnimationEvent()
    //{
    //    drawAnimationEventReceived = true;
    //}
}