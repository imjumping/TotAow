using UnityEngine;
using UniVRM10;

public class VRMAI_Blink : MonoBehaviour
{
    [Tooltip("Vrm10实例")]
    public Vrm10Instance vrm;

    [Header("眨眼间隔范围（秒）")]
    public float minInterval = 2.0f;
    public float maxInterval = 5.0f;

    [Header("闭眼/睁眼速度")]
    public float closeSpeed = 10f;
    public float openSpeed = 8f;

    /// <summary>眨眼状态</summary>
    private enum BlinkState
    {
        Waiting,    // 等待下一次眨眼
        Closing,    // 闭眼过程
        Opening     // 睁眼过程
    }

    private BlinkState _state;
    private float _nextBlinkTime;

    void Start()
    {
        if (vrm == null)
            vrm = GetComponent<Vrm10Instance>();

        _state = BlinkState.Waiting;
        ScheduleNextBlink();
    }

    void Update()
    {
        if (vrm == null || vrm.Runtime == null)
            return;

        float currentWeight = vrm.Runtime.Expression.GetWeight(ExpressionKey.Blink);

        switch (_state)
        {
            case BlinkState.Waiting:
                if (Time.time >= _nextBlinkTime)
                {
                    // 开始闭眼
                    _state = BlinkState.Closing;
                }
                break;

            case BlinkState.Closing:
            {
                // 向 1（闭眼）过渡
                float newWeight = Mathf.MoveTowards(currentWeight, 1f, closeSpeed * Time.deltaTime);
                vrm.Runtime.Expression.SetWeight(ExpressionKey.Blink, newWeight);

                if (newWeight >= 0.99f)
                {
                    // 闭眼完成，切换到睁眼
                    _state = BlinkState.Opening;
                }
                break;
            }

            case BlinkState.Opening:
            {
                // 向 0（睁眼）过渡
                float newWeight = Mathf.MoveTowards(currentWeight, 0f, openSpeed * Time.deltaTime);
                vrm.Runtime.Expression.SetWeight(ExpressionKey.Blink, newWeight);

                if (newWeight <= 0.01f)
                {
                    // 睁眼完成，回到等待，排下一次眨眼
                    _state = BlinkState.Waiting;
                    ScheduleNextBlink();
                }
                break;
            }
        }
    }

    void ScheduleNextBlink()
    {
        _nextBlinkTime = Time.time + Random.Range(minInterval, maxInterval);
    }
}
