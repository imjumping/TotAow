using UnityEngine;

/// <summary>
/// 统一提示入口：底部深色胶囊 + 自动消失 + 点胶囊关掉。
///
/// 和 native 版的信息层级一致，但**不做整屏模糊** —— Unity 的 UI 和画面在同一个相机栈里，
/// 全屏模糊会把玩家自己的界面一起糊掉（见 <see cref="ToastOverlay"/>）。
/// </summary>
public static class UIToast
{
    /// <summary>普通提示停留时间。</summary>
    public const float DefaultHold = 2.5f;

    /// <summary>「需要多看两眼」的提示。</summary>
    public const float NetworkHold = 3.2f;

    /// <summary>只有一句话的提示（兼容旧调用）。</summary>
    public static void Show(string message, bool isError = true, float holdSeconds = DefaultHold)
    {
        ToastOverlay.Show(null, message, isError, holdSeconds);
    }

    /// <summary>标题 + 正文，对应 Android 版 BlurToast.Show(title, message)。</summary>
    public static void Show(string title, string message, float holdSeconds = NetworkHold)
    {
        ToastOverlay.Show(title, message, true, holdSeconds);
    }

    /// <summary>标题 + 正文 + 成功/失败配色。</summary>
    public static void Show(string title, string message, bool isError, float holdSeconds = NetworkHold)
    {
        ToastOverlay.Show(title, message, isError, holdSeconds);
    }

    /// <summary>立刻收起当前提示。</summary>
    public static void Hide()
    {
        ToastOverlay.Hide();
    }
}
