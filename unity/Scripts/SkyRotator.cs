using UnityEngine;

public class SkyRotator : MonoBehaviour
{
    // 旋转速度，可以在面板里调
    public float rotationSpeed = 1.0f;

    void Update()
    {
        // 每一帧都绕着 Y 轴（垂直轴）慢慢转动
        transform.Rotate(Vector3.up, rotationSpeed * Time.deltaTime);
    }
}
