using UnityEngine;

public class FloodDataToTexture : MonoBehaviour
{
    [Header("Data Source")]
    public CSVParser dataParser;
    public MeshRenderer roadRenderer; // 拖入你的 Road 物体

    [Header("Texture Settings")]
    public int resolution = 128; // 贴图分辨率，建议和你的 GridSize 接近，比如 128
    public string shaderPropertyName = "_FloodMask"; // Shader 里我们将要用到的属性名

    [Header("Time Control")]
    public float durationPerStep = 1.0f;
    public bool autoPlay = true;
    
    // 内部变量
    private Texture2D floodTexture;
    private Color[] pixelColors;
    private int currentIndex = 0;
    private int nextIndex = 1;
    private float lerpTimer = 0f;

    void Start()
    {
        // 1. 初始化一张空白贴图
        floodTexture = new Texture2D(resolution, resolution, TextureFormat.RFloat, false);
        floodTexture.wrapMode = TextureWrapMode.Clamp; // 防止边缘重复
        floodTexture.filterMode = FilterMode.Bilinear; // 自动平滑插值，让格子不明显
        
        pixelColors = new Color[resolution * resolution];
        
        // 2. 将贴图传给路面材质
        if (roadRenderer != null)
        {
            roadRenderer.material.SetTexture(shaderPropertyName, floodTexture);
        }
    }

    void Update()
    {
        if (!autoPlay || dataParser.floodData.totalTimeSteps <= 1) return;

        // --- 时间循环逻辑 (和你之前一样) ---
        lerpTimer += Time.deltaTime / durationPerStep;
        if (lerpTimer >= 1.0f)
        {
            lerpTimer -= 1.0f;
            currentIndex = nextIndex;
            nextIndex = (currentIndex + 1) % dataParser.floodData.totalTimeSteps;
        }

        UpdateTexture();
    }

    void UpdateTexture()
    {
        // 这里的逻辑是将你的 Grid 数据映射到 Texture 像素上
        // 假设你的 Grid 数据是按行排列的
        
        for (int y = 0; y < resolution; y++)
        {
            for (int x = 0; x < resolution; x++)
            {
                // 注意：你需要根据你的 anchorPoints 结构找到对应的数据点
                // 这里做一个简单的映射演示：
                int dataIndex = Mathf.Clamp(y * resolution + x, 0, dataParser.floodData.anchorPoints.Count - 1);
                
                var point = dataParser.floodData.anchorPoints[dataIndex];
                
                // 获取当前水位
                float h1 = point.wseTimeSeries[currentIndex];
                float h2 = point.wseTimeSeries[nextIndex];
                float currentHeight = Mathf.Lerp(h1, h2, lerpTimer);

                // --- 关键：如何把水位变成颜色 ---
                // 假设：水位 0 是干的，水位 0.2m 就算全湿了
                float wetness = Mathf.InverseLerp(0f, 0.2f, currentHeight);
                
                // 把这个值存入红色通道 (R)
                pixelColors[y * resolution + x] = new Color(wetness, 0, 0, 1);
            }
        }

        // 应用到显存
        floodTexture.SetPixels(pixelColors);
        floodTexture.Apply();
    }
}
