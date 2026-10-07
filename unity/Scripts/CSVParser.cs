using UnityEngine;
using System.Collections.Generic;
using System.IO;
using System.Globalization;

/// <summary>
/// Reads a hydrograph CSV (time, one column per anchor node, ponded depth in mm) into per-node series in metres.
/// The columns are named y<row>_x<col> and must match, in order, the nodes of the forcing file loaded by
/// FloodSceneConfig. ScenarioSwitcher sets floodCsvFile when the user changes experiment.
/// </summary>
public class CSVParser : MonoBehaviour
{
    [Tooltip("Hydrograph of the experiment shown at start. Leave empty to load the first experiment of the configuration.")]
    public TextAsset floodCsvFile;
    public FloodDataSet floodData = new FloodDataSet();
    public int CurrentExperiment { get; private set; } = 0;

    private readonly char[] delimiters = { ',' };

    void Awake()
    {
        var cfg = FloodSceneConfig.Instance;
        if (floodCsvFile == null && cfg.Loaded) floodCsvFile = cfg.LoadHydrograph(0);
        if (floodCsvFile != null) ParseData();
    }

    /// <summary>Load the hydrograph of experiment i (by the configuration) and parse it.</summary>
    public bool LoadExperiment(int i)
    {
        var t = FloodSceneConfig.Instance.LoadHydrograph(i);
        if (t == null) return false;
        floodCsvFile = t; CurrentExperiment = i;
        ParseData();
        return true;
    }

    public void ParseData()
    {
        var cfg = FloodSceneConfig.Instance;
        floodData.anchorPoints.Clear();
        floodData.totalTimeSteps = 0;
        var reader = new StringReader(floodCsvFile.text);
        string header = reader.ReadLine();
        if (header == null) { Debug.LogError("[CSVParser] empty hydrograph file"); return; }
        string[] cols = header.Trim().Split(delimiters);
        for (int i = 1; i < cols.Length; i++) floodData.anchorPoints.Add(new AnchorPoint(cols[i].Trim()));
        int n = floodData.anchorPoints.Count;
        if (cfg.Loaded)
        {
            if (n != cfg.NodeCount)
                Debug.LogError($"[CSVParser] {floodCsvFile.name}: {n} node columns but the forcing file lists {cfg.NodeCount} nodes");
            else
                for (int i = 0; i < n; i++)
                {
                    var a = floodData.anchorPoints[i]; var e = cfg.Export.nodes[i];
                    if (a.y != e.y || a.x != e.x)
                        Debug.LogError($"[CSVParser] column {i} is {a.column} but node {i} of the forcing file is y{e.y}_x{e.x}; the two files must list the nodes in the same order");
                }
        }
        float toMetres = 0.001f;   // the export writes millimetres
        if (cfg.Loaded && cfg.Export.depth_unit == "m") toMetres = 1f;
        string line; int steps = 0;
        while ((line = reader.ReadLine()) != null)
        {
            string t = line.Trim();
            if (string.IsNullOrEmpty(t)) continue;
            string[] v = t.Split(delimiters);
            if (v.Length < n + 1) continue;
            for (int i = 0; i < n; i++)
            {
                if (float.TryParse(v[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float mm))
                    floodData.anchorPoints[i].wseTimeSeries.Add(mm * toMetres);
                else
                    floodData.anchorPoints[i].wseTimeSeries.Add(0f);
            }
            steps++;
        }
        floodData.totalTimeSteps = steps;
        if (cfg.Loaded && cfg.Steps != steps)
            Debug.LogError($"[CSVParser] {floodCsvFile.name} has {steps} hourly rows but the forcing file has {cfg.Steps}; both must cover the same window");
        if (steps > 0) Debug.Log($"[CSVParser] {floodCsvFile.name}: {n} nodes, {steps} hourly rows");
        else Debug.LogError("[CSVParser] no data rows read from " + floodCsvFile.name);
    }
}
