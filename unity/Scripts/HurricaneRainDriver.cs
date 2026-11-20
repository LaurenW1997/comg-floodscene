using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Drives the rain particle systems, the surface agitation and the storm audio from the forcing series of the
/// exported JSON (through FloodSceneConfig), in step with FloodLevelMover. The experiment index selects which
/// components are present: the configuration states for every experiment whether it keeps the rain and the
/// wind, and the removed component is set to zero here, exactly as in the forcing the coupled model received.
/// </summary>
public class HurricaneRainDriver : MonoBehaviour
{
    [Header("Experiment (index into the configuration; ScenarioSwitcher changes it)")]
    public int experimentIndex = 0;

    [Header("Sync (found automatically when empty)")]
    public FloodLevelMover floodMover;

    [Header("Control objects")]
    public ParticleSystem hurricaneRain;
    [Tooltip("Other active rain systems named 'Hurricane Rain*' are added automatically")]
    public List<ParticleSystem> rainSystems = new List<ParticleSystem>();
    [Tooltip("Water renderer; empty = the renderer on the FloodLevelMover object")]
    public MeshRenderer waterRenderer;

    [Header("Rain")]
    public float maxEmissionRate = 12300f;
    [Tooltip("Cap on live drops of each rain system (maxEmissionRate x dropLifetime should not exceed it)")]
    public int maxParticles = 8000;
    [Tooltip("Seconds a drop lives. fallSpeed x dropLifetime should just reach the street from the emitter (15 m above the user)")]
    public float dropLifetime = 0.65f;
    [Tooltip("Rainfall rate (mm/h) at which the emission saturates; square-root mapping")]
    public float rainForMaxEmission = 25f;
    public float minEmissionRate = 100f;
    [Tooltip("Zero-size drops emitted per second while it does not rain, so that the baked rain mesh is refreshed")]
    public float idleEmissionRate = 5f;
    [Tooltip("Multiplies the size of a drop")]
    public float dropSizeScale = 1f;
    [Tooltip("Multiplies the start size of a drop along the two short axes of the rod (x, y) and along its length (z). (1, 1, 1) leaves the particle system as it is")]
    public Vector3 dropAxisScale = Vector3.one;
    [Tooltip("Multiplies the opacity of a drop. 1 leaves the particle system as it is")]
    [Range(0f, 1f)] public float dropAlpha = 1f;
    [Tooltip("Fall speed (m/s); the tilt of the rain is atan(wind x multiplier / fall speed)")]
    public float fallSpeed = 25f;

    [Header("Audio (found automatically when empty)")]
    public StormAmbience ambience;

    [Header("Wind")]
    public float windForceMultiplier = 0.5f;
    public float waveScaleAtRefWind = 0.05f;
    public float bumpStrengthAtRefWind = 0.8f;
    public float detailStrengthAtRefWind = 0.5f;
    public float refWindSpeed = 15f;
    [Tooltip("Lower bound of the wave factor (0 to 1): the ripple left on the water in calm air. 0 = flat when there is no wind")]
    public float calmWaveFactor = 0.4f;

    private FloodSceneConfig cfg;
    private int totalSteps;
    private MaterialPropertyBlock propBlock;
    private static readonly int WaveScaleID = Shader.PropertyToID("_WaveScale");
    private static readonly int BumpStrengthID = Shader.PropertyToID("Vector1_B9F56378");     // _BumpStrength
    private static readonly int DetailStrengthID = Shader.PropertyToID("Vector1_46E42935");   // _DetailStrength
    private bool warnedMismatch = false;
    private readonly Dictionary<ParticleSystem, float> baseDropSize = new Dictionary<ParticleSystem, float>();
    private struct DropShape { public ParticleSystem.MinMaxCurve y, z; public ParticleSystem.MinMaxGradient color; }
    private readonly Dictionary<ParticleSystem, DropShape> baseDropShape = new Dictionary<ParticleSystem, DropShape>();
    private readonly Dictionary<ParticleSystem, Vector3> appliedDropShape = new Dictionary<ParticleSystem, Vector3>();

    public bool RainOn => cfg != null && cfg.Loaded && cfg.Experiment(experimentIndex) != null && cfg.Experiment(experimentIndex).rain;
    public bool WindOn => cfg != null && cfg.Loaded && cfg.Experiment(experimentIndex) != null && cfg.Experiment(experimentIndex).wind;
    public int ForcingSteps => totalSteps;
    /// <summary>Rainfall rate (mm/h) of hour step, before the experiment switch.</summary>
    public float RainAt(int step)
    {
        if (cfg == null || !cfg.Loaded || cfg.Export.rain_mm_h == null || cfg.Export.rain_mm_h.Length == 0) return 0f;
        return cfg.Export.rain_mm_h[Mathf.Clamp(step, 0, cfg.Export.rain_mm_h.Length - 1)];
    }

    void Awake()
    {
        // The rain systems are saved in the scene with a preview emission rate and prewarm, which would put some
        // 20,000 drops in the very first frame. Nothing is emitted until the forcing of the current hour is applied.
        foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
            if (ps.gameObject.name.StartsWith("Hurricane Rain")) { var em = ps.emission; em.rateOverTime = 0f; ps.Clear(true); }
    }

    void Start()
    {
        cfg = FloodSceneConfig.Instance;
        totalSteps = cfg.Loaded ? cfg.Steps : 0;
        if (floodMover == null) floodMover = FindFirstObjectByType<FloodLevelMover>();
        if (waterRenderer == null && floodMover != null) waterRenderer = floodMover.GetComponent<MeshRenderer>();
        if (ambience == null) ambience = FindFirstObjectByType<StormAmbience>();
        propBlock = new MaterialPropertyBlock();
        rainSystems.Clear();
        if (hurricaneRain != null) rainSystems.Add(hurricaneRain);
        foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
            if (ps.gameObject.activeInHierarchy && ps.gameObject.name.StartsWith("Hurricane Rain") && !rainSystems.Contains(ps)) rainSystems.Add(ps);
        foreach (var ps in rainSystems)
        {
            var main = ps.main; main.gravityModifier = 0f;
            if (maxParticles > 0) main.maxParticles = maxParticles;
            if (dropLifetime > 0f) main.startLifetime = dropLifetime;
        }
        Debug.Log($"[RainDriver] {rainSystems.Count} rain systems, {totalSteps} forcing steps, experiment {experimentIndex}");
        ReprewarmNow();
    }

    /// <summary>Select experiment i (rain and wind flags from the configuration) and re-warm the rain.</summary>
    public void SetExperiment(int i) { experimentIndex = i; ReprewarmNow(); }

    /// <summary>Apply the current hour's forcing and re-warm the particle systems with it.</summary>
    public void ReprewarmNow()
    {
        if (cfg == null || !cfg.Loaded || totalSteps == 0 || floodMover == null) return;
        int step0 = Mathf.Clamp(floodMover.freeze ? floodMover.freezeStep : floodMover.CurrentIndex, 0, totalSteps - 1);
        ApplyStep(step0, step0, 0f);
        foreach (var ps in rainSystems)
        {
            if (ps == null) continue;
            ps.Clear(true); ps.Simulate(1.5f, true, true); ps.Play(true);
        }
    }

    void ApplyStep(int i0, int i1, float t)
    {
        var e = cfg.Export;
        float rain = Mathf.Lerp(e.rain_mm_h[i0], e.rain_mm_h[i1], t);
        float wind = Mathf.Lerp(e.wind_speed_mps[i0], e.wind_speed_mps[i1], t);
        float dir = Mathf.LerpAngle(e.wind_dir_deg[i0], e.wind_dir_deg[i1], t);
        if (!RainOn) rain = 0f;
        if (!WindOn) wind = 0f;
        ApplyRain(rain, wind, dir);
        ApplyWaves(wind);
        // audio: the rain loops follow the rainfall with the same square-root scaling as the emission rate, the wind loop the wind;
        // lightning is still gated by the larger of the two linear ratios, as before
        if (ambience != null)
        {
            ambience.SetForcing(Mathf.Sqrt(Mathf.Clamp01(rain / rainForMaxEmission)), Mathf.Clamp01(wind / refWindSpeed));
            ambience.stormIntensity = Mathf.Clamp01(Mathf.Max(rain / rainForMaxEmission, wind / refWindSpeed));
        }
    }

    void Update()
    {
        if (cfg == null || !cfg.Loaded || totalSteps == 0 || floodMover == null || !floodMover.IsInitialized) return;
        if (floodMover.TotalSteps != totalSteps && !warnedMismatch)
        {
            Debug.LogError($"[RainDriver] CSV has {floodMover.TotalSteps} steps, forcing file {totalSteps}; both must cover the same window");
            warnedMismatch = true;
        }
        int i0 = Mathf.Clamp(floodMover.CurrentIndex, 0, totalSteps - 1);
        int i1 = Mathf.Clamp(floodMover.NextIndex, 0, totalSteps - 1);
        ApplyStep(i0, i1, floodMover.LerpT);
    }

    void ApplyRain(float rain, float wind, float dirDeg)
    {
        float rate = maxEmissionRate * Mathf.Sqrt(Mathf.Clamp01(rain / rainForMaxEmission));
        if (rate < minEmissionRate) rate = 0f;
        float rad = dirDeg * Mathf.Deg2Rad;      // direction the wind blows toward
        float force = wind * windForceMultiplier;
        float vx = Mathf.Sin(rad) * force, vz = Mathf.Cos(rad) * force;
        foreach (var ps in rainSystems)
        {
            if (ps == null) continue;
            // With no rain the system keeps emitting a few drops of zero size. A headset that bakes the particles to a
            // mesh does not bake an empty system again, so without them the last real drops would stay on screen.
            var emission = ps.emission; var main = ps.main;
            if (!baseDropSize.TryGetValue(ps, out float size0)) { size0 = main.startSizeMultiplier; baseDropSize[ps] = size0; }
            if (rate > 0f) { emission.rateOverTime = rate; main.startSizeMultiplier = size0 * dropSizeScale * dropAxisScale.x; }
            else { emission.rateOverTime = idleEmissionRate; main.startSizeMultiplier = 0f; }
            ApplyDropShape(ps);
            var vel = ps.velocityOverLifetime; vel.x = vx; vel.z = vz; vel.y = -fallSpeed;
            var follower = ps.GetComponent<RainFollower>();
            if (follower != null)
            {
                float t = follower.offset.y / Mathf.Max(1f, fallSpeed);
                follower.offset.x = -vx * t; follower.offset.z = -vz * t;
            }
        }
    }

    /// <summary>Scale the other two axes of the drop and its opacity. Nothing is touched while the settings are (1, 1, 1) and 1.</summary>
    void ApplyDropShape(ParticleSystem ps)
    {
        var want = new Vector3(dropAxisScale.y, dropAxisScale.z, dropAlpha);
        bool touched = appliedDropShape.TryGetValue(ps, out Vector3 have);
        if (touched ? have == want : want == Vector3.one) return;
        var main = ps.main;
        if (!baseDropShape.TryGetValue(ps, out DropShape b))
        {
            b = new DropShape { y = main.startSizeY, z = main.startSizeZ, color = main.startColor };
            baseDropShape[ps] = b;
        }
        if (main.startSize3D) { main.startSizeY = Scaled(b.y, want.x); main.startSizeZ = Scaled(b.z, want.y); }
        if (b.color.mode == ParticleSystemGradientMode.Color)
        {
            Color c = b.color.color; c.a *= want.z;
            main.startColor = new ParticleSystem.MinMaxGradient(c);
        }
        appliedDropShape[ps] = want;
    }

    static ParticleSystem.MinMaxCurve Scaled(ParticleSystem.MinMaxCurve c, float s)
    {
        switch (c.mode)
        {
            case ParticleSystemCurveMode.Constant: return new ParticleSystem.MinMaxCurve(c.constant * s);
            case ParticleSystemCurveMode.TwoConstants: return new ParticleSystem.MinMaxCurve(c.constantMin * s, c.constantMax * s);
            default: c.curveMultiplier *= s; return c;
        }
    }

    void ApplyWaves(float wind)
    {
        if (waterRenderer == null) return;
        float k = Mathf.Max(calmWaveFactor, Mathf.Clamp01(wind / refWindSpeed));
        waterRenderer.GetPropertyBlock(propBlock);
        propBlock.SetFloat(WaveScaleID, waveScaleAtRefWind * k);
        propBlock.SetFloat(BumpStrengthID, bumpStrengthAtRefWind * k);
        propBlock.SetFloat(DetailStrengthID, detailStrengthAtRefWind * k);
        waterRenderer.SetPropertyBlock(propBlock);
    }
}
