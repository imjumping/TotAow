using UnityEngine;

public class Orbit : MonoBehaviour
{
    public Transform target; // 拖拽场景中的中心物体到这里
    public float speed = 30f; // 公转速度（度/秒）

    void Update()
    {
        if (target != null)
        {
            // 围绕目标物体的位置，以世界坐标的 Y 轴为轴心旋转
            transform.RotateAround(target.position, Vector3.up, speed * Time.deltaTime);
        }
    }
}