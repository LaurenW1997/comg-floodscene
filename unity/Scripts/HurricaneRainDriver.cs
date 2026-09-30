using UnityEngine;
using System.Collections.Generic;
using System;

// --- JSON 结构 (Assets/Flood Data/ida_sites_all.json, 已切成 96 h 窗口, 97 步, 与 CSV 逐行对齐) ---
[Serializable]
public class WeatherDataRoot
{
    public List<long> time_utc;
    public List<SiteData> sites;
}

[Serializable]
public class SiteData
{
    public string id;
    public List<float> rain_mm_h;
    public List<float> wind_speed_mps;
    public List<float> wind_dir_deg;
}

/// <summary>
/// 按当前 forcing scenario 驱动雨粒子和水面风浪, 时间步与 FloodLevelMover 同步.
///   R1 full     : 雨 + 风
///   R2 no wind  : 雨, 风 = 0  -> 雨垂直下, 水面无风浪
///   R3 no rain  : 风, 雨 = 0  -> 无雨粒子, 水面有风浪
///   R4 neither  : 都为 0
/// 雨量/风速/风向来自 JSON 的 R1 强迫场 (HRRR), 场景开关只是把对应分量置零, 与四组 run 的做法一致.
/// </summary>
public class HurricaneRainDriver : MonoBehaviour
{
    public enum Scenario { R1_Full, R2_NoWind, R3_NoRain, R4_Neither }

    [Header("Scenario (和 DATA_MANAGER 里挂的 CSV 保持一致)")]
    public Scenario scenario = Scenario.R1_Full;

    [Header("Data Source")]
    public TextAsset jsonFile;
    public string siteId = "new_orleans_french_quarter";

    [Header("Sync (留空则自动查找)")]
    public FloodLevelMover floodMover;

    [Header("Control Objects")]
    public ParticleSystem hurricaneRain;
    [Tooltip("场景里其他激活的雨粒子 (名字以 Hurricane Rain 开头) 会自动加进来一起驱动")]
    public List<ParticleSystem> rainSystems = new List<ParticleSystem>();
    [Tooltip("水面 renderer, 留空则取 floodMover 所在物体的 MeshRenderer")]
    public MeshRenderer waterRenderer;

    [Header("Rain")]
    public float maxEmissionRate = 20000f;
    [Tooltip("达到这个雨强 (mm/h) 时发射率拉满; 映射用平方根, 5 mm/h 就有一半密度")]
    public float rainForMaxEmission = 25f;
    public float minEmissionRate = 100f;
    [Tooltip("下落速度 (m/s). 脚本会把粒子系统的 gravity modifier 置 0, 让雨沿直线飞, 倾角 = atan(风速*倍率 / 这个值)")]
    public float fallSpeed = 25f;

    [Header("Audio (留空自动找 StormAmbience)")]
    public StormAmbience ambience;

    [Header("Wind")]
    [Tooltip("水平速度 = 风速 * 倍率. 13 m/s 风 * 0.5 = 6.5 m/s, 对 25 m/s 下落 => 约 15° 倾斜; 17 m/s 峰值风 => 约 19°")]
    public float windForceMultiplier = 0.5f;
    [Tooltip("水面 _WaveScale 在风速达到 refWindSpeed 时取 waveScaleAtRefWind")]
    public float waveScaleAtRefWind = 0.05f;
    [Tooltip("法线贴图强度 _BumpStrength (材质原值 0.8) 在 refWindSpeed 时的值; 无风时为 0, 水面变平")]
    public float bumpStrengthAtRefWind = 0.8f;
    [Tooltip("细节法线强度 _DetailStrength (材质原值 0.5) 在 refWindSpeed 时的值; 无风时为 0")]
    public float detailStrengthAtRefWind = 0.5f;
    public float refWindSpeed = 15f;

    // --- 内部 ---
    private SiteData site;
    private int totalSteps;
    private MaterialPropertyBlock propBlock;
    private static readonly int WaveScaleID = Shader.PropertyToID("_WaveScale");
    private static readonly int BumpStrengthID = Shader.PropertyToID("Vector1_B9F56378");     // _BumpStrength (no override reference name)
    private static readonly int DetailStrengthID = Shader.PropertyToID("Vector1_46E42935");   // _DetailStrength (no override reference name)
    private bool warnedMismatch = false;

    /// <summary>当前场景有没有雨 (R1, R2).</summary>
    public bool RainOn => scenario == Scenario.R1_Full || scenario == Scenario.R2_NoWind;
    /// <summary>JSON 里的时间步数, 数据没加载时为 0.</summary>
    public int ForcingSteps => site == null ? 0 : totalSteps;
    /// <summary>第 step 小时的雨强 (mm/h), 不看场景开关.</summary>
    public float RainAt(int step)
    {
        if (site == null || site.rain_mm_h == null || site.rain_mm_h.Count == 0) return 0f;
        return site.rain_mm_h[Mathf.Clamp(step, 0, site.rain_mm_h.Count - 1)];
    }

    void Start()
    {
        if (floodMover == null) floodMover = FindFirstObjectByType<FloodLevelMover>();
        if (waterRenderer == null && floodMover != null) waterRenderer = floodMover.GetComponent<MeshRenderer>();
        if (ambience == null) ambience = FindFirstObjectByType<StormAmbience>();
        propBlock = new MaterialPropertyBlock();

        // 收集所有要驱动的雨粒子: 指定的那个 + 场景里其他激活的 "Hurricane Rain*"
        rainSystems.Clear();
        if (hurricaneRain != null) rainSystems.Add(hurricaneRain);
        foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
        {
            if (ps.gameObject.activeInHierarchy && ps.gameObject.name.StartsWith("Hurricane Rain") && !rainSystems.Contains(ps))
                rainSystems.Add(ps);
        }
        foreach (var ps in rainSystems)
        {
            var main = ps.main;
            main.gravityModifier = 0f;   // 直线下落, 倾斜完全由风决定
        }
        Debug.Log($"[RainDriver] 驱动 {rainSystems.Count} 个雨粒子系统");

        if (jsonFile != null) LoadData();

        // 一进 Play 就按当前场景/小时把参数设好, 并用这些参数重新预热.
        // 否则粒子系统会先用场景里存的旧发射率 prewarm, 无雨场景会闪一下雨.
        ReprewarmNow();
    }

    /// <summary>按当前 scenario 和 (冻结的) 小时设好参数, 清空粒子并用新参数重新预热. 切换场景后调用.</summary>
    public void ReprewarmNow()
    {
        if (site == null || floodMover == null) return;
        // 冻结时用冻结的小时; 否则用当前播放到的小时 (刚进 Play 时是 0, 切换情景时保持不变)
        int step0 = Mathf.Clamp(floodMover.freeze ? floodMover.freezeStep : floodMover.CurrentIndex, 0, totalSteps - 1);
        ApplyStep(step0, step0, 0f);
        foreach (var ps in rainSystems)
        {
            if (ps == null) continue;
            ps.Clear(true);
            ps.Simulate(1.5f, true, true);
            ps.Play(true);
        }
    }

    // 按时间步 (i0 -> i1, 插值 t) 取强迫并应用到雨和水面
    void ApplyStep(int i0, int i1, float t)
    {
        float rain = Mathf.Lerp(site.rain_mm_h[i0], site.rain_mm_h[i1], t);
        float wind = Mathf.Lerp(site.wind_speed_mps[i0], site.wind_speed_mps[i1], t);
        float dir  = Mathf.LerpAngle(site.wind_dir_deg[i0], site.wind_dir_deg[i1], t);

        bool rainOn = scenario == Scenario.R1_Full || scenario == Scenario.R2_NoWind;
        bool windOn = scenario == Scenario.R1_Full || scenario == Scenario.R3_NoRain;
        if (!rainOn) rain = 0f;
        if (!windOn) wind = 0f;

        ApplyRain(rain, wind, dir);
        ApplyWaves(wind);
        // 音效强度 = 雨、风相对各自参考值的较大者 (0 = 无雨无风, 1 = 满)
        if (ambience != null)
            ambience.stormIntensity = Mathf.Clamp01(Mathf.Max(rain / rainForMaxEmission, wind / refWindSpeed));
    }

    void LoadData()
    {
        WeatherDataRoot data = JsonUtility.FromJson<WeatherDataRoot>(jsonFile.text);
        if (data == null || data.sites == null) { Debug.LogError("[RainDriver] JSON 解析失败"); return; }
        foreach (var s in data.sites) if (s.id == siteId) { site = s; break; }
        if (site == null) { Debug.LogError($"[RainDriver] JSON 中没有站点 {siteId}"); return; }
        totalSteps = data.time_utc.Count;
        Debug.Log($"[RainDriver] 加载 {totalSteps} 步, scenario = {scenario}");
    }

    void Update()
    {
        if (site == null || floodMover == null || !floodMover.IsInitialized) return;

        if (floodMover.TotalSteps != totalSteps && !warnedMismatch)
        {
            Debug.LogError($"[RainDriver] 时间步不一致: CSV {floodMover.TotalSteps} 步, JSON {totalSteps} 步. 两者必须同一个窗口.");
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

        // JSON 的 wind_dir_deg 是"吹向"航向 (Eq. 3, atan2(U, V)), 雨滴顺风飘, 不再加 180°
        float rad = dirDeg * Mathf.Deg2Rad;
        float force = wind * windForceMultiplier;
        float vx = Mathf.Sin(rad) * force;
        float vz = Mathf.Cos(rad) * force;

        foreach (var ps in rainSystems)
        {
            if (ps == null) continue;

            var emission = ps.emission;
            emission.rateOverTime = rate;

            var vel = ps.velocityOverLifetime;
            vel.x = vx;
            vel.z = vz;
            vel.y = -fallSpeed;

            // 发射盒在头顶 h 米, 雨滴落到视线高度要 h/fallSpeed 秒, 期间被风推 (vx,vz)*t.
            // 把发射盒逆风挪同样距离, 斜雨才会正好落在观众身上, 而不是飘到镜头后面.
            var follower = ps.GetComponent<RainFollower>();
            if (follower != null)
            {
                float t = follower.offset.y / Mathf.Max(1f, fallSpeed);
                follower.offset.x = -vx * t;
                follower.offset.z = -vz * t;
            }
        }
    }

    void ApplyWaves(float wind)
    {
        if (waterRenderer == null) return;
        float k = Mathf.Clamp01(wind / refWindSpeed);
        float scale = waveScaleAtRefWind * k;
        // Speeds stay constant: the shader scrolls by time x speed, so a changing speed makes the
        // pattern jump back and forth. Calm water is obtained by flattening the normal detail instead.
        float bump = bumpStrengthAtRefWind * k;
        float detail = detailStrengthAtRefWind * k;
        waterRenderer.GetPropertyBlock(propBlock);
        propBlock.SetFloat(WaveScaleID, scale);
        propBlock.SetFloat(BumpStrengthID, bump);
        propBlock.SetFloat(DetailStrengthID, detail);
        waterRenderer.SetPropertyBlock(propBlock);
    }
}
