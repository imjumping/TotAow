using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 运行时搭 uGUI 用的小工具：圆角九宫格 Sprite、TMP 文本、整屏 Canvas。
/// 提示层（ToastOverlay）和主场景的备份按钮（BackupActionsPanel）共用，保证两边长得一样。
/// </summary>
public static class UiFactory
{
    /// <summary>生成一张圆角矩形 Sprite（九宫格，border = radius），运行时用，不依赖项目贴图。</summary>
    public static Sprite CreateRoundedSprite(int size, int radius, string name = "RoundedRect")
    {
        radius = Mathf.Clamp(radius, 1, size / 2);

        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            name = name
        };

        Color32[] pixels = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        float inner = half - radius;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x - half) - inner);
                float dy = Mathf.Max(0f, Mathf.Abs(y - half) - inner);
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(radius - distance + 0.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);

        return Sprite.Create(
            texture,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(radius, radius, radius, radius));
    }

    /// <summary>建一个只读的 TMP 文本（默认字体 + TMP Settings 里的中文回退字体）。</summary>
    public static TMP_Text CreateText(
        Transform parent,
        string name,
        float fontSize,
        Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);

        TextMeshProUGUI text = go.GetComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        text.text = string.Empty;
        return text;
    }

    /// <summary>建一个 ScreenSpaceOverlay 的 Canvas（带缩放与射线检测）。</summary>
    public static Canvas CreateOverlayCanvas(
        Transform parent,
        string name,
        int sortingOrder,
        float referenceWidth = 1920f,
        float referenceHeight = 1080f)
    {
        GameObject go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(parent, false);

        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        CanvasScaler scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(referenceWidth, referenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        return canvas;
    }

    /// <summary>铺满父节点。</summary>
    public static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.localScale = Vector3.one;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
    }

    /// <summary>按文本内容测宽（临时把宽度放到 maxWidth 排版一次，测完还原原来的尺寸设置）。</summary>
    public static float MeasureWidth(TMP_Text text, float maxWidth)
    {
        if (text == null) return 0f;

        RectTransform rect = text.rectTransform;
        Vector2 savedSize = rect.sizeDelta;

        rect.sizeDelta = new Vector2(maxWidth, rect.sizeDelta.y);
        text.ForceMeshUpdate();

        float width = Mathf.Ceil(Mathf.Clamp(text.preferredWidth, 1f, maxWidth));

        // 还原：拉伸锚点的文本 sizeDelta 是用来表达内边距的，不能留着测量时的宽度
        rect.sizeDelta = savedSize;
        return width;
    }
}
