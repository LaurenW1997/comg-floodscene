using System.Collections.Generic;

// 存储单个锚点的固定坐标和 WSE 时间序列
[System.Serializable]
public class AnchorPoint
{
    public float gridX;
    public float gridZ;
    public float lat;
    public float lon;
    
    // 所有时间步的 WSE 数据 (已转换为米)
    public List<float> wseTimeSeries = new List<float>();

    public AnchorPoint(float x, float z, float lt, float ln)
    {
        gridX = x;
        gridZ = z;
        lat = lt;
        lon = ln;
    }
}

[System.Serializable]
public class FloodDataSet
{
    // 关键修正: 初始化必须是 AnchorPoint 类型
    public List<AnchorPoint> anchorPoints = new List<AnchorPoint>();
    public int totalTimeSteps;
}
