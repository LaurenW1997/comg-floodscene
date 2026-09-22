using UnityEngine;
using System.Collections.Generic;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SpatialFloodVisualizer : MonoBehaviour
{
    [Header("Data Source")]
    public CSVParser dataParser;

    [Header("Visual Settings")]
    public Material waterMaterial;

    [Header("Grid Settings")]
    [Tooltip("网格分辨率，100-150 是 Vision Pro 的推荐甜点区")]
    public int gridSize = 120;
    public float areaSize = 200f;

    [Header("Time Control")]
    public float durationPerStep = 1.0f;
    public bool autoPlay = true;

    [Header("Hurricane Storm Physics")]
    [Tooltip("大涌浪的高度 (Swell)")]
    public float swellHeight = 0.5f;
    [Tooltip("大涌浪的波长")]
    public float swellLength = 15.0f;
    [Tooltip("大涌浪的速度")]
    public float swellSpeed = 1.2f;

    [Header("Wind Chop Details")]
    [Tooltip("风暴碎浪的高度")]
    public float chopHeight = 0.2f;
    [Tooltip("碎浪的频率")]
    public float chopFrequency = 0.8f;
    [Tooltip("碎浪的流动速度")]
    public float chopSpeed = 2.5f;

    // --- 内部变量 ---
    private Mesh mesh;
    private Vector3[] vertices;
    private Vector3[] normals; // 我们手动管理法线，不依赖 Unity 计算
    private List<AnchorPoint> anchorPoints;
    
    // 动画状态
    private int currentIndex = 0;
    private int nextIndex = 1;
    private float lerpTimer = 0f;

    // 缓存权重 [vertexIndex][anchorIndex]
    private float[][] cachedWeights;

    void Start()
    {
        if (dataParser == null || dataParser.floodData.anchorPoints.Count < 1)
        {
            Debug.LogError("Data Source Missing!");
            enabled = false;
            return;
        }

        InitializeMesh();
        
        anchorPoints = dataParser.floodData.anchorPoints;
        
        Debug.Log($"[FloodVis] Precomputing weights for {vertices.Length} vertices...");
        PrecomputeIDWWeights();
    }

    void Update()
    {
        if (!autoPlay || dataParser.floodData.totalTimeSteps <= 1) return;

        // 1. 时间步进逻辑
        lerpTimer += Time.deltaTime / durationPerStep;
        if (lerpTimer >= 1.0f)
        {
            lerpTimer -= 1.0f;
            currentIndex = nextIndex;
            nextIndex = (currentIndex + 1) % dataParser.floodData.totalTimeSteps;
        }

        // 2. 核心渲染循环
        UpdateWaterSurface();
    }

    void UpdateWaterSurface()
    {
        float time = Time.time;
        
        // 使用 SmoothStep 让时间插值更丝滑，避免机械感
        float smoothT = Mathf.SmoothStep(0f, 1f, lerpTimer);

        // 预计算波浪参数以节省循环内的开销
        float swellK = 2 * Mathf.PI / swellLength; // Wave Number
        float swellOffset = swellSpeed * time;
        
        float chopOffset = chopSpeed * time;

        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 finalPos = vertices[i];
            
            // --- A. 数据驱动的水位 (IDW) ---
            float dataHeight = 0f;
            // 假设 anchorPoints 数量不多 (<20)，这个循环在 CPU 还可以接受
            // 如果 anchor 非常多，建议只取最近的 4 个
            for (int j = 0; j < anchorPoints.Count; j++)
            {
                float w = cachedWeights[i][j];
                if (w < 0.001f) continue; // 忽略微小权重优化性能

                float h1 = anchorPoints[j].wseTimeSeries[currentIndex];
                float h2 = anchorPoints[j].wseTimeSeries[nextIndex];
                
                // 线性混合两个时间点
                dataHeight += Mathf.Lerp(h1, h2, smoothT) * w;
            }

            // --- B. 风暴波浪算法 (Sum of Sines) ---
            // 1. 大涌浪 (Swell) - 沿 Z 轴移动
            float swellPhase = finalPos.x * 0.2f + finalPos.z * swellK + swellOffset;
            float swellY = Mathf.Sin(swellPhase) * swellHeight;

            // 2. 碎浪 (Chop) - 稍微带有角度，制造混乱感
            // 使用 Perlin Noise 模拟不规则的风吹水面
            float noiseInput = (finalPos.x * chopFrequency) + (finalPos.z * chopFrequency * 0.8f) + chopOffset;
            float chopY = (Mathf.PerlinNoise(noiseInput, chopOffset * 0.5f) - 0.5f) * 2.0f * chopHeight;

            // 叠加高度：基准水位 + 涌浪 + 碎浪
            finalPos.y = dataHeight + swellY + chopY;
            vertices[i] = finalPos;

            // --- C. 解析法线计算 (Analytic Normals Approximation) ---
            // 这是一个近似值，比 RecalculateNormals 快得多，且足够产生波光粼粼的效果
            // 核心思想：法线是切线的叉积。我们主要根据 Swell 的导数来算。
            
            // Swell 的导数 (Cosine)
            float dSwell = Mathf.Cos(swellPhase) * swellK * swellHeight;
            
            // 构建近似法线：(-dy/dx, 1, -dy/dz)
            // 这里我们主要考虑 Z 方向的导数 (因为涌浪主要沿 Z)
            Vector3 fakeNormal = new Vector3(0, 1, -dSwell);
            
            // 加上一点随机扰动模拟碎浪的法线 (Optional but adds realism)
            fakeNormal.x += (Mathf.PerlinNoise(noiseInput + 50, time) - 0.5f) * chopHeight * 2;
            fakeNormal.z += (Mathf.PerlinNoise(noiseInput - 50, time) - 0.5f) * chopHeight * 2;

            normals[i] = fakeNormal.normalized;
        }

        // 应用数据
        mesh.vertices = vertices;
        mesh.normals = normals; // 极速更新法线
        
        // Bounds 也是个耗时操作，如果水面不会突然变得巨大，可以不每帧更新，或者手动设置一个很大的 Bounds
        // mesh.RecalculateBounds();
    }

    private void InitializeMesh()
    {
        mesh = new Mesh();
        mesh.MarkDynamic(); // 关键：告诉 Unity 这个 Mesh 会频繁改动
        GetComponent<MeshFilter>().sharedMesh = mesh;
        
        // 如果没有材质，给一个默认的
        MeshRenderer renderer = GetComponent<MeshRenderer>();
        if (renderer.material == null && waterMaterial != null) renderer.material = waterMaterial;

        vertices = new Vector3[gridSize * gridSize];
        normals = new Vector3[gridSize * gridSize];
        Vector2[] uvs = new Vector2[gridSize * gridSize];
        int[] triangles = new int[(gridSize - 1) * (gridSize - 1) * 6];

        float step = areaSize / (gridSize - 1);
        float offset = areaSize / 2f;

        for (int z = 0; z < gridSize; z++)
        {
            for (int x = 0; x < gridSize; x++)
            {
                int i = z * gridSize + x;
                vertices[i] = new Vector3(x * step - offset, 0, z * step - offset);
                uvs[i] = new Vector2((float)x / (gridSize - 1), (float)z / (gridSize - 1));
                normals[i] = Vector3.up; // 初始法线
            }
        }

        int t = 0;
        for (int z = 0; z < gridSize - 1; z++)
        {
            for (int x = 0; x < gridSize - 1; x++)
            {
                int i = z * gridSize + x;
                triangles[t++] = i;
                triangles[t++] = i + gridSize;
                triangles[t++] = i + 1;
                triangles[t++] = i + 1;
                triangles[t++] = i + gridSize;
                triangles[t++] = i + gridSize + 1;
            }
        }

        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.uv = uvs;
        mesh.normals = normals;
        
        // 手动设置一个巨大的包围盒，避免 Update 中每帧计算 Bounds
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(areaSize, 50f, areaSize));
    }

    // IDW 预计算保持不变 (除了加了些简单的优化逻辑)
    void PrecomputeIDWWeights()
    {
        int vCount = vertices.Length;
        int aCount = anchorPoints.Count;
        cachedWeights = new float[vCount][];

        for (int i = 0; i < vCount; i++)
        {
            cachedWeights[i] = new float[aCount];
            double sum = 0;
            float vx = vertices[i].x;
            float vz = vertices[i].z;

            // 1. 计算距离平方
            for (int j = 0; j < aCount; j++)
            {
                float dx = vx - anchorPoints[j].gridX;
                float dz = vz - anchorPoints[j].gridZ;
                float distSq = dx*dx + dz*dz;
                
                // 距离加权优化：使用 power 3 可以让局部影响更明显，避免过于平滑
                float w = 1.0f / Mathf.Pow(Mathf.Max(0.01f, distSq), 1.5f);
                cachedWeights[i][j] = w;
                sum += w;
            }

            // 2. 归一化
            if (sum > 0)
            {
                for (int j = 0; j < aCount; j++)
                    cachedWeights[i][j] /= (float)sum;
            }
        }
    }
}
