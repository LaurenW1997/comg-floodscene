using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

/// <summary>
/// Lets the user switch between the four forcing experiments inside the headset.
/// Attach to the Rain Driver object and drag the four CSV files (Exp1..Exp4) in order.
/// One press cycles to the next experiment: the CSV is re-parsed, the water plane is
/// reset to the first hour, the rain driver takes the matching scenario and re-warms.
/// The JSON forcing file is shared by all four experiments; the rain driver zeroes the
/// removed component itself according to the scenario.
///
/// Input (any of these):
///   - keyboard key (editor), default Space
///   - a controller button by control name, default "primaryButton" (A on the right
///     Quest controller, X on the left), on any XR controller or gamepad
///   - a touch or pinch: on visionOS the PolySpatial pinch arrives as a touch
/// </summary>
public class ScenarioSwitcher : MonoBehaviour
{
    [Header("Exported files, in Exp1..Exp4 order")]
    public TextAsset[] csvFiles = new TextAsset[4];
    public string[] labels = { "Exp1  full forcing", "Exp2  wind removed", "Exp3  precipitation removed", "Exp4  both removed" };

    [Header("References (found automatically when empty)")]
    public CSVParser parser;
    public FloodLevelMover mover;
    public HurricaneRainDriver rainDriver;

    [Header("Input")]
    public Key editorKey = Key.Space;
    [Tooltip("Control name on the controller, e.g. primaryButton (A/X) or secondaryButton (B/Y)")]
    public string controllerButton = "primaryButton";
    [Tooltip("Also switch on a touch or pinch (visionOS pinch is delivered as a touch)")]
    public bool useTouchOrPinch = true;
    public float debounceSeconds = 0.8f;

    [Header("Optional on-screen label")]
    public TextMesh label3D;
    public UnityEngine.UI.Text labelUI;

    public int Current => index;
    private int index = 0;
    private float lastSwitch = -10f;
    private bool switching = false;

    void Start()
    {
        if (parser == null) parser = FindFirstObjectByType<CSVParser>();
        if (mover == null) mover = FindFirstObjectByType<FloodLevelMover>();
        if (rainDriver == null) rainDriver = FindFirstObjectByType<HurricaneRainDriver>();
        // start from whichever CSV the parser already holds
        for (int i = 0; i < csvFiles.Length; i++)
            if (csvFiles[i] != null && parser != null && parser.floodCsvFile == csvFiles[i]) { index = i; break; }
        if (rainDriver != null) rainDriver.scenario = (HurricaneRainDriver.Scenario)index;
        ShowLabel();
    }

    void Update()
    {
        if (switching || Time.time - lastSwitch < debounceSeconds) return;
        if (Pressed()) Next();
    }

    bool Pressed()
    {
        var kb = Keyboard.current;
        if (kb != null && kb[editorKey].wasPressedThisFrame) return true;
        var gp = Gamepad.current;
        if (gp != null && gp.buttonSouth.wasPressedThisFrame) return true;
        if (!string.IsNullOrEmpty(controllerButton))
        {
            foreach (var dev in InputSystem.devices)
            {
                if (dev is Keyboard || dev is Mouse || dev is Touchscreen) continue;
                var b = dev.TryGetChildControl<ButtonControl>(controllerButton);
                if (b != null && b.wasPressedThisFrame) return true;
            }
        }
        if (useTouchOrPinch)
        {
            var ts = Touchscreen.current;
            if (ts != null && ts.primaryTouch.press.wasPressedThisFrame) return true;
        }
        return false;
    }

    /// <summary>Cycle to the next experiment.</summary>
    public void Next() { Select((index + 1) % Mathf.Max(1, csvFiles.Length)); }

    /// <summary>Select experiment i (0 = Exp1 .. 3 = Exp4).</summary>
    public void Select(int i)
    {
        if (i < 0 || i >= csvFiles.Length || csvFiles[i] == null) { Debug.LogWarning($"[ScenarioSwitcher] no CSV for index {i}"); return; }
        if (parser == null || mover == null || rainDriver == null) { Debug.LogError("[ScenarioSwitcher] missing parser, mover or rain driver"); return; }
        StartCoroutine(Apply(i));
    }

    IEnumerator Apply(int i)
    {
        switching = true;
        index = i; lastSwitch = Time.time;
        parser.floodCsvFile = csvFiles[i];
        parser.ParseData();                       // replaces the anchor series in place
        mover.Reinitialize();                     // water plane back to hour 0 of the new file
        rainDriver.scenario = (HurricaneRainDriver.Scenario)i;
        yield return null;                        // let the mover initialise on the new data
        yield return null;
        rainDriver.ReprewarmNow();                // rain and waves for the new scenario
        ShowLabel();
        Debug.Log($"[ScenarioSwitcher] {labels[i]}");
        switching = false;
    }

    void ShowLabel()
    {
        string t = (index < labels.Length) ? labels[index] : ("Exp" + (index + 1));
        if (label3D != null) label3D.text = t;
        if (labelUI != null) labelUI.text = t;
    }
}
