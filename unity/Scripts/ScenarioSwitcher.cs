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
/// Lets the user cycle through the experiments of the configuration inside the headset. One trigger loads
/// the next hydrograph (by the name pattern of the configuration), keeps the current hour of the window and
/// switches the rain driver to that experiment; the forcing file is shared by all experiments.
///
/// Triggers: the controller button named in controllerButton (Meta Quest 2 and any XR controller or gamepad);
/// on the Apple Vision Pro a pinch while looking at pinchTarget (a sign with a collider; any pinch if empty);
/// in the editor the key in editorKey.
/// </summary>
public class ScenarioSwitcher : MonoBehaviour
{
    [Header("Labels (empty = '<name>  <label>' from the configuration)")]
    public string[] labels = new string[0];

    [Header("References (found automatically when empty)")]
    public CSVParser parser;
    public FloodLevelMover mover;
    public HurricaneRainDriver rainDriver;

    [Header("Input")]
    public Key editorKey = Key.Space;
    [Tooltip("Control name on the controller, e.g. primaryButton (A/X) or secondaryButton (B/Y)")]
    public string controllerButton = "primaryButton";
    [Tooltip("Vision Pro: the object (with a collider) the user must look at and pinch. Empty = any pinch.")]
    public Collider pinchTarget;
    public float debounceSeconds = 0.8f;

    [Header("Optional label (TextMeshPro text, updated on every switch)")]
    public TMPro.TMP_Text label;

    public int Current => index;
    public int Count => FloodSceneConfig.Instance.ExperimentCount;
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
        if (parser != null) index = parser.CurrentExperiment;
        if (rainDriver != null) rainDriver.experimentIndex = index;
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
            foreach (var dev in InputSystem.devices)
            {
                if (dev is Keyboard || dev is Mouse || dev is Touchscreen) continue;
                var b = dev.TryGetChildControl<ButtonControl>(controllerButton);
                if (b != null && b.wasPressedThisFrame) return true;
            }
#if UNITY_VISIONOS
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

    /// <summary>Record experiment i as current and update the label without touching the data (FigureCapture).</summary>
    public void SetCurrent(int i) { index = Mathf.Clamp(i, 0, Mathf.Max(0, Count - 1)); ShowLabel(); }

    public void Next() { Select((index + 1) % Mathf.Max(1, Count)); }

    public void Select(int i)
    {
        if (i < 0 || i >= Count) { Debug.LogWarning($"[ScenarioSwitcher] no experiment {i}"); return; }
        if (parser == null || mover == null || rainDriver == null) { Debug.LogError("[ScenarioSwitcher] missing parser, mover or rain driver"); return; }
        StartCoroutine(Apply(i));
    }

    IEnumerator Apply(int i)
    {
        switching = true;
        index = i; lastSwitch = Time.time;
        if (!parser.LoadExperiment(i)) { switching = false; yield break; }
        mover.ReloadData();                       // new series, same hour of the window
        yield return null;
        yield return null;
        rainDriver.SetExperiment(i);              // rain and waves for the new experiment
        ShowLabel();
        Debug.Log($"[ScenarioSwitcher] {LabelOf(i)}");
        switching = false;
    }

    public string LabelOf(int i)
    {
        if (labels != null && i < labels.Length && !string.IsNullOrEmpty(labels[i])) return labels[i];
        var e = FloodSceneConfig.Instance.Experiment(i);
        return e != null ? $"{e.name}  {e.label}" : ("Exp" + (i + 1));
    }

    void ShowLabel() { if (label != null) label.text = LabelOf(index); }
}
