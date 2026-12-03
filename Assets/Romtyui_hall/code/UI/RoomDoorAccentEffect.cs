using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Image))]
public class RoomDoorAccentEffect : BaseMeshEffect
{
    [Header("跟隨的門板")]
    [SerializeField, Tooltip("原本 SingleDoor 上的 RoomDoorPerspectiveEffect。")]
    private RoomDoorPerspectiveEffect doorEffect;

    [Header("米白外框")]
    [SerializeField, Tooltip("門板外框顏色。")]
    private Color outlineColor = new Color(0.957f, 0.922f, 0.839f, 1f);

    [SerializeField, Min(0f), Tooltip("外框寬度，使用此 Canvas 的 UI 單位。")]
    private float outlineWidth = 10f;

    [Header("黃色速度線")]
    [SerializeField, Tooltip("速度線顏色。")]
    private Color streakColor = new Color(1f, 0.72f, 0.05f, 1f);

    [SerializeField, Range(1, 6), Tooltip("速度線數量。")]
    private int streakCount = 3;

    [SerializeField, Min(0f), Tooltip("速度線長度，使用此 Canvas 的 UI 單位。")]
    private float streakLength = 180f;

    [SerializeField, Min(0f), Tooltip("速度線寬度。")]
    private float streakWidth = 6f;

    private float outlineAmount;
    private float streakAmount;

    public void SetEffect(float outline, float streak)
    {
        outlineAmount = Mathf.Clamp01(outline);
        streakAmount = Mathf.Clamp01(streak);

        if (graphic != null) graphic.SetVerticesDirty();
    }

    private Vector2 ProjectPoint(Vector2 point)
    {
        Vector3 doorLocalPoint = doorEffect.ProjectLocalPoint(point);
        Vector3 worldPoint = doorEffect.transform.TransformPoint(doorLocalPoint);
        Vector3 localPoint = transform.InverseTransformPoint(worldPoint);

        return new Vector2(localPoint.x, localPoint.y);
    }

    public override void ModifyMesh(VertexHelper vertexHelper)
    {
        if (!IsActive()) return;

        vertexHelper.Clear();

        if (doorEffect == null) return;
        if (outlineAmount <= 0f && streakAmount <= 0f) return;

        Rect rect = doorEffect.GetDoorRect();
        if (rect.width <= 0f || rect.height <= 0f) return;

        if (outlineAmount > 0f)
        {
            Vector2 bottomLeft = ProjectPoint(new Vector2(rect.xMin, rect.yMin));
            Vector2 topLeft = ProjectPoint(new Vector2(rect.xMin, rect.yMax));
            Vector2 topRight = ProjectPoint(new Vector2(rect.xMax, rect.yMax));
            Vector2 bottomRight = ProjectPoint(new Vector2(rect.xMax, rect.yMin));

            Color color = outlineColor;
            color.a *= outlineAmount;

            AddLine(vertexHelper, bottomLeft, topLeft, outlineWidth, color);
            AddLine(vertexHelper, topLeft, topRight, outlineWidth, color);
            AddLine(vertexHelper, topRight, bottomRight, outlineWidth, color);
            AddLine(vertexHelper, bottomRight, bottomLeft, outlineWidth, color);
        }

        if (streakAmount > 0f)
        {
            int count = Mathf.Clamp(streakCount, 1, 6);
            float freeEdgeX = doorEffect.HingeOnLeft ? rect.xMax : rect.xMin;
            float direction = doorEffect.HingeOnLeft ? 1f : -1f;

            Color color = streakColor;
            color.a *= streakAmount;

            for (int i = 0; i < count; i++)
            {
                float ratio = count == 1 ? 0.5f : Mathf.Lerp(0.25f, 0.75f, i / (float)(count - 1));
                float y = Mathf.Lerp(rect.yMin, rect.yMax, ratio);
                Vector2 start = ProjectPoint(new Vector2(freeEdgeX, y));

                float length = streakLength * (0.75f + i * 0.15f);
                float tilt = (i - (count - 1) * 0.5f) * 12f;
                Vector2 end = start + new Vector2(direction * length, tilt);

                AddLine(vertexHelper, start, end, streakWidth, color);
            }
        }
    }

    private void AddLine(VertexHelper vertexHelper, Vector2 start, Vector2 end, float width, Color color)
    {
        Vector2 delta = end - start;
        if (delta.sqrMagnitude <= 0.0001f || width <= 0f) return;

        Vector2 normal = new Vector2(-delta.y, delta.x).normalized * width * 0.5f;
        int index = vertexHelper.currentVertCount;

        vertexHelper.AddVert(new Vector3(start.x - normal.x, start.y - normal.y, 0f), color, Vector2.zero);
        vertexHelper.AddVert(new Vector3(start.x + normal.x, start.y + normal.y, 0f), color, Vector2.zero);
        vertexHelper.AddVert(new Vector3(end.x + normal.x, end.y + normal.y, 0f), color, Vector2.zero);
        vertexHelper.AddVert(new Vector3(end.x - normal.x, end.y - normal.y, 0f), color, Vector2.zero);

        vertexHelper.AddTriangle(index, index + 1, index + 2);
        vertexHelper.AddTriangle(index + 2, index + 3, index);
    }
}