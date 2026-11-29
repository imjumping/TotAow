using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 待上传清单（对应 native 版首页的「备份清单」）。
/// 只负责记录和状态，真正的上传由 <see cref="BackupActionsPanel"/> 驱动。
/// </summary>
public static class BackupUploadQueue
{
    private static readonly List<PickedItem> Items = new List<PickedItem>();

    /// <summary>清单变化（数量 / 状态）时触发，给 UI 刷新计数用。</summary>
    public static event Action Changed;

    public static int Count => Items.Count;

    public static int UploadedCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].uploaded) count++;
            }
            return count;
        }
    }

    public static int PendingCount => Count - UploadedCount;

    public static long PendingBytes
    {
        get
        {
            long total = 0;
            for (int i = 0; i < Items.Count; i++)
            {
                if (!Items[i].uploaded) total += Math.Max(0, Items[i].sizeBytes);
            }
            return total;
        }
    }

    public static IReadOnlyList<PickedItem> All => Items;

    public static void AddRange(IEnumerable<PickedItem> items)
    {
        if (items == null) return;

        bool added = false;
        foreach (PickedItem item in items)
        {
            if (item == null || string.IsNullOrEmpty(item.path)) continue;

            // 同一个路径不重复入队
            bool exists = false;
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].path == item.path)
                {
                    exists = true;
                    break;
                }
            }

            if (exists) continue;
            Items.Add(item);
            added = true;
        }

        if (added) Changed?.Invoke();
    }

    public static List<PickedItem> SnapshotPending()
    {
        List<PickedItem> pending = new List<PickedItem>();
        for (int i = 0; i < Items.Count; i++)
        {
            if (!Items[i].uploaded) pending.Add(Items[i]);
        }
        return pending;
    }

    public static void MarkUploaded(PickedItem item)
    {
        if (item == null) return;
        item.uploaded = true;
        item.error = null;
        Changed?.Invoke();
    }

    public static void MarkFailed(PickedItem item, string error)
    {
        if (item == null) return;
        item.uploaded = false;
        item.error = error;
        Changed?.Invoke();
    }

    public static void Clear()
    {
        if (Items.Count == 0) return;
        Items.Clear();
        Changed?.Invoke();
    }
}
