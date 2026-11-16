using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Drives the water surface and owns the step counter that every other script follows (Section 4.3).
///
/// The surface is a mesh over the block of anchor nodes placed by FloodSceneConfig, with cellsPerSpacing cells
/// between neighbouring nodes. The height of a vertex above the street is the interpolated water surface
/// elevation minus the interpolated terrain: at a wet node the water surface elevation is terrain plus the
/// exported ponded depth, and at a dry node it is the mean water surface elevation of the wet nodes, so that
/// the surface there lies below the street and is hidden by it. The bilinear weights of every vertex are
/// computed once when the mesh is built. A fixed perturbation that vanishes at the nodes stands in for the
/// relief of a real street. At a node the depth shown equals the exported value.
/// </summary>
public class FloodLevelMover : MonoBehaviour
{
    [Header("1. Data (found automatically when empty)")]
    public CSVParser dataParser;

    [Header("2. Surface")]
    [Tooltip("Mesh cells between two neighbouring nodes; 100 gives 1 m cells for a 100 m grid.")]
    public int cellsPerSpacing = 100;
    [Tooltip("A node holding more than this depth (m) counts as wet.")]
    public float wetThreshold = 0.001f;
    [Tooltip("Hide the surface when no node holds more than this depth (m).")]
    public float hideBelowDepth = 0.005f;
    [Tooltip("Near the waterline the surface is lowered by up to this much (m) where it is shallower than 5 cm, to avoid flicker against the street. Zero at the nodes.")]
    public float shoreBias = 0.005f;
    [Tooltip("Amplitude (m) and horizontal scale (m) of the fixed perturbation. Taken from the configuration file at start unless overrideScenePerturbation is set.")]
    public float perturbationAmplitude = 0.025f;
    [Header("Opacity written to the second UV set (x = opacity, y = depth in m), read by a transparent water material")]
    public float opacityAtEdge = 0f;
    public float opacityAtDepth = 1f;
    public float opacityFadeDepth = 0.05f;
    public float perturbationScale = 12f;
    public bool overrideScenePerturbation = false;

    [Header("3. Playback")]
    [Tooltip("Minutes for the whole window. Taken from the configuration file at start unless overrideSceneLoop is set.")]
    public float loopDurationMinutes = 3.0f;
    public bool overrideSceneLoop = false;
    public bool autoPlay = true;

    [Header("4. Freeze at one hour (for captures)")]
    public bool freeze = false;
    public int freezeStep = 24;

    // step counter shared with the mask and the rain
    private float lerpTimer = 0f;
    private int currentIndex = 0;
    private int nextIndex = 1;
    public int CurrentIndex => currentIndex;
    public int NextIndex => nextIndex;
    public float LerpT => lerpTimer;
    public int TotalSteps => (dataParser != null) ? dataParser.floodData.totalTimeSteps : 0;
    public bool IsInitialized => isInitialized;
    public bool SurfaceReady => isInitialized && waterMesh != null;
    public bool SurfaceVisible => surfaceVisible;
    /// <summary>Incremented whenever the mesh is rebuilt; the mask recomputes its weights when it changes.</summary>
    public int LayoutVersion => layoutVersion;

    private float durationPerStep = 1.0f;
    private List<AnchorPoint> anchorPoints;
    private bool isInitialized = false;
    private bool surfaceVisible = false;
    private Renderer[] waterRenderers;
    private FloodSceneConfig cfg;
    private int nodeCount, rows, cols, side_u, side_v;

    private MeshFilter meshFilter;
    private Mesh waterMesh;
    private Vector3[] baseVertices, workVertices;
    private Vector2[] workUV1;
    private int[] vertexNodes;        // 4 per vertex
    private float[] vertexWeights;    // 4 per vertex
    private float[] vertexNoise;      // perturbation, already zeroed at the nodes
    private float[] vertexShore;      // shore bias factor, zero at the nodes
    private float[] nodeHeights, appliedHeights;
    private bool layoutDirty = false, meshDirty = true;
    private int layoutVersion = 0;
    private readonly int[] tmpIdx = new int[4];
    private readonly float[] tmpW = new float[4];
    private const float MeshUpdateStep = 0.0002f;

    void Start()
    {
        waterRenderers = GetComponentsInChildren<Renderer>(true);
        if (dataParser == null) dataParser = FindFirstObjectByType<CSVParser>();
    }

    void Update()
    {
        if (!isInitialized)
        {
            if (dataParser != null && dataParser.floodData.anchorPoints != null && dataParser.floodData.anchorPoints.Count > 0 && dataParser.floodData.totalTimeSteps > 0)
            {
                if (!Initialize()) return;
                isInitialized = true;
                // apply the heights of the current hour in this same frame: the mesh has just been built flat at street
                // level, and on a headset the next frame can be seconds away while the scene is still loading
                int n0 = dataParser.floodData.totalTimeSteps;
                if (freeze) { int f0 = Mathf.Clamp(freezeStep, 0, n0 - 1); currentIndex = f0; nextIndex = f0; lerpTimer = 0f; }
                MoveSurface();
            }
            return;
        }
        int totalSteps = dataParser.floodData.totalTimeSteps;
        if (freeze)
        {
            int f = Mathf.Clamp(freezeStep, 0, totalSteps - 1);
            if (currentIndex != f || nextIndex != f) { currentIndex = f; nextIndex = f; lerpTimer = 0f; }
            MoveSurface();
            return;
        }
        if (!autoPlay) return;
        if (totalSteps > 1) durationPerStep = (loopDurationMinutes * 60f) / totalSteps;
        lerpTimer += Time.deltaTime / durationPerStep;
        if (lerpTimer >= 1.0f)
        {
            lerpTimer -= 1.0f;
            currentIndex = nextIndex;
            nextIndex = (currentIndex + 1) % totalSteps;
        }
        MoveSurface();
    }

    /// <summary>After a new CSV: re-read the series and restart from hour 0.</summary>
    public void Reinitialize() { isInitialized = false; currentIndex = 0; nextIndex = 1; lerpTimer = 0f; }
    /// <summary>After a new CSV: re-read the series and keep the current hour (scenario switch).</summary>
    public void ReloadData() { isInitialized = false; }
    /// <summary>Rewrite the surface on the next frame (after a change of the opacity settings).</summary>
    public void RefreshSurface() { meshDirty = true; }

    bool Initialize()
    {
        cfg = FloodSceneConfig.Instance;
        if (!cfg.Loaded) { Debug.LogError("[FloodMover] configuration not loaded"); return false; }
        anchorPoints = dataParser.floodData.anchorPoints;
        nodeCount = cfg.NodeCount; rows = cfg.Rows; cols = cfg.Cols;
        if (anchorPoints.Count != nodeCount) { Debug.LogError($"[FloodMover] CSV has {anchorPoints.Count} nodes, forcing file {nodeCount}"); return false; }
        int steps = dataParser.floodData.totalTimeSteps;
        currentIndex %= steps; nextIndex %= steps;
        if (!overrideScenePerturbation) { perturbationAmplitude = cfg.Config.scene.perturbation_amplitude_m; perturbationScale = cfg.Config.scene.perturbation_scale_m; }
        if (!overrideSceneLoop) loopDurationMinutes = cfg.Config.scene.loop_minutes;
        nodeHeights = new float[nodeCount]; appliedHeights = new float[nodeCount];
        for (int i = 0; i < nodeCount; i++) appliedHeights[i] = float.NaN;
        // the object sits at street level; vertex heights are local y
        var pos = transform.position; pos.y = 0f; transform.position = pos;
        if (meshFilter == null) meshFilter = GetComponent<MeshFilter>();
        if (meshFilter == null) meshFilter = gameObject.AddComponent<MeshFilter>();
        if (waterMesh == null || layoutDirty) BuildSurfaceMesh();
        return true;
    }

    void OnValidate() { layoutDirty = true; }

    // ---- perturbation and shore bias, shared with the wetness mask ----
    public float NoiseAtWorld(Vector3 world)
    {
        float s = Mathf.Max(0.5f, perturbationScale);
        float n1 = Mathf.PerlinNoise(world.x / s + 137.2f, world.z / s + 211.7f) - 0.5f;
        float n2 = Mathf.PerlinNoise(world.x / (0.35f * s) + 305.1f, world.z / (0.35f * s) + 491.3f) - 0.5f;
        return 1.4f * n1 + 0.6f * n2;
    }
    /// <summary>Perturbation at a point, multiplied by a factor that is zero at the nodes (maxWeight = 1).</summary>
    public float SurfaceNoise(Vector3 world, float maxWeight) => NoiseAtWorld(world) * (1f - maxWeight * maxWeight);
    /// <summary>Height above the street at a point: weighted node heights, perturbation, shore bias.</summary>
    public float HeightAt(int[] idx, float[] w, float noise, float shoreFactor)
    {
        float h = w[0] * nodeHeights[idx[0]] + w[1] * nodeHeights[idx[1]] + w[2] * nodeHeights[idx[2]] + w[3] * nodeHeights[idx[3]];
        h += perturbationAmplitude * noise;
        h -= shoreBias * shoreFactor * (1f - Mathf.Clamp01(h / 0.05f));
        return h;
    }

    void BuildSurfaceMesh()
    {
        int n = Mathf.Clamp(cellsPerSpacing, 4, 400);
        side_u = (cols - 1) * n + 1; side_v = (rows - 1) * n + 1;
        int count = side_u * side_v;
        baseVertices = new Vector3[count]; workVertices = new Vector3[count]; workUV1 = new Vector2[count];
        vertexNodes = new int[count * 4]; vertexWeights = new float[count * 4];
        vertexNoise = new float[count]; vertexShore = new float[count];
        var uvs = new Vector2[count]; var normals = new Vector3[count];
        for (int j = 0; j < side_v; j++)
            for (int i = 0; i < side_u; i++)
            {
                int v = j * side_u + i;
                float u = (float)i / n, vv = (float)j / n;
                Vector3 world = cfg.WorldOfGrid(u, vv);
                Vector3 local = transform.InverseTransformPoint(world); local.y = 0f;
                baseVertices[v] = local;
                uvs[v] = new Vector2(1f - (float)i / (side_u - 1), 1f - (float)j / (side_v - 1));
                normals[v] = Vector3.up;
                float m = cfg.CellWeights(u, vv, tmpIdx, tmpW);
                for (int k = 0; k < 4; k++) { vertexNodes[v * 4 + k] = tmpIdx[k]; vertexWeights[v * 4 + k] = tmpW[k]; }
                vertexNoise[v] = SurfaceNoise(world, m);
                vertexShore[v] = 1f - m * m;
            }
        var tris = new int[(side_u - 1) * (side_v - 1) * 6];
        int q = 0;
        for (int j = 0; j < side_v - 1; j++)
            for (int i = 0; i < side_u - 1; i++)
            {
                int v00 = j * side_u + i, v10 = v00 + 1, v01 = v00 + side_u, v11 = v01 + 1;
                tris[q++] = v00; tris[q++] = v01; tris[q++] = v10;
                tris[q++] = v10; tris[q++] = v01; tris[q++] = v11;
            }
        if (waterMesh == null) { waterMesh = new Mesh(); waterMesh.name = "FloodSceneWaterSurface"; waterMesh.MarkDynamic(); }
        waterMesh.Clear();
        waterMesh.indexFormat = count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        waterMesh.vertices = baseVertices; waterMesh.uv = uvs; waterMesh.normals = normals; waterMesh.triangles = tris;
        waterMesh.RecalculateTangents(); waterMesh.RecalculateBounds();
        meshFilter.sharedMesh = waterMesh;
        layoutDirty = false; meshDirty = true; layoutVersion++;
        Debug.Log($"[FloodMover] water surface mesh {side_u}x{side_v} vertices over {rows}x{cols} nodes");
    }

    /// <summary>
    /// Height above the street at every node (m), in CSV column order, for the current hour and interpolation.
    /// Wet nodes carry their exported depth; dry nodes carry the mean water surface elevation of the wet nodes
    /// minus their own terrain, limited to zero. Returns false when no node is wet.
    /// </summary>
    public bool GetNodeHeights(float[] s)
    {
        float wse = 0f; int nWet = 0;
        for (int i = 0; i < nodeCount; i++)
        {
            var series = anchorPoints[i].wseTimeSeries;
            s[i] = Mathf.Lerp(series[currentIndex], series[nextIndex], lerpTimer);
            if (s[i] > wetThreshold) { wse += cfg.NodeTerrain(i) + s[i]; nWet++; }
        }
        if (nWet == 0) return false;
        wse /= nWet;
        for (int i = 0; i < nodeCount; i++)
            if (s[i] <= wetThreshold) s[i] = Mathf.Min(0f, wse - cfg.NodeTerrain(i));
        return true;
    }
    public int NodeCount => nodeCount;

    /// <summary>Height of the water surface above the street (m) at a scene position, for the current hour; negative below the street.</summary>
    public float HeightAtWorld(Vector3 world)
    {
        if (!SurfaceReady || nodeHeights == null) return 0f;
        float m = cfg.CellWeightsAtWorld(world, tmpIdx, tmpW);
        return HeightAt(tmpIdx, tmpW, SurfaceNoise(world, m), 1f - m * m);
    }

    void MoveSurface()
    {
        if (layoutDirty) BuildSurfaceMesh();
        bool anyWet = GetNodeHeights(nodeHeights);
        float maxDepth = float.NegativeInfinity;
        for (int i = 0; i < nodeCount; i++) maxDepth = Mathf.Max(maxDepth, nodeHeights[i]);
        surfaceVisible = anyWet && maxDepth >= hideBelowDepth;
        if (waterRenderers != null)
            foreach (var r in waterRenderers) if (r != null && r.enabled != surfaceVisible) r.enabled = surfaceVisible;
        if (!surfaceVisible) return;
        for (int k = 0; k < nodeCount && !meshDirty; k++)
            if (float.IsNaN(appliedHeights[k]) || Mathf.Abs(nodeHeights[k] - appliedHeights[k]) > MeshUpdateStep) meshDirty = true;
        if (!meshDirty) return;
        float yScale = Mathf.Approximately(transform.lossyScale.y, 0f) ? 1f : transform.lossyScale.y;
        for (int v = 0; v < baseVertices.Length; v++)
        {
            int o = v * 4;
            tmpIdx[0] = vertexNodes[o]; tmpIdx[1] = vertexNodes[o + 1]; tmpIdx[2] = vertexNodes[o + 2]; tmpIdx[3] = vertexNodes[o + 3];
            tmpW[0] = vertexWeights[o]; tmpW[1] = vertexWeights[o + 1]; tmpW[2] = vertexWeights[o + 2]; tmpW[3] = vertexWeights[o + 3];
            float h = HeightAt(tmpIdx, tmpW, vertexNoise[v], vertexShore[v]);
            workVertices[v] = new Vector3(baseVertices[v].x, h / yScale, baseVertices[v].z);
            workUV1[v] = new Vector2(Mathf.Lerp(opacityAtEdge, opacityAtDepth, Mathf.Clamp01(h / Mathf.Max(0.001f, opacityFadeDepth))), h);
        }
        waterMesh.vertices = workVertices;
        waterMesh.uv2 = workUV1;
        waterMesh.RecalculateBounds();
        for (int k = 0; k < nodeCount; k++) appliedHeights[k] = nodeHeights[k];
        meshDirty = false;
    }

    /// <summary>Depth shown at node k (m): the mesh vertex at the node, or 0 when the surface is hidden or below the street. For the fidelity check.</summary>
    public float SampledNodeDepth(int k)
    {
        if (!SurfaceReady || !surfaceVisible || workVertices == null) return 0f;
        int n = Mathf.Clamp(cellsPerSpacing, 4, 400);
        int i = (k % cols) * n, j = (k / cols) * n;
        float yScale = Mathf.Approximately(transform.lossyScale.y, 0f) ? 1f : transform.lossyScale.y;
        return Mathf.Max(0f, workVertices[j * side_u + i].y * yScale);
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (cfg == null || !cfg.Loaded) return;
        for (int k = 0; k < cfg.NodeCount; k++)
        {
            Vector3 p = cfg.NodeWorld(k);
            Gizmos.color = cfg.NodeTerrain(k) < -0.8f ? Color.cyan : Color.yellow;
            Gizmos.DrawSphere(p, 1f);
            string label = $"y{cfg.Export.nodes[k].y} x{cfg.Export.nodes[k].x}  ground {cfg.NodeTerrain(k):F2} m";
            if (Application.isPlaying && isInitialized) label += $"  surface {nodeHeights[k]:+0.00;-0.00} m";
            UnityEditor.Handles.Label(p + Vector3.up * 3f, label);
        }
    }
#endif
}
