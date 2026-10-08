using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Captures the figure panels (editor Play mode only): press the hotkey in the Game view and the scene is
/// frozen at every listed hour for every experiment of the configuration and saved as PNG.
/// </summary>
public class FigureCapture : MonoBehaviour
{
    [Header("Output")]
    public string outputDir = "/Users/com/Desktop/Chapter3/figures";
    public int superSize = 2;
    public Key hotkey = Key.F9;

    [Header("Hours to capture (step 0 = start of the window)")]
    public int[] steps = new int[] { 24, 96 };

    [Header("References (found automatically when empty)")]
    public CSVParser parser;
    public FloodLevelMover mover;
    public HurricaneRainDriver rainDriver;
    public ScenarioSwitcher switcher;
    [Tooltip("Hide the scenario sign while capturing")]
    public bool hideSign = false;
    [Tooltip("When the sign is shown, scale it up by this factor during the captures so its text stays legible in the printed figure; restored afterwards")]
    public float signScale = 2.2f;

    private bool running = false;

    void Start()
    {
        if (parser == null) parser = FindFirstObjectByType<CSVParser>();
        if (mover == null) mover = FindFirstObjectByType<FloodLevelMover>();
        if (rainDriver == null) rainDriver = FindFirstObjectByType<HurricaneRainDriver>();
        if (switcher == null) switcher = FindFirstObjectByType<ScenarioSwitcher>();
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (!running && kb != null && kb[hotkey].wasPressedThisFrame) StartCoroutine(CaptureAll());
    }

    IEnumerator CaptureAll()
    {
#if UNITY_EDITOR
        running = true;
        Directory.CreateDirectory(outputDir);
        var cfg = FloodSceneConfig.Instance;
        GameObject sign = null;
        if (switcher != null)
        {
            if (switcher.pinchTarget != null) sign = switcher.pinchTarget.gameObject;
            else if (switcher.label != null) sign = switcher.label.gameObject;
            if (sign != null && !sign.activeSelf) sign = null;
        }
        Vector3 signScale0 = Vector3.one;
        if (sign != null && hideSign) sign.SetActive(false);
        else if (sign != null && signScale > 0f && !Mathf.Approximately(signScale, 1f)) { signScale0 = sign.transform.localScale; sign.transform.localScale = signScale0 * signScale; }
        foreach (int step in steps)
            for (int r = 0; r < cfg.ExperimentCount; r++)
            {
                if (!parser.LoadExperiment(r)) continue;
                mover.freeze = true; mover.freezeStep = step;
                mover.Reinitialize();
                if (switcher != null) switcher.SetCurrent(r);
                yield return null;
                yield return null;
                rainDriver.SetExperiment(r);
                yield return new WaitForSeconds(1.0f);
                yield return new WaitForEndOfFrame();
                string file = Path.Combine(outputDir, $"fig_step{step}_{cfg.Experiment(r).name}.png");
                ScreenCapture.CaptureScreenshot(file, superSize);
                Debug.Log($"[FigureCapture] {file}");
                yield return new WaitForSeconds(1.0f);
            }
        if (sign != null && hideSign) sign.SetActive(true);
        else if (sign != null) sign.transform.localScale = signScale0;
        Debug.Log("[FigureCapture] done");
        running = false;
#else
        yield break;
#endif
    }
}
