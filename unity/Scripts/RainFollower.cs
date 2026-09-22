using UnityEngine;

public class RainFollower : MonoBehaviour
{
    public Transform target; // 这里我们要拖入 Main Camera
    public Vector3 offset = new Vector3(0, 15, 0); // 雨在头顶的高度

    void LateUpdate()
    {
        if (target != null)
        {
            // 核心逻辑：只复制位置，完全无视旋转！
            // 这样你转头时，发射器纹丝不动，只有你走路时它才跟着平移。
            transform.position = target.position + offset;
        }
    }
}
