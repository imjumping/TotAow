using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 主场景里的「云端文件」面板：列表 / 刷新 / 下载 / 删除。
///
/// 和备份按钮一样在运行时自建 uGUI，不依赖预制体；sortingOrder 31500
/// 介于备份按钮（31000）和提示层（32000）之间。
/// </summary>
[DisallowMultipleComponent]
public class CloudBrowserPanel : MonoBehaviour
{
    private const int SortingOrder = 31500;
    private const float ReferenceWidth = 1920f;
    private const float ReferenceHeight = 1080f;
    private const float PanelWidth = 1180f;
    private const float PanelHeight = 820f;
    private const float RowHeight = 96f;

    private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.62f);
    private static readonly Color PanelColor = new Color32(0x1A, 0x1C, 0x23, 0xFA);
    private static readonly Color RowColor = new Color32(0x26, 0x29, 0x33, 0xFF);
    private static readonly Color TitleColor = new Color32(0xF2, 0xF3, 0xF8, 0xFF);
    private static readonly Color MetaColor = new Color32(0xA9, 0xAE, 0xBC, 0xFF);
    private static readonly Color AccentColor = new Color32(0xB9, 0xC3, 0xFF, 0xFF);
    private static readonly Color DangerColor = new Color32(0xFF, 0x9A, 0x9A, 0xFF);

    private static CloudBrowserPanel _instance;
    public static bool IsOpen { get; private set; }

    private CanvasGroup _group;
    private RectTransform _content;
    private TMP_Text _status;
    private Sprite _roundSprite;
    private readonly List<GameObject> _rows = new List<GameObject>();

    private bool _built;
    private bool _loading;
    private string _pendingDelete;
    private TMP_Text _pendingDeleteLabel;
    private Coroutine _resetPending;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _instance = null;
        IsOpen = false;
    }

    public static void Show()
    {
        Ensure().SetVisible(true);
    }

    public static void Hide()
    {
        if (_instance != null) _instance.SetVisible(false);
    }

    private static CloudBrowserPanel Ensure()
    {
        if (_instance != null) return _instance;

        GameObject go = new GameObject("CloudBrowserPanel");
        DontDestroyOnLoad(go);
        return go.AddComponent<CloudBrowserPanel>();
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;
        Build();
    }

    private void OnDestroy()
    {
        if (_instance == this) _instance = null;
        IsOpen = false;
    }

    // ---------------------------------------------------------------- 构建

    private void Build()
    {
        if (_built) return;
        _built = true;

        Canvas canvas = UiFactory.CreateOverlayCanvas(transform, "Canvas", SortingOrder, ReferenceWidth, ReferenceHeight);

        GameObject rootGo = new GameObject("Root", typeof(RectTransform), typeof(CanvasGroup));
        rootGo.transform.SetParent(canvas.transform, false);
        UiFactory.Stretch((RectTransform)rootGo.transform);

        _group = rootGo.GetComponent<CanvasGroup>();
        _group.alpha = 0f;
        _group.blocksRaycasts = false;
        _group.interactable = false;

        _roundSprite = UiFactory.CreateRoundedSprite(64, 22, "CloudPanelRound");

        // 半透明遮罩，点空白处关闭
        GameObject dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image), typeof(Button));
        dimGo.transform.SetParent(rootGo.transform, false);
        UiFactory.Stretch((RectTransform)dimGo.transform);

        Image dim = dimGo.GetComponent<Image>();
        dim.color = DimColor;
        dim.raycastTarget = true;

        Button dimButton = dimGo.GetComponent<Button>();
        dimButton.transition = Selectable.Transition.None;
        dimButton.onClick.AddListener(() => SetVisible(false));

        // 面板
        GameObject panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(rootGo.transform, false);

        RectTransform panel = (RectTransform)panelGo.transform;
        panel.anchorMin = new Vector2(0.5f, 0.5f);
        panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        panel.anchoredPosition = Vector2.zero;

        Image panelImage = panelGo.GetComponent<Image>();
        panelImage.sprite = _roundSprite;
        panelImage.type = Image.Type.Sliced;
        panelImage.color = PanelColor;
        panelImage.raycastTarget = true;

        TMP_Text title = UiFactory.CreateText(panel, "Title", 34f, TitleColor, TextAlignmentOptions.Left);
        title.text = "云端文件";
        RectTransform titleRect = title.rectTransform;
        titleRect.anchorMin = new Vector2(0f, 1f);
        titleRect.anchorMax = new Vector2(0f, 1f);
        titleRect.pivot = new Vector2(0f, 1f);
        titleRect.sizeDelta = new Vector2(400f, 48f);
        titleRect.anchoredPosition = new Vector2(32f, -26f);

        _status = UiFactory.CreateText(panel, "Status", 20f, MetaColor, TextAlignmentOptions.Left);
        RectTransform statusRect = _status.rectTransform;
        statusRect.anchorMin = new Vector2(0f, 0f);
        statusRect.anchorMax = new Vector2(1f, 0f);
        statusRect.pivot = new Vector2(0.5f, 0f);
        statusRect.offsetMin = new Vector2(32f, 16f);
        statusRect.offsetMax = new Vector2(-32f, 46f);

        CreateButton(
            panel,
            "刷新",
            new Color32(0x33, 0x37, 0x44, 0xFF),
            new Vector2(104f, 50f),
            new Vector2(-150f, -20f),
            Refresh);

        Button close = CreateButton(
            panel,
            "×",
            new Color32(0x33, 0x37, 0x44, 0xFF),
            new Vector2(52f, 50f),
            new Vector2(-20f, -20f),
            () => SetVisible(false));
        close.GetComponentInChildren<TMP_Text>().fontSize = 30f;

        BuildList(panel);
    }

    private void BuildList(RectTransform panel)
    {
        GameObject scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
        scrollGo.transform.SetParent(panel, false);

        RectTransform scrollRect = (RectTransform)scrollGo.transform;
        scrollRect.anchorMin = Vector2.zero;
        scrollRect.anchorMax = Vector2.one;
        scrollRect.offsetMin = new Vector2(24f, 52f);
        scrollRect.offsetMax = new Vector2(-24f, -92f);

        GameObject viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(scrollGo.transform, false);
        RectTransform viewport = (RectTransform)viewportGo.transform;
        UiFactory.Stretch(viewport);

        GameObject contentGo = new GameObject(
            "Content",
            typeof(RectTransform),
            typeof(VerticalLayoutGroup),
            typeof(ContentSizeFitter));
        contentGo.transform.SetParent(viewportGo.transform, false);

        _content = (RectTransform)contentGo.transform;
        _content.anchorMin = new Vector2(0f, 1f);
        _content.anchorMax = new Vector2(1f, 1f);
        _content.pivot = new Vector2(0.5f, 1f);
        _content.sizeDelta = new Vector2(0f, 0f);
        _content.anchoredPosition = Vector2.zero;

        VerticalLayoutGroup layout = contentGo.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 10f;
        layout.padding = new RectOffset(0, 0, 0, 8);
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        ContentSizeFitter fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scroll = scrollGo.GetComponent<ScrollRect>();
        scroll.content = _content;
        scroll.viewport = viewport;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 60f;
        scroll.inertia = true;
    }

    private Button CreateButton(
        Transform parent,
        string label,
        Color background,
        Vector2 size,
        Vector2 position,
        UnityEngine.Events.UnityAction onClick)
    {
        GameObject go = new GameObject("Button_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);

        RectTransform rect = (RectTransform)go.transform;
        rect.anchorMin = new Vector2(1f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(1f, 1f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;

        Image image = go.GetComponent<Image>();
        image.sprite = _roundSprite;
        image.type = Image.Type.Sliced;
        image.color = background;
        image.raycastTarget = true;

        Button button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.ColorTint;

        ColorBlock colors = button.colors;
        colors.normalColor = new Color(0.84f, 0.84f, 0.88f, 1f);
        colors.highlightedColor = Color.white;
        colors.pressedColor = new Color(0.7f, 0.7f, 0.76f, 1f);
        colors.selectedColor = new Color(0.84f, 0.84f, 0.88f, 1f);
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(onClick);

        TMP_Text text = UiFactory.CreateText(go.transform, "Label", 24f, TitleColor);
        text.text = label;
        UiFactory.Stretch(text.rectTransform);

        return button;
    }

    // ---------------------------------------------------------------- 显示

    private void SetVisible(bool visible)
    {
        if (!_built) Build();

        IsOpen = visible;
        _group.alpha = visible ? 1f : 0f;
        _group.blocksRaycasts = visible;
        _group.interactable = visible;

        if (visible)
        {
            Refresh();
        }
        else
        {
            _pendingDelete = null;
        }
    }

    private void Update()
    {
        if (!IsOpen) return;

        // 项目用的是新版 Input System（com.unity.inputsystem），不再走 UnityEngine.Input
#if ENABLE_INPUT_SYSTEM
        var keyboard = UnityEngine.InputSystem.Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) SetVisible(false);
#else
        if (Input.GetKeyDown(KeyCode.Escape)) SetVisible(false);
#endif
    }

    private void Refresh()
    {
        if (_loading) return;

        _loading = true;
        _status.text = "正在读取云端清单…";
        ClearRows();

        CloudApi.FetchFiles(
            files =>
            {
                _loading = false;
                Rebuild(files);
            },
            error =>
            {
                _loading = false;
                _status.text = error;
                UIToast.Show("拉取云端清单失败", error, UIToast.NetworkHold);
            });
    }

    private void Rebuild(RemoteFileDto[] files)
    {
        ClearRows();

        _status.text = files == null || files.Length == 0
            ? "云端还没有文件"
            : $"共 {files.Length} 个文件 · 照片/视频/音乐会自动存到对应的 totaowbackups 目录";

        if (files == null || files.Length == 0)
        {
            TMP_Text empty = UiFactory.CreateText(_content, "Empty", 26f, MetaColor);
            empty.text = "先在主场景里备份一些内容，再回来看看";
            LayoutElement element = empty.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 80f;
            element.minHeight = 80f;
            _rows.Add(empty.gameObject);
            return;
        }

        for (int i = 0; i < files.Length; i++) AddRow(files[i]);
    }

    private void ClearRows()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i] != null) Destroy(_rows[i]);
        }
        _rows.Clear();
    }

    private void AddRow(RemoteFileDto file)
    {
        GameObject rowGo = new GameObject(
            "Row",
            typeof(RectTransform),
            typeof(Image),
            typeof(Button),
            typeof(LayoutElement));
        rowGo.transform.SetParent(_content, false);

        LayoutElement layout = rowGo.GetComponent<LayoutElement>();
        layout.preferredHeight = RowHeight;
        layout.minHeight = RowHeight;

        Image background = rowGo.GetComponent<Image>();
        background.sprite = _roundSprite;
        background.type = Image.Type.Sliced;
        background.color = RowColor;
        background.raycastTarget = true;

        Button button = rowGo.GetComponent<Button>();
        button.targetGraphic = background;
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(() => Download(file));

        TMP_Text name = UiFactory.CreateText(rowGo.transform, "Name", 25f, TitleColor, TextAlignmentOptions.MidlineLeft);
        name.text = file.name;
        name.overflowMode = TextOverflowModes.Ellipsis;
        RectTransform nameRect = name.rectTransform;
        nameRect.anchorMin = new Vector2(0f, 1f);
        nameRect.anchorMax = new Vector2(1f, 1f);
        nameRect.pivot = new Vector2(0f, 1f);
        nameRect.offsetMin = new Vector2(24f, -50f);
        nameRect.offsetMax = new Vector2(-220f, -10f);

        TMP_Text meta = UiFactory.CreateText(rowGo.transform, "Meta", 19f, MetaColor, TextAlignmentOptions.MidlineLeft);
        meta.text = $"{FormatSize(file.sizeBytes)} · {file.KindLabel}" +
            (string.IsNullOrEmpty(file.origin) ? string.Empty : " · " + file.origin);
        meta.overflowMode = TextOverflowModes.Ellipsis;
        RectTransform metaRect = meta.rectTransform;
        metaRect.anchorMin = new Vector2(0f, 1f);
        metaRect.anchorMax = new Vector2(1f, 1f);
        metaRect.pivot = new Vector2(0f, 1f);
        metaRect.offsetMin = new Vector2(24f, -86f);
        metaRect.offsetMax = new Vector2(-220f, -52f);

        // 下载
        GameObject downloadGo = new GameObject("Download", typeof(RectTransform), typeof(Image), typeof(Button));
        downloadGo.transform.SetParent(rowGo.transform, false);
        RectTransform downloadRect = (RectTransform)downloadGo.transform;
        downloadRect.anchorMin = new Vector2(1f, 0.5f);
        downloadRect.anchorMax = new Vector2(1f, 0.5f);
        downloadRect.pivot = new Vector2(1f, 0.5f);
        downloadRect.sizeDelta = new Vector2(96f, 46f);
        downloadRect.anchoredPosition = new Vector2(-96f, 0f);

        Image downloadImage = downloadGo.GetComponent<Image>();
        downloadImage.sprite = _roundSprite;
        downloadImage.type = Image.Type.Sliced;
        downloadImage.color = new Color32(0x2F, 0x3B, 0x58, 0xFF);

        Button downloadButton = downloadGo.GetComponent<Button>();
        downloadButton.targetGraphic = downloadImage;
        downloadButton.transition = Selectable.Transition.ColorTint;
        ColorBlock downloadColors = downloadButton.colors;
        downloadColors.normalColor = new Color(0.84f, 0.84f, 0.88f, 1f);
        downloadColors.highlightedColor = Color.white;
        downloadColors.pressedColor = new Color(0.7f, 0.7f, 0.76f, 1f);
        downloadColors.selectedColor = new Color(0.84f, 0.84f, 0.88f, 1f);
        downloadButton.colors = downloadColors;
        downloadButton.onClick.AddListener(() => Download(file));

        TMP_Text downloadText = UiFactory.CreateText(downloadGo.transform, "Label", 22f, AccentColor);
        downloadText.text = file.IsArchive ? "还原" : "拉取";
        UiFactory.Stretch(downloadText.rectTransform);

        // 删除（点一次变「确认」，再点才真删）
        GameObject deleteGo = new GameObject("Delete", typeof(RectTransform), typeof(Image), typeof(Button));
        deleteGo.transform.SetParent(rowGo.transform, false);
        RectTransform deleteRect = (RectTransform)deleteGo.transform;
        deleteRect.anchorMin = new Vector2(1f, 0.5f);
        deleteRect.anchorMax = new Vector2(1f, 0.5f);
        deleteRect.pivot = new Vector2(1f, 0.5f);
        deleteRect.sizeDelta = new Vector2(56f, 46f);
        deleteRect.anchoredPosition = new Vector2(-20f, 0f);

        Image deleteImage = deleteGo.GetComponent<Image>();
        deleteImage.sprite = _roundSprite;
        deleteImage.type = Image.Type.Sliced;
        deleteImage.color = new Color32(0x3A, 0x2A, 0x2E, 0xFF);

        Button deleteButton = deleteGo.GetComponent<Button>();
        deleteButton.targetGraphic = deleteImage;
        deleteButton.transition = Selectable.Transition.None;

        TMP_Text deleteText = UiFactory.CreateText(deleteGo.transform, "Label", 21f, DangerColor);
        deleteText.text = "删";
        UiFactory.Stretch(deleteText.rectTransform);

        deleteButton.onClick.AddListener(() => OnDelete(file, deleteText));

        _rows.Add(rowGo);
    }

    // ---------------------------------------------------------------- 行为

    private void Download(RemoteFileDto file)
    {
        if (file == null) return;

        if (file.IsArchive)
        {
            // 选目录是异步的（Android 上要等 SAF 的 Activity 结果）
            BackupPickerService.PickFolderAsync("选择还原到的文件夹", customDir =>
            {
                if (string.IsNullOrEmpty(customDir)) return;
                DoRestore(file, customDir);
            });
            return;
        }

        DoRestore(file, null);
    }

    private void DoRestore(RemoteFileDto file, string customDir)
    {
        _status.text = "正在下载 " + file.name + "…";
        CloudRestoreService.Restore(file, customDir, (ok, message) =>
        {
            _status.text = message;
            if (ok)
            {
                UIToast.Show("拉取完成", message, false, 2.8f);
            }
            else
            {
                UIToast.Show("拉取失败", message, true, UIToast.NetworkHold);
            }
        });
    }

    private void OnDelete(RemoteFileDto file, TMP_Text label)
    {
        if (_pendingDelete != file.remoteId)
        {
            _pendingDelete = file.remoteId;
            _pendingDeleteLabel = label;
            label.text = "确认";
            label.fontSize = 18f;

            if (_resetPending != null) StopCoroutine(_resetPending);
            _resetPending = StartCoroutine(ResetPending());
            return;
        }

        _pendingDelete = null;
        if (_resetPending != null) StopCoroutine(_resetPending);
        _status.text = "正在删除 " + file.name + "…";

        CloudApi.Delete(file.remoteId, (ok, error) =>
        {
            if (ok)
            {
                _status.text = "已删除 " + file.name;
                UIToast.Show("已删除", file.name, false, 2.4f);
                Refresh();
            }
            else
            {
                _status.text = error;
                UIToast.Show("删除失败", error ?? "未知错误", true, UIToast.NetworkHold);
            }
        });
    }

    private IEnumerator ResetPending()
    {
        yield return new WaitForSecondsRealtime(2.5f);

        if (_pendingDeleteLabel != null)
        {
            _pendingDeleteLabel.text = "删";
            _pendingDeleteLabel.fontSize = 21f;
        }
        _pendingDelete = null;
        _pendingDeleteLabel = null;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024f).ToString("0.0") + " KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / 1024f / 1024f).ToString("0.0") + " MB";
        return (bytes / 1024f / 1024f / 1024f).ToString("0.00") + " GB";
    }
}
