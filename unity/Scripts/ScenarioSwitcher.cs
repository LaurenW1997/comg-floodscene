using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#if UNITY_VISIONOS
using Unity.PolySpatial.InputDevices;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;
#endif

/// <summary>
/// Lets the user switch between the four forcing experiments inside the headset.
/// Attach to the Rain Driver object and drag the four CSV files (Exp1..Exp4) in order.
/// One trigger cycles to the next experiment: the CSV is re-parsed, the water plane is
/// reset to the first hour, the rain driver takes the matching scenario and re-warms.
/// The JSON forcing file is shared by all four experiments; the rain driver zeroes the
/// removed component itself according to the scenario.
///
/// Triggers:
///   - Meta Quest 2 (and any XR controller or gamepad): the button named in
///     controllerButton, default "primaryButton" (A on the right controller, X on the left).
///   - Apple Vision Pro: an indirect pinch while looking at the object assigned to
///     pinchTarget (a sign with a collider). Pinches on anything else are ignored, so the
///     user cannot switch by accident while looking around. If no target is assigned,
///     any pinch switches.
///   - Editor: the key in editorKey, default Space.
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
    [Tooltip("Vision Pro: the object (with a collider) the user must look at and pinch. Leave empty to accept any pinch.")]
    public Collider pinchTarget;
    public float debounceSeconds = 0.8f;

    [Header("Optional label (TextMeshPro 3D text, updated on every switch)")]
    public TMPro.TMP_Text label;

    public int Current => index;
    private int index = 0;
    private float lastSwitch = -10f;
    private bool switching = false;

    void OnEnable()
    {
#if UNITY_VISIONOS
        EnhancedTouchSupport.Enable();
#endif
    }

    void Start()
    {
        if (parser == null) parser = FindFirstObjectByType<CSVParser>();
        if (mover == null) mover = FindFirstObjectByType<FloodLevelMover>();
        if (rainDriver == null) rainDriver = FindFirstObjectByType<HurricaneRainDriver>();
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
#if UNITY_VISIONOS
        // PolySpatial delivers a pinch as a touch whose spatial pointer state names the object hit.
        var touches = Touch.activeTouches;
        for (int i = 0; i < touches.Count; i++)
        {
            var t = touches[i];
            if (t.phase != TouchPhase.Began) continue;
            SpatialPointerState s = EnhancedSpatialPointerSupport.GetPointerState(t);
            if (s.Kind != SpatialPointerKind.IndirectPinch && s.Kind != SpatialPointerKind.DirectPinch && s.Kind != SpatialPointerKind.Touch) continue;
            if (pinchTarget == null) return true;
            var hit = s.targetObject;
            if (hit != null && (hit == pinchTarget.gameObject || hit.transform.IsChildOf(pinchTarget.transform))) return true;
        }
#endif
        return false;
    }

    /// <summary>Record experiment i as the current one and update the label, without touching the data.
    /// For scripts that switch the data themselves (FigureCapture).</summary>
    public void SetCurrent(int i)
    {
        index = Mathf.Clamp(i, 0, Mathf.Max(0, labels.Length - 1));
        ShowLabel();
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
        if (label != null) label.text = t;
    }
}
