using System.Collections;
using UnityEngine.Events;
using UnityEngine;

[DisallowMultipleComponent]
public class RoomUIController : MonoBehaviour
{
    [Header("房間專屬 UI")]
    [SerializeField, Tooltip("此房間需要顯示的 UI 根物件上的 CanvasGroup。只指定最外層群組，避免重複指定父子物件。")]
    private CanvasGroup[] uiGroups;

    [SerializeField, Min(0f), Tooltip("房間轉場完成後，專屬 UI 淡入的時間。設為 0 代表立即顯示。")]
    private float fadeInDuration = 0.25f;
    [Header("顯示完成事件")]
    [SerializeField, Tooltip("房間 UI 顯示完成後觸發，可綁定房間自己的專屬演出。")]
    private UnityEvent onUIShown = new UnityEvent();

    private Coroutine showCoroutine;

    private void OnEnable()
    {
        HideUI();
    }

    private void OnDisable()
    {
        HideUI();
    }

    public void HideUI()
    {
        StopShowing();
        SetUIState(0f, false);
    }

    public void ShowUI()
    {
        if (!isActiveAndEnabled || uiGroups == null || uiGroups.Length == 0) return;

        StopShowing();

        if (fadeInDuration <= 0f)
        {
            SetUIState(1f, true);
            onUIShown.Invoke();
            return;
        }

        showCoroutine = StartCoroutine(ShowUIRoutine());
    }

    private IEnumerator ShowUIRoutine()
    {
        float[] startAlphas = new float[uiGroups.Length];

        for (int i = 0; i < uiGroups.Length; i++)
        {
            CanvasGroup group = uiGroups[i];
            if (group == null) continue;

            startAlphas[i] = group.alpha;
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        float duration = Mathf.Max(0.01f, fadeInDuration);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            float easedProgress = Mathf.SmoothStep(0f, 1f, progress);

            for (int i = 0; i < uiGroups.Length; i++)
            {
                CanvasGroup group = uiGroups[i];
                if (group == null) continue;

                group.alpha = Mathf.Lerp(startAlphas[i], 1f, easedProgress);
            }

            yield return null;
        }

        SetUIState(1f, true);
        showCoroutine = null;
        onUIShown.Invoke();
    }

    private void SetUIState(float alpha, bool allowInteraction)
    {
        if (uiGroups == null) return;

        foreach (CanvasGroup group in uiGroups)
        {
            if (group == null) continue;

            group.alpha = alpha;
            group.interactable = allowInteraction;
            group.blocksRaycasts = allowInteraction;
        }
    }

    private void StopShowing()
    {
        if (showCoroutine == null) return;

        StopCoroutine(showCoroutine);
        showCoroutine = null;
    }
}