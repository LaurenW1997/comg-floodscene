using UnityEngine;

/// <summary>
/// Loudness of the wind and rain loops. HurricaneRainDriver calls SetForcing every frame with the rainfall and the wind of
/// the hour on display, so the rain loops follow the rainfall alone and the wind loop the wind alone: no rain, no rain
/// sound; no wind, no wind sound. stormIntensity (the larger of the two) is kept for StormLightning.
/// Without a driver the three loops follow stormIntensity, as before.
/// </summary>
public class StormAmbience : MonoBehaviour
{
    [Header("Audio source configuration")]
    public AudioSource windSource;
    public AudioSource lightRainSource;
    public AudioSource heavyRainSource;

    [Header("Strength of the storm (0 to 1)")]
    [Range(0, 1)] public float stormIntensity = 0.5f;
    [Range(0, 1)] public float rainIntensity = 0.5f;
    [Range(0, 1)] public float windIntensity = 0.5f;
    private bool driven = false;

    /// <summary>Rain and wind strength of the hour on display, each 0 to 1.</summary>
    public void SetForcing(float rain01, float wind01)
    {
        rainIntensity = Mathf.Clamp01(rain01); windIntensity = Mathf.Clamp01(wind01);
        stormIntensity = Mathf.Max(rainIntensity, windIntensity);
        driven = true;
    }

    void Update()
    {
        float rain = driven ? rainIntensity : stormIntensity;
        if (windSource != null) windSource.volume = driven ? windIntensity : 0.3f + stormIntensity * 0.7f;
        // light rain fades in up to half strength, then cross-fades to the heavy rain loop
        float light, heavy;
        if (rain < 0.5f) { light = rain * 2f; heavy = 0f; }
        else { float t = (rain - 0.5f) * 2f; light = 1f - t; heavy = t; }
        if (lightRainSource != null) lightRainSource.volume = light;
        if (heavyRainSource != null) heavyRainSource.volume = heavy;
    }
}
