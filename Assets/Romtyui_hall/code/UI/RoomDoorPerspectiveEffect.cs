using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Image))]
public class RoomDoorPerspectiveEffect : BaseMeshEffect
{
    [Header("單門設定")]
    [SerializeField, Tooltip("勾選時使用左側鉸鏈，取消時使用右側鉸鏈。")]
    private bool hingeOnLeft = true;

    [SerializeField, Range(0f, 150f), Tooltip("門完全推開時的模擬旋轉角度。建議先使用 120。")]
    private float openAngle = 120f;

    [SerializeField, Min(0.1f), Tooltip("模擬透視距離，相對於門板寬度。數值越小，透視感越強。")]
    private float perspectiveDistanceRatio = 1.2f;

    [SerializeField, Range(2, 32), Tooltip("門板網格細分數量，較高可減少貼圖在變形時的拉扯。")]
    private int subdivisions = 16;

    [Header("進入時蓄力")]
    [SerializeField, Range(0f, 8f), Tooltip("蓄力時反向偏轉的角度。只影響進入演出，不影響原本退出動畫。")]
    private float anticipationAngle = 3f;

    [SerializeField, Range(1f, 1.08f), Tooltip("蓄力時門板輕微放大的倍率。")]
    private float anticipationScale = 1.015f;

    private float openAmount;
    private float anticipationAmount;

    public bool HingeOnLeft => hingeOnLeft;

    public void SetOpenAmount(float amount)
    {
        openAmount = Mathf.Clamp01(amount);
        anticipationAmount = 0f;

        if (graphic != null) graphic.SetVerticesDirty();
    }

    public void SetEntrancePose(float amount, float anticipation)
    {
        openAmount = Mathf.Clamp01(amount);
        anticipationAmount = Mathf.Clamp01(anticipation);

        if (graphic != null) graphic.SetVerticesDirty();
    }

    public Rect GetDoorRect()
    {
        return graphic != null ? graphic.GetPixelAdjustedRect() : new Rect();
    }

    public Vector3 ProjectLocalPoint(Vector2 point)
    {
        Rect rect = GetDoorRect();

        if (rect.width <= 0f || rect.height <= 0f) return new Vector3(point.x, point.y, 0f);

        float angle = (Mathf.Clamp(openAngle, 0f, 150f) * openAmount - Mathf.Clamp(anticipationAngle, 0f, 8f) * anticipationAmount) * Mathf.Deg2Rad;
        float cosine = Mathf.Cos(angle);
        float sine = Mathf.Sin(angle);
        float perspectiveDistance = Mathf.Max(0.01f, rect.width * Mathf.Max(0.1f, perspectiveDistanceRatio));
        float hingeX = hingeOnLeft ? rect.xMin : rect.xMax;
        float direction = hingeOnLeft ? 1f : -1f;
        float distanceFromHinge = hingeOnLeft ? point.x - rect.xMin : rect.xMax - point.x;

        float rotatedX = hingeX + direction * distanceFromHinge * cosine;
        float depth = distanceFromHinge * sine;
        float denominator = Mathf.Max(perspectiveDistance * 0.05f, perspectiveDistance + depth);
        float perspectiveScale = perspectiveDistance / denominator;

        float projectedX = rect.center.x + (rotatedX - rect.center.x) * perspectiveScale;
        float projectedY = rect.center.y + (point.y - rect.center.y) * perspectiveScale;

        float scale = Mathf.Lerp(1f, anticipationScale, anticipationAmount);
        projectedX = hingeX + (projectedX - hingeX) * scale;
        projectedY = rect.center.y + (projectedY - rect.center.y) * scale;

        return new Vector3(projectedX, projectedY, 0f);
    }

    public override void ModifyMesh(VertexHelper vertexHelper)
    {
        if (!IsActive() || vertexHelper.currentVertCount == 0) return;

        Image image = graphic as Image;
        if (image == null) return;

        Rect rect = GetDoorRect();
        if (rect.width <= 0f || rect.height <= 0f) return;

        Sprite sprite = image.overrideSprite != null ? image.overrideSprite : image.sprite;
        Vector4 uv = sprite != null ? DataUtility.GetOuterUV(sprite) : new Vector4(0f, 0f, 1f, 1f);
        Color32 vertexColor = graphic.color;

        int segments = Mathf.Clamp(subdivisions, 2, 32);
        int stride = segments + 1;

        vertexHelper.Clear();

        for (int y = 0; y <= segments; y++)
        {
            float v = y / (float)segments;
            float originalY = Mathf.Lerp(rect.yMin, rect.yMax, v);

            for (int x = 0; x <= segments; x++)
            {
                float u = x / (float)segments;
                float originalX = Mathf.Lerp(rect.xMin, rect.xMax, u);

                UIVertex vertex = UIVertex.simpleVert;
                vertex.position = ProjectLocalPoint(new Vector2(originalX, originalY));
                vertex.color = vertexColor;
                vertex.uv0 = new Vector2(Mathf.Lerp(uv.x, uv.z, u), Mathf.Lerp(uv.y, uv.w, v));

                vertexHelper.AddVert(vertex);
            }
        }

        for (int y = 0; y < segments; y++)
        {
            for (int x = 0; x < segments; x++)
            {
                int index = y * stride + x;

                vertexHelper.AddTriangle(index, index + stride, index + stride + 1);
                vertexHelper.AddTriangle(index + stride + 1, index + 1, index);
            }
        }
    }
}