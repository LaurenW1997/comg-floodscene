using UnityEngine;

public class SimpleStormCycle : MonoBehaviour
{
    [Header("受控组件")]
    public ParticleSystem rainSystem;

    [Header("风暴节奏控制")]
    [Tooltip("风暴强度曲线：横轴是时间(0-1)，纵轴是强度(0-1)。请在Inspector里画一个'山峰'形状")]
    public AnimationCurve stormCurve = new AnimationCurve(
        new Keyframe(0, 0),    // 开始：无雨
        new Keyframe(0.5f, 1), // 中间：最大暴雨
        new Keyframe(1, 0)     // 结束：雨停
    );

    public float cycleDuration = 60.0f; // 整个过程持续多少秒
    public bool loopCycle = true;       // 是否循环播放

    [Header("强度映射参数")]
    public float maxEmissionRate = 8000f; // 曲线最高点时的粒子数量
    public float baseWindX = -5f;         // 平时的微风
    public float maxWindX = -25f;         // 曲线最高点时的狂风 (负数向左吹)
    public float gravityY = -25f;         // 垂直下落速度 (保持不变)

    // --- 内部计时器 ---
    private float timer = 0f;

    void Update()
    {
        if (rainSystem == null) return;

        // 1. 计算时间进度 (0 到 1)
        timer += Time.deltaTime;
        float progress = timer / cycleDuration;

        if (progress > 1.0f)
        {
            if (loopCycle) timer = 0f; // 循环
            else progress = 1.0f;      // 停在最后
        }

        // 2. 从曲线读取当前的“风暴强度” (0 到 1)
        float intensity = stormCurve.Evaluate(progress);

        // 3. 驱动雨量 (Emission)
        var emission = rainSystem.emission;
        emission.rateOverTime = intensity * maxEmissionRate;

        // 4. 驱动风力 (Velocity) - 风随雨大
        var velocity = rainSystem.velocityOverLifetime;
        
        // 风速从 base 插值到 max
        float currentWindX = Mathf.Lerp(baseWindX, maxWindX, intensity);
        
        velocity.x = currentWindX;
        velocity.y = gravityY; // 保持重力恒定
        velocity.z = 0;
    }
}
