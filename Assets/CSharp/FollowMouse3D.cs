using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 让 3D 物体在相机视野内跟随鼠标/触摸。
/// 只使用屏幕像素坐标做 ScreenToWorldPoint / ScreenPointToRay，
/// 不再经过 UI RectTransform 的局部坐标（那是 2D UI 空间，不能直接赋给世界坐标）。
/// </summary>
public class FollowMouse3D : MonoBehaviour
{
    [Header("相机")]
    [Tooltip("渲染本物体的相机。留空会优先找名字带 Trail 的相机，再退回 Camera.main。")]
    public Camera targetCamera;

    [Header("透视相机")]
    [Tooltip("物体沿相机视线方向距离相机多少米。")]
    public float distanceFromCamera = 10f;

    [Header("正交相机")]
    [Tooltip("物体沿相机前向、距离相机多少个世界单位。必须大于相机近裁剪面，否则会被裁掉。")]
    public float planeZ = 10f;

    [Header("显示拖尾的 UI")]
    [Tooltip("Trail Camera 渲染到 RenderTexture，再由这个 RawImage 显示。拖进来后鼠标坐标会按贴图区域换算。")]
    public RawImage displayRawImage;
    [Tooltip("鼠标移到 RawImage 外面时，是否把坐标限制在贴图边缘。")]
    public bool clampToImage = true;

    private void Awake()
    {
        if (targetCamera == null)
            targetCamera = FindTargetCamera();
    }

    private void Update()
    {
        if (targetCamera == null)
            return;

        Vector2 screenPos = ReadScreenPosition();
        Vector2 viewport = GetViewportPoint(screenPos);

        Vector3 worldPos;
        if (targetCamera.orthographic)
        {
            // 正交相机：按视口的实际世界尺寸换算，不依赖射线打平面。
            // 这能避开「平面正好在相机近裁剪面上 / 射线背离平面」导致完全不动的情况。
            float dist = Mathf.Max(planeZ, targetCamera.nearClipPlane + 0.05f);
            float height = targetCamera.orthographicSize * 2f;
            float width = height * Mathf.Max(targetCamera.aspect, 0.0001f);

            Transform camT = targetCamera.transform;
            Vector3 center = camT.position + camT.forward * dist;

            worldPos = center
                       + camT.right * ((viewport.x - 0.5f) * width)
                       + camT.up * ((viewport.y - 0.5f) * height);
        }
        else
        {
            // 透视相机：沿视线走 distanceFromCamera 米。
            Ray ray = targetCamera.ViewportPointToRay(viewport);
            worldPos = ray.GetPoint(Mathf.Max(distanceFromCamera, targetCamera.nearClipPlane + 0.05f));
        }

        transform.position = worldPos;
    }

    /// <summary>
    /// 屏幕像素坐标 -> 目标相机的 viewport(0..1)。
    /// Trail Camera 渲染到 RenderTexture，不能拿整屏像素直接 ScreenPointToRay，
    /// 必须按显示这张贴图的 RawImage 区域归一化。
    /// </summary>
    private Vector2 GetViewportPoint(Vector2 screenPos)
    {
        if (displayRawImage != null)
        {
            RectTransform rt = displayRawImage.rectTransform;
            Rect rect = rt.rect;
            Canvas canvas = displayRawImage.canvas;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    rt, screenPos, canvas != null ? canvas.worldCamera : null, out Vector2 local))
            {
                Vector2 uv = new Vector2(
                    rect.width > 0.001f ? (local.x - rect.xMin) / rect.width : 0.5f,
                    rect.height > 0.001f ? (local.y - rect.yMin) / rect.height : 0.5f);

                if (clampToImage)
                    uv = new Vector2(Mathf.Clamp01(uv.x), Mathf.Clamp01(uv.y));

                return uv;
            }
        }

        Vector2 fallback = targetCamera.ScreenToViewportPoint(screenPos);
        if (clampToImage)
            fallback = new Vector2(Mathf.Clamp01(fallback.x), Mathf.Clamp01(fallback.y));

        return fallback;
    }

    private static Vector2 ReadScreenPosition()
    {
        if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.isPressed)
            return Touchscreen.current.primaryTouch.position.ReadValue();

        if (Mouse.current != null)
            return Mouse.current.position.ReadValue();

        return Vector2.zero;
    }

    private Camera FindTargetCamera()
    {
        Camera[] cameras = Camera.allCameras;
        for (int i = 0; i < cameras.Length; i++)
        {
            Camera cam = cameras[i];
            if (cam != null && cam.name.IndexOf("Trail", StringComparison.OrdinalIgnoreCase) >= 0)
                return cam;
        }

        if (Camera.main != null)
            return Camera.main;

        return cameras.Length > 0 ? cameras[0] : null;
    }
}
