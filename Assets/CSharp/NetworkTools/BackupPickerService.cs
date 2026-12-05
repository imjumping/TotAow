using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>备份入口的四种类型，和 native 版的四个入口一一对应。</summary>
public enum BackupPickKind
{
    Photos,
    Videos,
    Files,
    Folder
}

/// <summary>选中的一项（本地文件 / 文件夹路径）。</summary>
[Serializable]
public class PickedItem
{
    public string path;
    public string name;
    public long sizeBytes;
    public BackupPickKind kind;

    // 运行时状态（不需要序列化到磁盘）
    [NonSerialized] public bool uploaded;
    [NonSerialized] public string error;
}

/// <summary>
/// 选文件的同步服务。
///
/// - 编辑器：EditorUtility 面板（只支持单选，多点几次会追加到队列）；
/// - Windows 独立程序：WinForms 对话框（反射调用，拿不到就当作不可用，不影响编译）；
/// - Android：走 Assets/Plugins/Android/totaow-chooser.aar（SAF / Photo Picker），
///   和 native 端共用同一套选择逻辑，见 <see cref="PickAsync"/>。
///
/// 返回值：null = 用户取消 / 当前平台不可用；空列表不会返回。
/// </summary>
public static class BackupPickerService
{
    private static string _lastDirectory = string.Empty;

    // ------------------------------------------------------------ 异步入口（两端统一）
    //
    // 系统选择器是异步的（要等 Activity 结果），所以 Android 上必须走回调版。
    // 编辑器 / Windows 仍是同步对话框，用同一个回调包一层，调用方不用分平台。

    public static void PickAsync(BackupPickKind kind, Action<List<PickedItem>> done)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        PickOnAndroid(kind, done);
#else
        done?.Invoke(Pick(kind));
#endif
    }

    /// <summary>
    /// 只选一个目录（克隆模式、还原压缩包用）。取消返回 null。
    /// Android 上返回的其实是 AAR 把所选目录展开到 App 私有缓存后的真实路径 ——
    /// Unity 侧用的是 .NET 文件系统 API，读不了 content:// tree uri。
    /// 注意：目前还原会写进这个缓存目录，还没做到「直接写回用户选的 SAF 目录」。
    /// </summary>
    public static void PickFolderAsync(string title, Action<string> done)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        TotAowChooser.Pick(new PickRequest
        {
            kind = "folder",
            multiple = false,
            persistable = true,
            materialize = true,
            title = title,
            tag = "pick_folder"
        }, result =>
        {
            if (result == null || result.cancelled || result.files.Length == 0)
            {
                done?.Invoke(null);
                return;
            }
            if (!string.IsNullOrEmpty(result.error))
            {
                UIToast.Show("选择失败", result.error, UIToast.NetworkHold);
                done?.Invoke(null);
                return;
            }
            PickedFileEntry entry = result.files[0];
            done?.Invoke(!string.IsNullOrEmpty(entry.path) ? entry.path : entry.uri);
        });
#else
        done?.Invoke(PickFolder(title));
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private static void PickOnAndroid(BackupPickKind kind, Action<List<PickedItem>> done)
    {
        string androidKind = kind == BackupPickKind.Photos ? "photo"
            : kind == BackupPickKind.Videos ? "video"
            : kind == BackupPickKind.Folder ? "folder" : "file";

        TotAowChooser.Pick(new PickRequest
        {
            kind = androidKind,
            multiple = kind != BackupPickKind.Folder,
            persistable = true,
            // 把 content:// 落地成真实文件/目录路径，PickedItem.path 才能被 .NET File API 直接用
            materialize = true,
            title = "选择要备份的" + DisplayName(kind),
            tag = "backup_" + kind
        }, result =>
        {
            if (result == null || result.cancelled)
            {
                done?.Invoke(null);
                return;
            }
            if (!string.IsNullOrEmpty(result.error))
            {
                UIToast.Show("选择失败", result.error, UIToast.NetworkHold);
                done?.Invoke(null);
                return;
            }
            if (result.files.Length == 0)
            {
                done?.Invoke(null);
                return;
            }

            var list = new List<PickedItem>(result.files.Length);
            for (int i = 0; i < result.files.Length; i++)
            {
                PickedFileEntry f = result.files[i];
                list.Add(new PickedItem
                {
                    path = !string.IsNullOrEmpty(f.path) ? f.path : f.uri,
                    name = string.IsNullOrEmpty(f.name) ? "未命名" : f.name,
                    sizeBytes = f.size,
                    kind = kind
                });
            }
            done?.Invoke(list);
        });
    }
#endif

    public static string DisplayName(BackupPickKind kind)
    {
        switch (kind)
        {
            case BackupPickKind.Photos: return "照片";
            case BackupPickKind.Videos: return "视频";
            case BackupPickKind.Files: return "文件";
            default: return "文件夹";
        }
    }

    public static List<PickedItem> Pick(BackupPickKind kind)
    {
        List<PickedItem> picked;

#if UNITY_EDITOR
        picked = PickInEditor(kind);
#elif UNITY_STANDALONE_WIN
        picked = PickWithWindowsDialog(kind);
#else
        picked = null;
#endif

        if (picked == null)
        {
#if !UNITY_EDITOR
            NotAvailable(kind);
#endif
            return null;
        }

        return picked.Count == 0 ? null : picked;
    }

    /// <summary>只选一个目录（克隆模式、还原压缩包用）。取消或平台不支持返回 null。</summary>
    public static string PickFolder(string title)
    {
#if UNITY_EDITOR
        string dir = UnityEditor.EditorUtility.OpenFolderPanel(title, _lastDirectory, string.Empty);
        if (string.IsNullOrEmpty(dir)) return null;
        _lastDirectory = dir;
        return dir;
#elif UNITY_STANDALONE_WIN
        try
        {
            Type folderType = Type.GetType("System.Windows.Forms.FolderBrowserDialog, System.Windows.Forms");
            if (folderType == null) return null;

            object dialog = Activator.CreateInstance(folderType);
            folderType.GetProperty("Description")?.SetValue(dialog, title);
            if (!IsOk(folderType.GetMethod("ShowDialog", Type.EmptyTypes)?.Invoke(dialog, null))) return null;

            string dir = folderType.GetProperty("SelectedPath")?.GetValue(dialog) as string;
            if (string.IsNullOrEmpty(dir)) return null;

            _lastDirectory = dir;
            return dir;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Picker] 目录对话框打开失败：" + e.Message);
            return null;
        }
#else
        UIToast.Show(
            "选择器还没接入",
            "Android 端选目录需要系统 SAF（一个带 Activity 的 aar）。\n目前请先用编辑器 / PC 版验证。",
            UIToast.NetworkHold);
        return null;
#endif
    }

    private static void NotAvailable(BackupPickKind kind)
    {
        UIToast.Show(
            "选择器还没接入",
            $"Android 端选{DisplayName(kind)}需要系统选择器（一个带 Activity 的 aar）。\n" +
            "目前请先用编辑器 / PC 版验证流程。",
            UIToast.NetworkHold);
    }

    // ------------------------------------------------------------ 编辑器

#if UNITY_EDITOR
    private static List<PickedItem> PickInEditor(BackupPickKind kind)
    {
        if (kind == BackupPickKind.Folder)
        {
            string dir = PickFolder("选择要备份的文件夹");
            if (string.IsNullOrEmpty(dir)) return null;
            return new List<PickedItem> { FromPath(dir, kind) };
        }

        string[] filters = kind switch
        {
            BackupPickKind.Photos => new[] { "图片", "png,jpg,jpeg,webp,gif,heic,bmp", "所有文件", "*" },
            BackupPickKind.Videos => new[] { "视频", "mp4,mov,webm,mkv,avi,m4v", "所有文件", "*" },
            _ => new[] { "所有文件", "*" }
        };

        string path = UnityEditor.EditorUtility.OpenFilePanelWithFilters(
            $"选择要备份的{DisplayName(kind)}", _lastDirectory, filters);

        if (string.IsNullOrEmpty(path)) return null;

        _lastDirectory = Path.GetDirectoryName(path) ?? _lastDirectory;
        return new List<PickedItem> { FromPath(path, kind) };
    }
#endif

    // ------------------------------------------------------------ Windows 独立程序

#if UNITY_STANDALONE_WIN
    private static List<PickedItem> PickWithWindowsDialog(BackupPickKind kind)
    {
        try
        {
            if (kind == BackupPickKind.Folder)
            {
                string dir = PickFolder("选择要备份的文件夹");
                if (string.IsNullOrEmpty(dir)) return null;
                return new List<PickedItem> { FromPath(dir, kind) };
            }

            Type fileType = Type.GetType("System.Windows.Forms.OpenFileDialog, System.Windows.Forms");
            if (fileType == null) return null;

            object fileDialog = Activator.CreateInstance(fileType);
            fileType.GetProperty("Multiselect")?.SetValue(fileDialog, true);
            fileType.GetProperty("Title")?.SetValue(fileDialog, $"选择要备份的{DisplayName(kind)}");
            fileType.GetProperty("Filter")?.SetValue(fileDialog, BuildWindowsFilter(kind));
            if (!string.IsNullOrEmpty(_lastDirectory))
                fileType.GetProperty("InitialDirectory")?.SetValue(fileDialog, _lastDirectory);

            if (!IsOk(fileType.GetMethod("ShowDialog", Type.EmptyTypes)?.Invoke(fileDialog, null))) return null;

            string[] files = fileType.GetProperty("FileNames")?.GetValue(fileDialog) as string[];
            if (files == null || files.Length == 0) return null;

            _lastDirectory = Path.GetDirectoryName(files[0]) ?? _lastDirectory;

            List<PickedItem> list = new List<PickedItem>(files.Length);
            for (int i = 0; i < files.Length; i++) list.Add(FromPath(files[i], kind));
            return list;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Picker] 系统文件对话框打开失败：" + e.Message);
            return null;
        }
    }

    private static bool IsOk(object dialogResult)
    {
        // WinForms 的 DialogResult.OK == 1
        return dialogResult is int code && code == 1;
    }

    private static string BuildWindowsFilter(BackupPickKind kind)
    {
        switch (kind)
        {
            case BackupPickKind.Photos:
                return "图片|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.heic;*.bmp|所有文件|*.*";
            case BackupPickKind.Videos:
                return "视频|*.mp4;*.mov;*.webm;*.mkv;*.avi;*.m4v|所有文件|*.*";
            default:
                return "所有文件|*.*";
        }
    }
#endif

    // ------------------------------------------------------------ 公共

    private static PickedItem FromPath(string path, BackupPickKind kind)
    {
        string trimmed = path.TrimEnd('/', '\\');
        string name = Path.GetFileName(trimmed);
        long size = 0;

        try
        {
            if (kind != BackupPickKind.Folder && File.Exists(path))
                size = new FileInfo(path).Length;
        }
        catch (Exception)
        {
            // 读不到大小就当未知，和 native 版「文件夹不显示体积」的处理一致
        }

        return new PickedItem
        {
            path = path,
            name = string.IsNullOrEmpty(name) ? trimmed : name,
            sizeBytes = size,
            kind = kind
        };
    }

    /// <summary>按扩展名猜 MIME，交给 CloudApi.RequestUploadTicket 用。</summary>
    public static string GuessMime(PickedItem item)
    {
        if (item == null) return "application/octet-stream";

        string kind = item.kind == BackupPickKind.Photos ? "image"
            : item.kind == BackupPickKind.Videos ? "video"
            : "file";
        return GuessMime(item.path, kind);
    }

    /// <summary>按扩展名 + 业务类型猜 MIME（克隆包、文件夹 zip 用）。</summary>
    public static string GuessMime(string path, string kind)
    {
        switch (Path.GetExtension(path ?? string.Empty).ToLowerInvariant())
        {
            case ".png": return "image/png";
            case ".jpg":
            case ".jpeg": return "image/jpeg";
            case ".webp": return "image/webp";
            case ".gif": return "image/gif";
            case ".heic": return "image/heic";
            case ".bmp": return "image/bmp";
            case ".mp4": return "video/mp4";
            case ".m4v": return "video/x-m4v";
            case ".mov": return "video/quicktime";
            case ".webm": return "video/webm";
            case ".mkv": return "video/x-matroska";
            case ".avi": return "video/x-msvideo";
            case ".mp3": return "audio/mpeg";
            case ".flac": return "audio/flac";
            case ".wav": return "audio/wav";
            case ".m4a": return "audio/mp4";
            case ".zip": return "application/zip";
            default:
                return kind == "image" ? "image/*"
                    : kind == "video" ? "video/*"
                    : kind == "audio" ? "audio/*"
                    : kind == "folder" || kind == "bundle" ? "application/zip"
                    : "application/octet-stream";
        }
    }
}
