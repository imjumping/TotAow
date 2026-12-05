using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 主场景（MainActivity）里的备份入口：照片 / 视频 / 文件 / 文件夹。
///
/// 行为与 native 版一致：
/// - 点一下 → 打开系统选择器 → 选中的东西进「待上传」清单；
/// - 选完立刻尝试上传（<see cref="CloudApi.RequestUploadTicket"/>），接口没写就弹模糊提示；
/// - 三个时候自动隐藏：相机可移动（<see cref="Transforming.IsCamCanMove"/>）、设置面板打开、
///   大型 Toast（<see cref="ToastMgr"/>）打开；选文件的过程中也暂时收起。
///
/// 界面在运行时创建（和 ToastOverlay 用同一套 UiFactory），不需要在场景里摆按钮，
/// 颜色 / 尺寸都在下面的常量里改。
/// </summary>
[DisallowMultipleComponent]
public class BackupActionsPanel : MonoBehaviour
{
    private const int SortingOrder = 31000;
    private const float ReferenceWidth = 1920f;
    private const float ReferenceHeight = 1080f;
    private const float FadeSeconds = 0.16f;
    private const float ChipHeight = 62f;
    private const float ChipGap = 12f;
    private const float ChipPadH = 30f;
    private const float MinChipWidth = 132f;
    private const float BottomOffset = 52f;
    private const float CornerRadius = 18f;

    private static readonly Color ChipColor = new Color32(0x2A, 0x2A, 0x34, 0xF2);
    private static readonly Color ChipTextColor = new Color32(0xE8, 0xE5, 0xEF, 0xFF);
    private static readonly Color CounterColor = new Color32(0xB9, 0xC3, 0xFF, 0xFF);

    private static readonly (string label, BackupPickKind kind)[] Entries =
    {
        ("照片", BackupPickKind.Photos),
        ("视频", BackupPickKind.Videos),
        ("文件", BackupPickKind.Files),
        ("文件夹", BackupPickKind.Folder)
    };

    private readonly List<RectTransform> _chipRects = new List<RectTransform>();
    private readonly List<TMP_Text> _chipTexts = new List<TMP_Text>();

    private CanvasGroup _group;
    private RectTransform _row;
    private TMP_Text _counter;
    private Sprite _chipSprite;

    private float _alpha;
    private bool _built;
    private bool _picking;
    private bool _uploading;
    private string _progressText = string.Empty;

    private void Start()
    {
        Build();
        BackupUploadQueue.Changed += OnQueueChanged;
        RefreshLayout();
    }

    private void OnDestroy()
    {
        BackupUploadQueue.Changed -= OnQueueChanged;
    }

    private void OnQueueChanged()
    {
        RefreshLayout();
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

        GameObject rowGo = new GameObject("Chips", typeof(RectTransform));
        rowGo.transform.SetParent(rootGo.transform, false);

        _row = (RectTransform)rowGo.transform;
        _row.anchorMin = new Vector2(0.5f, 0f);
        _row.anchorMax = new Vector2(0.5f, 0f);
        _row.pivot = new Vector2(0.5f, 0f);
        _row.anchoredPosition = new Vector2(0f, BottomOffset);

        _chipSprite = UiFactory.CreateRoundedSprite(64, (int)CornerRadius, "BackupChip");

        for (int i = 0; i < Entries.Length; i++)
        {
            int index = i;
            CreateChip(Entries[index].label, () => OnChipClicked(Entries[index].kind));
        }

        CreateChip("云端", CloudBrowserPanel.Show);

        _counter = UiFactory.CreateText(rowGo.transform, "Counter", 24f, CounterColor, TextAlignmentOptions.Left);
        _counter.gameObject.SetActive(false);
    }

    private void CreateChip(string label, Action onClick)
    {
        GameObject chipGo = new GameObject($"Chip_{label}", typeof(RectTransform), typeof(Image), typeof(Button));
        chipGo.transform.SetParent(_row, false);

        RectTransform rect = (RectTransform)chipGo.transform;
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(MinChipWidth, ChipHeight);
        rect.anchoredPosition = Vector2.zero;
        rect.localScale = Vector3.one;

        Image image = chipGo.GetComponent<Image>();
        image.sprite = _chipSprite;
        image.type = Image.Type.Sliced;
        // 顶点色会被钳到 0~1，所以「悬停变亮」用反过来的做法：
        // 贴图本身给偏亮的基础色，normal 时压暗一点，highlighted 回到 1.0
        image.color = ChipColor;
        image.raycastTarget = true;

        Button button = chipGo.GetComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.ColorTint;

        ColorBlock colors = button.colors;
        colors.normalColor = new Color(0.82f, 0.82f, 0.86f, 1f);
        colors.highlightedColor = Color.white;
        colors.pressedColor = new Color(0.66f, 0.66f, 0.72f, 1f);
        colors.selectedColor = new Color(0.82f, 0.82f, 0.86f, 1f);
        colors.disabledColor = new Color(1f, 1f, 1f, 0.4f);
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        button.onClick.AddListener(() => onClick());

        TMP_Text text = UiFactory.CreateText(chipGo.transform, "Label", 26f, ChipTextColor);
        text.text = label;

        RectTransform textRect = text.rectTransform;
        UiFactory.Stretch(textRect);
        textRect.offsetMin = new Vector2(ChipPadH, 0f);
        textRect.offsetMax = new Vector2(-ChipPadH, 0f);

        _chipRects.Add(rect);
        _chipTexts.Add(text);
    }

    private void RefreshLayout()
    {
        if (!_built) return;

        float x = 0f;
        for (int i = 0; i < _chipRects.Count; i++)
        {
            float width = Mathf.Max(MinChipWidth, UiFactory.MeasureWidth(_chipTexts[i], 400f) + ChipPadH * 2f);
            _chipRects[i].sizeDelta = new Vector2(width, ChipHeight);
            _chipRects[i].anchoredPosition = new Vector2(x, 0f);
            x += width + ChipGap;
        }

        bool showCounter = BackupUploadQueue.Count > 0 || _uploading;
        if (_counter != null)
        {
            _counter.gameObject.SetActive(showCounter);
            if (showCounter)
            {
                _counter.text = _uploading
                    ? (string.IsNullOrEmpty(_progressText) ? "正在上传…" : _progressText)
                    : BackupUploadQueue.PendingCount > 0
                        ? $"待上传 {BackupUploadQueue.PendingCount} 项"
                        : $"已完成 {BackupUploadQueue.Count} 项";
                float counterWidth = UiFactory.MeasureWidth(_counter, 400f);

                RectTransform counterRect = _counter.rectTransform;
                counterRect.anchorMin = new Vector2(0f, 0.5f);
                counterRect.anchorMax = new Vector2(0f, 0.5f);
                counterRect.pivot = new Vector2(0f, 0.5f);
                counterRect.sizeDelta = new Vector2(counterWidth, ChipHeight);
                counterRect.anchoredPosition = new Vector2(x + 8f, 0f);
                x += counterWidth + 8f;
            }
        }

        _row.sizeDelta = new Vector2(Mathf.Max(0f, x), ChipHeight);
    }

    // ---------------------------------------------------------------- 交互

    private void OnChipClicked(BackupPickKind kind)
    {
        if (_picking || _uploading) return;
        _picking = true;

        // Android 上系统选择器是异步的，_picking 要保持到用户选完/取消，
        // 期间面板继续隐藏，免得选择器打开时还能点到底下的按钮。
        BackupPickerService.PickAsync(kind, picked =>
        {
            _picking = false;
            if (picked == null || picked.Count == 0) return;

            BackupUploadQueue.AddRange(picked);
            StartCoroutine(UploadPending());
        });
    }

    /// <summary>把清单里还没上传的项依次推上去；文件夹会先展开成文件。</summary>
    private IEnumerator UploadPending()
    {
        if (_uploading) yield break;

        List<PickedItem> pending = BackupUploadQueue.SnapshotPending();
        if (pending.Count == 0)
        {
            UIToast.Show("清单还是空的", "先选照片、视频、文件或文件夹");
            yield break;
        }

        _uploading = true;
        _progressText = "正在登录…";
        RefreshLayout();

        // 没 token 就先用配置里的账号自动登一次
        bool tokenReady = false;
        bool tokenOk = false;
        string tokenMessage = null;
        CloudApi.EnsureToken((ok, message) =>
        {
            tokenOk = ok;
            tokenMessage = message;
            tokenReady = true;
        });
        while (!tokenReady) yield return null;

        if (!tokenOk)
        {
            _uploading = false;
            _progressText = string.Empty;
            RefreshLayout();
            UIToast.Show("还没登录云端", tokenMessage ?? "先在登录页连一次服务器");
            yield break;
        }

        int totalFiles = 0;
        for (int i = 0; i < pending.Count; i++) totalFiles += Expand(pending[i]).Count;
        int doneFiles = 0;
        int failedItems = 0;
        string firstError = null;

        for (int i = 0; i < pending.Count; i++)
        {
            PickedItem item = pending[i];
            List<PickedItem> files = Expand(item);

            if (files.Count == 0)
            {
                failedItems++;
                BackupUploadQueue.MarkFailed(item, "文件夹里没有文件");
                continue;
            }

            bool allOk = true;
            for (int f = 0; f < files.Count; f++)
            {
                PickedItem file = files[f];
                _progressText = $"上传中 {doneFiles + 1}/{totalFiles}";
                RefreshLayout();

                UploadOutcome outcome = null;
                CloudApi.Upload(file, result => outcome = result);
                while (outcome == null) yield return null;

                doneFiles++;
                if (!outcome.ok)
                {
                    allOk = false;
                    firstError ??= outcome.message;
                    Debug.LogWarning($"[Backup] 上传失败 {file.path}：{outcome.message}");
                }
            }

            if (allOk)
            {
                BackupUploadQueue.MarkUploaded(item);
            }
            else
            {
                failedItems++;
                BackupUploadQueue.MarkFailed(item, firstError);
            }
        }

        _uploading = false;
        _progressText = string.Empty;
        RefreshLayout();

        if (failedItems == 0)
        {
            UIToast.Show("备份完成", $"共 {totalFiles} 个文件已上传", UIToast.DefaultHold);
        }
        else
        {
            UIToast.Show("部分上传失败", $"{failedItems} 项失败：{firstError}", UIToast.NetworkHold);
        }
    }

    /// <summary>文件夹展开成单个文件；普通文件原样返回。</summary>
    private static List<PickedItem> Expand(PickedItem item)
    {
        List<PickedItem> files = new List<PickedItem>();
        if (item == null) return files;

        if (item.kind != BackupPickKind.Folder)
        {
            files.Add(item);
            return files;
        }

        try
        {
            if (!Directory.Exists(item.path))
            {
                Debug.LogWarning("[Backup] 文件夹不存在：" + item.path);
                return files;
            }

            string[] paths = Directory.GetFiles(item.path, "*", SearchOption.AllDirectories);
            for (int i = 0; i < paths.Length; i++)
            {
                FileInfo info = new FileInfo(paths[i]);
                files.Add(new PickedItem
                {
                    path = paths[i],
                    name = info.Name,
                    sizeBytes = info.Length,
                    kind = BackupPickKind.Files
                });
            }
        }
        catch (Exception error)
        {
            Debug.LogWarning("[Backup] 展开文件夹失败：" + error.Message);
        }

        return files;
    }

    // ---------------------------------------------------------------- 显隐

    private void Update()
    {
        if (!_built) return;

        bool canMove = Transforming.Instance != null && Transforming.Instance.IsCamCanMove;
        bool settingsOpen = SettingsShower.Instance != null && SettingsShower.Instance.isOpenSettings;
        bool bigToastOpen = ToastMgr.Instance != null && ToastMgr.Instance.IsOpen;
        bool cloudOpen = CloudBrowserPanel.IsOpen;

        bool show = !(canMove || settingsOpen || bigToastOpen || cloudOpen || _picking);

        float target = show ? 1f : 0f;
        if (!Mathf.Approximately(_alpha, target))
        {
            _alpha = Mathf.MoveTowards(_alpha, target, Time.unscaledDeltaTime / FadeSeconds);
            _group.alpha = _alpha;

            bool interactive = _alpha > 0.95f && !_uploading;
            _group.blocksRaycasts = interactive;
            _group.interactable = interactive;
        }
    }
}
