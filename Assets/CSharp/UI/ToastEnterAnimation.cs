using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class ToastEnterAnimation : MonoBehaviour
{
    public static ToastEnterAnimation instance;
    [Header("Animator")]
    public Animator _animat;
    
    [Header("TextMesh")]
    public TextMeshProUGUI text0;

    [Header("Settings")]
    public float showDuration = 3f;
    public float exitDuration = 0.3f;

    public bool toasting_ = false;
    
    // Toast 等待队列
    private Queue<string> toastQueue = new Queue<string>();

    // 当前队列处理协程
    private Coroutine toastCoroutine;
    void Awake()
    {
        if (instance == null){
            instance = this;
        }
        else{
            Destroy(gameObject);
        }
    }
    // 外部调用入口
    public void toastit(string text1)
    {
        // 将文本加入队列
        toastQueue.Enqueue(text1);

        // 如果当前没有处理队列，则启动协程
        if (toastCoroutine == null)
        {
            toastCoroutine = StartCoroutine(StartToast());
        }
    }

    IEnumerator StartToast()
    {
        toasting_ = true;

        // 只要队列里还有内容，就继续显示
        while (toastQueue.Count > 0)
        {
            // 取出队首文本
            string currentText = toastQueue.Dequeue();

            // 更新文本
            text0.text = currentText;

            // 播放入场动画
            _animat.SetBool("toasting", true);

            // 等待显示时间
            yield return new WaitForSeconds(showDuration);

            // 播放退出动画
            _animat.SetBool("toasting", false);

            // 等待退出动画完成
            yield return new WaitForSeconds(exitDuration);
        }

        // 队列处理完毕
        toasting_ = false;
        toastCoroutine = null;
    }
}
