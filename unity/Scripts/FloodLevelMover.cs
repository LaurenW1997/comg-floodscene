using UnityEngine;
using System.Collections.Generic;

public class FloodLevelMover : MonoBehaviour
{
    [Header("1. data connection")]
    public CSVParser dataParser;

    [Header("2. physical setup")]
    public float dataUnitScale = 1.0f;
    
    [Header("3. Datum (Eq. 4)")]
    [Tooltip("水面高度 = 四节点平均水深 × dataUnitScale − groundOffset. 默认 0: 渲染水面直接等于模型均值深度, 与湿度掩膜同一基准.")]
    public float groundOffset = 0f;

    [Tooltip("平均水深低于此值 (m) 时隐藏水面, 避免水面与路面重合闪烁. Exp3/Exp4 全程为 0 即全程隐藏.")]
    public float hideBelowDepth = 0.005f;

    [Tooltip("旧行为 (2026-09-22 前): 另减去首帧均值 + startDepthOffset, 会让水面比模型均值低约 3 cm. 仅作对比, 默认关.")]
    public bool subtractStartLevel = false;
    public float startDepthOffset = 0.02f;

    [HideInInspector] // 自动计算，不需要你填
    public float calculatedGroundElevation;

    [Header("4. Time Control")]
    public float loopDurationMinutes = 3.0f;
    public bool autoPlay = true;

    [Header("5. Freeze at one hour (for screenshots)")]
    [Tooltip("勾上后停在 freezeStep 这一小时, 雨/风/水位都用这一步. 步 0 = 2021-08-29 00:00 UTC, 每步 1 h. 雨最大: 步 24 (08-30 00Z, 34.6 mm/h, 风 13.3 m/s), 步 44 (08-30 20Z, 38.9 mm/h, 风 6.3 m/s); 风最大: 步 21 (08-29 21Z, 17.2 m/s, 雨 15.5 mm/h)")]
    public bool freeze = false;
    public int freezeStep = 24;

    // 内部变量
    private float lerpTimer = 0f;
    private int currentIndex = 0;
    private int nextIndex = 1;

    // 给其他脚本(HurricaneRainDriver)同步用:当前时间步和插值系数
    public int CurrentIndex => currentIndex;
    public int NextIndex => nextIndex;
    public float LerpT => lerpTimer;
    public int TotalSteps => (dataParser != null) ? dataParser.floodData.totalTimeSteps : 0;
    public bool IsInitialized => isInitialized;
    private float durationPerStep = 1.0f;
    private List<AnchorPoint> anchorPoints;
    private bool isInitialized = false;
    private Renderer[] waterRenderers;

    void Start()
    {
        // 初始位置藏在地下
        transform.position = new Vector3(transform.position.x, -5f, transform.position.z);
        waterRenderers = GetComponentsInChildren<Renderer>(true);
    }

    void Update()
    {
        if (!isInitialized)
        {
            if (dataParser != null && dataParser.floodData.anchorPoints != null && dataParser.floodData.anchorPoints.Count >= 4)
            {
                InitializeBaseLevel();
                isInitialized = true;
            }
            return;
        }

        int totalSteps = dataParser.floodData.totalTimeSteps;

        if (freeze)
        {
            int f = Mathf.Clamp(freezeStep, 0, totalSteps - 1);
            if (currentIndex != f || nextIndex != f)
            {
                currentIndex = f; nextIndex = f; lerpTimer = 0f;
                Debug.Log($"[FloodMover] 冻结在步 {f} = 2021-08-29 00:00 UTC + {f} h");
            }
            MoveWaterSurface();
            return;
        }

        if (!autoPlay) return;

        // 自动计算播放速度
        if (totalSteps > 1)
        {
            durationPerStep = (loopDurationMinutes * 60f) / (float)totalSteps;
        }

        lerpTimer += Time.deltaTime / durationPerStep;
        if (lerpTimer >= 1.0f)
        {
            lerpTimer -= 1.0f;
            currentIndex = nextIndex;
            nextIndex = (currentIndex + 1) % totalSteps;
        }

        MoveWaterSurface();
    }

    /// <summary>换了 CSV 之后调用: 重新按第一帧归零, 时间步回到 0.</summary>
    public void Reinitialize()
    {
        isInitialized = false;
        currentIndex = 0; nextIndex = 1; lerpTimer = 0f;
    }

    void InitializeBaseLevel()
    {
        anchorPoints = dataParser.floodData.anchorPoints;
        
        // 默认: 无偏移, 水面 = 模型均值深度 (Eq. 4 中 E_datum = 0). 与掩膜 (groundElevation = 0) 同一基准.
        calculatedGroundElevation = groundOffset;
        if (subtractStartLevel)
        {
            float startWSE = 0f;
            for(int i=0; i<4; i++) startWSE += anchorPoints[i].wseTimeSeries[0];
            startWSE /= 4f;
            calculatedGroundElevation += (startWSE * dataUnitScale) + startDepthOffset;
        }
        Debug.Log($"[FloodMover] 基准偏移 = {calculatedGroundElevation:F3} m (subtractStartLevel={subtractStartLevel})");
    }

    void MoveWaterSurface()
    {
        float avgWSE1 = 0;
        float avgWSE2 = 0;

        for(int i=0; i<4; i++)
        {
            avgWSE1 += anchorPoints[i].wseTimeSeries[currentIndex];
            avgWSE2 += anchorPoints[i].wseTimeSeries[nextIndex];
        }
        avgWSE1 /= 4f;
        avgWSE2 /= 4f;

        float currentWSE = Mathf.Lerp(avgWSE1, avgWSE2, lerpTimer);

        // 计算目标高度
        float depth = currentWSE * dataUnitScale;
        float targetY = depth - calculatedGroundElevation;

        Vector3 pos = transform.position;
        pos.y = targetY;
        transform.position = pos;

        // 水深接近 0 时隐藏水面, 代替原来的 2 cm 埋深
        bool visible = depth >= hideBelowDepth;
        if (waterRenderers != null)
            foreach (var r in waterRenderers) if (r != null && r.enabled != visible) r.enabled = visible;
    }
}
