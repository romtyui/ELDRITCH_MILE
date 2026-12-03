using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;


public class ExchangePresentationUI : MonoBehaviour
{
    [Header("Overlay")]
    public GameObject overlayRoot;
    public Canvas overlayCanvas;
    public CanvasGroup blackBackground;
    public RectTransform cardDisplayRoot;
    public RectTransform sourceCardPoint;
    public RectTransform exchangeCardPoint;
    public Button confirmButton;
    public Button cancelSelectionButton;

    [Header("Timing")]
    [Min(0.01f)] public float backgroundFadeDuration = 0.18f;
    [Min(0.01f)] public float cardMoveDuration = 0.25f;
    [Min(0f)] public float drawPreviewHoldDuration = 0.6f;

    [Header("Display Scale")]
    public Vector2 sourceDisplayScale = new Vector2(1.15f, 1.15f);
    public Vector2 exchangeDisplayScale = new Vector2(1.15f, 1.15f);

    [Header("Movement")]
    public float selectionArcHeight = 60f;

    public bool IsRunning { get; private set; }
    public bool IsConfirmed { get; private set; }
    public CardInstance SelectedCard => previewState != null && previewState.view != null ? previewState.view.CardInstance : null;

    

    public bool IsCancellationRequested { get; private set; }


    private HandUIController handUI;
    private ViewState sourceState;
    private ViewState previewState;
    private ViewState drawnState;
    private RectState discardRootState;

    private int previewLayoutIndex;
    private int drawnLayoutIndex;
    private bool previewMoving;

    private Canvas handCanvas;
    private GraphicRaycaster handRaycaster;
    private bool addedHandCanvas;
    private bool addedHandRaycaster;
    private bool originalHandCanvasEnabled;
    private bool originalHandOverrideSorting;
    private int originalHandSortingLayer;
    private int originalHandSortingOrder;
    private bool originalHandRaycasterEnabled;

    private class RectState
    {
        public RectTransform rect;
        public Transform parent;
        public int siblingIndex;
        public Vector2 anchorMin;
        public Vector2 anchorMax;
        public Vector2 pivot;
        public Vector2 sizeDelta;
        public Vector3 anchoredPosition;
        public Vector3 localPosition;
        public Vector3 localScale;
        public Quaternion localRotation;

        public RectState(RectTransform target)
        {
            rect = target;
            parent = target.parent;
            siblingIndex = target.GetSiblingIndex();
            anchorMin = target.anchorMin;
            anchorMax = target.anchorMax;
            pivot = target.pivot;
            sizeDelta = target.sizeDelta;
            anchoredPosition = target.anchoredPosition3D;
            localPosition = target.localPosition;
            localScale = target.localScale;
            localRotation = target.localRotation;
        }

        public void Restore()
        {
            if (rect == null || parent == null) return;

            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.sizeDelta = sizeDelta;
            rect.anchoredPosition3D = anchoredPosition;
            rect.localScale = localScale;
            rect.localRotation = localRotation;
            rect.SetSiblingIndex(siblingIndex);
        }

        public void RestoreParentKeepingWorldPosition()
        {
            if (rect == null || parent == null) return;

            rect.SetParent(parent, true);
            rect.SetSiblingIndex(siblingIndex);
        }
    }

    private class ViewState
    {
        public CardViewUI view;
        public RectState rectState;

        private CardDragUI drag;
        private CardHoverUI hover;
        private bool dragEnabled;
        private bool hoverEnabled;

        public ViewState(CardViewUI target)
        {
            view = target;

            RectTransform rect = target.GetComponent<RectTransform>();

            // 先保存完整原始狀態，回到手牌時仍可恢復原本的錨點與尺寸。
            rectState = new RectState(rect);

            Vector2 originalSize = rect.rect.size;
            Vector3 originalWorldPosition = rect.position;

            // 展示期間固定卡牌尺寸，避免 Stretch 錨點隨新父物件大小改變卡牌比例。
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = originalSize;
            rect.position = originalWorldPosition;

            drag = target.GetComponent<CardDragUI>();
            hover = target.GetComponent<CardHoverUI>();
            dragEnabled = drag != null && drag.enabled;
            hoverEnabled = hover != null && hover.enabled;
        }

        public void DisableInput()
        {
            if (drag != null) drag.enabled = false;
            if (hover != null) hover.enabled = false;
        }

        public void RestoreInput()
        {
            if (drag != null) drag.enabled = dragEnabled;
            if (hover != null) hover.enabled = hoverEnabled;
        }
    }

    public IEnumerator BeginRoutine(HandUIController controller, CardViewUI sourceCard)
    {
        if (IsRunning) yield break;

        if (controller == null || sourceCard == null || overlayRoot == null || overlayCanvas == null || blackBackground == null || cardDisplayRoot == null || sourceCardPoint == null || exchangeCardPoint == null || confirmButton == null)
        {
            Debug.LogError("[ExchangePresentationUI] 換手展示的參考欄位尚未指定完整。");
            yield break;
        }

        if (controller.handRoot == null || controller.handFanLayout == null || controller.discardAnimationRoot == null || controller.discardTargetPoint == null)
        {
            Debug.LogError("[ExchangePresentationUI] 手牌排列或棄牌動畫參考尚未指定完整。");
            yield break;
        }

        if (controller.discardAnimationRoot == cardDisplayRoot || cardDisplayRoot.IsChildOf(controller.discardAnimationRoot))
        {
            Debug.LogError("[ExchangePresentationUI] Card Display Root 不可放在 Discard Animation Root 裡。");
            yield break;
        }

        handUI = controller;
        IsRunning = true;
        IsConfirmed = false;
        previewMoving = false;

        sourceState = new ViewState(sourceCard);
        sourceState.DisableInput();

        overlayRoot.SetActive(true);
        blackBackground.alpha = 0f;
        blackBackground.blocksRaycasts = true;

        ElevateHandCanvas();

        confirmButton.onClick.AddListener(OnConfirmPressed);
        confirmButton.gameObject.SetActive(true);
        confirmButton.interactable = false;

        discardRootState = new RectState(handUI.discardAnimationRoot);
        handUI.discardAnimationRoot.SetParent(cardDisplayRoot, true);

        sourceState.rectState.rect.SetParent(cardDisplayRoot, true);
        sourceState.rectState.rect.SetAsLastSibling();

        yield return FadeBackgroundRoutine(1f);
        yield return MoveToPointRoutine(sourceState.rectState.rect, sourceCardPoint, sourceDisplayScale, cardMoveDuration, selectionArcHeight);
    }

    private void ElevateHandCanvas()
    {
        handCanvas = handUI.handRoot.GetComponent<Canvas>();
        addedHandCanvas = handCanvas == null;

        if (addedHandCanvas) handCanvas = handUI.handRoot.gameObject.AddComponent<Canvas>();

        originalHandCanvasEnabled = handCanvas.enabled;
        originalHandOverrideSorting = handCanvas.overrideSorting;
        originalHandSortingLayer = handCanvas.sortingLayerID;
        originalHandSortingOrder = handCanvas.sortingOrder;

        handCanvas.enabled = true;
        handCanvas.overrideSorting = true;
        handCanvas.sortingLayerID = overlayCanvas.sortingLayerID;
        handCanvas.sortingOrder = overlayCanvas.sortingOrder + 1;

        handRaycaster = handUI.handRoot.GetComponent<GraphicRaycaster>();
        addedHandRaycaster = handRaycaster == null;

        if (addedHandRaycaster) handRaycaster = handUI.handRoot.gameObject.AddComponent<GraphicRaycaster>();

        originalHandRaycasterEnabled = handRaycaster.enabled;
        handRaycaster.enabled = true;
    }

    private void RestoreHandCanvas()
    {
        if (handRaycaster != null)
        {
            if (addedHandRaycaster)
            {
                handRaycaster.enabled = false;
                Destroy(handRaycaster);
            }
            else
            {
                handRaycaster.enabled = originalHandRaycasterEnabled;
            }
        }

        if (handCanvas != null)
        {
            if (addedHandCanvas)
            {
                handCanvas.enabled = false;
                Destroy(handCanvas);
            }
            else
            {
                handCanvas.overrideSorting = originalHandOverrideSorting;
                handCanvas.sortingLayerID = originalHandSortingLayer;
                handCanvas.sortingOrder = originalHandSortingOrder;
                handCanvas.enabled = originalHandCanvasEnabled;
            }
        }

        handCanvas = null;
        handRaycaster = null;
    }

    public void ResetConfirmation()
    {
        IsConfirmed = false;
        IsCancellationRequested = handUI != null && handUI.IsPendingCardPlayCanceled;

        if (confirmButton != null) confirmButton.gameObject.SetActive(true);
        if (cancelSelectionButton != null) cancelSelectionButton.gameObject.SetActive(true);

        RefreshSelectionButtons();
    }

    private void OnConfirmPressed()
    {
        if (!IsRunning || previewMoving || IsConfirmed || IsCancellationRequested) return;
        if (previewState == null || previewState.view == null) return;
        if (handUI != null && handUI.IsPendingCardPlayCanceled) return;

        BattleManager owner = handUI != null ? handUI.PendingCardPlayOwner : null;

        if (owner != null && owner.CanCancelPendingCardPlay)
        {
            if (!owner.TryCommitPendingCardPlay())
            {
                IsCancellationRequested = true;
                RefreshSelectionButtons();
                return;
            }
        }

        IsConfirmed = true;

        RefreshSelectionButtons();
    }

    public void HideConfirmation()
    {
        IsCancellationRequested = false;

        if (confirmButton != null)
        {
            confirmButton.interactable = false;
            confirmButton.gameObject.SetActive(false);
        }

        if (cancelSelectionButton != null)
        {
            cancelSelectionButton.interactable = false;
            cancelSelectionButton.gameObject.SetActive(false);
        }
    }

    public IEnumerator ShowSelectionRoutine(CardViewUI view)
    {
        if (!IsRunning || view == null || previewMoving || IsConfirmed || IsCancellationRequested) yield break;

        previewMoving = true;

        RefreshSelectionButtons();

        try
        {
            yield return ReturnPreviewRoutine();

            if (!IsRunning || view == null) yield break;

            previewState = new ViewState(view);
            previewState.DisableInput();

            RectTransform rect = previewState.rectState.rect;

            previewLayoutIndex = handUI.handFanLayout.cards.IndexOf(rect);
            handUI.handFanLayout.cards.Remove(rect);
            handUI.handFanLayout.ClearAllSelection();

            rect.SetParent(cardDisplayRoot, true);
            rect.SetAsLastSibling();

            yield return MoveToPointRoutine(rect, exchangeCardPoint, exchangeDisplayScale, cardMoveDuration, selectionArcHeight);

            IsConfirmed = false;
        }
        finally
        {
            previewMoving = false;

            RefreshSelectionButtons();
        }
    }

    private IEnumerator ReturnPreviewRoutine()
    {
        if (previewState == null) yield break;

        ViewState state = previewState;
        RectTransform rect = state.rectState.rect;

        if (rect != null && state.rectState.parent != null)
        {
            rect.SetParent(state.rectState.parent, true);

            yield return MoveLocalRoutine(rect, state.rectState.localPosition, state.rectState.localScale, state.rectState.localRotation, cardMoveDuration, selectionArcHeight);
        }

        RestoreUnconfirmedPreviewImmediate();
    }

    public void RestoreUnconfirmedPreviewImmediate()
    {
        if (previewState == null) return;

        ViewState state = previewState;
        previewState = null;

        if (state.view == null || state.rectState.rect == null) return;

        state.rectState.Restore();
        state.RestoreInput();

        if (handUI != null && handUI.handFanLayout != null)
        {
            RectTransform rect = state.rectState.rect;

            if (!handUI.handFanLayout.cards.Contains(rect)) handUI.handFanLayout.cards.Insert(Mathf.Clamp(previewLayoutIndex, 0, handUI.handFanLayout.cards.Count), rect);

            handUI.handFanLayout.ClearAllSelection();
        }
    }

    public void ReleaseDiscardedPreview()
    {
        // 卡牌已實際棄掉，交由 HandUIController 的棄牌動畫接管。
        previewState = null;
        IsConfirmed = false;

        if (confirmButton != null) confirmButton.interactable = false;
    }

    public IEnumerator PresentDrawnCardRoutine(CardViewUI view)
    {
        if (!IsRunning || view == null || handUI == null) yield break;

        handUI.handFanLayout.RefreshLayout();

        drawnState = new ViewState(view);
        drawnState.DisableInput();

        RectTransform rect = drawnState.rectState.rect;
        drawnLayoutIndex = handUI.handFanLayout.cards.IndexOf(rect);

        handUI.handFanLayout.cards.Remove(rect);
        handUI.handFanLayout.ClearAllSelection();

        rect.SetParent(cardDisplayRoot, true);
        rect.SetAsLastSibling();
        rect.position = handUI.drawStartPoint != null ? handUI.drawStartPoint.position : handUI.handRoot.TransformPoint(Vector3.zero);

        // 抽牌起始大小也保留正常手牌的長寬比例。
        rect.localScale = GetHandProportionalDisplayScale(rect, Vector2.one * handUI.startScale);
        rect.localRotation = Quaternion.identity;

        try
        {
            yield return MoveToPointRoutine(rect, exchangeCardPoint, exchangeDisplayScale, handUI.drawDuration, handUI.arcHeight);

            if (drawPreviewHoldDuration > 0f) yield return new WaitForSecondsRealtime(drawPreviewHoldDuration);

            if (!IsRunning || drawnState == null || rect == null) yield break;

            rect.SetParent(drawnState.rectState.parent, true);

            yield return MoveLocalRoutine(rect, drawnState.rectState.localPosition, drawnState.rectState.localScale, drawnState.rectState.localRotation, handUI.drawDuration, handUI.arcHeight);
        }
        finally
        {
            RestoreDrawnCardImmediate();
        }
    }

    private void RestoreDrawnCardImmediate()
    {
        if (drawnState == null) return;

        ViewState state = drawnState;
        drawnState = null;

        if (state.view == null || state.rectState.rect == null) return;

        state.rectState.Restore();
        state.RestoreInput();

        if (handUI != null && handUI.handFanLayout != null)
        {
            RectTransform rect = state.rectState.rect;

            if (!handUI.handFanLayout.cards.Contains(rect)) handUI.handFanLayout.cards.Insert(Mathf.Clamp(drawnLayoutIndex, 0, handUI.handFanLayout.cards.Count), rect);

            handUI.handFanLayout.RefreshLayout();
        }
    }

    private IEnumerator MoveToPointRoutine(RectTransform rect, RectTransform point, Vector2 scale, float duration, float arcHeight)
    {
        if (rect == null || point == null || rect.parent == null) yield break;

        Vector3 targetPosition = rect.parent.InverseTransformPoint(point.position);
        Vector3 targetScale = GetHandProportionalDisplayScale(rect, scale);

        yield return MoveLocalRoutine(rect, targetPosition, targetScale, Quaternion.identity, duration, arcHeight);
    }

    private IEnumerator MoveLocalRoutine(RectTransform rect, Vector3 targetPosition, Vector3 targetScale, Quaternion targetRotation, float duration, float arcHeight)
    {
        if (rect == null) yield break;

        Vector3 initialPosition = rect.localPosition;
        Vector3 initialScale = rect.localScale;
        Quaternion initialRotation = rect.localRotation;

        float timer = 0f;
        float actualDuration = Mathf.Max(0.01f, duration);

        while (timer < actualDuration)
        {
            if (!IsRunning || rect == null) yield break;

            timer += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(timer / actualDuration);
            float smoothT = t * t * (3f - 2f * t);

            Vector3 position = Vector3.Lerp(initialPosition, targetPosition, smoothT);
            position.y += Mathf.Sin(Mathf.PI * smoothT) * arcHeight;

            rect.localPosition = position;
            rect.localScale = Vector3.Lerp(initialScale, targetScale, smoothT);
            rect.localRotation = Quaternion.Slerp(initialRotation, targetRotation, smoothT);

            yield return null;
        }

        if (!IsRunning || rect == null) yield break;

        rect.localPosition = targetPosition;
        rect.localScale = targetScale;
        rect.localRotation = targetRotation;
    }

    private IEnumerator FadeBackgroundRoutine(float targetAlpha)
    {
        if (blackBackground == null) yield break;

        float initialAlpha = blackBackground.alpha;
        float duration = Mathf.Max(0.01f, backgroundFadeDuration);
        float timer = 0f;

        while (timer < duration)
        {
            if (!IsRunning || blackBackground == null) yield break;

            timer += Time.unscaledDeltaTime;

            float t = Mathf.Clamp01(timer / duration);
            blackBackground.alpha = Mathf.Lerp(initialAlpha, targetAlpha, t * t * (3f - 2f * t));

            yield return null;
        }

        if (blackBackground != null) blackBackground.alpha = targetAlpha;
    }

    public IEnumerator EndRoutine()
    {
        if (!IsRunning) yield break;

        HideConfirmation();

        yield return FadeBackgroundRoutine(0f);

        EndImmediate();
    }

    public void EndImmediate()
    {
        if (!IsRunning) return;

        IsRunning = false;

        HideConfirmation();
        RestoreUnconfirmedPreviewImmediate();
        RestoreDrawnCardImmediate();

        if (sourceState != null)
        {
            // 保留匕首目前的右上位置，後續直接在這裡播放原本 Outro。
            sourceState.rectState.RestoreParentKeepingWorldPosition();
            sourceState.RestoreInput();
            sourceState = null;
        }

        if (discardRootState != null)
        {
            discardRootState.Restore();
            discardRootState = null;
        }

        RestoreHandCanvas();

        if (confirmButton != null) confirmButton.onClick.RemoveListener(OnConfirmPressed);
        if (blackBackground != null) blackBackground.alpha = 0f;
        if (overlayRoot != null) overlayRoot.SetActive(false);

        IsConfirmed = false;
        previewMoving = false;
        handUI = null;
    }

    private Vector3 GetHandProportionalDisplayScale(RectTransform cardRect, Vector2 displayMultiplier)
    {
        Vector3 fallbackScale = new Vector3(displayMultiplier.x, displayMultiplier.y, 1f);

        if (cardRect == null || cardRect.parent == null) return fallbackScale;
        if (handUI == null || handUI.cardPrefab == null || handUI.handRoot == null || handUI.handFanLayout == null) return fallbackScale;

        RectTransform referenceRect = handUI.cardPrefab.transform as RectTransform;

        if (referenceRect == null) return fallbackScale;

        Vector2 referenceSize = referenceRect.rect.size;
        Vector2 normalScale = handUI.handFanLayout.normalScale;
        Vector2 currentSize = cardRect.rect.size;

        if (referenceSize.x <= 0f || referenceSize.y <= 0f || currentSize.x <= 0f || currentSize.y <= 0f)
        {
            Debug.LogWarning("[ExchangePresentationUI] 卡牌尺寸無效，無法換算正常手牌的展示比例。");
            return fallbackScale;
        }

        // 取得正常手牌在世界座標中的寬度與高度向量，包含手牌父物件的縮放。
        Vector3 worldWidth = handUI.handRoot.TransformVector(new Vector3(referenceSize.x * normalScale.x, 0f, 0f));
        Vector3 worldHeight = handUI.handRoot.TransformVector(new Vector3(0f, referenceSize.y * normalScale.y, 0f));

        // 將正常手牌大小換算到目前展示容器的座標。
        float targetWidth = cardRect.parent.InverseTransformVector(worldWidth).magnitude;
        float targetHeight = cardRect.parent.InverseTransformVector(worldHeight).magnitude;

        float scaleX = targetWidth / currentSize.x * displayMultiplier.x;
        float scaleY = targetHeight / currentSize.y * displayMultiplier.y;

        return new Vector3(scaleX, scaleY, 1f);
    }

    private void OnEnable()
    {
        if (cancelSelectionButton == null) return;

        cancelSelectionButton.onClick.AddListener(RequestCancelSelection);
        cancelSelectionButton.interactable = false;
        cancelSelectionButton.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (!IsRunning) return;
        if (Mouse.current == null) return;

        if (Mouse.current.rightButton.wasPressedThisFrame) RequestCancelSelection();
    }

    private void RefreshSelectionButtons()
    {
        bool playCanceled = handUI != null && handUI.IsPendingCardPlayCanceled;
        bool canConfirm = IsRunning && !previewMoving && !IsConfirmed && !IsCancellationRequested && !playCanceled && previewState != null && previewState.view != null;
        bool canCancel = IsRunning && !IsConfirmed && !IsCancellationRequested && handUI != null && handUI.PendingCardPlayOwner != null && handUI.PendingCardPlayOwner.CanCancelPendingCardPlay;

        if (confirmButton != null) confirmButton.interactable = canConfirm;
        if (cancelSelectionButton != null) cancelSelectionButton.interactable = canCancel;
    }

    public void RequestCancelSelection()
    {
        if (!IsRunning || IsConfirmed || IsCancellationRequested) return;
        if (handUI == null || handUI.PendingCardPlayOwner == null) return;

        BattleManager owner = handUI.PendingCardPlayOwner;

        if (!owner.CanCancelPendingCardPlay) return;

        owner.RequestCancelPendingCardPlay();

        IsCancellationRequested = owner.IsPendingCardPlayCanceled;

        RefreshSelectionButtons();
    }

    public IEnumerator CancelSelectionRoutine()
    {
        if (!IsRunning || IsConfirmed) yield break;

        if (handUI != null && handUI.PendingCardPlayOwner != null)
        {
            handUI.PendingCardPlayOwner.RequestCancelPendingCardPlay();
        }

        IsCancellationRequested = true;
        previewMoving = true;

        RefreshSelectionButtons();

        try
        {
            // 撤回整次出牌前，先讓尚未真正棄掉的預覽牌返回手牌。
            yield return ReturnPreviewRoutine();
        }
        finally
        {
            previewMoving = false;

            RefreshSelectionButtons();
        }
    }


    private void OnDisable()
    {
        if (cancelSelectionButton != null) cancelSelectionButton.onClick.RemoveListener(RequestCancelSelection);

        if (IsRunning && handUI != null && handUI.PendingCardPlayOwner != null)
        {
            handUI.PendingCardPlayOwner.RequestCancelPendingCardPlay();
        }

        EndImmediate();

        IsCancellationRequested = false;
    }
}