using System.Collections.Generic;

// One anchor node: its grid indices and its ponded-depth series in metres (from the hydrograph CSV)
[System.Serializable]
public class AnchorPoint
{
    public int y;
    public int x;
    public string column;
    public List<float> wseTimeSeries = new List<float>();

    public AnchorPoint(string col) { column = col; ParseColumn(col, out y, out x); }

    public static bool ParseColumn(string col, out int y, out int x)
    {
        y = x = -1;
        var m = System.Text.RegularExpressions.Regex.Match(col, @"^y(\d+)_x(\d+)$");
        if (!m.Success) return false;
        y = int.Parse(m.Groups[1].Value); x = int.Parse(m.Groups[2].Value);
        return true;
    }
}

[System.Serializable]
public class FloodDataSet
{
    public List<AnchorPoint> anchorPoints = new List<AnchorPoint>();
    public int totalTimeSteps;
}
