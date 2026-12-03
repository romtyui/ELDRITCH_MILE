using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class PreparationRoomUIIntro : MonoBehaviour
{
    [System.Serializable]
    public class RevealStep
    {
        [Tooltip("方便在 Inspector 辨識這個步驟。")]
        public string label;

        [Tooltip("此步驟的物件。一般模式同時出現；依序模式則按照陣列順序出現。")]
        public Transform[] targets;

        [Tooltip("是否讓此步驟的物件，按照 Targets 陣列順序逐個出現。")]
        public bool staggerTargets = false;

        [Min(0f), Tooltip("依序模式下，相鄰兩個物件開始出現的時間間隔。可以小於 Duration，讓動畫交錯播放。")]
        public float targetStartInterval = 0.035f;

        [Min(0.01f), Tooltip("每個物件從出現到回彈完成的時間。")]
        public float duration = 0.35f;

        [Min(0f), Tooltip("此步驟全部完成後，等待多久再播放下一步。")]
        public float delayAfter = 0.08f;

        [Range(0f, 1f), Tooltip("開始出現時，相對原始大小的縮放倍率。")]
        public float startScale = 0f;

        [Min(1f), Tooltip("彈出時的最大倍率，之後會回到原始大小。")]
        public float peakScale = 1.12f;

        [Range(0.1f, 0.95f), Tooltip("每個物件的動畫前多少比例用來放大，剩餘時間用來回彈。")]
        public float growRatio = 0.7f;

        [Tooltip("出現起點相對原始位置的偏移，最後會回到原位。使用父物件的本地座標。")]
        public Vector3 startOffset;
    }

    private class ElementState
    {
        public Transform target;
        public Vector3 originalPosition;
        public Vector3 originalScale;
    }

    [Header("演出期間的操作")]
    [SerializeField, Tooltip("建議指定 MainPanel 上的 CanvasGroup。演出期間停用其 UI 操作，結束後恢復。")]
    private CanvasGroup interactionGroup;

    [Header("依序組裝")]
    [SerializeField]
    private RevealStep[] steps = new RevealStep[]
    {
        new RevealStep { label = "1. mouth" },
        new RevealStep { label = "2. 方塊" },
        new RevealStep { label = "3. Slider" },
        new RevealStep { label = "4. Item_Root 與 Relics_Root" },
        new RevealStep { label = "5. Button" }
    };

    private readonly Dictionary<Transform, ElementState> elementStates = new Dictionary<Transform, ElementState>();

    private Coroutine introCoroutine;
    private bool cached;
    private bool isPlaying;
    private bool inputLocked;
    private bool originalInteractable;

    private void OnEnable()
    {
        CacheElements();
        HideAll();
    }

    private void OnDisable()
    {
        if (introCoroutine != null) StopCoroutine(introCoroutine);

        introCoroutine = null;
        isPlaying = false;

        RestoreAll();
        SetInputLocked(false);
    }

    private void CacheElements()
    {
        if (cached) return;

        cached = true;

        if (steps == null) return;

        foreach (RevealStep step in steps)
        {
            if (step == null || step.targets == null) continue;

            foreach (Transform target in step.targets)
            {
                if (target == null || elementStates.ContainsKey(target)) continue;

                ElementState state = new ElementState();
                state.target = target;
                state.originalPosition = target.localPosition;
                state.originalScale = target.localScale;

                elementStates.Add(target, state);
            }
        }
    }

    private void HideAll()
    {
        if (steps == null) return;

        foreach (RevealStep step in steps)
        {
            if (step == null || step.targets == null) continue;

            foreach (Transform target in step.targets)
            {
                if (target == null || !elementStates.TryGetValue(target, out ElementState state)) continue;

                target.localPosition = state.originalPosition + step.startOffset;
                target.localScale = Vector3.zero;
            }
        }
    }

    private void RestoreAll()
    {
        foreach (ElementState state in elementStates.Values)
        {
            if (state.target == null) continue;

            state.target.localPosition = state.originalPosition;
            state.target.localScale = state.originalScale;
        }
    }

    public void PlayIntro()
    {
        if (!isActiveAndEnabled || isPlaying) return;

        CacheElements();
        HideAll();

        isPlaying = true;
        SetInputLocked(true);
        introCoroutine = StartCoroutine(PlayIntroRoutine());
    }

    private IEnumerator PlayIntroRoutine()
    {
        if (steps != null)
        {
            for (int i = 0; i < steps.Length; i++)
            {
                RevealStep step = steps[i];
                if (step == null) continue;

                yield return PlayStep(step);

                if (i < steps.Length - 1 && step.delayAfter > 0f) yield return new WaitForSecondsRealtime(step.delayAfter);
            }
        }

        RestoreAll();
        SetInputLocked(false);

        isPlaying = false;
        introCoroutine = null;
    }

    private IEnumerator PlayStep(RevealStep step)
    {
        if (step.targets == null || step.targets.Length == 0) yield break;

        List<ElementState> targetStates = new List<ElementState>();

        foreach (Transform target in step.targets)
        {
            if (target == null || !elementStates.TryGetValue(target, out ElementState state)) continue;
            if (targetStates.Contains(state)) continue;

            targetStates.Add(state);
        }

        if (targetStates.Count == 0) yield break;

        float duration = Mathf.Max(0.01f, step.duration);
        float interval = step.staggerTargets ? Mathf.Max(0f, step.targetStartInterval) : 0f;
        float totalDuration = duration + interval * (targetStates.Count - 1);
        float growRatio = Mathf.Clamp(step.growRatio, 0.1f, 0.95f);
        float startScale = Mathf.Clamp01(step.startScale);
        float peakScale = Mathf.Max(1f, step.peakScale);
        float elapsed = 0f;

        while (elapsed < totalDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            for (int i = 0; i < targetStates.Count; i++)
            {
                ElementState state = targetStates[i];
                if (state.target == null) continue;

                float localElapsed = elapsed - interval * i;
                if (localElapsed < 0f) continue;

                float progress = Mathf.Clamp01(localElapsed / duration);
                float moveProgress = Mathf.SmoothStep(0f, 1f, progress);
                float scaleMultiplier;

                if (progress <= growRatio)
                {
                    float growProgress = Mathf.SmoothStep(0f, 1f, progress / growRatio);
                    scaleMultiplier = Mathf.Lerp(startScale, peakScale, growProgress);
                }
                else
                {
                    float settleProgress = Mathf.SmoothStep(0f, 1f, (progress - growRatio) / (1f - growRatio));
                    scaleMultiplier = Mathf.Lerp(peakScale, 1f, settleProgress);
                }

                state.target.localPosition = Vector3.Lerp(state.originalPosition + step.startOffset, state.originalPosition, moveProgress);
                state.target.localScale = state.originalScale * scaleMultiplier;
            }

            yield return null;
        }

        foreach (ElementState state in targetStates)
        {
            if (state.target == null) continue;

            state.target.localPosition = state.originalPosition;
            state.target.localScale = state.originalScale;
        }
    }

    private void SetInputLocked(bool locked)
    {
        if (locked)
        {
            if (inputLocked || interactionGroup == null) return;

            originalInteractable = interactionGroup.interactable;
            interactionGroup.interactable = false;
            inputLocked = true;
            return;
        }

        if (!inputLocked) return;

        if (interactionGroup != null) interactionGroup.interactable = originalInteractable;

        inputLocked = false;
    }
}