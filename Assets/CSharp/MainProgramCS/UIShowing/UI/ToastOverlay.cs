using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 全局 Toast 覆盖层：底部深色胶囊 + 自动消失 + 点胶囊关掉。
///
/// 出场/退场是自定义动画：
/// - RectMask2D 做「从左到右揭开」的裁切（wipe reveal）；
/// - 胶囊本体用 EaseOutBack 做弹性缩放 + 轻微倾斜形变；
/// - 文字额外做一点横向错位跟随，整体更像 HyperOS/科技感的弹出。
///
/// 这里**不做整屏背景模糊**：Unity 的 UI 和画面在同一相机栈里，全屏模糊会把玩家 UI 一起糊掉。
/// 第一次调用时自建 Canvas，DontDestroyOnLoad 跨场景常驻。
/// </summary>
public class ToastOverlay : MonoBehaviour
{
    private const float ReferenceWidth = 1920f;
    private const float ReferenceHeight = 1080f;

    private static readonly Color PillColor = new Color32(0x2B, 0x2B, 0x31, 0xF2);
    private static readonly Color MessageColor = new Color32(0xF3, 0xF0, 0xF8, 0xFF);
    private static readonly Color ErrorAccent = new Color32(0xB9, 0xC3, 0xFF, 0xFF);
    private static readonly Color SuccessAccent = new Color32(0x8E, 0xF8, 0xE7, 0xFF);

    private const float RevealSeconds = 0.36f;
    private const float HideSeconds = 0.22f;
    private const float BottomOffset = 96f;
    private const float MaxTextWidth = 1000f;
    private const float PadH = 44f;
    private const float PadV = 26f;
    private const float TitleGap = 8f;
    private const float PillCornerRadius = 24f;

    public static ToastOverlay Instance { get; private set; }

    private CanvasGroup _group;
    private RectTransform _maskRect;
    private RectMask2D _mask;
    private RectTransform _pill;
    private TMP_Text _titleText;
    private TMP_Text _messageText;

    private float _pillWidth = 200f;
    private float _titleTop;
    private float _messageTop;
    private float _reveal;

    private Coroutine _routine;
    private int _seq;
    private bool _built;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    /// <summary>弹一条提示。[title] 可为空；[isError] 只影响标题颜色。</summary>
    public static void Show(string title, string message, bool isError = true, float holdSeconds = 2.5f)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        ToastOverlay overlay = EnsureInstance();
        overlay.Present(title ?? string.Empty, message, isError, holdSeconds);
    }

    public static void Hide()
    {
        if (Instance != null) Instance.Dismiss();
    }

    private static ToastOverlay EnsureInstance()
    {
        if (Instance != null) return Instance;

        GameObject go = new GameObject("ToastOverlay");
        DontDestroyOnLoad(go);
        return go.AddComponent<ToastOverlay>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        Build();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------------- 构建

    private void Build()
    {
        if (_built) return;
        _built = true;

        Canvas canvas = UiFactory.CreateOverlayCanvas(transform, "Canvas", 32000, ReferenceWidth, ReferenceHeight);

        GameObject rootGo = new GameObject("Root", typeof(RectTransform), typeof(CanvasGroup));
        rootGo.transform.SetParent(canvas.transform, false);
        UiFactory.Stretch((RectTransform)rootGo.transform);

        _group = rootGo.GetComponent<CanvasGroup>();
        _group.alpha = 0f;
        _group.interactable = true;
        _group.blocksRaycasts = true;

        // 裁切容器：wipe reveal 靠动态改 RectMask2D.padding 实现
        GameObject maskGo = new GameObject("PillMask", typeof(RectTransform), typeof(RectMask2D));
        maskGo.transform.SetParent(rootGo.transform, false);

        _maskRect = (RectTransform)maskGo.transform;
        _maskRect.anchorMin = new Vector2(0.5f, 0f);
        _maskRect.anchorMax = new Vector2(0.5f, 0f);
        _maskRect.pivot = new Vector2(0.5f, 0f);
        _maskRect.anchoredPosition = new Vector2(0f, BottomOffset);
        _maskRect.sizeDelta = new Vector2(_pillWidth, 80f);

        _mask = maskGo.GetComponent<RectMask2D>();
        _mask.padding = new Vector4(0f, 0f, _pillWidth, 0f);

        // 胶囊
        GameObject pillGo = new GameObject("Pill", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Shadow));
        pillGo.transform.SetParent(maskGo.transform, false);

        _pill = (RectTransform)pillGo.transform;
        _pill.anchorMin = new Vector2(0.5f, 0f);
        _pill.anchorMax = new Vector2(0.5f, 0f);
        _pill.pivot = new Vector2(0.5f, 0f);
        _pill.anchoredPosition = Vector2.zero;
        _pill.localScale = Vector3.one;

        Image pillImage = pillGo.GetComponent<Image>();
        pillImage.sprite = UiFactory.CreateRoundedSprite(64, (int)PillCornerRadius, "ToastPill");
        pillImage.type = Image.Type.Sliced;
        pillImage.color = PillColor;
        pillImage.raycastTarget = true;

        Shadow shadow = pillGo.GetComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
        shadow.effectDistance = new Vector2(0f, -4f);

        Button button = pillGo.GetComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(Dismiss);

        _titleText = UiFactory.CreateText(pillGo.transform, "Title", 26f, ErrorAccent);
        _messageText = UiFactory.CreateText(pillGo.transform, "Message", 30f, MessageColor);

        pillGo.SetActive(false);
    }

    // ---------------------------------------------------------------- 展示

    private void Present(string title, string message, bool isError, float holdSeconds)
    {
        if (!_built) Build();

        _titleText.color = isError ? ErrorAccent : SuccessAccent;

        _pill.gameObject.SetActive(true);
        _group.blocksRaycasts = true;

        LayoutPill(title, message);

        _seq++;
        if (_routine != null) StopCoroutine(_routine);
        _routine = StartCoroutine(ShowRoutine(Mathf.Max(0.6f, holdSeconds), _seq));
    }

    private void LayoutPill(string title, string message)
    {
        bool hasTitle = !string.IsNullOrEmpty(title);
        _titleText.gameObject.SetActive(hasTitle);

        _messageText.text = message;
        float messageWidth = UiFactory.MeasureWidth(_messageText, MaxTextWidth);
        float messageHeight = Mathf.Ceil(_messageText.preferredHeight);

        float titleWidth = 0f;
        float titleHeight = 0f;
        if (hasTitle)
        {
            _titleText.text = title;
            titleWidth = UiFactory.MeasureWidth(_titleText, MaxTextWidth);
            titleHeight = Mathf.Ceil(_titleText.preferredHeight);
        }

        float contentWidth = Mathf.Max(messageWidth, titleWidth);
        float contentHeight = messageHeight + (hasTitle ? titleHeight + TitleGap : 0f);

        _pillWidth = contentWidth + PadH * 2f;
        _pill.sizeDelta = new Vector2(_pillWidth, contentHeight + PadV * 2f);
        _maskRect.sizeDelta = _pill.sizeDelta;

        if (hasTitle)
        {
            _titleTop = -PadV;
            PlaceText(_titleText, titleWidth, titleHeight, _titleTop);
        }

        _messageTop = -(PadV + (hasTitle ? titleHeight + TitleGap : 0f));
        PlaceText(_messageText, messageWidth, messageHeight, _messageTop);
    }

    private static void PlaceText(TMP_Text text, float width, float height, float topOffset)
    {
        RectTransform rect = text.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 1f);
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(0f, topOffset);
    }

    // ---------------------------------------------------------------- 动画

    private IEnumerator ShowRoutine(float holdSeconds, int seq)
    {
        _reveal = 0f;
        ApplyVisual();

        yield return AnimateReveal(0f, 1f, RevealSeconds);
        if (seq != _seq) yield break;

        yield return new WaitForSecondsRealtime(holdSeconds);
        if (seq != _seq) yield break;

        yield return AnimateReveal(_reveal, 0f, HideSeconds);
        if (seq != _seq) yield break;

        Finish();
    }

    private IEnumerator AnimateReveal(float from, float to, float duration)
    {
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            _reveal = Mathf.Lerp(from, to, t);
            ApplyVisual();
            yield return null;
        }

        _reveal = to;
        ApplyVisual();
    }

    private IEnumerator HideRoutine()
    {
        yield return AnimateReveal(_reveal, 0f, HideSeconds);
        Finish();
    }

    private void Finish()
    {
        _reveal = 0f;
        ApplyVisual();
        if (_pill != null) _pill.gameObject.SetActive(false);
        _group.blocksRaycasts = false;
        _routine = null;
    }

    private void ApplyVisual()
    {
        float reveal = Mathf.Clamp01(_reveal);
        float smooth = Mathf.SmoothStep(0f, 1f, reveal);
        float back = EaseOutBack(reveal);

        _group.alpha = Mathf.Clamp01(reveal * 3.5f);

        // 从右往左揭开胶囊
        _mask.padding = new Vector4(0f, 0f, _pillWidth * (1f - smooth), 0f);

        // 弹性缩放 + 轻微倾斜（形变）
        float scaleX = Mathf.Lerp(0.86f, 1f, back);
        float scaleY = Mathf.Lerp(0.92f, 1f, back);
        _pill.localScale = new Vector3(scaleX, scaleY, 1f);
        _pill.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(-2.5f, 0f, smooth));

        // 文字跟着做一个很短的横向滑入
        float slide = (1f - smooth) * 18f;
        if (_titleText != null && _titleText.gameObject.activeSelf)
        {
            _titleText.rectTransform.anchoredPosition = new Vector2(slide, _titleTop);
        }
        if (_messageText != null)
        {
            _messageText.rectTransform.anchoredPosition = new Vector2(slide, _messageTop);
        }
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    private void Dismiss()
    {
        _seq++;
        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }

        if (!_built || _pill == null) return;
        _routine = StartCoroutine(HideRoutine());
    }
}
