using UnityEngine;
using System.Collections.Generic;

public class FloodLevelMover : MonoBehaviour
{
    public enum SurfaceMode { MeanPlane, LevelPool }
    public enum NorthAxis { PlusZ, PlusX, MinusZ, MinusX }

    [Header("1. data connection")]
    public CSVParser dataParser;

    [Header("2. physical setup")]
    public float dataUnitScale = 1.0f;
    
    [Header("3. Datum (Eq. 4)")]
    [Tooltip("街面基准偏移 (m). 默认 0: 水面高度直接以街面为零点, 与湿度掩膜同一基准. MeanPlane 模式下水面高度 = 四节点平均水深 × dataUnitScale − groundOffset.")]
    public float groundOffset = 0f;

    [Tooltip("水深低于此值 (m) 时隐藏水面 (LevelPool 看四个节点里最深的, MeanPlane 看平均), 避免水面与路面重合闪烁. Exp3/Exp4 全程为 0 即全程隐藏.")]
    public float hideBelowDepth = 0.005f;

    [Tooltip("旧行为 (2026-09-22 前, 只影响 MeanPlane 模式): 另减去首帧均值 + startDepthOffset, 会让水面比模型均值低约 3 cm. 仅作对比, 默认关.")]
    public bool subtractStartLevel = false;
    public float startDepthOffset = 0.02f;

    [HideInInspector] // 自动计算，不需要你填
    public float calculatedGroundElevation;

    [Header("3b. Water surface")]
    [Tooltip("MeanPlane: 旧做法, 整块平面放在四节点平均水深. LevelPool: 每个顶点的高度 = 模型水面高程 − 模型地形 (四节点双线性插值). 湿节点处水深等于模型值, 干节点处水面沉到路面以下, 中间自然出现水边线.")]
    public SurfaceMode surfaceMode = SurfaceMode.LevelPool;

    [Tooltip("四个节点的模型地形高程 (m), 顺序同 CSV 列: (y1345,x3891) 西南, (y1345,x3892) 东南, (y1346,x3891) 西北, (y1346,x3892) 东北. 取自 metadata.json 的 land_elevation_m.")]
    public float[] nodeTerrainElevation = { -1.1296415f, -0.5996185f, -1.0823682f, -0.5024786f };

    [Tooltip("可选: 拖入导出脚本写的 metadata.json, 用其中四个节点的 land_elevation_m 覆盖上面的值.")]
    public TextAsset metadataJson;

    [Tooltip("场景里哪个方向是模型网格的北. 水面平面的四个角就是四个节点 (选中 RisingWater 时 Scene 视图里有 SW/SE/NW/NE 标注).")]
    public NorthAxis north = NorthAxis.PlusZ;

    [Tooltip("水深超过此值 (m) 的节点算湿")]
    public float wetThreshold = 0.001f;

    [Tooltip("水边线处把水面压低这么多 (m), 水深 5 cm 以上不受影响. 避免极薄的水和路面重合闪烁.")]
    public float shoreBias = 0.005f;

    [Tooltip("LevelPool 水面网格每边的格数. 100 = 每格 1 m, 水边线才有细节.")]
    public int meshCells = 100;

    [Tooltip("水面的起伏幅度 (m). 城市模型的街面和人行道是平的, 这个起伏代替真实地面的微地形, 让水和路面、路缘、人行道相交的线都不是直线. 在四个节点处起伏为 0, 节点水深仍等于模型值. 0 = 关.")]
    public float edgeNoiseAmplitude = 0.025f;

    [Tooltip("起伏的水平尺度 (m)")]
    public float edgeNoiseScale = 12f;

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

    // LevelPool: 自建的细网格, 每个顶点对四个节点的双线性权重和起伏值在建网格时算一次
    private MeshFilter meshFilter;
    private Mesh originalMesh;                 // 场景里原来的 Plane, MeanPlane 模式用
    private Mesh waterMesh;                    // LevelPool 模式用
    private Vector3[] baseVertices;
    private Vector3[] workVertices;
    private float[] vertexWeights;             // 每个顶点 4 个
    private float[] vertexNoise;
    private Bounds baseBounds;
    private bool layoutDirty = false;
    private bool meshDirty = true;
    private int layoutVersion = 0;
    private readonly float[] cornerHeights = new float[4];
    private readonly float[] appliedHeights = new float[4];
    private readonly float[] tmpWeights = new float[4];
    private const float MeshUpdateStep = 0.0002f;   // 四角高度变化超过 0.2 mm 才重写顶点

    /// <summary>当前是否按 LevelPool 渲染 (模式选中且网格、权重、地形都就绪). FloodTextureController 据此选同一个水深场.</summary>
    public bool LevelPoolActive => surfaceMode == SurfaceMode.LevelPool && isInitialized && waterMesh != null && vertexWeights != null
                                   && nodeTerrainElevation != null && nodeTerrainElevation.Length >= 4;
    /// <summary>网格重建 (north 或起伏参数改变) 后加一, 掩膜据此重算自己的权重.</summary>
    public int LayoutVersion => layoutVersion;

    [System.Serializable] private class NodeMeta { public float land_elevation_m = 0f; }
    [System.Serializable] private class ExportMeta { public NodeMeta[] nodes = null; }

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

    /// <summary>换了 CSV 之后调用: 重新读入节点序列, 播放位置 (当前小时) 保持不变. 情景切换用这个.</summary>
    public void ReloadData()
    {
        isInitialized = false;
    }

    void InitializeBaseLevel()
    {
        anchorPoints = dataParser.floodData.anchorPoints;
        int steps = dataParser.floodData.totalTimeSteps;
        if (steps > 0) { currentIndex %= steps; nextIndex %= steps; }   // 新文件更短时不越界
        
        // 默认: 无偏移, 街面就是零点, 与掩膜 (groundElevation = 0) 同一基准.
        calculatedGroundElevation = groundOffset;
        if (subtractStartLevel)
        {
            float startWSE = 0f;
            for(int i=0; i<4; i++) startWSE += anchorPoints[i].wseTimeSeries[0];
            startWSE /= 4f;
            calculatedGroundElevation += (startWSE * dataUnitScale) + startDepthOffset;
        }
        Debug.Log($"[FloodMover] 基准偏移 = {calculatedGroundElevation:F3} m (subtractStartLevel={subtractStartLevel})");

        LoadTerrainFromMetadata();
        if (meshFilter == null)
        {
            meshFilter = GetComponent<MeshFilter>();
            if (meshFilter != null && meshFilter.sharedMesh != null)
            {
                originalMesh = meshFilter.sharedMesh;
                baseBounds = originalMesh.bounds;
            }
            else Debug.LogWarning("[FloodMover] 没有 MeshFilter, LevelPool 不可用, 退回 MeanPlane.");
        }
        if (originalMesh != null) BuildSurfaceMesh();
    }

    void OnValidate() { layoutDirty = true; }

    void LoadTerrainFromMetadata()
    {
        if (metadataJson == null) return;
        var meta = JsonUtility.FromJson<ExportMeta>(metadataJson.text);
        if (meta == null || meta.nodes == null || meta.nodes.Length < 4)
        {
            Debug.LogWarning("[FloodMover] metadata.json 里没有四个节点, 沿用 Inspector 里的地形高程.");
            return;
        }
        nodeTerrainElevation = new float[4];
        for (int i = 0; i < 4; i++) nodeTerrainElevation[i] = meta.nodes[i].land_elevation_m;
    }

    // ---------- LevelPool: 水面 = 模型水面高程 − 模型地形 ----------

    /// <summary>平面局部坐标 (x, z) 处对四个节点 [西南, 东南, 西北, 东北] 的双线性权重.</summary>
    void FootprintWeights(float localX, float localZ, float[] w)
    {
        float a = Mathf.InverseLerp(baseBounds.min.x, baseBounds.max.x, localX);   // 沿场景 +x, 0..1
        float b = Mathf.InverseLerp(baseBounds.min.z, baseBounds.max.z, localZ);   // 沿场景 +z, 0..1
        float e, n;                                                                 // 向东、向北的分数
        switch (north)
        {
            case NorthAxis.PlusX:  e = 1f - b; n = a;      break;
            case NorthAxis.MinusZ: e = 1f - a; n = 1f - b; break;
            case NorthAxis.MinusX: e = b;      n = 1f - a; break;
            default:               e = a;      n = b;      break;
        }
        w[0] = (1f - e) * (1f - n);
        w[1] = e * (1f - n);
        w[2] = (1f - e) * n;
        w[3] = e * n;
    }

    /// <summary>世界坐标处对四个节点的双线性权重, 范围外按边缘取值. 掩膜用它和水面保持同一个水深场.</summary>
    public void WeightsAtWorld(Vector3 world, float[] w)
    {
        Vector3 local = transform.InverseTransformPoint(world);
        FootprintWeights(local.x, local.z, w);
    }

    /// <summary>平面上分数位置 (a 沿 +x, b 沿 +z) 的世界坐标.</summary>
    public Vector3 FootprintWorld(float a, float b)
    {
        return transform.TransformPoint(new Vector3(Mathf.Lerp(baseBounds.min.x, baseBounds.max.x, a), 0f,
                                                    Mathf.Lerp(baseBounds.min.z, baseBounds.max.z, b)));
    }

    /// <summary>世界坐标处的起伏值, 约 −1..1, 固定在场景里不随时间变.</summary>
    public float NoiseAtWorld(Vector3 world)
    {
        float s = Mathf.Max(0.5f, edgeNoiseScale);
        float n1 = Mathf.PerlinNoise(world.x / s + 137.2f, world.z / s + 211.7f) - 0.5f;
        float n2 = Mathf.PerlinNoise(world.x / (0.35f * s) + 305.1f, world.z / (0.35f * s) + 491.3f) - 0.5f;
        return 1.4f * n1 + 0.6f * n2;
    }

    /// <summary>世界坐标处的起伏值, 已乘上在四个节点处归零的系数. w 是该点对四个节点的权重.</summary>
    public float SurfaceNoise(Vector3 world, float[] w)
    {
        float m = Mathf.Max(Mathf.Max(w[0], w[1]), Mathf.Max(w[2], w[3]));   // 在节点上为 1
        return NoiseAtWorld(world) * (1f - m * m);
    }

    /// <summary>水面相对街面的高度 h 加上起伏.</summary>
    public float PerturbedHeight(float h, float noise)
    {
        return h + edgeNoiseAmplitude * noise;
    }

    // 在原 Plane 的范围内建一张 meshCells × meshCells 的网格, UV 与内置 Plane 同向
    void BuildSurfaceMesh()
    {
        int n = Mathf.Clamp(meshCells, 10, 250);
        int side = n + 1;
        int count = side * side;
        baseVertices = new Vector3[count];
        workVertices = new Vector3[count];
        vertexWeights = new float[count * 4];
        vertexNoise = new float[count];
        var uvs = new Vector2[count];
        var normals = new Vector3[count];
        for (int j = 0; j < side; j++)
        {
            for (int i = 0; i < side; i++)
            {
                int v = j * side + i;
                float a = (float)i / n, b = (float)j / n;
                var local = new Vector3(Mathf.Lerp(baseBounds.min.x, baseBounds.max.x, a), 0f, Mathf.Lerp(baseBounds.min.z, baseBounds.max.z, b));
                baseVertices[v] = local;
                uvs[v] = new Vector2(1f - a, 1f - b);
                normals[v] = Vector3.up;
                FootprintWeights(local.x, local.z, tmpWeights);
                for (int k = 0; k < 4; k++) vertexWeights[v * 4 + k] = tmpWeights[k];
                vertexNoise[v] = SurfaceNoise(transform.TransformPoint(local), tmpWeights);
            }
        }
        var tris = new int[n * n * 6];
        int q = 0;
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                int v00 = j * side + i, v10 = v00 + 1, v01 = v00 + side, v11 = v01 + 1;
                tris[q++] = v00; tris[q++] = v01; tris[q++] = v10;
                tris[q++] = v10; tris[q++] = v01; tris[q++] = v11;
            }
        }
        if (waterMesh == null) { waterMesh = new Mesh(); waterMesh.name = "LevelPoolSurface"; waterMesh.MarkDynamic(); }
        waterMesh.Clear();
        waterMesh.indexFormat = count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        waterMesh.vertices = baseVertices;
        waterMesh.uv = uvs;
        waterMesh.normals = normals;
        waterMesh.triangles = tris;
        waterMesh.RecalculateTangents();
        waterMesh.RecalculateBounds();
        layoutDirty = false;
        meshDirty = true;
        layoutVersion++;
    }

    /// <summary>
    /// 四个节点处水面相对街面的高度 (m), 顺序同 CSV 列.
    /// 湿节点 = 模型水深. 干节点 = 湿节点的平均水面高程 − 本节点地形, 不超过 0, 即水面在路面以下.
    /// 返回是否有湿节点.
    /// </summary>
    public bool GetCornerHeights(float[] s)
    {
        float wse = 0f;
        int nWet = 0;
        for (int i = 0; i < 4; i++)
        {
            var series = anchorPoints[i].wseTimeSeries;
            s[i] = Mathf.Lerp(series[currentIndex], series[nextIndex], lerpTimer) * dataUnitScale;
            if (s[i] > wetThreshold) { wse += nodeTerrainElevation[i] + s[i]; nWet++; }
        }
        if (nWet == 0) return false;
        wse /= nWet;
        for (int i = 0; i < 4; i++)
            if (s[i] <= wetThreshold) s[i] = Mathf.Min(0f, wse - nodeTerrainElevation[i]);
        return true;
    }

    void MoveLevelPool()
    {
        if (layoutDirty) BuildSurfaceMesh();
        if (meshFilter.sharedMesh != waterMesh) { meshFilter.sharedMesh = waterMesh; meshDirty = true; }
        bool anyWet = GetCornerHeights(cornerHeights);

        // 平面本身停在街面, 顶点在局部 y 上取各自的高度
        Vector3 pos = transform.position;
        pos.y = -calculatedGroundElevation;
        transform.position = pos;

        float maxDepth = Mathf.Max(Mathf.Max(cornerHeights[0], cornerHeights[1]), Mathf.Max(cornerHeights[2], cornerHeights[3]));
        bool visible = anyWet && maxDepth >= hideBelowDepth;
        if (waterRenderers != null)
            foreach (var r in waterRenderers) if (r != null && r.enabled != visible) r.enabled = visible;
        if (!visible) return;

        for (int k = 0; k < 4 && !meshDirty; k++)
            if (Mathf.Abs(cornerHeights[k] - appliedHeights[k]) > MeshUpdateStep) meshDirty = true;
        if (!meshDirty) return;

        float yScale = Mathf.Approximately(transform.lossyScale.y, 0f) ? 1f : transform.lossyScale.y;
        for (int v = 0; v < baseVertices.Length; v++)
        {
            int o = v * 4;
            float h = vertexWeights[o] * cornerHeights[0] + vertexWeights[o + 1] * cornerHeights[1]
                    + vertexWeights[o + 2] * cornerHeights[2] + vertexWeights[o + 3] * cornerHeights[3];
            h = PerturbedHeight(h, vertexNoise[v]);
            h -= shoreBias * (1f - Mathf.Clamp01(h / 0.05f));
            workVertices[v] = new Vector3(baseVertices[v].x, h / yScale, baseVertices[v].z);
        }
        waterMesh.vertices = workVertices;
        waterMesh.RecalculateBounds();
        for (int k = 0; k < 4; k++) appliedHeights[k] = cornerHeights[k];
        meshDirty = false;
    }

#if UNITY_EDITOR
    // 选中 RisingWater 时在四个角标出节点名和地形高程, 用来核对 north 选得对不对
    void OnDrawGizmosSelected()
    {
        var mf = GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null || nodeTerrainElevation == null || nodeTerrainElevation.Length < 4) return;
        Bounds bd = originalMesh != null ? baseBounds : mf.sharedMesh.bounds;
        string[] names = { "SW", "SE", "NW", "NE" };
        bool live = Application.isPlaying && isInitialized && surfaceMode == SurfaceMode.LevelPool && waterMesh != null;
        for (int i = 0; i < 4; i++)
        {
            float e = i % 2, n = i / 2, a, b;
            switch (north)
            {
                case NorthAxis.PlusX:  a = n;      b = 1f - e; break;
                case NorthAxis.MinusZ: a = 1f - e; b = 1f - n; break;
                case NorthAxis.MinusX: a = 1f - n; b = e;      break;
                default:               a = e;      b = n;      break;
            }
            Vector3 p = transform.TransformPoint(new Vector3(Mathf.Lerp(bd.min.x, bd.max.x, a), 0f, Mathf.Lerp(bd.min.z, bd.max.z, b)));
            p.y = -groundOffset;
            Gizmos.color = nodeTerrainElevation[i] < -0.8f ? Color.cyan : Color.yellow;
            Gizmos.DrawSphere(p, 1f);
            string label = $"{names[i]}  ground {nodeTerrainElevation[i]:F2} m";
            if (live) label += $"  surface {cornerHeights[i]:+0.00;-0.00} m";
            UnityEditor.Handles.Label(p + Vector3.up * 3f, label);
        }
    }
#endif

    void MoveWaterSurface()
    {
        if (LevelPoolActive)
        {
            MoveLevelPool();
            return;
        }
        if (meshFilter != null && originalMesh != null && meshFilter.sharedMesh != originalMesh) meshFilter.sharedMesh = originalMesh;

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
