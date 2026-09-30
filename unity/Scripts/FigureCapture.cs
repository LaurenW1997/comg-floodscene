using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// 一键截 Figure 9 的 8 张图 (仅 Editor 里 Play 模式有效).
/// 挂在 Rain Driver 上. Play 之后, Game 视图里按 F9, 依次:
///   step 24 / 96  ×  Exp1..Exp4 (scenario R1..R4)
/// 每张切 CSV -> 重新归零水位 -> 设 scenario -> 重新预热雨 -> ScreenCapture 存 PNG.
/// </summary>
public class FigureCapture : MonoBehaviour
{
    [Header("输出")]
    public string outputDir = "/Users/com/Desktop/Chapter3/figures";
    [Tooltip("截图分辨率倍数 (相对 Game 视图). 2 = 两倍")]
    public int superSize = 2;
    [Tooltip("Game 视图有焦点时按这个键开始")]
    public Key hotkey = Key.F9;

    [Header("要截的小时 (步 0 = 2021-08-29 00Z)")]
    public int[] steps = new int[] { 24, 96 };

    [Header("引用 (留空自动找)")]
    public CSVParser parser;
    public FloodLevelMover mover;
    public HurricaneRainDriver rainDriver;
    [Tooltip("场景里的情景牌子 (Scenario Sign) 由它更新文字; 留空自动找, 没有也行")]
    public ScenarioSwitcher switcher;
    [Tooltip("截图时隐藏情景牌子. 图里每一行已经标了实验名, 牌子挡在街道中间.")]
    public bool hideSign = true;

    private static readonly string[] CsvPaths = {
        "Assets/Flood Data/Exp1_sfcheadsubrt_4pts.csv",
        "Assets/Flood Data/Exp2_sfcheadsubrt_4pts.csv",
        "Assets/Flood Data/Exp3_sfcheadsubrt_4pts.csv",
        "Assets/Flood Data/Exp4_sfcheadsubrt_4pts.csv",
    };
    private static readonly HurricaneRainDriver.Scenario[] Scenarios = {
        HurricaneRainDriver.Scenario.R1_Full, HurricaneRainDriver.Scenario.R2_NoWind,
        HurricaneRainDriver.Scenario.R3_NoRain, HurricaneRainDriver.Scenario.R4_Neither,
    };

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
        Debug.Log($"[FigureCapture] 开始, 输出到 {outputDir}");

        GameObject sign = null;
        if (hideSign && switcher != null)
        {
            if (switcher.pinchTarget != null) sign = switcher.pinchTarget.gameObject;
            else if (switcher.label != null) sign = switcher.label.gameObject;
            if (sign != null && !sign.activeSelf) sign = null;      // 本来就关着的不管
            if (sign != null) sign.SetActive(false);
        }

        foreach (int step in steps)
        {
            for (int r = 0; r < 4; r++)
            {
                var csv = AssetDatabase.LoadAssetAtPath<TextAsset>(CsvPaths[r]);
                if (csv == null) { Debug.LogError("[FigureCapture] 找不到 " + CsvPaths[r]); continue; }

                // 1. 换数据
                parser.floodCsvFile = csv;
                parser.ParseData();
                mover.freeze = true;
                mover.freezeStep = step;
                mover.Reinitialize();
                rainDriver.scenario = Scenarios[r];
                if (switcher != null) switcher.SetCurrent(r);   // 牌子上的文字跟着换

                // 2. 等水位脚本初始化并移动到位, 再按新场景预热雨
                yield return null;
                yield return null;
                rainDriver.ReprewarmNow();
                yield return new WaitForSeconds(1.0f);

                // 3. 截图
                yield return new WaitForEndOfFrame();
                string file = Path.Combine(outputDir, $"fig9_step{step}_R{r + 1}.png");
                ScreenCapture.CaptureScreenshot(file, superSize);
                Debug.Log($"[FigureCapture] {file}");
                yield return new WaitForSeconds(1.0f);   // 让上一张写完
            }
        }
        if (sign != null) sign.SetActive(true);
        Debug.Log("[FigureCapture] 完成 8 张");
        running = false;
#else
        yield break;
#endif
    }
}
