using UnityEngine;
using UnityEngine.InputSystem; // 必须引用新系统

public class EditorFlyCam : MonoBehaviour
{
    [Header("参数设置")]
    public float moveSpeed = 5.0f;
    public float mouseSensitivity = 0.1f; // 新系统鼠标灵敏度较高，需调小
    public float fastMultiplier = 3.0f; // 按Shift加速倍率

    private float rotX;
    private float rotY;

    void Start()
    {
        Vector3 rot = transform.localRotation.eulerAngles;
        rotY = rot.y;
        rotX = rot.x;
    }

    void Update()
    {
        // 1. 安全检查：确保键盘鼠标存在 (防止空指针)
        if (Keyboard.current == null || Mouse.current == null) return;

        // --- 鼠标旋转 (按住右键) ---
        // 使用 Mouse.current.rightButton 代替 Input.GetMouseButton
        if (Mouse.current.rightButton.isPressed)
        {
            Cursor.visible = false;
            Cursor.lockState = CursorLockMode.Locked;

            // 使用 Mouse.current.delta 代替 Input.GetAxis
            Vector2 mouseDelta = Mouse.current.delta.ReadValue();
            
            rotY += mouseDelta.x * mouseSensitivity;
            rotX -= mouseDelta.y * mouseSensitivity;
            rotX = Mathf.Clamp(rotX, -90, 90);

            transform.localRotation = Quaternion.Euler(rotX, rotY, 0);
        }
        else
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        // --- 键盘移动 (WASD) ---
        float moveX = 0;
        float moveZ = 0;
        float moveY = 0; // 升降

        // 使用 Keyboard.current.xKey.isPressed 代替 Input.GetKey
        if (Keyboard.current.wKey.isPressed) moveZ = 1;
        if (Keyboard.current.sKey.isPressed) moveZ = -1;
        if (Keyboard.current.aKey.isPressed) moveX = -1;
        if (Keyboard.current.dKey.isPressed) moveX = 1;
        if (Keyboard.current.eKey.isPressed) moveY = 1; // E 上升
        if (Keyboard.current.qKey.isPressed) moveY = -1; // Q 下降

        // 加速
        float currentSpeed = moveSpeed;
        if (Keyboard.current.leftShiftKey.isPressed) currentSpeed *= fastMultiplier;

        Vector3 dir = new Vector3(moveX, moveY, moveZ).normalized;
        
        // 朝向摄像机前方移动
        Vector3 moveDir = transform.TransformDirection(dir);
        transform.position += moveDir * currentSpeed * Time.deltaTime;
    }
}
