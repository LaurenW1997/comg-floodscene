using UnityEngine;

/// <summary>
/// Writes the wetness mask of the street surface (Section 4.4). Each texel is located through the UV layout
/// of the road mesh, converted to a scene position and evaluated on the same height field as the water
/// surface (FloodLevelMover), so the wet-dry boundary of the street coincides with the waterline. In the
/// experiments with rainfall the street also carries a base wetness that rises with the recent rainfall.
/// The mask resolution comes from the configuration file.
/// </summary>
public class FloodTextureController : MonoBehaviour
{
    [Header("1. Connection")]
    public MeshRenderer roadRenderer;
    [Tooltip("Reference name of the mask texture in the road shader graph")]
    public string shaderPropertyName = "_FLoodMask";
    [Tooltip("Found automatically when empty")]
    public FloodLevelMover floodMover;
    public HurricaneRainDriver rainDriver;

    [Header("2. Standing water")]
    [Tooltip("Fully wet at this depth (m)")]
    public float fullWetDepth = 0.01f;
    [Tooltip("The street starts to look wet when the water surface is this far (m) below it")]
    public float fringeDepth = 0.02f;

    [Header("3. Rain wetness (experiments with precipitation)")]
    [Range(0f, 1f)] public float dampBase = 0.35f;
    [Range(0f, 1f)] public float dampAfterRain = 0.65f;
    [Tooltip("Recent rainfall (mm, decayed with the half-life) at which the wetness reaches dampAfterRain")]
    public float rainForFullDamp = 10f;
    public float dampHalfLifeHours = 12f;
    [Tooltip("Road_Ida shader graph: smoothness = clamp(mask^power x gain); the mask is encoded to undo it")]
    public float shaderMaskPower = 9.43f;
    public float shaderMaskGain = 4.4f;

    [Tooltip("Mask resolution; taken from the configuration file at start unless overrideSceneResolution is set")]
    public int resolution = 100;
    public bool overrideSceneResolution = false;

    [Header("4. Road UV frame (filled in by the editor and before a build)")]
    [Tooltip("Road-local positions of the vertices at UV (0,0), (1,0) and (0,1)")]
    [SerializeField] private bool uvFrameStored = false;
    [SerializeField] private Vector3 uvCorner00, uvCorner10, uvCorner01;

    private Texture2D floodTexture;
    private Color[] pixelColors;
    private MaterialPropertyBlock propBlock;
    private int propID;
    private FloodSceneConfig cfg;
    private int[] poolIdx; private float[] poolW; private float[] poolNoise; private float[] poolShore;
    private int poolLayoutVersion = -1;
    private float[] nodeHeights;
    private float[] recentRain; private float recentRainHalfLife = -1f; private int recentRainExperiment = -1;
    private readonly int[] tmpIdx = new int[4]; private readonly float[] tmpW = new float[4];
    private int currentIndex, nextIndex; private float lerpTimer;

    void Start()
    {
        if (floodMover == null) floodMover = FindFirstObjectByType<FloodLevelMover>();
        if (rainDriver == null) rainDriver = FindFirstObjectByType<HurricaneRainDriver>();
        cfg = FloodSceneConfig.Instance;
        if (cfg.Loaded && !overrideSceneResolution) resolution = Mathf.Max(8, cfg.Config.scene.mask_resolution);
        propBlock = new MaterialPropertyBlock();
        propID = Shader.PropertyToID(shaderPropertyName);
        floodTexture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
        floodTexture.wrapMode = TextureWrapMode.Clamp;
        floodTexture.filterMode = FilterMode.Bilinear;
        pixelColors = new Color[resolution * resolution];
        floodTexture.SetPixels(pixelColors); floodTexture.Apply();
        UpdateMaterial();
    }

    void Update()
    {
        if (floodMover == null || !floodMover.SurfaceReady) return;
        if (nodeHeights == null || nodeHeights.Length != floodMover.NodeCount) nodeHeights = new float[floodMover.NodeCount];
        currentIndex = floodMover.CurrentIndex; nextIndex = floodMover.NextIndex; lerpTimer = floodMover.LerpT;
        if (poolIdx == null || poolLayoutVersion != floodMover.LayoutVersion) PrecomputeWeights();
        UpdateTexture();
    }

    // The road material samples the mask through the road mesh's UV0, so the world position of a texel follows
    // from the vertices at UV (0,0), (1,0) and (0,1). In a player build static batching replaces the mesh of a static
    // road by a combined mesh that scripts cannot read, so the three corners are read in the editor and before a
    // build (Editor/RoadMaskBuildStep.cs) and kept in the component in the road's local space.
    bool ReadRoadUvCorners(out Vector3 c00, out Vector3 c10, out Vector3 c01)
    {
        c00 = c10 = c01 = Vector3.zero;
        MeshFilter mf = roadRenderer != null ? roadRenderer.GetComponent<MeshFilter>() : null;
        Mesh mesh = mf != null ? mf.sharedMesh : null;
        if (mesh == null || !mesh.isReadable || mesh.name.StartsWith("Combined Mesh")) return false;
        Vector3[] verts = mesh.vertices; Vector2[] uvs = mesh.uv;
        if (uvs == null || uvs.Length != verts.Length || verts.Length < 3) return false;
        int i00 = -1, i10 = -1, i01 = -1; float d00 = float.MaxValue, d10 = float.MaxValue, d01 = float.MaxValue;
        for (int i = 0; i < uvs.Length; i++)
        {
            float a = uvs[i].sqrMagnitude, b = (uvs[i] - new Vector2(1f, 0f)).sqrMagnitude, c = (uvs[i] - new Vector2(0f, 1f)).sqrMagnitude;
            if (a < d00) { d00 = a; i00 = i; }
            if (b < d10) { d10 = b; i10 = i; }
            if (c < d01) { d01 = c; i01 = i; }
        }
        const float tol = 1e-4f;
        if (d00 > tol || d10 > tol || d01 > tol) return false;
        c00 = verts[i00]; c10 = verts[i10]; c01 = verts[i01];
        return true;
    }

    /// <summary>Reads the UV corners of the road mesh and keeps them in the component. Returns false when the mesh cannot be read.</summary>
    public bool StoreRoadUvFrame()
    {
        if (!ReadRoadUvCorners(out Vector3 c00, out Vector3 c10, out Vector3 c01)) return false;
        uvCorner00 = c00; uvCorner10 = c10; uvCorner01 = c01; uvFrameStored = true;
        return true;
    }

#if UNITY_EDITOR
    void OnValidate() { if (!Application.isPlaying) StoreRoadUvFrame(); }
#endif

    bool TryGetRoadUvFrame(out Vector3 p00, out Vector3 du, out Vector3 dv)
    {
        p00 = du = dv = Vector3.zero;
        if (roadRenderer == null) return false;
        Vector3 c00 = uvCorner00, c10 = uvCorner10, c01 = uvCorner01;
        if (!uvFrameStored && !ReadRoadUvCorners(out c00, out c10, out c01)) return false;
        Transform tr = roadRenderer.transform;
        p00 = tr.TransformPoint(c00); du = tr.TransformPoint(c10) - p00; dv = tr.TransformPoint(c01) - p00;
        return true;
    }

    /// <summary>The UV frame in scene coordinates, for log lines.</summary>
    public string RoadUvFrameText()
    {
        if (!TryGetRoadUvFrame(out Vector3 p00, out Vector3 du, out Vector3 dv)) return "no road UV frame";
        return $"origin ({p00.x:F1}, {p00.z:F1}), u ({du.x:F1}, {du.z:F1}), v ({dv.x:F1}, {dv.z:F1}){(uvFrameStored ? ", kept in the component" : "")}";
    }

    void PrecomputeWeights()
    {
        bool haveFrame = TryGetRoadUvFrame(out Vector3 p00, out Vector3 du, out Vector3 dv);
        if (haveFrame) Debug.Log($"[FloodTexture] mask follows the road UV frame: {RoadUvFrameText()}");
        else Debug.LogWarning("[FloodTexture] the road mesh cannot be read and no UV frame is kept in the component; the mask is assumed to cover the node block exactly");
        int count = resolution * resolution;
        poolIdx = new int[count * 4]; poolW = new float[count * 4]; poolNoise = new float[count]; poolShore = new float[count];
        for (int y = 0; y < resolution; y++)
            for (int x = 0; x < resolution; x++)
            {
                float u = (x + 0.5f) / resolution, v = (y + 0.5f) / resolution;
                Vector3 world = haveFrame ? p00 + u * du + v * dv : cfg.WorldOfGrid(u * (cfg.Cols - 1), v * (cfg.Rows - 1));
                int i = y * resolution + x;
                float m = cfg.CellWeightsAtWorld(world, tmpIdx, tmpW);
                for (int k = 0; k < 4; k++) { poolIdx[i * 4 + k] = tmpIdx[k]; poolW[i * 4 + k] = tmpW[k]; }
                poolNoise[i] = floodMover.SurfaceNoise(world, m);
                poolShore[i] = 1f - m * m;
            }
        poolLayoutVersion = floodMover.LayoutVersion;
    }

    float RainGloss()
    {
        if (rainDriver == null || !rainDriver.RainOn) return 0f;
        int steps = rainDriver.ForcingSteps;
        if (steps <= 0) return dampBase;
        if (recentRain == null || recentRain.Length != steps || recentRainHalfLife != dampHalfLifeHours)
        {
            recentRain = new float[steps];
            float decay = Mathf.Pow(0.5f, 1f / Mathf.Max(0.1f, dampHalfLifeHours));
            float acc = 0f;
            for (int i = 0; i < steps; i++) { acc = acc * decay + rainDriver.RainAt(i); recentRain[i] = acc; }
            recentRainHalfLife = dampHalfLifeHours;
        }
        float r = Mathf.Lerp(recentRain[Mathf.Clamp(currentIndex, 0, steps - 1)], recentRain[Mathf.Clamp(nextIndex, 0, steps - 1)], lerpTimer);
        return Mathf.Lerp(dampBase, Mathf.Max(dampBase, dampAfterRain), Mathf.Clamp01(r / Mathf.Max(0.01f, rainForFullDamp)));
    }

    // wetness 0..1 -> mask value, undoing the shader's power and gain and the sRGB sampling of the texture
    float GlossToMask(float gloss)
    {
        if (gloss >= 1f) return 1f;
        if (gloss <= 0f) return 0f;
        float m = Mathf.Pow(gloss / Mathf.Max(0.01f, shaderMaskGain), 1f / Mathf.Max(0.01f, shaderMaskPower));
        return QualitySettings.activeColorSpace == ColorSpace.Linear ? Mathf.LinearToGammaSpace(m) : m;
    }

    void UpdateTexture()
    {
        bool anyWet = floodMover.GetNodeHeights(nodeHeights);
        float rainGloss = RainGloss();
        float rainMask = GlossToMask(rainGloss);
        for (int i = 0; i < pixelColors.Length; i++)
        {
            float mask = rainMask;
            if (anyWet)
            {
                int o = i * 4;
                tmpIdx[0] = poolIdx[o]; tmpIdx[1] = poolIdx[o + 1]; tmpIdx[2] = poolIdx[o + 2]; tmpIdx[3] = poolIdx[o + 3];
                tmpW[0] = poolW[o]; tmpW[1] = poolW[o + 1]; tmpW[2] = poolW[o + 2]; tmpW[3] = poolW[o + 3];
                float h = floodMover.HeightAt(tmpIdx, tmpW, poolNoise[i], poolShore[i]);
                float poolGloss = Mathf.InverseLerp(-fringeDepth, fullWetDepth, h);
                if (poolGloss > rainGloss) mask = GlossToMask(poolGloss);
            }
            pixelColors[i] = new Color(mask, 0f, 0f, 1f);
        }
        floodTexture.SetPixels(pixelColors); floodTexture.Apply();
        UpdateMaterial();
    }

    void UpdateMaterial()
    {
        if (roadRenderer == null) return;
        roadRenderer.GetPropertyBlock(propBlock);
        propBlock.SetTexture(propID, floodTexture);
        roadRenderer.SetPropertyBlock(propBlock);
    }
}
