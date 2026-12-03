using UnityEngine;

[DisallowMultipleComponent]
public class RoomEntrance : MonoBehaviour
{
    [Header("共用控制器")]
    [Tooltip("場景中共用的房間過渡控制器。")]
    [SerializeField] private RoomTransitionController transitionController;

    [Header("入口設定")]
    [Tooltip("這個入口要前往的房間根物件。")]
    [SerializeField] private GameObject destinationRoom;

    [Tooltip("鏡頭走向的門口位置。留空時使用這個入口物件本身的位置。")]
    [SerializeField] private Transform entrancePoint;

    [Tooltip("進入目的地後的攝影機位置與旋轉。留空時沿用走入前的攝影機位置與旋轉。")]
    [SerializeField] private Transform destinationCameraPoint;

    [Header("滑鼠停留動畫")]
    [Tooltip("是否啟用門板與搖桿的移動動畫。")]
    [SerializeField] private bool enableHoverAnimation = true;

    [Tooltip("實際滑動的單門物件，不要指定包含門框的總根物件。可不指定。")]
    [SerializeField] private Transform doorPanel;

    [Tooltip("門完全打開時，相對關門位置的位移，使用門板父物件的本地座標。2D 通常只調整 X、Y。")]
    [SerializeField] private Vector3 doorOpenOffset = new Vector3(-0.6f, 0f, 0f);

    [Tooltip("實際上下移動的搖桿物件。可不指定。")]
    [SerializeField] private Transform lever;

    [Tooltip("門完全打開時，搖桿相對原始位置的位移，使用搖桿父物件的本地座標。")]
    [SerializeField] private Vector3 leverOpenOffset = new Vector3(0f, -0.1f, 0f);

    [Tooltip("從完全關閉到完全打開的時間。設為 0 代表立即打開。")]
    [Min(0f)]
    [SerializeField] private float openDuration = 0.35f;

    [Tooltip("從完全打開到完全關閉的時間。設為 0 代表立即關閉。")]
    [Min(0f)]
    [SerializeField] private float closeDuration = 0.25f;

    private Vector3 doorClosedPosition;
    private Vector3 leverClosedPosition;
    private float openProgress;
    private float targetOpenProgress;
    private bool isEntering;
    private bool positionsCached;

    private void Awake()
    {
        if (doorPanel != null) doorClosedPosition = doorPanel.localPosition;
        if (lever != null) leverClosedPosition = lever.localPosition;

        positionsCached = true;
        ResetHoverAnimation();
    }

    private void Update()
    {
        if (isEntering && (transitionController == null || !transitionController.IsTransitioning))
        {
            ResetHoverAnimation();
        }

        if (!enableHoverAnimation)
        {
            if (openProgress > 0f || targetOpenProgress > 0f) ResetHoverAnimation();
            return;
        }

        if (Mathf.Approximately(openProgress, targetOpenProgress)) return;

        float duration = targetOpenProgress > openProgress ? openDuration : closeDuration;

        if (duration <= 0f) openProgress = targetOpenProgress;
        else openProgress = Mathf.MoveTowards(openProgress, targetOpenProgress, Time.unscaledDeltaTime / duration);

        ApplyHoverAnimation();
    }

    private void OnDisable()
    {
        ResetHoverAnimation();
    }

    public void OpenDoor()
    {
        if (!isActiveAndEnabled || !enableHoverAnimation) return;

        targetOpenProgress = 1f;

        if (openDuration <= 0f)
        {
            openProgress = 1f;
            ApplyHoverAnimation();
        }
    }

    public void CloseDoor()
    {
        if (!isActiveAndEnabled || !enableHoverAnimation || isEntering) return;

        targetOpenProgress = 0f;

        if (closeDuration <= 0f)
        {
            openProgress = 0f;
            ApplyHoverAnimation();
        }
    }

    private void ApplyHoverAnimation()
    {
        if (!positionsCached) return;

        float easedProgress = Mathf.SmoothStep(0f, 1f, openProgress);

        if (doorPanel != null) doorPanel.localPosition = doorClosedPosition + doorOpenOffset * easedProgress;
        if (lever != null) lever.localPosition = leverClosedPosition + leverOpenOffset * easedProgress;
    }

    private void ResetHoverAnimation()
    {
        isEntering = false;
        openProgress = 0f;
        targetOpenProgress = 0f;

        ApplyHoverAnimation();
    }

    public void EnterRoom()
    {
        if (!isActiveAndEnabled) return;

        if (transitionController == null || destinationRoom == null)
        {
            Debug.LogWarning("RoomEntrance：請指定共用過渡控制器與目的地房間。", this);
            return;
        }

        if (transitionController.IsTransitioning) return;

        Transform targetEntrance = entrancePoint != null ? entrancePoint : transform;
        transitionController.EnterRoom(destinationRoom, targetEntrance, destinationCameraPoint);

        if (!transitionController.IsTransitioning) return;

        isEntering = true;
        OpenDoor();
    }

    public void ExitRoom()
    {
        if (!isActiveAndEnabled) return;

        if (transitionController == null || destinationRoom == null)
        {
            Debug.LogWarning("RoomEntrance：請指定共用過渡控制器與返回的目的地房間。", this);
            return;
        }

        if (transitionController.IsTransitioning) return;

        transitionController.ExitRoom(destinationRoom, destinationCameraPoint);
    }
}