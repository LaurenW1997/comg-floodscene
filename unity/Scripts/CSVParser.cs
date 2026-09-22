using UnityEngine;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;

public class CSVParser : MonoBehaviour
{
    public TextAsset floodCsvFile;
    public FloodDataSet floodData = new FloodDataSet();
    
    [System.Serializable]
    public struct CoordDef {
        public float x;
        public float z;
        public float lat;
        public float lon;
        public CoordDef(float _x, float _z, float _lat, float _ln) { x=_x; z=_z; lat=_lat; lon=_ln; }
    }

    // 锚点信息 (已硬编码)
    private readonly CoordDef[] FixedAnchors = new CoordDef[]
    {
        // grid nodes (y1345,x3891) (y1345,x3892) (y1346,x3891) (y1346,x3892), CSV column order
        new CoordDef(3f, 5f, 29.954933f, -90.069618f),
        new CoordDef(4f, 5f, 29.954933f, -90.068581f),
        new CoordDef(3f, 6f, 29.955833f, -90.069618f),
        new CoordDef(4f, 6f, 29.955833f, -90.068581f)
    };
    
    // 最终修正：只使用逗号作为分隔符 (为 WSE_CLEAN.txt 优化)
    private readonly char[] delimiters = new char[] { ',' };

    void Awake()
    {
        if (floodCsvFile != null) ParseData();
    }

    public void ParseData()
    {
        // 1. 初始化锚点结构
        InitializeAnchorPoints();
        
        StringReader reader = new StringReader(floodCsvFile.text);
        
        // 2. 跳过表头行 (跳过 1 行表头: "TimeIndex,WSE_A,...")
        if (reader.ReadLine() == null) return;
        
        string line;
        int timeStepCount = 0;

        // 3. 循环读取数据
        while ((line = reader.ReadLine()) != null)
        {
            string trimmedLine = line.Trim();
            
            // 关键修正：如果行是空的或只有空格，则跳过
            if (string.IsNullOrEmpty(trimmedLine)) continue;
            
            string[] values = trimmedLine.Split(delimiters, System.StringSplitOptions.RemoveEmptyEntries);
            
            // 检查列数：确保至少有 5 列（TimeIndex + 4列 WSE）
            if (values.Length < 5) continue;
            
            for (int i = 0; i < floodData.anchorPoints.Count; i++)
            {
                // WSE 数据在 values[1] 到 values[4]
                if (float.TryParse(values[i + 1], out float wse_mm))
                {
                    // 核心转换：毫米 (mm) -> 米 (m)
                    float wse_m = wse_mm / 1000f;
                    floodData.anchorPoints[i].wseTimeSeries.Add(wse_m);
                }
            }
            timeStepCount++;
        }
        
        floodData.totalTimeSteps = timeStepCount;
        
        if (timeStepCount > 0)
        {
            Debug.Log($"SUCCESS! Data successfully loaded and parsed. Total time steps: {timeStepCount}.");
        }
        else
        {
             // 最终错误信息
             Debug.LogError("FATAL DATA ERROR: Anchor points initialized, but 0 time steps were read. File is likely empty or structure is wrong.");
        }
    }

    private void InitializeAnchorPoints()
    {
        floodData.anchorPoints.Clear();
        foreach (var def in FixedAnchors)
        {
            // 注意：这里使用简化的坐标 (3f, 5f) 来避免大规模数字带来的浮点精度问题
            floodData.anchorPoints.Add(new AnchorPoint(def.x, def.z, def.lat, def.lon));
        }
    }
}
