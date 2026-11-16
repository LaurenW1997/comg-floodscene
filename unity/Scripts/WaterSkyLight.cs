using UnityEngine;

/// <summary>
/// Lights the water surface at the same level on both rendering pipelines. It is created automatically at start.
/// On visionOS, RealityKit lights every object from the room the user is in, so a glossy water surface mirrors the
/// ceiling lights and reads as metal. There this component lights the water surface from the storm sky image of the
/// scene (the texture of the object that carries SkyRotator) at 2^intensityExponent of its brightness, and reduces
/// the share of the room lighting on it.
/// Under the Universal Render Pipeline (the editor and the Android build) the brightness of the light cannot be set
/// for one object, so the same factor is applied to the color of the water instead.
/// </summary>
public class WaterSkyLight : MonoBehaviour
{
    [Tooltip("Brightness of the light on the water in stops: 0 leaves it as it is, -2 is a quarter")]
    public float intensityExponent = -2f;
    [Tooltip("visionOS: share of the room lighting left on the water, 0 to 1")]
    [Range(0f, 1f)] public float environmentWeight = 0.6f;

    // _ShallowColor and _DeepColor of the water shader graph, under the reference names the graph gives them
    static readonly int[] ColorIds = { Shader.PropertyToID("Color_F01C36BF"), Shader.PropertyToID("Color_7D9A58EC") };
    MaterialPropertyBlock block;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindFirstObjectByType<WaterSkyLight>() == null) new GameObject("WaterSkyLight").AddComponent<WaterSkyLight>();
    }

    void Start() { Apply(); }

    /// <summary>Apply the settings to every renderer of the water surface.</summary>
    public void Apply()
    {
        var mover = FindFirstObjectByType<FloodLevelMover>();
        if (mover == null) return;
#if UNITY_VISIONOS
        if (Application.platform == RuntimePlatform.VisionOS) { ApplySkyLight(mover); return; }
#endif
        ApplyToColor(mover);
    }

    /// <summary>Universal Render Pipeline: scale the color of the water, in linear space, by 2^intensityExponent.</summary>
    void ApplyToColor(FloodLevelMover mover)
    {
        float f = Mathf.Pow(2f, intensityExponent);
        if (block == null) block = new MaterialPropertyBlock();
        foreach (var r in mover.GetComponentsInChildren<Renderer>(true))
        {
            var m = r.sharedMaterial;
            if (m == null) continue;
            r.GetPropertyBlock(block);
            foreach (int id in ColorIds)
            {
                if (!m.HasProperty(id)) continue;
                Color authored = m.GetColor(id);
                Color lin = authored.linear * f; lin.a = authored.a;
                block.SetColor(id, lin.gamma);
            }
            r.SetPropertyBlock(block);
        }
    }

#if UNITY_VISIONOS
    Unity.PolySpatial.VisionOSImageBasedLight light;

    /// <summary>visionOS: create the sky light if needed and apply the two settings.</summary>
    void ApplySkyLight(FloodLevelMover mover)
    {
        if (light == null)
        {
            Texture sky = null; var rot = FindFirstObjectByType<SkyRotator>();
            if (rot != null) { var rr = rot.GetComponent<Renderer>(); if (rr != null && rr.sharedMaterial != null) sky = rr.sharedMaterial.mainTexture; }
            if (sky == null) { Debug.LogWarning("[WaterSkyLight] no sky texture found"); return; }
            light = gameObject.AddComponent<Unity.PolySpatial.VisionOSImageBasedLight>();
            light.FirstSource = sky;
        }
        light.IntensityExponent = intensityExponent;
        foreach (var r in mover.GetComponentsInChildren<Renderer>(true))
        {
            var rc = r.gameObject.GetComponent<Unity.PolySpatial.VisionOSImageBasedLightReceiver>();
            if (rc == null) rc = r.gameObject.AddComponent<Unity.PolySpatial.VisionOSImageBasedLightReceiver>();
            rc.ImageBasedLight = light;
            var ec = r.gameObject.GetComponent<Unity.PolySpatial.VisionOSEnvironmentLightingConfiguration>();
            if (ec == null) ec = r.gameObject.AddComponent<Unity.PolySpatial.VisionOSEnvironmentLightingConfiguration>();
            ec.EnvironmentLightingWeight = environmentWeight;
        }
    }
#endif
}
