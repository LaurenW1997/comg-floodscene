using UnityEngine;
using System.Collections;

public class StormLightning : MonoBehaviour
{
    [Header("Setting")]
    public Light mainLight;
    public Renderer skyRenderer;
    public AudioSource thunderSource; // 你的那个喇叭

    [Header("Thunder Audio")]
    public AudioClip deepRumbleClip;  // 低沉的（用作余音/回声）
    public AudioClip loudCrackClip;   // 炸裂的（用作主雷）

    [Header("Lighting Parameters")]
    public float minTime = 8.0f;      // 稍微把间隔拉长一点，因为雷声变长了
    public float maxTime = 20.0f;
    public float flashIntensity = 2.5f;

    [Header("Gate by forcing intensity (reads StormAmbience.stormIntensity, set by HurricaneRainDriver)")]
    [Tooltip("留空则自动查找场景里的 StormAmbience")]
    public StormAmbience ambience;
    [Range(0f, 1f)]
    [Tooltip("stormIntensity 低于此值时不放闪电. 0.5 约等于雨强 12.5 mm/h 或风速 7.5 m/s")]
    public float minIntensityForLightning = 0.5f;

    private Color defaultSkyColor;
    private float defaultLightIntensity;

    void Start()
    {
        if (mainLight != null) defaultLightIntensity = mainLight.intensity;
        if (skyRenderer != null) defaultSkyColor = skyRenderer.material.color;
        if (ambience == null) ambience = FindFirstObjectByType<StormAmbience>();

        StartCoroutine(LightningLoop());
    }

    IEnumerator LightningLoop()
    {
        while (true)
        {
            float waitTime = Random.Range(minTime, maxTime);
            yield return new WaitForSeconds(waitTime);

            // 只在强迫强度高的小时放闪电 (雨带过境/登陆前后); 雨停风歇后不闪
            if (ambience != null && ambience.stormIntensity < minIntensityForLightning) continue;

            // 启动闪电流程
            StartCoroutine(FlashAndSoundSequence());
        }
    }

    IEnumerator FlashAndSoundSequence()
    {
        // === 1. 视觉：先闪光 ===
        // 随机决定这次是不是大炸雷
        bool isBigStorm = Random.value < 0.4f;
        int flashCount = isBigStorm ? Random.Range(3, 6) : Random.Range(2, 4);

        for (int i = 0; i < flashCount; i++)
        {
            // 变亮
            if (mainLight != null) mainLight.intensity = defaultLightIntensity * flashIntensity;
            if (skyRenderer != null) skyRenderer.material.color = Color.white;
            
            // 随机的极短闪烁时间
            yield return new WaitForSeconds(Random.Range(0.05f, 0.12f));

            // 恢复
            if (mainLight != null) mainLight.intensity = defaultLightIntensity;
            if (skyRenderer != null) skyRenderer.material.color = defaultSkyColor;

            // 两次闪烁之间的黑屏间隔
            yield return new WaitForSeconds(Random.Range(0.05f, 0.2f));
        }

        // === 2. 听觉：声音的“组合拳” ===
        if (thunderSource != null)
        {
            // 物理延迟：光比声音快
            float delay = isBigStorm ? 0.3f : 1.5f;
            yield return new WaitForSeconds(delay);

            if (isBigStorm)
            {
                // 【组合A：大炸雷】
                // 1. 先响一声炸雷
                thunderSource.PlayOneShot(loudCrackClip, 1.0f);

                // 2. (关键) 0.5秒后，立刻叠加一个低沉的雷声，模拟余音
                yield return new WaitForSeconds(0.5f);
                thunderSource.PlayOneShot(deepRumbleClip, 0.7f);

                // 3. 再过 1.5秒，再叠加一个更轻的低沉雷声，模拟远处的反射
                yield return new WaitForSeconds(1.5f);
                thunderSource.PlayOneShot(deepRumbleClip, 0.4f);
            }
            else
            {
                // 【组合B：闷雷】
                // 只播放低沉的声音，但播放两次，制造层次感
                thunderSource.PlayOneShot(deepRumbleClip, 0.8f);
                
                // 稍微错开一点时间再放一次，让声音听起来更厚实
                yield return new WaitForSeconds(0.4f);
                thunderSource.PlayOneShot(deepRumbleClip, 0.5f);
            }
        }
    }
}
