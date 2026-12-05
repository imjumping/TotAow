using System;
using UnityEngine;

// ---------------------------------------------------------------- 数据契约
// 和 AAR 里的 com.totaow.chooser.Choice / Pick 一一对应。
// 用 JsonUtility（Unity 内置），不需要额外引第三方 JSON 包。

[Serializable]
public class ChooserItem
{
    public string id;
    public string label;
    public string subtitle = "";
    public bool enabled = true;

    public ChooserItem() { }

    public ChooserItem(string id, string label, string subtitle = "")
    {
        this.id = id;
        this.label = label;
        this.subtitle = subtitle;
    }
}

[Serializable]
public class ChooserRequest
{
    public string mode = "single";   // single / multi / confirm
    public string title = "";
    public string message = "";
    public ChooserItem[] items = new ChooserItem[0];
    public int[] selected = new int[0];
    public string positive = "确定";
    public string negative = "取消";
    public bool cancelable = true;
    public string theme = "system";  // system / light / dark
    public string tag = "";
}

[Serializable]
public class ChooserResult
{
    public string type;
    public string tag;
    public bool cancelled;
    public bool confirmed;
    public int[] indices;
    public string[] ids;
    public string[] labels;
}

[Serializable]
public class PickRequest
{
    public string kind = "file";     // photo / video / audio / file / folder / mixed
    public bool multiple = true;
    public string[] mimeTypes = new string[0];
    public int maxCount = 0;
    public bool persistable = true;
    public bool materialize = false;
    public string title = "";
    public string tag = "";
}

[Serializable]
public class PickedFileEntry
{
    public string uri;
    public string name;
    public long size;
    public string mime;
    public string kind;
    public string path;
}

[Serializable]
public class PickResult
{
    public string type;
    public string tag;
    public bool cancelled;
    public string error;
    public PickedFileEntry[] files;
}

/// <summary>
/// 两端共用的选择中心（AAR：Assets/Plugins/Android/totaow-chooser.aar）的 Unity 侧入口。
///
/// AAR 提供两类「选择」：
///  - ShowChoice：应用内选项弹窗（单选 / 多选 / 确认），原生 MD3 风格卡片；
///  - Pick：系统文件 / 文件夹选择器（SAF / Android 13+ Photo Picker）。
///
/// 两端（native Compose 与 Unity）走的是同一套 Java 实现与同一份 JSON 契约，
/// 所以弹窗样式、选择逻辑、结果格式完全一致。
///
/// 用法：
/// <code>
/// TotAowChooser.Confirm("删除云端文件？", "删了就找不回来了", ok =&gt; { if (ok) Delete(); });
/// TotAowChooser.Pick(new PickRequest { kind = "photo", materialize = true }, r =&gt; { ... });
/// </code>
/// </summary>
public static class TotAowChooser
{
    private const string JavaClass = "com.totaow.chooser.TotAowChooser";

    public static bool IsAvailable
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return true;
#else
            return false;
#endif
        }
    }

    // ---------------------------------------------------------------- 选择弹窗

    public static void ShowChoice(ChooserRequest request, Action<ChooserResult> done)
    {
        if (request == null) request = new ChooserRequest();
        string json = JsonUtility.ToJson(request);

#if UNITY_ANDROID && !UNITY_EDITOR
        ChooserDispatcher.Ensure();
        try
        {
            using (AndroidJavaObject activity = CurrentActivity())
            using (var chooser = new AndroidJavaClass(JavaClass))
            {
                chooser.CallStatic("showChoiceJson", activity, json, new ResultProxy(raw =>
                {
                    ChooserResult result = Parse<ChooserResult>(raw);
                    if (result != null)
                    {
                        result.indices = result.indices ?? new int[0];
                        result.ids = result.ids ?? new string[0];
                        result.labels = result.labels ?? new string[0];
                    }
                    done?.Invoke(result);
                }));
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[TotAowChooser] 弹出选择弹窗失败：" + e.Message);
            done?.Invoke(null);
        }
#else
        Debug.Log("[TotAowChooser] 编辑器里跳过原生选择弹窗：" + json);
        done?.Invoke(null);
#endif
    }

    /// <summary>确认弹窗：点「确定」回调 true，取消 / 返回键回调 false。</summary>
    public static void Confirm(string title, string message, Action<bool> done,
        string positive = "确定", string negative = "取消", string tag = "confirm")
    {
        ShowChoice(new ChooserRequest
        {
            mode = "confirm",
            title = title,
            message = message,
            positive = positive,
            negative = negative,
            tag = tag
        }, r => done?.Invoke(r != null && !r.cancelled && r.confirmed));
    }

    /// <summary>单选项弹窗，回调选中索引（取消为 -1）。</summary>
    public static void SingleChoice(string title, ChooserItem[] items, Action<int> done,
        string tag = "single")
    {
        ShowChoice(new ChooserRequest
        {
            mode = "single",
            title = title,
            items = items,
            tag = tag
        }, r => done?.Invoke(r == null || r.cancelled || r.indices.Length == 0 ? -1 : r.indices[0]));
    }

    // ---------------------------------------------------------------- 系统文件选择

    public static void Pick(PickRequest request, Action<PickResult> done)
    {
        if (request == null) request = new PickRequest();
        string json = JsonUtility.ToJson(request);

#if UNITY_ANDROID && !UNITY_EDITOR
        ChooserDispatcher.Ensure();
        try
        {
            using (AndroidJavaObject activity = CurrentActivity())
            using (var chooser = new AndroidJavaClass(JavaClass))
            {
                chooser.CallStatic("pickJson", activity, json, new ResultProxy(raw =>
                {
                    PickResult result = Parse<PickResult>(raw);
                    if (result != null) result.files = result.files ?? new PickedFileEntry[0];
                    done?.Invoke(result);
                }));
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[TotAowChooser] 打开系统选择器失败：" + e.Message);
            done?.Invoke(null);
        }
#else
        Debug.Log("[TotAowChooser] 编辑器里跳过系统选择器：" + json);
        done?.Invoke(null);
#endif
    }

    // ---------------------------------------------------------------- 内部

#if UNITY_ANDROID && !UNITY_EDITOR
    private static AndroidJavaObject CurrentActivity()
    {
        using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
        {
            return unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
        }
    }
#endif

    private static T Parse<T>(string json) where T : class
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            return JsonUtility.FromJson<T>(json);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[TotAowChooser] 解析结果失败：" + e.Message + " / " + json);
            return null;
        }
    }

    /// <summary>AndroidJavaProxy 按方法名匹配 Java 接口，方法名必须是 onResult。</summary>
    private sealed class ResultProxy : AndroidJavaProxy
    {
        private readonly Action<string> _callback;

        public ResultProxy(Action<string> callback) : base("com.totaow.chooser.UnityCallback")
        {
            _callback = callback;
        }

        // 由 JNI 在 Android UI 线程调用，只做入队，不碰 Unity 对象
        public void onResult(string json)
        {
            ChooserDispatcher.Post(() => _callback?.Invoke(json));
        }
    }
}
