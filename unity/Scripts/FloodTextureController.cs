using UnityEngine;
using System.Collections.Generic;

public class FloodTextureController : MonoBehaviour
{
    [Header("1. Connection and settings")]
    public CSVParser dataParser;
    public MeshRenderer roadRenderer;
    [Tooltip("必须完全匹配 Shader Graph 里的 Reference Name (注意大小写 _FLoodMask)")]
    public string shaderPropertyName = "_FLoodMask";

    [Header("2. Grids and Mapping")]
    public int resolution = 100;
    [Tooltip("区域大小 (米)，必须和你的路面大小一致 (比如 100)")]
    public float areaSize = 100f;

    [Header("3. Physical parameters")]
    [Tooltip("如果 RawWSE 已经是 1.x (米)，这里填 1。如果是 1449 (毫米)，这里填 0.001")]
    public float dataUnitScale = 1.0f;
    
    [Tooltip("地面海拔。Depth = (WSE * Scale) - Ground。建议先设为 0 测试")]
    public float groundElevation = 0f;
    
    [Tooltip("水深达到多少米算全湿？建议 0.01 (1cm)")]
    public float fullWetDepth = 0.01f;

    [Header("4. Sync (留空则自动查找 FloodLevelMover)")]
    [Tooltip("掩膜的小时步、插值系数和 freeze 全部跟随水面 (FloodLevelMover), 与 HurricaneRainDriver 同一个步计数器. 找不到时才退回下面的独立计时器.")]
    public FloodLevelMover floodMover;

    [Header("5. Fallback playback (仅在没有 FloodLevelMover 时使用)")]
    public float durationPerStep = 1.0f;
    public bool autoPlay = true;

    // --- 内部变量 ---
    private Texture2D floodTexture;
    private Color[] pixelColors;
    private float lerpTimer = 0f;
    private int currentIndex = 0;
    private int nextIndex = 1;
    private bool warnedNoMover = false;
    
    private MaterialPropertyBlock propBlock;
    private int propID;
    
    // IDW 缓存
    private float[][] cachedWeights;
    private List<AnchorPoint> anchorPoints;
    private bool isInitialized = false;

    void Start()
    {
        if (floodMover == null) floodMover = FindFirstObjectByType<FloodLevelMover>();

        // 1. 初始化 PropertyBlock (Vision Pro 专用)
        propBlock = new MaterialPropertyBlock();
        propID = Shader.PropertyToID(shaderPropertyName);

        // 2. 创建贴图
        floodTexture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
        floodTexture.wrapMode = TextureWrapMode.Clamp;
        floodTexture.filterMode = FilterMode.Bilinear;
        pixelColors = new Color[resolution * resolution];
        
        // 初始应用全黑 (干)
        floodTexture.SetPixels(pixelColors);
        floodTexture.Apply();
        UpdateMaterial();
    }

    void Update()
    {
        // 1. 等待 CSV 数据加载
        if (!isInitialized)
        {
            if (dataParser != null && dataParser.floodData.anchorPoints != null && dataParser.floodData.anchorPoints.Count >= 4)
            {
                InitializeData(); // 数据到位，初始化坐标
                isInitialized = true;
            }
            return;
        }

        int totalSteps = dataParser.floodData.totalTimeSteps;

        // 2. 时间步进: 跟随水面的步计数器 (含 freeze), 掩膜、水面、降雨三者同一小时
        if (floodMover != null)
        {
            if (!floodMover.IsInitialized) return;
            currentIndex = Mathf.Clamp(floodMover.CurrentIndex, 0, totalSteps - 1);
            nextIndex = Mathf.Clamp(floodMover.NextIndex, 0, totalSteps - 1);
            lerpTimer = floodMover.LerpT;
            UpdateTexturePhysics();
            return;
        }

        // 退回独立计时器 (仅当场景里没有 FloodLevelMover)
        if (!warnedNoMover)
        {
            Debug.LogWarning("[FloodTexture] 没找到 FloodLevelMover, 掩膜用独立计时器, 与水面/降雨不同步.");
            warnedNoMover = true;
        }
        if (!autoPlay) return;
        lerpTimer += Time.deltaTime / durationPerStep;
        if (lerpTimer >= 1.0f)
        {
            lerpTimer -= 1.0f;
            currentIndex = nextIndex;
            nextIndex = (currentIndex + 1) % totalSteps;
        }

        UpdateTexturePhysics();
    }

    // --- 初始化数据坐标 (因为 CSV 没坐标) ---
    void InitializeData()
    {
        anchorPoints = dataParser.floodData.anchorPoints;
        float halfSize = areaSize / 2f;

        // 强制把前4个点分配到正方形的四个角
        // 顺序假设：0=左下, 1=右下, 2=左上, 3=右上 (顺序不重要，只要铺满就行)
        if (anchorPoints.Count >= 4)
        {
            anchorPoints[0].gridX = -halfSize; anchorPoints[0].gridZ = -halfSize;
            anchorPoints[1].gridX = halfSize;  anchorPoints[1].gridZ = -halfSize;
            anchorPoints[2].gridX = -halfSize; anchorPoints[2].gridZ = halfSize;
            anchorPoints[3].gridX = halfSize;  anchorPoints[3].gridZ = halfSize;
        }

        PrecomputeIDWWeights();
    }

    // --- 预计算 IDW 权重 ---
    void PrecomputeIDWWeights()
    {
        int pixelCount = resolution * resolution;
        int anchorCount = 4; // 只取前4个点
        
        cachedWeights = new float[pixelCount][];
        
        float step = areaSize / (resolution - 1);
        float offset = areaSize / 2f;

        for (int y = 0; y < resolution; y++)
        {
            for (int x = 0; x < resolution; x++)
            {
                int i = y * resolution + x;
                cachedWeights[i] = new float[anchorCount];

                float pixelWorldX = x * step - offset;
                float pixelWorldZ = y * step - offset;
                double sum_weights = 0;

                for (int j = 0; j < anchorCount; j++)
                {
                    float dx = pixelWorldX - anchorPoints[j].gridX;
                    float dz = pixelWorldZ - anchorPoints[j].gridZ;
                    float dist_sq = dx * dx + dz * dz;

                    // IDW 公式
                    float w = 1.0f / Mathf.Max(0.01f, dist_sq);
                    cachedWeights[i][j] = w;
                    sum_weights += w;
                }

                // 归一化
                if (sum_weights > 0)
                {
                    for (int j = 0; j < anchorCount; j++)
                        cachedWeights[i][j] /= (float)sum_weights;
                }
            }
        }
    }

    // --- 每一帧更新贴图 ---
    void UpdateTexturePhysics()
    {
        int pixelCount = pixelColors.Length;
        int anchorCount = 4;

        for (int i = 0; i < pixelCount; i++)
        {
            float wseInterpolated = 0f;

            // 1. 空间插值
            for (int j = 0; j < anchorCount; j++)
            {
                float h1 = anchorPoints[j].wseTimeSeries[currentIndex];
                float h2 = anchorPoints[j].wseTimeSeries[nextIndex];
                wseInterpolated += Mathf.Lerp(h1, h2, lerpTimer) * cachedWeights[i][j];
            }

            // 2. 物理换算 (WSE -> Depth)
            float depth = (wseInterpolated * dataUnitScale) - groundElevation;
            
            // 3. 颜色映射 (干/湿)
            float wetness = Mathf.InverseLerp(0f, fullWetDepth, depth);
            pixelColors[i] = new Color(wetness, 0, 0, 1);
        }

        floodTexture.SetPixels(pixelColors);
        floodTexture.Apply();
        
        UpdateMaterial();
    }

    void UpdateMaterial()
    {
        if (roadRenderer != null)
        {
            roadRenderer.GetPropertyBlock(propBlock);
            propBlock.SetTexture(propID, floodTexture);
            roadRenderer.SetPropertyBlock(propBlock);
        }
    }
}
