using UnityEngine;

public class StormAmbience : MonoBehaviour
{
    [Header("Audio source configuration")]
    public AudioSource windSource;      // 拖入挂着风声的 AudioSource
    public AudioSource lightRainSource; // 拖入挂着小雨的 AudioSource
    public AudioSource heavyRainSource; // 拖入挂着大雨的 AudioSource

    [Header("Strength of the Storm")]
    [Range(0, 1)]
    public float stormIntensity = 0.5f; // 0是毛毛雨，1是毁天灭地的飓风

    void Update()
    {
        // === 动态控制音量 ===
        
        // 1. 风声：随着强度增加，风声变大
        // 设个底噪 0.3，最大到 1.0
        windSource.volume = 0.3f + (stormIntensity * 0.7f);

        // 2. 雨声混合逻辑 (Cross-fade)
        if (stormIntensity < 0.5f)
        {
            // 强度小于一半时：只响小雨，声音随强度变大
            lightRainSource.volume = stormIntensity * 2.0f;
            heavyRainSource.volume = 0;
        }
        else
        {
            // 强度大于一半时：小雨慢慢减弱，大雨慢慢增强
            // 这是一个简单的交叉淡入淡出算法
            float t = (stormIntensity - 0.5f) * 2.0f; // 把 0.5-1 映射到 0-1
            
            lightRainSource.volume = 1.0f - t; // 小雨渐隐
            heavyRainSource.volume = t;        // 大雨渐显
        }
    }
}
