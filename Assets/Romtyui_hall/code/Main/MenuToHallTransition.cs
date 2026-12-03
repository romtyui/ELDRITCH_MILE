using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class MenuToHallTransition : MonoBehaviour
{
    [Header("開始畫面")]
    [SerializeField, Tooltip("開始畫面的總根物件，轉場完全變黑後關閉。不要包含真正的大廳或共用攝影機。")]
    private GameObject mainMenuRoot;

    [SerializeField, Tooltip("OptionButton_Root 上的 CanvasGroup，用來讓按鈕淡出。")]
    private CanvasGroup menuButtonsGroup;

    [SerializeField, Tooltip("開始畫面標題的 CanvasGroup。未指定時不處理標題淡出。")]
    private CanvasGroup menuTitleGroup;

    [SerializeField, Tooltip("遮住開始視角破圖區域的封面物件，深入到指定比例時關閉。")]
    private GameObject menuCoverObject;

    [SerializeField, Range(0f, 1f), Tooltip("鏡頭深入進行到多少時間比例時關閉封面。0.5 代表深入到一半時關閉。")]
    private float coverHideRatio = 0.5f;

    [Header("攝影機初始視角")]
    [SerializeField, Tooltip("開始畫面啟動時，攝影機的世界座標位置。")]
    private Vector3 initialCameraPosition;

    [SerializeField, Tooltip("開始畫面啟動時，攝影機的世界旋轉角度，單位為度。")]
    private Vector3 initialCameraEulerAngles;

    [Header("場景調色材質")]
    [SerializeField, Tooltip("Renderer Feature 實際使用的調色材質，例如 MAT_MenuPalette。")]
    private Material scenePaletteMaterial;

    [SerializeField, Tooltip("Shader Graph 中控制效果強度的 Reference 名稱，必須與 Graph Inspector 的 Reference 完全一致。")]
    private string effectAmountProperty = "_EffectAmount";

    [Header("鏡頭深入")]
    [SerializeField, Tooltip("是否在開始畫面放大時，同時移動攝影機位置。")]
    private bool moveCameraDuringMenu = true;

    [SerializeField, Tooltip("深入階段結束時，攝影機的世界座標位置。")]
    private Vector3 menuApproachPosition;

    [SerializeField, Tooltip("勾選時使用下方指定的深入終點旋轉；取消時沿用目標朝向設定。")]
    private bool useCustomApproachRotation = true;

    [SerializeField, Tooltip("深入階段結束時，攝影機的世界旋轉角度，單位為度。")]
    private Vector3 menuApproachEulerAngles;

    [Header("斜切轉場")]
    [SerializeField, Tooltip("勾選時使用米白邊與黑色斜切遮罩，取消時使用原本的黑幕淡入淡出。")]
    private bool useDiagonalWipe = true;

    [SerializeField, Tooltip("WipeRoot 底下的米白色 Image RectTransform。")]
    private RectTransform whiteEdge;

    [SerializeField, Tooltip("WipeRoot 底下的黑色 Image RectTransform。")]
    private RectTransform blackWipe;

    [SerializeField, Range(-45f, 45f), Tooltip("斜切遮罩的旋轉角度。")]
    private float wipeAngle = -12f;

    [SerializeField, Range(0f, 0.45f), Tooltip("米白邊與黑色遮罩的時間差比例。數值越大，露出的米白區域越寬。")]
    private float wipeEdgeLeadRatio = 0.12f;

    private float wipeTravelDistance;


    [Header("開始畫面鏡頭放大")]
    [SerializeField, Range(1f, 179f), Tooltip("開始畫面放大後的 Field of View。必須小於攝影機原本的 FOV，才會呈現放大。")]
    private float menuZoomFov = 25f;

    [SerializeField, Tooltip("未使用自訂深入旋轉時，是否讓鏡頭逐漸轉向指定的世界座標。")]
    private bool turnTowardMenuFocus = true;

    [SerializeField, Tooltip("鏡頭深入時希望朝向的目標世界座標。使用自訂深入旋轉時不生效。")]
    private Vector3 menuFocusPosition;

    [SerializeField, Min(0.01f), Tooltip("開始畫面深入移動、旋轉與 FOV 放大的總時間。")]
    private float menuZoomDuration = 1.1f;

    [SerializeField, Min(0.01f), Tooltip("開始畫面按鈕與標題淡出的時間。")]
    private float buttonFadeDuration = 0.2f;

    [SerializeField, Range(0f, 0.95f), Tooltip("深入進行到多少時間比例時開始淡黑。")]
    private float blackStartRatio = 0.55f;

    [SerializeField, Min(0f), Tooltip("全黑並完成大廳低頭視角設定後，停留的時間。")]
    private float blackHoldDuration = 0.15f;

    [Header("大廳")]
    [SerializeField, Tooltip("測試場景內的大廳總根物件，包含 Hall、Preparation Room 等內容。")]
    private GameObject lobbyRoot;

    [SerializeField, Tooltip("顯示開始畫面背景與大廳的透視攝影機。")]
    private Camera sceneCamera;

    [SerializeField, Tooltip("轉場結束時，攝影機在大廳的世界座標位置。")]
    private Vector3 hallViewPosition;

    [SerializeField, Tooltip("轉場結束時，攝影機在大廳的世界旋轉角度，單位為度。")]
    private Vector3 hallViewEulerAngles;

    [Header("大廳 FOV 效果")]
    [UnityEngine.Serialization.FormerlySerializedAs("hallStartFov")]
    [SerializeField, Range(1f, 179f), Tooltip("在黑幕下先設定的大廳最小 Field of View，抬頭時逐漸恢復正常。")]
    private float hallMinFov = 40f;

    [SerializeField, Range(1f, 179f), Tooltip("大廳正常觀看時的 Field of View。")]
    private float hallFinalFov = 60f;

    [UnityEngine.Serialization.FormerlySerializedAs("fovShrinkRatio")]
    [SerializeField, Range(0f, 0.95f), Tooltip("大廳進場動畫前段維持最小 FOV 的時間比例，之後恢復正常。設為 0 代表抬頭開始就恢復。")]
    private float fovRestoreStartRatio = 0f;

    [Header("低頭抬頭效果")]
    [SerializeField, Range(0f, 60f), Tooltip("剛進入大廳時，相對正常朝向的低頭角度。")]
    private float lookDownAngle = 18f;

    [SerializeField, Min(0.01f), Tooltip("低頭抬回正前方、FOV 恢復、暗角與場景調色消失的時間。")]
    private float hallRevealDuration = 1.3f;

    [SerializeField, Min(0.01f), Tooltip("進入大廳後，斜切遮罩滑出或黑幕淡出的時間。")]
    private float blackRevealDuration = 0.45f;

    [Header("轉場遮罩")]
    [SerializeField, Tooltip("BlackImage 上的 CanvasGroup。")]
    private CanvasGroup blackGroup;

    [SerializeField, Tooltip("全螢幕 RawImage。腳本會自動建立中央透明、四周黑色的暗角。")]
    private RawImage vignetteImage;

    [SerializeField, Range(0f, 1f), Tooltip("剛進入大廳時的暗角強度。")]
    private float initialVignetteAlpha = 0.9f;

    [Header("攝影機控制")]
    [SerializeField, Tooltip("轉場期間需要暫停的鏡頭跟隨、邊緣移動等控制腳本。不要放入本腳本。")]
    private Behaviour[] cameraControlsToPause;

    [Header("完成事件")]
    [SerializeField, Tooltip("鏡頭回到正常大廳視角，遮罩與調色消失後觸發。")]
    private UnityEvent onTransitionCompleted = new UnityEvent();

    private bool isPlaying;
    private Texture2D vignetteTexture;
    private bool[] cameraControlStates;

    private void Awake()
    {
        if (sceneCamera != null) sceneCamera.transform.SetPositionAndRotation(initialCameraPosition, Quaternion.Euler(initialCameraEulerAngles));

        SetPaletteAmount(0f);

        // 開始畫面先隱藏斜切色塊。
        if (whiteEdge != null) whiteEdge.gameObject.SetActive(false);
        if (blackWipe != null) blackWipe.gameObject.SetActive(false);

        if (blackGroup != null)
        {
            blackGroup.alpha = 0f;
            blackGroup.interactable = false;
            blackGroup.blocksRaycasts = false;
        }

        if (vignetteImage != null)
        {
            vignetteTexture = CreateVignetteTexture();
            vignetteImage.texture = vignetteTexture;
            vignetteImage.raycastTarget = false;
            SetVignetteAlpha(0f);
        }
    }

    private void OnDestroy()
    {
        if (vignetteTexture != null) Destroy(vignetteTexture);
    }

    public void PlayTransition()
    {
        if (!isActiveAndEnabled || isPlaying) return;

        if (mainMenuRoot == null || lobbyRoot == null || sceneCamera == null || blackGroup == null || vignetteImage == null)
        {
            Debug.LogWarning("MenuToHallTransition：請先指定開始畫面、大廳、攝影機與兩個遮罩。", this);
            return;
        }

        if (sceneCamera.orthographic)
        {
            Debug.LogWarning("MenuToHallTransition：攝影機需要使用 Perspective，才能透過 Field of View 放大畫面。", this);
            return;
        }

        if (!InitializeDiagonalWipe()) return;

        isPlaying = true;
        SetPaletteAmount(1f);
        StartCoroutine(TransitionRoutine());
    }

    private IEnumerator TransitionRoutine()
    {
        PauseCameraControls();

        blackGroup.alpha = 0f;
        blackGroup.blocksRaycasts = true;
        SetVignetteAlpha(0f);

        if (useDiagonalWipe) SetWipeCover(0f);

        float paletteStartAmount = scenePaletteMaterial != null && !string.IsNullOrWhiteSpace(effectAmountProperty) && scenePaletteMaterial.HasProperty(effectAmountProperty) ? scenePaletteMaterial.GetFloat(effectAmountProperty) : 1f;

        Vector3 originalMenuPosition = sceneCamera.transform.position;
        Vector3 targetMenuPosition = moveCameraDuringMenu ? menuApproachPosition : originalMenuPosition;
        Quaternion originalMenuRotation = sceneCamera.transform.rotation;
        Quaternion targetMenuRotation = originalMenuRotation;
        float originalMenuFov = sceneCamera.fieldOfView;
        float targetMenuFov = Mathf.Clamp(menuZoomFov, 1f, originalMenuFov);

        if (useCustomApproachRotation)
        {
            targetMenuRotation = Quaternion.Euler(menuApproachEulerAngles);
        }
        else if (turnTowardMenuFocus)
        {
            Vector3 focusDirection = menuFocusPosition - targetMenuPosition;

            if (focusDirection.sqrMagnitude > 0.0001f)
            {
                Vector3 focusUp = sceneCamera.transform.up;

                if (Vector3.Cross(focusDirection.normalized, focusUp).sqrMagnitude < 0.0001f) focusUp = sceneCamera.transform.right;

                targetMenuRotation = Quaternion.LookRotation(focusDirection.normalized, focusUp);
            }
        }

        float originalButtonAlpha = menuButtonsGroup != null ? menuButtonsGroup.alpha : 1f;
        bool originalButtonInteractable = menuButtonsGroup != null && menuButtonsGroup.interactable;
        bool originalButtonBlocksRaycasts = menuButtonsGroup != null && menuButtonsGroup.blocksRaycasts;

        float originalTitleAlpha = menuTitleGroup != null ? menuTitleGroup.alpha : 1f;
        bool originalTitleInteractable = menuTitleGroup != null && menuTitleGroup.interactable;
        bool originalTitleBlocksRaycasts = menuTitleGroup != null && menuTitleGroup.blocksRaycasts;

        if (menuButtonsGroup != null)
        {
            menuButtonsGroup.interactable = false;
            menuButtonsGroup.blocksRaycasts = false;
        }

        if (menuTitleGroup != null)
        {
            menuTitleGroup.interactable = false;
            menuTitleGroup.blocksRaycasts = false;
        }

        float duration = Mathf.Max(0.01f, menuZoomDuration);
        float fadeStart = Mathf.Clamp(blackStartRatio, 0f, 0.95f);
        float hideRatio = Mathf.Clamp01(coverHideRatio);
        bool coverHidden = false;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float easedProgress = Mathf.SmoothStep(0f, 1f, progress);

            Vector3 cameraPosition = Vector3.Lerp(originalMenuPosition, targetMenuPosition, easedProgress);
            Quaternion cameraRotation = Quaternion.Slerp(originalMenuRotation, targetMenuRotation, easedProgress);

            sceneCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
            sceneCamera.fieldOfView = Mathf.Lerp(originalMenuFov, targetMenuFov, easedProgress);

            if (!coverHidden && progress >= hideRatio)
            {
                if (menuCoverObject != null) menuCoverObject.SetActive(false);
                coverHidden = true;
            }

            float uiFade = 1f - Mathf.Clamp01(elapsed / Mathf.Max(0.01f, buttonFadeDuration));

            if (menuButtonsGroup != null) menuButtonsGroup.alpha = originalButtonAlpha * uiFade;
            if (menuTitleGroup != null) menuTitleGroup.alpha = originalTitleAlpha * uiFade;

            float blackProgress = Mathf.InverseLerp(fadeStart, 1f, progress);

            if (useDiagonalWipe) SetWipeCover(blackProgress);
            else blackGroup.alpha = Mathf.SmoothStep(0f, 1f, blackProgress);

            yield return null;
        }

        sceneCamera.transform.SetPositionAndRotation(targetMenuPosition, targetMenuRotation);
        sceneCamera.fieldOfView = targetMenuFov;

        if (useDiagonalWipe) SetWipeCover(1f);

        blackGroup.alpha = 1f;

        Vector3 finalCameraPosition = hallViewPosition;
        Quaternion finalCameraRotation = Quaternion.Euler(hallViewEulerAngles);
        Quaternion downRotation = finalCameraRotation * Quaternion.Euler(lookDownAngle, 0f, 0f);
        float minimumFov = Mathf.Clamp(hallMinFov, 1f, hallFinalFov);

        mainMenuRoot.SetActive(false);

        // 開始畫面隱藏後，還原 UI 狀態。
        if (menuButtonsGroup != null)
        {
            menuButtonsGroup.alpha = originalButtonAlpha;
            menuButtonsGroup.interactable = originalButtonInteractable;
            menuButtonsGroup.blocksRaycasts = originalButtonBlocksRaycasts;
        }

        if (menuTitleGroup != null)
        {
            menuTitleGroup.alpha = originalTitleAlpha;
            menuTitleGroup.interactable = originalTitleInteractable;
            menuTitleGroup.blocksRaycasts = originalTitleBlocksRaycasts;
        }

        // 在遮罩下提供正常大廳朝向，供啟用時需要記錄基準的元件使用。
        sceneCamera.transform.SetPositionAndRotation(finalCameraPosition, finalCameraRotation);
        sceneCamera.fieldOfView = minimumFov;
        lobbyRoot.SetActive(true);

        // 遮罩仍完整遮住畫面，先設定低頭與最小 FOV。
        sceneCamera.transform.SetPositionAndRotation(finalCameraPosition, downRotation);
        sceneCamera.fieldOfView = minimumFov;
        SetVignetteAlpha(initialVignetteAlpha);

        if (blackHoldDuration > 0f) yield return new WaitForSecondsRealtime(blackHoldDuration);

        yield return null;

        // 斜切模式由不透明色塊負責遮擋，滑出前先清除底下的全黑遮罩。
        if (useDiagonalWipe) blackGroup.alpha = 0f;

        duration = Mathf.Max(0.01f, hallRevealDuration);
        float revealBlackDuration = Mathf.Max(0.01f, blackRevealDuration);
        float totalDuration = Mathf.Max(duration, revealBlackDuration);
        float restoreStart = Mathf.Clamp(fovRestoreStartRatio, 0f, 0.95f);
        elapsed = 0f;

        while (elapsed < totalDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float easedProgress = Mathf.SmoothStep(0f, 1f, progress);

            sceneCamera.transform.SetPositionAndRotation(finalCameraPosition, Quaternion.Slerp(downRotation, finalCameraRotation, easedProgress));

            SetPaletteAmount(Mathf.Lerp(paletteStartAmount, 0f, easedProgress));

            float restoreProgress = Mathf.InverseLerp(restoreStart, 1f, progress);
            float easedRestoreProgress = Mathf.SmoothStep(0f, 1f, restoreProgress);
            sceneCamera.fieldOfView = Mathf.Lerp(minimumFov, hallFinalFov, easedRestoreProgress);

            float blackProgress = Mathf.Clamp01(elapsed / revealBlackDuration);

            if (useDiagonalWipe) SetWipeReveal(blackProgress);
            else blackGroup.alpha = 1f - Mathf.SmoothStep(0f, 1f, blackProgress);

            SetVignetteAlpha(initialVignetteAlpha * (1f - easedProgress));

            yield return null;
        }

        sceneCamera.transform.SetPositionAndRotation(finalCameraPosition, finalCameraRotation);
        sceneCamera.fieldOfView = hallFinalFov;
        SetPaletteAmount(0f);

        if (useDiagonalWipe) SetWipeReveal(1f);

        blackGroup.alpha = 0f;
        blackGroup.blocksRaycasts = false;
        SetVignetteAlpha(0f);

        RestoreCameraControls();

        isPlaying = false;
        onTransitionCompleted.Invoke();
    }

    private void SetPaletteAmount(float amount)
    {
        if (scenePaletteMaterial == null) return;

        if (string.IsNullOrWhiteSpace(effectAmountProperty) || !scenePaletteMaterial.HasProperty(effectAmountProperty))
        {
            Debug.LogWarning("MenuToHallTransition：調色材質找不到效果強度屬性，請確認 Shader Graph 的 Reference 名稱。", this);
            return;
        }

        scenePaletteMaterial.SetFloat(effectAmountProperty, Mathf.Clamp01(amount));
    }

    private void SetVignetteAlpha(float alpha)
    {
        if (vignetteImage == null) return;
        vignetteImage.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
    }

    private Texture2D CreateVignetteTexture()
    {
        const int size = 256;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "MenuTransitionVignette";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;

        Color[] pixels = new Color[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = x / (size - 1f) * 2f - 1f;
                float ny = y / (size - 1f) * 2f - 1f;
                float radius = Mathf.Sqrt(nx * nx + ny * ny);
                float edgeProgress = Mathf.InverseLerp(0.45f, 1f, radius);
                float alpha = Mathf.SmoothStep(0f, 1f, edgeProgress);
                pixels[y * size + x] = new Color(0f, 0f, 0f, alpha);
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private void PauseCameraControls()
    {
        if (cameraControlsToPause == null) return;

        cameraControlStates = new bool[cameraControlsToPause.Length];

        for (int i = 0; i < cameraControlsToPause.Length; i++)
        {
            Behaviour control = cameraControlsToPause[i];
            if (control == null || control == this) continue;

            cameraControlStates[i] = control.enabled;
            control.enabled = false;
        }
    }

    private void RestoreCameraControls()
    {
        if (cameraControlsToPause == null || cameraControlStates == null) return;

        int count = Mathf.Min(cameraControlsToPause.Length, cameraControlStates.Length);

        for (int i = 0; i < count; i++)
        {
            Behaviour control = cameraControlsToPause[i];
            if (control == null || control == this) continue;

            control.enabled = cameraControlStates[i];
        }

        cameraControlStates = null;
    }

    private bool InitializeDiagonalWipe()
    {
        if (!useDiagonalWipe) return true;

        if (whiteEdge == null || blackWipe == null || whiteEdge == blackWipe)
        {
            Debug.LogWarning("MenuToHallTransition：請分別指定米白邊與黑色斜切遮罩。", this);
            return false;
        }

        RectTransform parent = blackWipe.parent as RectTransform;

        if (parent == null || whiteEdge.parent != parent)
        {
            Debug.LogWarning("MenuToHallTransition：WhiteEdge 與 BlackWipe 必須放在同一個 RectTransform 容器底下。", this);
            return false;
        }

        Canvas.ForceUpdateCanvases();

        float width = parent.rect.width;
        float height = parent.rect.height;

        if (width <= 0f || height <= 0f)
        {
            Debug.LogWarning("MenuToHallTransition：斜切遮罩容器的寬高必須大於 0。", this);
            return false;
        }

        Vector2 centerAnchor = new Vector2(0.5f, 0.5f);
        Vector2 panelSize = new Vector2(width * 2f, height * 2f);

        whiteEdge.anchorMin = centerAnchor;
        whiteEdge.anchorMax = centerAnchor;
        whiteEdge.pivot = centerAnchor;
        whiteEdge.sizeDelta = panelSize;
        whiteEdge.localScale = Vector3.one;
        whiteEdge.localRotation = Quaternion.Euler(0f, 0f, wipeAngle);

        blackWipe.anchorMin = centerAnchor;
        blackWipe.anchorMax = centerAnchor;
        blackWipe.pivot = centerAnchor;
        blackWipe.sizeDelta = panelSize;
        blackWipe.localScale = Vector3.one;
        blackWipe.localRotation = Quaternion.Euler(0f, 0f, wipeAngle);

        wipeTravelDistance = Mathf.Max(width, height) * 3f;

        // 先移到畫面外，再顯示，避免出現初始小方塊。
        SetWipeCover(0f);

        whiteEdge.gameObject.SetActive(true);
        blackWipe.gameObject.SetActive(true);

        return true;
    }

    private void SetWipeCover(float progress)
    {
        if (!useDiagonalWipe || whiteEdge == null || blackWipe == null) return;

        float lead = Mathf.Clamp(wipeEdgeLeadRatio, 0f, 0.45f);
        float whiteProgress = Mathf.Clamp01(progress / (1f - lead));
        float blackProgress = Mathf.InverseLerp(lead, 1f, progress);

        float whiteX = Mathf.Lerp(-wipeTravelDistance, 0f, Mathf.SmoothStep(0f, 1f, whiteProgress));
        float blackX = Mathf.Lerp(-wipeTravelDistance, 0f, Mathf.SmoothStep(0f, 1f, blackProgress));

        whiteEdge.anchoredPosition3D = new Vector3(whiteX, 0f, 0f);
        blackWipe.anchoredPosition3D = new Vector3(blackX, 0f, 0f);
    }

    private void SetWipeReveal(float progress)
    {
        if (!useDiagonalWipe || whiteEdge == null || blackWipe == null) return;

        float lead = Mathf.Clamp(wipeEdgeLeadRatio, 0f, 0.45f);
        float blackProgress = Mathf.Clamp01(progress / (1f - lead));
        float whiteProgress = Mathf.InverseLerp(lead, 1f, progress);

        float blackX = Mathf.Lerp(0f, wipeTravelDistance, Mathf.SmoothStep(0f, 1f, blackProgress));
        float whiteX = Mathf.Lerp(0f, wipeTravelDistance, Mathf.SmoothStep(0f, 1f, whiteProgress));

        blackWipe.anchoredPosition3D = new Vector3(blackX, 0f, 0f);
        whiteEdge.anchoredPosition3D = new Vector3(whiteX, 0f, 0f);
    }
}