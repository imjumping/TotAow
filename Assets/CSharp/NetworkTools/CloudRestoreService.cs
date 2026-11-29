using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

/// <summary>
/// Unity 侧的「拉取」：
/// - 照片 → 图片目录/totaowbackups
/// - 视频 → 视频目录/totaowbackups
/// - 音乐 → 音乐目录/totaowbackups
/// - 其它文件 → 文档目录/totaowbackups
/// - 文件夹包 / 克隆包 → 解压到调用方选定的目录（保留目录结构）
/// </summary>
public static class CloudRestoreService
{
    public static string DefaultDirectory(string kind)
    {
        Environment.SpecialFolder folder;
        switch (kind)
        {
            case "image": folder = Environment.SpecialFolder.MyPictures; break;
            case "video": folder = Environment.SpecialFolder.MyVideos; break;
            case "audio": folder = Environment.SpecialFolder.MyMusic; break;
            default: folder = Environment.SpecialFolder.MyDocuments; break;
        }

        string root = string.Empty;
        try
        {
            root = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        }
        catch (Exception)
        {
            // 某些平台没有这类特殊目录，下面兜底
        }

        if (string.IsNullOrEmpty(root)) root = Application.persistentDataPath;
        return Path.Combine(root, "totaowbackups");
    }

    /// <summary>下载并还原。[onDone] 的参数是 (成功?, 说明文案)。</summary>
    public static void Restore(RemoteFileDto file, string customDir, Action<bool, string> onDone)
    {
        if (file == null)
        {
            onDone?.Invoke(false, "没有文件信息");
            return;
        }

        if (file.IsArchive)
        {
            if (string.IsNullOrEmpty(customDir))
            {
                onDone?.Invoke(false, "先选择一个目标文件夹");
                return;
            }

            string tempDir = Path.Combine(Application.temporaryCachePath, "totaow-restore");
            CloudApi.Download(file, tempDir, (path, error) =>
            {
                if (string.IsNullOrEmpty(path))
                {
                    onDone?.Invoke(false, error ?? "下载失败");
                    return;
                }

                try
                {
                    int count = Extract(path, customDir);
                    try { File.Delete(path); } catch (Exception) { }
                    onDone?.Invoke(true, $"{count} 个文件已还原到 {customDir}");
                }
                catch (Exception exception)
                {
                    onDone?.Invoke(false, "解压失败：" + exception.Message);
                }
            });
            return;
        }

        string dir = DefaultDirectory(file.kind);
        CloudApi.Download(file, dir, (path, error) =>
        {
            if (string.IsNullOrEmpty(path)) onDone?.Invoke(false, error ?? "下载失败");
            else onDone?.Invoke(true, "已保存到 " + dir);
        });
    }

    /// <summary>把 zip 解到目标目录，返回写出的文件数；会挡住 ../ 越权路径。</summary>
    public static int Extract(string zipPath, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        string root = Path.GetFullPath(targetDir);
        if (!root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
        {
            root += Path.DirectorySeparatorChar;
        }

        int count = 0;
        using (ZipArchive archive = ZipFile.OpenRead(zipPath))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string destination = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
                if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    Debug.LogWarning("[Restore] 跳过越界路径：" + entry.FullName);
                    continue;
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(destination);
                    continue;
                }

                string parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                entry.ExtractToFile(destination, true);
                count++;
            }
        }

        return count;
    }
}
