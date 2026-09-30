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

    [Header("3b. LevelPool: 水边过渡和雨后路面")]
    [Tooltip("水面还在路面以下这么多 (m) 时路面就开始变湿, 水边线前方出现一条渐湿带")]
    public float fringeDepth = 0.02f;
    [Tooltip("有雨的情景 (Exp1, Exp2) 里路面始终的光泽度 0..1. 窗口开始前 25 到 28 日已有降雨, 路面不是干的.")]
    [Range(0f, 1f)] public float dampBase = 0.5f;
    [Tooltip("近期雨量达到 rainForFullDamp 时路面的光泽度 0..1")]
    [Range(0f, 1f)] public float dampAfterRain = 0.8f;
    [Tooltip("近期雨量 (mm, 按半衰期衰减的累计) 达到此值时取 dampAfterRain")]
    public float rainForFullDamp = 10f;
    [Tooltip("近期雨量的半衰期 (小时), 雨停后路面按这个速度回到 dampBase")]
    public float dampHalfLifeHours = 12f;
    [Tooltip("Road_Ida shader graph 里掩膜的指数和增益: smoothness = clamp(mask^power × gain). 改了 shader 才需要动.")]
    public float shaderMaskPower = 9.43f;
    public float shaderMaskGain = 4.4f;
    [Tooltip("留空自动查找. 提供情景开关和雨强序列.")]
    public HurricaneRainDriver rainDriver;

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

    // LevelPool: 每个像素对四个节点的双线性权重 (与水面同一个水深场), 初始化时算一次
    private float[] poolWeights;                // 每个像素 4 个
    private float[] poolNoise;
    private int poolLayoutVersion = -1;
    private readonly float[] cornerHeights = new float[4];
    private readonly float[] tmpWeights = new float[4];
    private float[] recentRain;                 // 每个时间步的近期雨量 (mm)
    private float recentRainHalfLife = -1f;

    void Start()
    {
        if (floodMover == null) floodMover = FindFirstObjectByType<FloodLevelMover>();
        if (rainDriver == null) rainDriver = FindFirstObjectByType<HurricaneRainDriver>();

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
            if (floodMover.LevelPoolActive) UpdateTextureLevelPool();
            else UpdateTexturePhysics();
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

    // --- LevelPool: 掩膜像素 → 路面 UV → 世界坐标 → 水面平面上的双线性权重 ---
    // 路面材质用路面网格的 UV0 采样掩膜, 所以先从路面网格找出 UV (0,0), (1,0), (0,1) 三个角的世界位置.
    bool TryGetRoadUvFrame(out Vector3 p00, out Vector3 du, out Vector3 dv)
    {
        p00 = du = dv = Vector3.zero;
        MeshFilter mf = roadRenderer != null ? roadRenderer.GetComponent<MeshFilter>() : null;
        Mesh mesh = mf != null ? mf.sharedMesh : null;
        if (mesh == null || !mesh.isReadable) return false;
        Vector3[] verts = mesh.vertices;
        Vector2[] uvs = mesh.uv;
        if (uvs == null || uvs.Length != verts.Length || verts.Length < 3) return false;

        int i00 = -1, i10 = -1, i01 = -1;
        float d00 = float.MaxValue, d10 = float.MaxValue, d01 = float.MaxValue;
        for (int i = 0; i < uvs.Length; i++)
        {
            float a = (uvs[i] - new Vector2(0f, 0f)).sqrMagnitude;
            float b = (uvs[i] - new Vector2(1f, 0f)).sqrMagnitude;
            float c = (uvs[i] - new Vector2(0f, 1f)).sqrMagnitude;
            if (a < d00) { d00 = a; i00 = i; }
            if (b < d10) { d10 = b; i10 = i; }
            if (c < d01) { d01 = c; i01 = i; }
        }
        const float tol = 1e-4f;                           // UV 必须真的铺满 0..1
        if (d00 > tol || d10 > tol || d01 > tol) return false;

        Transform tr = roadRenderer.transform;
        p00 = tr.TransformPoint(verts[i00]);
        du = tr.TransformPoint(verts[i10]) - p00;
        dv = tr.TransformPoint(verts[i01]) - p00;
        return true;
    }

    void PrecomputePoolWeights()
    {
        Vector3 p00, du, dv;
        bool haveFrame = TryGetRoadUvFrame(out p00, out du, out dv);
        if (haveFrame)
            Debug.Log($"[FloodTexture] 掩膜随路面 UV 对位: UV(0,0) 在世界 ({p00.x:F1}, {p00.z:F1}), u 轴 ({du.x:F1}, {du.z:F1}), v 轴 ({dv.x:F1}, {dv.z:F1})");
        else
            Debug.LogWarning("[FloodTexture] 读不到路面网格的 UV, 假设掩膜正好铺在水面平面上 (u 沿 +x, v 沿 +z).");

        int pixelCount = resolution * resolution;
        poolWeights = new float[pixelCount * 4];
        poolNoise = new float[pixelCount];
        for (int y = 0; y < resolution; y++)
        {
            for (int x = 0; x < resolution; x++)
            {
                float u = (x + 0.5f) / resolution;
                float v = (y + 0.5f) / resolution;
                Vector3 world = haveFrame ? p00 + u * du + v * dv : floodMover.FootprintWorld(u, v);
                int i = y * resolution + x;
                floodMover.WeightsAtWorld(world, tmpWeights);
                for (int k = 0; k < 4; k++) poolWeights[i * 4 + k] = tmpWeights[k];
                poolNoise[i] = floodMover.SurfaceNoise(world, tmpWeights);
            }
        }
        poolLayoutVersion = floodMover.LayoutVersion;
    }

    // 有雨的情景里路面的光泽度: 基础值 + 近期雨量. 无雨的情景 (Exp3, Exp4) 为 0.
    float RainGloss()
    {
        if (rainDriver == null || !rainDriver.RainOn) return 0f;
        int steps = rainDriver.ForcingSteps;
        if (steps <= 0) return dampBase;
        if (recentRain == null || recentRain.Length != steps || recentRainHalfLife != dampHalfLifeHours)
        {
            recentRain = new float[steps];
            float decay = Mathf.Pow(0.5f, 1f / Mathf.Max(0.1f, dampHalfLifeHours));
            float acc = 0f;
            for (int i = 0; i < steps; i++) { acc = acc * decay + rainDriver.RainAt(i); recentRain[i] = acc; }
            recentRainHalfLife = dampHalfLifeHours;
        }
        float r = Mathf.Lerp(recentRain[Mathf.Clamp(currentIndex, 0, steps - 1)], recentRain[Mathf.Clamp(nextIndex, 0, steps - 1)], lerpTimer);
        return Mathf.Lerp(dampBase, Mathf.Max(dampBase, dampAfterRain), Mathf.Clamp01(r / Mathf.Max(0.01f, rainForFullDamp)));
    }

    // 光泽度 0..1 → 写进贴图的掩膜值, 抵消 shader 里的 mask^power × gain.
    // 贴图是 sRGB 的, Linear 色彩空间下采样时会先做 sRGB → linear, 所以这里再反过来编码一次.
    float GlossToMask(float gloss)
    {
        if (gloss >= 1f) return 1f;
        if (gloss <= 0f) return 0f;
        float m = Mathf.Pow(gloss / Mathf.Max(0.01f, shaderMaskGain), 1f / Mathf.Max(0.01f, shaderMaskPower));
        return QualitySettings.activeColorSpace == ColorSpace.Linear ? Mathf.LinearToGammaSpace(m) : m;
    }

    // --- 每一帧更新贴图 (LevelPool): 水深 = 水面相对街面的高度, 与 FloodLevelMover 的水面是同一个场 ---
    void UpdateTextureLevelPool()
    {
        if (poolWeights == null || poolLayoutVersion != floodMover.LayoutVersion) PrecomputePoolWeights();
        bool anyWet = floodMover.GetCornerHeights(cornerHeights);
        float rainGloss = RainGloss();
        float rainMask = GlossToMask(rainGloss);

        int pixelCount = pixelColors.Length;
        for (int i = 0; i < pixelCount; i++)
        {
            float mask = rainMask;
            if (anyWet)
            {
                int o = i * 4;
                float h = poolWeights[o] * cornerHeights[0] + poolWeights[o + 1] * cornerHeights[1]
                        + poolWeights[o + 2] * cornerHeights[2] + poolWeights[o + 3] * cornerHeights[3];
                h = floodMover.PerturbedHeight(h, poolNoise[i]);
                // 水面在路面以下 fringeDepth 处开始变湿, 水深 fullWetDepth 处全湿
                float poolGloss = Mathf.InverseLerp(-fringeDepth, fullWetDepth, h);
                if (poolGloss > rainGloss) mask = GlossToMask(poolGloss);
            }
            pixelColors[i] = new Color(mask, 0, 0, 1);
        }

        floodTexture.SetPixels(pixelColors);
        floodTexture.Apply();

        UpdateMaterial();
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
