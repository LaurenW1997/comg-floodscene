using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Fidelity check of Section 5.1: for every experiment and every integer hour of the window, freeze the scene, sample the
/// height of the water surface mesh at each anchor node and write it next to the exported value. tests/fidelity_check.py
/// reads the files. In the editor press F8 in the Game view (F10 is taken by the Unity Recorder). In a headset build
/// another script can start RunAll and point outputDir at the persistent data path of the device.
/// </summary>
public class FidelityCheck : MonoBehaviour
{
    public string outputDir = "/Users/com/Desktop/Chapter3/validation/fidelity";
    public Key hotkey = Key.F8;
    [Header("References (found automatically when empty)")]
    public CSVParser parser;
    public FloodLevelMover mover;
    public HurricaneRainDriver rainDriver;
    private bool running = false;
    public bool Running => running;

    void Start() { FindReferences(); }

    void FindReferences()
    {
        if (parser == null) parser = FindFirstObjectByType<CSVParser>();
        if (mover == null) mover = FindFirstObjectByType<FloodLevelMover>();
        if (rainDriver == null) rainDriver = FindFirstObjectByType<HurricaneRainDriver>();
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (!running && kb != null && kb[hotkey].wasPressedThisFrame) StartCoroutine(RunAll());
    }

    public IEnumerator RunAll()
    {
        FindReferences();          // a script that has just added this component calls RunAll before Start has run
        if (parser == null || mover == null || rainDriver == null) { Debug.LogError("[FidelityCheck] no parser, mover or rain driver in the scene"); yield break; }
        running = true;
        Directory.CreateDirectory(outputDir);
        var cfg = FloodSceneConfig.Instance;
        var ci = CultureInfo.InvariantCulture;
        for (int r = 0; r < cfg.ExperimentCount; r++)
        {
            if (!parser.LoadExperiment(r)) continue;
            rainDriver.SetExperiment(r);
            var sb = new StringBuilder("hour,node,csv_mm,scene_mm,diff_mm\n");
            float worst = 0f;
            int steps = parser.floodData.totalTimeSteps;
            for (int h = 0; h < steps; h++)
            {
                mover.freeze = true; mover.freezeStep = h;
                mover.ReloadData();
                yield return null;
                yield return null;
                yield return null;
                for (int k = 0; k < cfg.NodeCount; k++)
                {
                    float csvMm = parser.floodData.anchorPoints[k].wseTimeSeries[h] * 1000f;
                    float sceneMm = mover.SampledNodeDepth(k) * 1000f;
                    float d = sceneMm - csvMm;
                    worst = Mathf.Max(worst, Mathf.Abs(d));
                    sb.Append(h).Append(',').Append(k).Append(',').Append(csvMm.ToString("F4", ci)).Append(',')
                      .Append(sceneMm.ToString("F4", ci)).Append(',').Append(d.ToString("F4", ci)).Append('\n');
                }
            }
            string file = Path.Combine(outputDir, $"fidelity_{cfg.Experiment(r).name}.csv");
            File.WriteAllText(file, sb.ToString());
            Debug.Log($"[FidelityCheck] {cfg.Experiment(r).name}: {steps} hours x {cfg.NodeCount} nodes, largest |scene - csv| = {worst:F4} mm -> {file}");
        }
        mover.freeze = false;
        parser.LoadExperiment(0); mover.Reinitialize(); rainDriver.SetExperiment(0);
        running = false;
    }
}
