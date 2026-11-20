using System;
using TMPro;
using UnityEngine;

/// <summary>
/// The in-scene information panel (Section 4.6): experiment name, the model date and hour on display, the
/// rainfall rate and wind speed of that hour, the modeled water depth at the user's position, and a fixed caption. Attach to the scenario sign next to the
/// TextMeshPro label that ScenarioSwitcher updates; the panel rewrites that label every frame.
/// With followCamera the sign stays in front of the user (for joystick locomotion on the Meta Quest 2);
/// without it the sign is world-locked (Apple Vision Pro, where it is also the pinch target).
/// </summary>
public class SceneInfoPanel : MonoBehaviour
{
    [Header("References (found automatically when empty)")]
    public TMP_Text text;
    public ScenarioSwitcher switcher;
    public FloodLevelMover mover;
    public HurricaneRainDriver rainDriver;

    [Header("Lines")]
    public bool showTime = true;
    public bool showDepth = true;
    public bool showForcing = true;
    [TextArea] public string caption = "Modeled depth from a simulation without municipal drainage";
    [Tooltip("Rich-text size of the time and depth lines relative to the experiment name")]
    public string detailSize = "72%";
    public string captionSize = "58%";

    [Header("Follow the user (Quest)")]
    public bool followCamera = false;
    public Vector3 followOffset = new Vector3(0f, -0.25f, 1.8f);   // right, up, forward of the user's head
    public float followSmoothing = 4f;

    /// <summary>One more line for the sign, set by another script and shown above the caption; empty for none.</summary>
    [NonSerialized] public string extraLine = "";

    private FloodSceneConfig cfg;
    private Camera cam;
    private string lastText = "";

    void Start()
    {
        if (text == null) text = GetComponentInChildren<TMP_Text>(true);
        if (switcher == null) switcher = FindFirstObjectByType<ScenarioSwitcher>();
        if (mover == null) mover = FindFirstObjectByType<FloodLevelMover>();
        if (rainDriver == null) rainDriver = FindFirstObjectByType<HurricaneRainDriver>();
        cfg = FloodSceneConfig.Instance;
    }

    void LateUpdate()
    {
        if (cam == null) cam = Camera.main;
        if (followCamera && cam != null) Follow();
        if (text == null) return;
        string s = Compose();
        if (s != lastText) { text.text = s; lastText = s; }
    }

    string Compose()
    {
        string line = switcher != null ? switcher.LabelOf(switcher.Current) : "";
        if (showTime && mover != null && mover.IsInitialized && cfg != null && cfg.Loaded && cfg.Export.time_utc != null && cfg.Export.time_utc.Length > 0)
        {
            int i = Mathf.Clamp(mover.CurrentIndex, 0, cfg.Export.time_utc.Length - 1);
            var t = DateTimeOffset.FromUnixTimeSeconds(cfg.Export.time_utc[i]).UtcDateTime;
            line += $"\n<size={detailSize}>{t:d MMM yyyy, HH:00} UTC</size>";
        }
        if (showForcing && mover != null && mover.IsInitialized && cfg != null && cfg.Loaded && cfg.Export.rain_mm_h != null && cfg.Export.rain_mm_h.Length > 0)
        {
            // the values of the hour named on the line above, as they stand in the forcing file; the rain and the
            // water surface move between the hours, the readout does not
            int i = Mathf.Clamp(mover.CurrentIndex, 0, cfg.Export.rain_mm_h.Length - 1);
            float rain = cfg.Export.rain_mm_h[i];
            float wind = cfg.Export.wind_speed_mps[i];
            if (rainDriver != null && !rainDriver.RainOn) rain = 0f;
            if (rainDriver != null && !rainDriver.WindOn) wind = 0f;
            line += $"\n<size={detailSize}>rain {rain:F1} mm/h, wind {wind:F1} m/s</size>";
        }
        if (showDepth && mover != null && mover.SurfaceReady && cam != null)
        {
            float h = mover.HeightAtWorld(cam.transform.position);
            line += $"\n<size={detailSize}>" + (mover.SurfaceVisible && h > 0.005f ? $"water depth here {h:F2} m" : "no standing water here") + "</size>";
        }
        if (!string.IsNullOrEmpty(extraLine)) line += $"\n<size={detailSize}>{extraLine}</size>";
        if (!string.IsNullOrEmpty(caption)) line += $"\n<size={captionSize}><color=#A8B8C8>{caption}</color></size>";
        return line;
    }

    void Follow()
    {
        Vector3 fwd = cam.transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3 target = cam.transform.position + right * followOffset.x + Vector3.up * followOffset.y + fwd * followOffset.z;
        float k = 1f - Mathf.Exp(-followSmoothing * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, target, k);
        Vector3 look = transform.position - cam.transform.position; look.y = 0f;
        if (look.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(look), k);
    }
}
