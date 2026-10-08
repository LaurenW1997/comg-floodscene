using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Menu Chapter3 -> Create minimal demo scene. Builds a scene that runs the whole FloodScene runtime without
/// the commercial city model or any third-party asset: a 100 m street block with a crossing, curbs, sidewalks
/// and block buildings made of primitives, the Road_Ida street material with procedurally generated textures,
/// the water surface with the FloodScene/Water shader, the rain particle system, the data manager, the
/// scenario sign, the capture and fidelity helpers and a fly camera. Requires the scripts, shaders and the
/// Resources/FloodScene files of the repository in the project. Saves Assets/FloodScene/MinimalScene.unity.
/// </summary>
public static class FloodSceneDemoBuilder
{
    const string Folder = "Assets/FloodScene";
    const string DemoFolder = "Assets/FloodScene/Demo";
    const float Block = 100f;           // the street block, metres (the node block of the configuration)
    const float StreetWidth = 12f, Sidewalk = 3f, Curb = 0.12f;

    [MenuItem("Chapter3/Open main scene")]
    public static void OpenMain() { OpenScene("Assets/Scenes/MainScene.unity"); }

    [MenuItem("Chapter3/Open minimal demo scene")]
    public static void OpenDemo() { OpenScene(Folder + "/MinimalScene.unity"); }

    static void OpenScene(string path)
    {
        if (Application.isPlaying) { Debug.LogError("[Demo] exit Play mode first"); return; }
        if (!System.IO.File.Exists(path)) { Debug.LogError("[Demo] scene not found: " + path); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
    }

    [MenuItem("Chapter3/Create minimal demo scene")]
    public static void Run()
    {
        if (Application.isPlaying) { Debug.LogError("[Demo] exit Play mode first"); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Shader roadShader = FindShader("Road_Ida");
        Shader waterShader = Shader.Find("FloodScene/Water");
        if (roadShader == null || waterShader == null) { Debug.LogError("[Demo] Road_Ida.shadergraph and FloodSceneWater.shader must be in the project (copy unity/Shaders into Assets)"); return; }
        if (Resources.Load<TextAsset>("FloodScene/floodscene") == null) { Debug.LogError("[Demo] Resources/FloodScene/floodscene.json not found (copy the configuration and the exported files there)"); return; }
        EnsureFolder(Folder); EnsureFolder(DemoFolder);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // ---- light, sky, fog
        var sun = new GameObject("Directional Light").AddComponent<Light>();
        sun.type = LightType.Directional; sun.color = new Color(0.78f, 0.80f, 0.84f); sun.intensity = 0.7f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.46f, 0.50f, 0.56f);
        RenderSettings.ambientEquatorColor = new Color(0.36f, 0.38f, 0.40f);
        RenderSettings.ambientGroundColor = new Color(0.18f, 0.18f, 0.18f);
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared; RenderSettings.fogDensity = 0.012f;
        RenderSettings.fogColor = new Color(0.45f, 0.48f, 0.52f);
        RenderSettings.skybox = null;

        // ---- textures and materials
        var asphalt = SaveTexture(NoiseTexture(512, 0.19f, 0.07f, 9f, false), DemoFolder + "/Demo_Asphalt.png", false);
        var asphaltN = SaveTexture(NoiseTexture(512, 0.5f, 0.06f, 14f, true), DemoFolder + "/Demo_AsphaltNormal.png", true);
        var damage = SaveTexture(NoiseTexture(256, 0.5f, 0.35f, 3f, false), DemoFolder + "/Demo_Damage.png", false);
        var ripples = SaveTexture(NoiseTexture(256, 0.5f, 0.12f, 6f, true), DemoFolder + "/Demo_Ripples.png", true);
        var waterN1 = SaveTexture(NoiseTexture(512, 0.5f, 0.25f, 5f, true), DemoFolder + "/Demo_WaterNormalA.png", true);
        var waterN2 = SaveTexture(NoiseTexture(512, 0.5f, 0.18f, 11f, true), DemoFolder + "/Demo_WaterNormalB.png", true);

        var road = new Material(roadShader) { name = "Demo_Road" };
        SetTex(road, "Texture2D_D0D3780C", asphalt); SetTex(road, "Texture2D_B98FDA9A", asphaltN);
        SetTex(road, "Texture2D_DD12A863", damage); SetTex(road, "Texture2D_D884D6D3", asphaltN);
        SetTex(road, "Texture2D_4474FB7F", ripples);
        SetFloat(road, "Vector1_3636BC42", 25f); SetFloat(road, "Vector1_18EE4C90", 25f); SetFloat(road, "Vector1_FA36DE03", 8f);
        SetFloat(road, "Vector1_7401FF0E", 0.3f); SetFloat(road, "Vector1_6BE29FD9", 0.5f);
        SetFloat(road, "Vector1_32C4AC57", 40f); SetFloat(road, "Vector1_7C2E9897", 0.5f); SetFloat(road, "Vector1_6DF7D3D2", 0.3f);
        if (road.HasProperty("Color_3A8826D2")) road.SetColor("Color_3A8826D2", Color.white);
        AssetDatabase.CreateAsset(road, DemoFolder + "/Demo_Road.mat");

        var water = new Material(waterShader) { name = "Demo_Water" };
        water.SetTexture("_NormalA", waterN1); water.SetTexture("_NormalB", waterN2);
        AssetDatabase.CreateAsset(water, DemoFolder + "/Demo_Water.mat");

        var lit = Shader.Find("Universal Render Pipeline/Lit");
        Material Mat(string name, Color c, float smooth)
        {
            var m = new Material(lit) { name = name }; m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", smooth);
            AssetDatabase.CreateAsset(m, DemoFolder + "/" + name + ".mat"); return m;
        }
        var concrete = Mat("Demo_Concrete", new Color(0.62f, 0.60f, 0.56f), 0.15f);
        var curb = Mat("Demo_Curb", new Color(0.50f, 0.49f, 0.46f), 0.1f);
        var walls = new[] { Mat("Demo_Wall1", new Color(0.55f, 0.36f, 0.30f), 0.1f), Mat("Demo_Wall2", new Color(0.78f, 0.72f, 0.60f), 0.1f),
                            Mat("Demo_Wall3", new Color(0.62f, 0.66f, 0.62f), 0.1f), Mat("Demo_Wall4", new Color(0.70f, 0.58f, 0.50f), 0.1f) };

        // ---- the street surface: one plane over the whole block, the Road_Ida material carries the wetness mask
        var street = GameObject.CreatePrimitive(PrimitiveType.Plane); street.name = "Street";
        street.transform.localScale = Vector3.one * (Block / 10f);
        street.GetComponent<MeshRenderer>().sharedMaterial = road;
        street.isStatic = true;

        // ---- curbs, sidewalks and buildings in the four quadrants of the crossing
        var city = new GameObject("City");
        float half = Block / 2f, sw = StreetWidth / 2f;
        for (int qx = -1; qx <= 1; qx += 2)
            for (int qz = -1; qz <= 1; qz += 2)
            {
                float x0 = qx * sw, z0 = qz * sw;                                // inner corner of the quadrant
                float x1 = qx * half, z1 = qz * half;                            // outer corner
                // sidewalks along the two street frontages
                Box(city, "Sidewalk", concrete, new Vector3((x0 + x1) / 2f, Curb / 2f, z0 + qz * Sidewalk / 2f), new Vector3(half - sw, Curb, Sidewalk));
                Box(city, "Sidewalk", concrete, new Vector3(x0 + qx * Sidewalk / 2f, Curb / 2f, (z0 + z1) / 2f), new Vector3(Sidewalk, Curb, half - sw));
                Box(city, "Curb", curb, new Vector3((x0 + x1) / 2f, Curb / 2f, z0 + qz * 0.1f), new Vector3(half - sw, Curb + 0.005f, 0.2f));
                Box(city, "Curb", curb, new Vector3(x0 + qx * 0.1f, Curb / 2f, (z0 + z1) / 2f), new Vector3(0.2f, Curb + 0.005f, half - sw));
                // buildings along each frontage, 12 m deep, varied widths and heights
                var rnd = new System.Random(qx * 7 + qz * 13 + 101);
                float along = sw + Sidewalk; int k = 0;
                while (along < half - 2f)
                {
                    float wdt = Mathf.Min(8f + (float)rnd.NextDouble() * 10f, half - along); float hgt = 6f + (float)rnd.NextDouble() * 9f;
                    Box(city, "Building", walls[k++ % walls.Length], new Vector3(qx * (along + wdt / 2f), hgt / 2f + Curb, qz * (sw + Sidewalk + 6f)), new Vector3(wdt, hgt, 12f));
                    along += wdt + 0.6f;
                }
                along = sw + Sidewalk + 12.6f; k = 2;
                while (along < half - 2f)
                {
                    float wdt = Mathf.Min(8f + (float)rnd.NextDouble() * 10f, half - along); float hgt = 6f + (float)rnd.NextDouble() * 9f;
                    Box(city, "Building", walls[k++ % walls.Length], new Vector3(qx * (sw + Sidewalk + 6f), hgt / 2f + Curb, qz * (along + wdt / 2f)), new Vector3(12f, hgt, wdt));
                    along += wdt + 0.6f;
                }
            }

        // ---- data manager and the runtime scripts
        var data = new GameObject("DATA_MANAGER");
        data.AddComponent<FloodSceneConfig>();
        var parser = data.AddComponent<CSVParser>();
        data.AddComponent<FidelityCheck>();
        data.AddComponent<FigureCapture>().outputDir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "captures");
        data.AddComponent<FrameRateLogger>().logging = false;

        var waterGo = new GameObject("RisingWater");
        waterGo.AddComponent<MeshFilter>();
        var wr = waterGo.AddComponent<MeshRenderer>(); wr.sharedMaterial = water; wr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var mover = waterGo.AddComponent<FloodLevelMover>(); mover.dataParser = parser;

        var mask = street.AddComponent<FloodTextureController>();
        mask.roadRenderer = street.GetComponent<MeshRenderer>(); mask.floodMover = mover;

        // ---- camera with the fly controls
        var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>(); camGo.AddComponent<AudioListener>();
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.45f, 0.48f, 0.52f);
        cam.nearClipPlane = 0.05f; cam.farClipPlane = 400f;
        camGo.transform.position = new Vector3(-2f, 1.7f, -4f); camGo.transform.rotation = Quaternion.Euler(6f, 10f, 0f);
        camGo.AddComponent<EditorFlyCam>();
        camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();

        // ---- rain: a built-in particle system that HurricaneRainDriver drives
        var rainGo = new GameObject("Hurricane Rain");
        var ps = rainGo.AddComponent<ParticleSystem>();
        var main = ps.main; main.maxParticles = 30000; main.startLifetime = 1.0f; main.startSpeed = 0f; main.startSize = 0.025f;
        main.startColor = new Color(0.85f, 0.9f, 1f, 0.55f); main.gravityModifier = 0f; main.simulationSpace = ParticleSystemSimulationSpace.World;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(40f, 0.5f, 40f);
        var em = ps.emission; em.rateOverTime = 0f;
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        var psr = rainGo.GetComponent<ParticleSystemRenderer>();
        psr.renderMode = ParticleSystemRenderMode.Stretch; psr.velocityScale = 0.03f; psr.lengthScale = 0f;
        var rainMat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { name = "Demo_Rain" };
        rainMat.SetFloat("_Surface", 1f); rainMat.SetFloat("_Blend", 0f); rainMat.SetColor("_BaseColor", Color.white);
        rainMat.SetOverrideTag("RenderType", "Transparent"); rainMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); rainMat.renderQueue = 3000;
        AssetDatabase.CreateAsset(rainMat, DemoFolder + "/Demo_Rain.mat");
        psr.sharedMaterial = rainMat;
        var follow = rainGo.AddComponent<RainFollower>(); follow.target = camGo.transform; follow.offset = new Vector3(0f, 15f, 0f);

        var driverGo = new GameObject("Rain Driver");
        var driver = driverGo.AddComponent<HurricaneRainDriver>(); driver.hurricaneRain = ps; driver.floodMover = mover; driver.waterRenderer = wr;
        driverGo.AddComponent<ScenarioSwitcher>();

        // ---- the scenario sign with the information panel
        ScenarioSignStyler.Run();

        string path = Folder + "/MinimalScene.unity";
        EditorSceneManager.SaveScene(scene, path);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Demo] minimal scene saved to {path}. Press Play: the water rises on the street block, Space cycles the experiments, F9 captures, F10 runs the fidelity check.");
    }

    static void Box(GameObject parent, string name, Material m, Vector3 center, Vector3 size)
    {
        var b = GameObject.CreatePrimitive(PrimitiveType.Cube); b.name = name; b.transform.SetParent(parent.transform, false);
        b.transform.position = center; b.transform.localScale = size; b.GetComponent<MeshRenderer>().sharedMaterial = m; b.isStatic = true;
    }

    static Shader FindShader(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets(name + " t:Shader"))
        {
            var s = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            if (s != null && s.name.EndsWith(name)) return s;
        }
        return Shader.Find("Shader Graphs/" + name);
    }

    static void SetTex(Material m, string prop, Texture t) { if (m.HasProperty(prop)) m.SetTexture(prop, t); }
    static void SetFloat(Material m, string prop, float v) { if (m.HasProperty(prop)) m.SetFloat(prop, v); }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    // Tileable value noise: a grey texture (mean, amplitude) or a normal map derived from it
    static Texture2D NoiseTexture(int n, float mean, float amp, float scale, bool normalMap)
    {
        var h = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float v = 0f, a = 1f, f = scale, norm = 0f;
                for (int o = 0; o < 4; o++) { v += a * Tileable(x / (float)n * f, y / (float)n * f, f); norm += a; a *= 0.5f; f *= 2f; }
                h[y * n + x] = v / norm - 0.5f;
            }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, true, normalMap);
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (!normalMap)
                {
                    float g = Mathf.Clamp01(mean + amp * 2f * h[y * n + x]);
                    px[y * n + x] = new Color(g, g * 0.98f, g * 0.95f, 1f);
                }
                else
                {
                    float dx = (h[y * n + (x + 1) % n] - h[y * n + (x + n - 1) % n]) * n * amp * 0.5f;
                    float dy = (h[((y + 1) % n) * n + x] - h[((y + n - 1) % n) * n + x]) * n * amp * 0.5f;
                    var nrm = new Vector3(-dx, -dy, 1f).normalized;
                    px[y * n + x] = new Color(nrm.x * 0.5f + 0.5f, nrm.y * 0.5f + 0.5f, nrm.z * 0.5f + 0.5f, 1f);
                }
            }
        tex.SetPixels32(px); tex.Apply();
        return tex;
    }

    static float Tileable(float x, float y, float period)
    {
        // Perlin sampled on a torus so that the texture tiles
        float a = x / period * 2f * Mathf.PI, b = y / period * 2f * Mathf.PI;
        float r = period / (2f * Mathf.PI);
        return Mathf.PerlinNoise(r * Mathf.Cos(a) + 17.3f + r * Mathf.Sin(b), r * Mathf.Sin(a) + 41.7f + r * Mathf.Cos(b));
    }

    static Texture2D SaveTexture(Texture2D t, string path, bool normalMap)
    {
        File.WriteAllBytes(path, t.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
        imp.wrapMode = TextureWrapMode.Repeat; imp.sRGBTexture = !normalMap; imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
