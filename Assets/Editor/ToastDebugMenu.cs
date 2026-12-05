#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// 调试用：Play 模式下从菜单弹一条「和 Android 版一致」的提示，方便肉眼验收样式。
/// 菜单：Tools/TotAow/测试统一提示（快捷键 Ctrl+Shift+T / Cmd+Shift+T）
/// </summary>
public static class ToastDebugMenu
{
    [MenuItem("Tools/TotAow/测试统一提示 %#t")]
    private static void ShowSample()
    {
        if (!Application.isPlaying)
        {
            EditorUtility.DisplayDialog(
                "以防你不知道",
                "先开始游玩才能弹出，因为脚本稳定运行需要Play喵",
                "好喵");
            return;
        }

        UIToast.Show(
            "云端接口未实现",
            "requestUploadTicket() 还没实现\nPOST /uploads · 申请直传地址",
            UIToast.NetworkHold);
         ToastEnterAnimation.instance.toastit("喵喵喵喵喵喵喵喵喵喵喵喵喵喵喵喵喵喵");

    }

    [MenuItem("Tools/TotAow/测试普通提示")]
    private static void ShowPlain()
    {
        if (!Application.isPlaying)
        {
            EditorUtility.DisplayDialog(
                "以防你不知道",
                "先开始游玩才能弹出，因为脚本稳定运行需要Play喵",
                "好喵");
            return;
        }

        UIToast.Show("我在这里喵一句", false, 2f);
        ToastEnterAnimation.instance.toastit("这是另一个弹窗喵");
    }
}
#endif
