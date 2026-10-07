using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

/// <summary>
/// Records the frame time over one complete playback of the window and writes a summary (mean and
/// 99th-percentile frame time, mean frame rate) to Application.persistentDataPath/floodscene_frametimes.txt
/// and to the log. Works in headset builds; enable it for a performance measurement and disable it afterwards.
/// </summary>
public class FrameRateLogger : MonoBehaviour
{
    public bool logging = true;
    [Tooltip("Found automatically when empty")]
    public FloodLevelMover mover;
    private readonly List<float> frames = new List<float>(20000);
    private int lastIndex = -1; private bool started = false; private bool done = false;

    void Start() { if (mover == null) mover = FindFirstObjectByType<FloodLevelMover>(); }

    void Update()
    {
        if (!logging || done || mover == null || !mover.IsInitialized) return;
        int idx = mover.CurrentIndex;
        if (!started) { if (idx == 0 && lastIndex > 0) started = true; lastIndex = idx; if (!started) return; }
        frames.Add(Time.unscaledDeltaTime);
        if (started && idx == 0 && lastIndex > 0 && frames.Count > 10) Finish();
        lastIndex = idx;
    }

    void Finish()
    {
        done = true;
        var sorted = new List<float>(frames); sorted.Sort();
        float mean = 0f; foreach (var f in frames) mean += f; mean /= frames.Count;
        float p99 = sorted[Mathf.Min(sorted.Count - 1, Mathf.FloorToInt(0.99f * sorted.Count))];
        var ci = CultureInfo.InvariantCulture;
        string s = string.Format(ci, "device={0}\nframes={1}\nmean_ms={2:F2}\np99_ms={3:F2}\nmean_fps={4:F1}\nplayback_s={5:F1}\n",
                                 SystemInfo.deviceModel, frames.Count, mean * 1000f, p99 * 1000f, 1f / mean, mean * frames.Count);
        string file = Path.Combine(Application.persistentDataPath, "floodscene_frametimes.txt");
        try { File.WriteAllText(file, s); } catch (System.Exception e) { Debug.LogWarning("[FrameRate] could not write " + file + ": " + e.Message); }
        Debug.Log("[FrameRate] " + s.Replace("\n", "  ") + " -> " + file);
    }
}
