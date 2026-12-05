using UnityEngine;

/// <summary>
/// 把 AAR 的回调切回 Unity 主线程。
///
/// AndroidJavaProxy 的 onResult 是在 Android UI 线程上被 JNI 调进来的，
/// 在那里直接碰 GameObject / UI 会崩，所以只入队，由 Update 泵出来执行。
/// 必须在主线程（发起请求时）先 Ensure()，否则不能创建 GameObject。
/// </summary>
public class ChooserDispatcher : MonoBehaviour
{
    private static readonly System.Collections.Generic.Queue<System.Action> Pending =
        new System.Collections.Generic.Queue<System.Action>();

    private static ChooserDispatcher _instance;

    public static void Ensure()
    {
        if (_instance != null) return;
        var go = new GameObject("TotAowChooserDispatcher");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<ChooserDispatcher>();
    }

    public static void Post(System.Action action)
    {
        if (action == null) return;
        lock (Pending) Pending.Enqueue(action);
    }

    private void Update()
    {
        while (true)
        {
            System.Action action = null;
            lock (Pending)
            {
                if (Pending.Count > 0) action = Pending.Dequeue();
            }
            if (action == null) break;
            try
            {
                action();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[TotAowChooser] 回调异常：" + e.Message);
            }
        }
    }
}
