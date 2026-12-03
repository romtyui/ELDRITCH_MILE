using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;

public class RoomTransitionController : MonoBehaviour
{
    [Header("房間設定")]
    [Tooltip("遊戲開始時所在的房間，切換成功後自動更新。")]
    [SerializeField] private GameObject currentRoom;

    [Header("攝影機設定")]
    [Tooltip("實際顯示房間的攝影機。")]
    [SerializeField] private Camera sceneCamera;

    [Header("推門調色")]
    [Tooltip("Renderer Feature 實際使用的調色材質，例如 MAT_MenuPalette。未指定時不處理調色。")]
    [SerializeField] private Material roomPaletteMaterial;

    [Tooltip("控制效果強度的 Shader Graph Reference 名稱。")]
    [SerializeField] private string paletteAmountProperty = "_EffectAmount";

    [Header("轉場前重設")]
    [Tooltip("進入或退出房間前觸發。可綁定目前房間鏡頭控制器的立即重設方法，停止轉頭並恢復中央視角。")]
    [SerializeField] private UnityEvent onBeforeRoomTransition = new UnityEvent();

    [Header("走入效果")]
    [Tooltip("走向門口的總時間，後段會同時出現轉場門板。")]
    [Min(0.01f)]
    [SerializeField] private float approachDuration = 1.4f;

    [Tooltip("走向門口時的腳步起伏次數，可以使用小數。")]
    [Min(0f)]
    [SerializeField] private float walkStepCount = 2.5f;

    [Tooltip("上下起伏的幅度，單位為世界座標。")]
    [Min(0f)]
    [SerializeField] private float walkBobHeight = 0.04f;

    [Tooltip("左右晃動的幅度，單位為世界座標。")]
    [Min(0f)]
    [SerializeField] private float walkSwayWidth = 0.025f;

    [Tooltip("正交攝影機使用的放大倍率，模擬逐漸接近門口。")]
    [Min(1f)]
    [SerializeField] private float zoomMultiplier = 1.8f;

    [Tooltip("透視攝影機沿觀看方向前進到門口距離的比例。")]
    [Range(0f, 0.9f)]
    [SerializeField] private float perspectiveForwardRatio = 0.6f;

    [Header("黑幕設定")]
    [Tooltip("全螢幕黑色 Image 上的 CanvasGroup，亦負責轉場期間攔截點擊。")]
    [SerializeField] private CanvasGroup fadeGroup;

    [Tooltip("走入過程進行到多少比例時開始顯示單門或淡黑。")]
    [Range(0f, 0.95f)]
    [SerializeField] private float fadeStartRatio = 0.65f;

    [Tooltip("完全遮住畫面後，在切換房間前停留的時間。進入與退出共用。")]
    [Min(0f)]
    [SerializeField] private float blackHoldDuration = 0.05f;

    [Tooltip("進入房間時，單門推開的時間。未使用單門轉場時，代表黑幕淡出的時間。")]
    [Min(0.01f)]
    [SerializeField] private float fadeInDuration = 0.7f;

    [Header("單門推開轉場")]
    [Tooltip("勾選時使用單門轉場，取消時使用黑幕淡入淡出。")]
    [SerializeField] private bool useSingleDoorTransition = true;

    [Tooltip("SingleDoor 上的 CanvasGroup。不可與 Fade Group 使用同一個群組或互相包含。")]
    [SerializeField] private CanvasGroup singleDoorGroup;

    [Tooltip("SingleDoor 上的 RoomDoorPerspectiveEffect。")]
    [SerializeField] private RoomDoorPerspectiveEffect singleDoorEffect;

    [Header("推門時的前進")]
    [Tooltip("透視攝影機在新房間揭露時，從正常觀看位置後方多遠處開始向前走。設為 0 可關閉。")]
    [Min(0f)]
    [SerializeField] private float arrivalForwardDistance = 0.12f;

    [Tooltip("正交攝影機揭露新房間時，起始 Size 相對正常 Size 的倍率。1 代表不額外放大。")]
    [Min(1f)]
    [SerializeField] private float arrivalOrthographicSizeRatio = 1.03f;

    [Header("進房後拉回")]
    [Tooltip("推開門後，是否將鏡頭從較近的位置拉回正常觀看位置。")]
    [SerializeField] private bool enableArrivalPullback = true;

    [Tooltip("鏡頭拉回正常視角的時間。")]
    [Min(0.01f)]
    [SerializeField] private float arrivalPullbackDuration = 0.45f;

    [Tooltip("透視攝影機在推門結束時，比正常觀看位置更靠前的距離，之後會拉回。")]
    [Min(0f)]
    [SerializeField] private float arrivalPullbackDistance = 0.15f;

    [Tooltip("正交攝影機推門結束時的放大倍率，之後會拉回正常大小。1 代表不額外放大。")]
    [Min(1f)]
    [SerializeField] private float arrivalPullbackZoom = 1.04f;

    [Header("退出房間效果")]
    [Tooltip("鏡頭後退與單門關上的時間。")]
    [Min(0.01f)]
    [SerializeField] private float exitDuration = 0.55f;

    [Tooltip("透視攝影機退出時，沿自身後方移動的距離。")]
    [Min(0f)]
    [SerializeField] private float exitBackwardDistance = 0.2f;

    [Tooltip("正交攝影機退出時，Size 相對原本大小的倍率。數值越大，畫面拉遠越明顯。")]
    [Min(1f)]
    [SerializeField] private float exitOrthographicSizeRatio = 1.08f;

    [Tooltip("返回目的地後，關閉的門板或黑幕淡出的時間。")]
    [Min(0.01f)]
    [SerializeField] private float exitRevealDuration = 0.35f;

    [Header("進入推門演出")]
    [Tooltip("是否使用蓄力、快速推門與圖形線條效果。只影響進入，退出維持原本流程。")]
    [SerializeField] private bool useStylizedEntrance = true;

    [Tooltip("DoorAccent 上的 RoomDoorAccentEffect。未指定時不顯示外框與速度線。")]
    [SerializeField] private RoomDoorAccentEffect doorAccentEffect;

    [Tooltip("正式推門前，短暫反向偏轉與放大的時間。設為 0 可跳過蓄力。")]
    [Min(0f)]
    [SerializeField] private float entranceChargeDuration = 0.08f;

    [Tooltip("開門進度曲線。X 為時間比例，Y 為開門比例。")]
    [SerializeField] private AnimationCurve entranceOpenCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.12f, 0.03f), new Keyframe(0.48f, 0.85f), new Keyframe(1f, 1f));

    [Tooltip("門打開到多少比例後，場景調色才開始恢復原色。")]
    [Range(0f, 0.95f)]
    [SerializeField] private float entrancePaletteRestoreStart = 0.2f;

    private bool isTransitioning;

    public bool IsTransitioning => isTransitioning;

    private void Awake()
    {
        if (singleDoorGroup != null)
        {
            singleDoorGroup.alpha = 0f;
            singleDoorGroup.interactable = false;
            singleDoorGroup.blocksRaycasts = false;
        }

        if (singleDoorEffect != null) singleDoorEffect.SetOpenAmount(0f);

        if (fadeGroup != null)
        {
            fadeGroup.alpha = 0f;
            fadeGroup.blocksRaycasts = false;
            fadeGroup.interactable = false;
        }
    }

    public void EnterRoom(GameObject destinationRoom, Transform entrancePoint, Transform destinationCameraPoint)
    {
        if (!isActiveAndEnabled || isTransitioning) return;

        if (currentRoom == null || destinationRoom == null || sceneCamera == null || entrancePoint == null || fadeGroup == null)
        {
            Debug.LogWarning("RoomTransitionController：請確認目前房間、目的地房間、攝影機、入口位置與黑幕 CanvasGroup 都已指定。", this);
            return;
        }

        if (currentRoom == destinationRoom) return;
        if (!PrepareSingleDoor()) return;

        isTransitioning = true;
        StartCoroutine(TransitionWithRoomUIRoutine(destinationRoom, entrancePoint, destinationCameraPoint));
    }

    public void ExitRoom(GameObject destinationRoom, Transform destinationCameraPoint)
    {
        if (!isActiveAndEnabled || isTransitioning) return;

        if (currentRoom == null || destinationRoom == null || sceneCamera == null || fadeGroup == null)
        {
            Debug.LogWarning("RoomTransitionController：請確認目前房間、返回房間、攝影機與黑幕 CanvasGroup 都已指定。", this);
            return;
        }

        if (currentRoom == destinationRoom) return;
        if (!PrepareSingleDoor()) return;

        isTransitioning = true;
        StartCoroutine(TransitionWithRoomUIRoutine(destinationRoom, null, destinationCameraPoint, true));
    }

    private IEnumerator TransitionWithRoomUIRoutine(GameObject destinationRoom, Transform entrancePoint, Transform destinationCameraPoint, bool isExiting = false)
    {
        // 先停止房間內的轉頭動畫，還原中央朝向。
        // 後續轉場才會記錄正確的鏡頭起始狀態。
        onBeforeRoomTransition.Invoke();

        RoomUIController sourceUI = currentRoom.GetComponent<RoomUIController>();
        RoomUIController destinationUI = destinationRoom.GetComponent<RoomUIController>();

        if (sourceUI != null) sourceUI.HideUI();
        if (destinationUI != null) destinationUI.HideUI();

        if (isExiting)
        {
            yield return ExitTransitionRoutine(destinationRoom, destinationCameraPoint);
        }
        else
        {
            // 等待原本的走入、推門及拉回效果全部完成。
            yield return TransitionRoutine(destinationRoom, entrancePoint, destinationCameraPoint);
        }

        if (currentRoom != destinationRoom || !destinationRoom.activeInHierarchy || isTransitioning) yield break;

        if (destinationUI != null) destinationUI.ShowUI();
    }

    private bool PrepareSingleDoor()
    {
        if (!useSingleDoorTransition) return true;

        if (singleDoorGroup == null || singleDoorEffect == null)
        {
            Debug.LogWarning("RoomTransitionController：請指定 SingleDoor 的 CanvasGroup 與 RoomDoorPerspectiveEffect。", this);
            return false;
        }

        if (singleDoorGroup == fadeGroup || singleDoorGroup.transform.IsChildOf(fadeGroup.transform) || fadeGroup.transform.IsChildOf(singleDoorGroup.transform))
        {
            Debug.LogWarning("RoomTransitionController：SingleDoor 與黑幕必須使用分開的 CanvasGroup，且不能互相放在對方底下。", this);
            return false;
        }

        if (!singleDoorEffect.transform.IsChildOf(singleDoorGroup.transform))
        {
            Debug.LogWarning("RoomTransitionController：門板效果物件必須位於 Single Door Group 本身或其底下。", this);
            return false;
        }

        Canvas canvas = singleDoorEffect.GetComponentInParent<Canvas>();

        if (canvas == null || canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            Debug.LogWarning("RoomTransitionController：SingleDoor 請放在 Screen Space - Overlay Canvas 底下。", this);
            return false;
        }

        singleDoorGroup.alpha = 0f;
        singleDoorGroup.interactable = false;
        singleDoorGroup.blocksRaycasts = false;
        singleDoorGroup.gameObject.SetActive(true);
        singleDoorEffect.gameObject.SetActive(true);

        RectTransform doorRect = singleDoorEffect.GetComponent<RectTransform>();

        doorRect.anchorMin = Vector2.zero;
        doorRect.anchorMax = Vector2.one;
        doorRect.offsetMin = Vector2.zero;
        doorRect.offsetMax = Vector2.zero;
        doorRect.localScale = Vector3.one;
        doorRect.localRotation = Quaternion.identity;

        Image doorImage = singleDoorEffect.GetComponent<Image>();
        doorImage.type = Image.Type.Simple;
        doorImage.preserveAspect = false;
        doorImage.useSpriteMesh = false;
        doorImage.raycastTarget = false;

        singleDoorEffect.SetOpenAmount(0f);

        Canvas.ForceUpdateCanvases();
        return true;
    }

    private IEnumerator TransitionRoutine(GameObject destinationRoom, Transform entrancePoint, Transform destinationCameraPoint)
    {
        fadeGroup.alpha = 0f;
        fadeGroup.blocksRaycasts = true;
        SetDoorAccent(0f, 0f);

        if (useSingleDoorTransition)
        {
            singleDoorGroup.alpha = 0f;
            singleDoorEffect.SetOpenAmount(0f);
        }

        GameObject sourceRoom = currentRoom;
        Transform cameraTransform = sceneCamera.transform;
        Vector3 originalPosition = cameraTransform.position;
        Quaternion originalRotation = cameraTransform.rotation;
        float originalSize = sceneCamera.orthographicSize;
        bool isOrthographic = sceneCamera.orthographic;

        Vector3 cameraRight = cameraTransform.right;
        Vector3 cameraUp = cameraTransform.up;
        Vector3 cameraForward = cameraTransform.forward;

        Vector3 offset = entrancePoint.position - originalPosition;
        Vector3 lateralOffset = Vector3.ProjectOnPlane(offset, cameraForward);
        Vector3 approachPosition = originalPosition + lateralOffset;

        if (!isOrthographic)
        {
            float forwardDistance = Mathf.Max(0f, Vector3.Dot(offset, cameraForward));
            approachPosition += cameraForward * forwardDistance * Mathf.Clamp(perspectiveForwardRatio, 0f, 0.9f);
        }

        // 在關閉來源房間前，先記住目的地的正常觀看位置。
        Vector3 destinationPosition = destinationCameraPoint != null ? destinationCameraPoint.position : originalPosition;
        Quaternion destinationRotation = destinationCameraPoint != null ? destinationCameraPoint.rotation : originalRotation;

        float targetSize = originalSize / Mathf.Max(1f, zoomMultiplier);
        float duration = Mathf.Max(0.01f, approachDuration);
        float fadeStart = Mathf.Clamp(fadeStartRatio, 0f, 0.95f);
        float stepCount = Mathf.Max(0f, walkStepCount);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float moveProgress = Mathf.SmoothStep(0f, 1f, progress);

            float walkEnvelope = Mathf.Sin(progress * Mathf.PI);
            float stepPhase = moveProgress * stepCount * Mathf.PI * 2f;
            float verticalOffset = 0f;
            float horizontalOffset = 0f;

            if (stepCount > 0f)
            {
                verticalOffset = (Mathf.Cos(stepPhase) - 1f) * 0.5f * walkBobHeight * walkEnvelope;
                horizontalOffset = Mathf.Sin(stepPhase * 0.5f) * walkSwayWidth * walkEnvelope;
            }

            Vector3 basePosition = Vector3.Lerp(originalPosition, approachPosition, moveProgress);
            cameraTransform.position = basePosition + cameraUp * verticalOffset + cameraRight * horizontalOffset;

            if (isOrthographic) sceneCamera.orthographicSize = Mathf.Lerp(originalSize, targetSize, moveProgress);

            float fadeProgress = Mathf.InverseLerp(fadeStart, 1f, progress);
            float easedFadeProgress = Mathf.SmoothStep(0f, 1f, fadeProgress);

            if (useSingleDoorTransition) singleDoorGroup.alpha = easedFadeProgress;
            else fadeGroup.alpha = easedFadeProgress;

            yield return null;
        }

        cameraTransform.position = approachPosition;

        if (useSingleDoorTransition) singleDoorGroup.alpha = 1f;

        fadeGroup.alpha = 1f;

        if (blackHoldDuration > 0f) yield return new WaitForSecondsRealtime(blackHoldDuration);

        sourceRoom.SetActive(false);

        // 先提供正常觀看位置，供房間啟用時需要記錄基準的元件使用。
        cameraTransform.SetPositionAndRotation(destinationPosition, destinationRotation);
        sceneCamera.orthographicSize = originalSize;

        currentRoom = destinationRoom;
        destinationRoom.SetActive(true);

        Vector3 destinationForward = destinationRotation * Vector3.forward;
        Vector3 arrivalStartPosition = destinationPosition;
        Vector3 arrivalEndPosition = destinationPosition;
        float arrivalStartSize = originalSize;
        float arrivalEndSize = originalSize;
        bool playPullback = useSingleDoorTransition && enableArrivalPullback;

        if (useSingleDoorTransition)
        {
            if (isOrthographic)
            {
                arrivalStartSize = originalSize * Mathf.Max(1f, arrivalOrthographicSizeRatio);

                if (playPullback) arrivalEndSize = originalSize / Mathf.Max(1f, arrivalPullbackZoom);
            }
            else
            {
                arrivalStartPosition = destinationPosition - destinationForward * Mathf.Max(0f, arrivalForwardDistance);

                if (playPullback) arrivalEndPosition = destinationPosition + destinationForward * Mathf.Max(0f, arrivalPullbackDistance);
            }

            cameraTransform.SetPositionAndRotation(arrivalStartPosition, destinationRotation);
            sceneCamera.orthographicSize = arrivalStartSize;

            // 門板與黑幕仍遮住畫面時，先啟用完整調色。
            SetRoomPaletteAmount(1f);
        }

        yield return null;

        if (useSingleDoorTransition)
        {
            // 蓄力期間保留底下的全黑遮罩。
            if (useStylizedEntrance) yield return PlayEntranceCharge();

            fadeGroup.alpha = 0f;
        }

        duration = Mathf.Max(0.01f, fadeInDuration);
        elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float easedProgress = Mathf.SmoothStep(0f, 1f, progress);

            if (useSingleDoorTransition)
            {
                float doorProgress = easedProgress;
                float cameraProgress = easedProgress;
                float paletteProgress = easedProgress;

                if (useStylizedEntrance)
                {
                    if (entranceOpenCurve != null && entranceOpenCurve.length > 0) doorProgress = Mathf.Clamp01(entranceOpenCurve.Evaluate(progress));

                    // 蓄力快速釋放，接上正式推門。
                    float chargeRelease = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / 0.14f));
                    if (entranceChargeDuration <= 0f) chargeRelease = 0f;

                    singleDoorEffect.SetEntrancePose(doorProgress, chargeRelease);

                    // 鏡頭稍晚接力，避免所有效果同時衝出。
                    cameraProgress = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 1f, progress));

                    float paletteStart = Mathf.Clamp(entrancePaletteRestoreStart, 0f, 0.95f);
                    paletteProgress = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(paletteStart, 1f, doorProgress));

                    float streakPhase = Mathf.Clamp01((progress - 0.12f) / 0.65f);
                    float streak = Mathf.Sin(streakPhase * Mathf.PI);
                    float outline = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.75f, 1f, progress));

                    SetDoorAccent(outline, streak);
                }
                else
                {
                    singleDoorEffect.SetOpenAmount(doorProgress);
                }

                SetRoomPaletteAmount(1f - paletteProgress);

                cameraTransform.SetPositionAndRotation(Vector3.Lerp(arrivalStartPosition, arrivalEndPosition, cameraProgress), destinationRotation);

                if (isOrthographic) sceneCamera.orthographicSize = Mathf.Lerp(arrivalStartSize, arrivalEndSize, cameraProgress);
            }
            else
            {
                fadeGroup.alpha = 1f - easedProgress;
            }

            yield return null;
        }

        if (useSingleDoorTransition)
        {
            cameraTransform.SetPositionAndRotation(arrivalEndPosition, destinationRotation);

            if (isOrthographic) sceneCamera.orthographicSize = arrivalEndSize;

            SetRoomPaletteAmount(0f);
            SetDoorAccent(0f, 0f);

            // 門完全推開後隱藏，再執行拉回。
            singleDoorGroup.alpha = 0f;
            singleDoorEffect.SetOpenAmount(0f);

            if (playPullback) yield return PlayArrivalPullback(destinationPosition, destinationRotation, originalSize, isOrthographic);

            cameraTransform.SetPositionAndRotation(destinationPosition, destinationRotation);
            sceneCamera.orthographicSize = originalSize;
        }

        fadeGroup.alpha = 0f;
        fadeGroup.blocksRaycasts = false;
        isTransitioning = false;
    }

    private IEnumerator ExitTransitionRoutine(GameObject destinationRoom, Transform destinationCameraPoint)
    {
        fadeGroup.alpha = 0f;
        fadeGroup.blocksRaycasts = true;
        SetDoorAccent(0f, 0f);

        GameObject sourceRoom = currentRoom;
        Transform cameraTransform = sceneCamera.transform;
        Vector3 originalPosition = cameraTransform.position;
        Quaternion originalRotation = cameraTransform.rotation;
        float originalSize = sceneCamera.orthographicSize;
        bool isOrthographic = sceneCamera.orthographic;

        Vector3 destinationPosition = destinationCameraPoint != null ? destinationCameraPoint.position : originalPosition;
        Quaternion destinationRotation = destinationCameraPoint != null ? destinationCameraPoint.rotation : originalRotation;

        Vector3 retreatPosition = originalPosition;
        float retreatSize = originalSize;

        if (isOrthographic)
        {
            retreatSize = originalSize * Mathf.Max(1f, exitOrthographicSizeRatio);
        }
        else
        {
            retreatPosition = originalPosition - cameraTransform.forward * Mathf.Max(0f, exitBackwardDistance);
        }

        if (useSingleDoorTransition)
        {
            // 從完全推開狀態開始，往關門方向播放。
            singleDoorEffect.SetOpenAmount(1f);
            singleDoorGroup.alpha = 1f;
            SetRoomPaletteAmount(0f);
        }

        float duration = Mathf.Max(0.01f, exitDuration);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float easedProgress = Mathf.SmoothStep(0f, 1f, progress);

            cameraTransform.SetPositionAndRotation(Vector3.Lerp(originalPosition, retreatPosition, easedProgress), originalRotation);

            if (isOrthographic) sceneCamera.orthographicSize = Mathf.Lerp(originalSize, retreatSize, easedProgress);

            if (useSingleDoorTransition)
            {
                singleDoorEffect.SetOpenAmount(1f - easedProgress);
                SetRoomPaletteAmount(easedProgress);

                // 外框在關門初期出現。
                float outline = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.15f, progress));

                // 速度線在關門中段出現，完全關閉前退去。
                float streakPhase = Mathf.InverseLerp(0.05f, 0.85f, progress);
                float streak = Mathf.Sin(streakPhase * Mathf.PI);

                SetDoorAccent(outline, streak);
            }
            else
            {
                fadeGroup.alpha = easedProgress;
            }

            yield return null;
        }

        cameraTransform.SetPositionAndRotation(retreatPosition, originalRotation);

        if (isOrthographic) sceneCamera.orthographicSize = retreatSize;

        if (useSingleDoorTransition)
        {
            singleDoorEffect.SetOpenAmount(0f);
            singleDoorGroup.alpha = 1f;
            SetRoomPaletteAmount(1f);

            // 完全關門後只保留外框。
            SetDoorAccent(1f, 0f);
        }

        fadeGroup.alpha = 1f;

        if (blackHoldDuration > 0f) yield return new WaitForSecondsRealtime(blackHoldDuration);

        // 門板與黑幕完整遮住時，切換返回房間。
        sourceRoom.SetActive(false);

        cameraTransform.SetPositionAndRotation(destinationPosition, destinationRotation);
        sceneCamera.orthographicSize = originalSize;

        currentRoom = destinationRoom;
        destinationRoom.SetActive(true);

        yield return null;

        // 返回後不再推門，讓門板與其底下的外框一起淡出。
        if (useSingleDoorTransition) fadeGroup.alpha = 0f;

        duration = Mathf.Max(0.01f, exitRevealDuration);
        elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float easedProgress = Mathf.SmoothStep(0f, 1f, progress);
            float remaining = 1f - easedProgress;

            if (useSingleDoorTransition)
            {
                singleDoorGroup.alpha = remaining;
                SetRoomPaletteAmount(remaining);
            }
            else
            {
                fadeGroup.alpha = remaining;
            }

            yield return null;
        }

        if (useSingleDoorTransition)
        {
            singleDoorGroup.alpha = 0f;
            singleDoorEffect.SetOpenAmount(0f);
            SetRoomPaletteAmount(0f);
        }

        SetDoorAccent(0f, 0f);

        fadeGroup.alpha = 0f;
        fadeGroup.blocksRaycasts = false;
        isTransitioning = false;
    }

    private IEnumerator PlayArrivalPullback(Vector3 destinationPosition, Quaternion destinationRotation, float originalSize, bool isOrthographic)
    {
        Transform cameraTransform = sceneCamera.transform;
        Vector3 startPosition = cameraTransform.position;
        float startSize = sceneCamera.orthographicSize;

        float duration = Mathf.Max(0.01f, arrivalPullbackDuration);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float easedProgress = Mathf.SmoothStep(0f, 1f, progress);

            cameraTransform.SetPositionAndRotation(Vector3.Lerp(startPosition, destinationPosition, easedProgress), destinationRotation);

            if (isOrthographic) sceneCamera.orthographicSize = Mathf.Lerp(startSize, originalSize, easedProgress);

            yield return null;
        }

        cameraTransform.SetPositionAndRotation(destinationPosition, destinationRotation);
        sceneCamera.orthographicSize = originalSize;
    }

    private void SetRoomPaletteAmount(float amount)
    {
        if (roomPaletteMaterial == null || string.IsNullOrWhiteSpace(paletteAmountProperty)) return;
        if (!roomPaletteMaterial.HasProperty(paletteAmountProperty)) return;

        roomPaletteMaterial.SetFloat(paletteAmountProperty, Mathf.Clamp01(amount));
    }

    private void SetDoorAccent(float outline, float streak)
    {
        if (doorAccentEffect == null) return;
        doorAccentEffect.SetEffect(outline, streak);
    }

    private IEnumerator PlayEntranceCharge()
    {
        singleDoorEffect.SetEntrancePose(0f, 0f);
        SetDoorAccent(1f, 0f);

        if (entranceChargeDuration <= 0f) yield break;

        float duration = Mathf.Max(0.01f, entranceChargeDuration);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float charge = Mathf.SmoothStep(0f, 1f, progress);

            singleDoorEffect.SetEntrancePose(0f, charge);
            SetDoorAccent(1f, 0f);

            yield return null;
        }

        singleDoorEffect.SetEntrancePose(0f, 1f);
    }
}