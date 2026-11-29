using UnityEngine;
using UnityEngine.InputSystem;

public class MovingShow : MonoBehaviour
{
    [Header("引用")]
    [SerializeField] private CanvasGroup group;

    [Header("参数")]
    [SerializeField] private float fadeInSpeed = 5f;
    [SerializeField] private float fadeOutSpeed = 8f;

    [Header("ComeButton")]
    [Tooltip("开启后：绑定跟随的时候强制隐藏本UI")]
    [SerializeField] private bool bejmeowhide;

    private float currentAlpha;

    void Awake()
    {
        if (group == null) group = GetComponent<CanvasGroup>();
        if (group == null)
        {
            Debug.LogError($"{name}: 缺少 CanvasGroup 组件", this);
            enabled = false;
            return;
        }
        currentAlpha = group.alpha;
    }

    void Update()
    {
        var t = Transforming.Instance;
        if (t == null) return;

        bool canMove = t.IsCamCanMove;
        bool bound = t.IsCameraBound;

        float targetAlpha;

        // 最高优先级：bejmeowhide + bound 强制隐藏
        if (bejmeowhide && bound)
        {
            targetAlpha = 0f;
        }
        else if (!canMove)
        {
            // 不允许移动的时候，默认隐藏
            targetAlpha = 0f;
        }
        else
        {
            // ✅ 允许移动时才检测输入
            bool hasTouchInput = CheckTouchInput();
            bool hasWASDInput = CheckWASDInput();

            if (hasWASDInput)
            {
                // 检测到WASD键盘输入 → 隐藏
                targetAlpha = 0f;
            }
            else if (hasTouchInput)
            {
                // 检测到触屏 → 显示
                targetAlpha = 1f;
            }
            else
            {
                // 没有任何输入：保持当前状态（不强行变，避免来回闪）
                targetAlpha = currentAlpha;
            }
        }

        // 根据目标选择淡入淡出速度
        float speed = targetAlpha > currentAlpha ? fadeInSpeed : fadeOutSpeed;
        currentAlpha = Mathf.MoveTowards(currentAlpha, targetAlpha, speed * Time.deltaTime);

        Apply(currentAlpha);
    }

    /// <summary>
    /// 新输入系统：检测是否有触屏按压
    /// </summary>
    private bool CheckTouchInput()
    {
        if (Touchscreen.current == null) return false;
        foreach (var touch in Touchscreen.current.touches)
        {
            // 只要任意一根手指处于按压/移动状态就判定为触屏输入
            if (touch.press.isPressed)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 新输入系统：检测W A S D任意键按下
    /// </summary>
    private bool CheckWASDInput()
    {
        if (Keyboard.current == null) return false;
        return Keyboard.current.wKey.isPressed ||
               Keyboard.current.aKey.isPressed ||
               Keyboard.current.sKey.isPressed ||
               Keyboard.current.dKey.isPressed;
    }

    private void Apply(float a)
    {
        bool visible = a > 0.001f;

        group.alpha = a;
        group.interactable = visible;
        group.blocksRaycasts = visible;
    }
}
