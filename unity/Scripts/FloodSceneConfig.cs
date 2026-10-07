using System;
using System.IO;
using UnityEngine;

// ---------- configuration file (config/<location>.json; the same file the preprocessing reads) ----------
[Serializable] public class FloodSceneAoi { public int rows = 2; public int cols = 2; }
[Serializable] public class FloodSceneModel { public string vertical_datum = ""; public string water_level_unit = "m"; public string land_quantity = ""; }
[Serializable] public class FloodSceneExperiment { public string name = ""; public string label = ""; public bool rain = true; public bool wind = true; }
[Serializable] public class FloodSceneExport { public string hydrograph_file = "{name}_hydrographs.csv"; public string forcing_file = "{location_id}_forcing.json"; }
[Serializable] public class FloodSceneSceneSettings
{
    public double origin_lat; public double origin_lon;
    public float[] origin_xz = { 0f, 0f };
    public float scale = 1f;
    public float rotation_deg = 0f;
    public int mask_resolution = 100;
    public float loop_minutes = 3f;
    public float perturbation_amplitude_m = 0.025f;
    public float perturbation_scale_m = 12f;
}
[Serializable] public class FloodSceneConfigData
{
    public string schema = ""; public string location_id = ""; public string description = "";
    public FloodSceneAoi aoi; public FloodSceneModel model; public FloodSceneExperiment[] experiments;
    public FloodSceneExport export; public FloodSceneSceneSettings scene;
}

// ---------- exported forcing file (<location_id>_forcing.json, written by export_products.py) ----------
[Serializable] public class FloodSceneNode { public int y; public int x; public double lat; public double lon; public float terrain_m; public float scene_x; public float scene_z; }
[Serializable] public class FloodSceneWindow { public string start_utc = ""; public string end_utc = ""; public int step_hours = 1; public int steps; }
[Serializable] public class FloodSceneExportData
{
    public string schema = ""; public string location_id = ""; public string quantity = ""; public string depth_unit = "mm";
    public int depth_decimals = 1; public string vertical_datum = "";
    public FloodSceneAoi aoi; public FloodSceneNode[] nodes; public FloodSceneWindow window;
    public long[] time_utc; public float[] rain_mm_h; public float[] wind_speed_mps; public float[] wind_dir_deg;
}

/// <summary>
/// Loads the configuration file and the exported forcing file, and places the block of anchor nodes in the
/// scene (Section 3.5 of the paper). Every other script reads the location, the nodes, the experiments and the
/// scene transform from here instead of carrying them in its own fields.
///
/// Files are loaded from Resources/<resourcesFolder>/: the configuration as <configResourceName>.json and the
/// forcing and hydrograph files under the names the configuration states. Drag the files into the Inspector to
/// override the lookup. If no FloodSceneConfig exists in the scene, the first script that needs one creates it.
///
/// Scene placement: a node's local east-north offset from (origin_lat, origin_lon), rotated by rotation_deg
/// about the vertical axis, scaled and shifted by origin_xz, gives its (x, z) in the scene. The rows x cols
/// block is then treated as a lattice spanned by the mean column and row vectors, so that a point of the scene
/// has fractional grid coordinates (u along columns, v along rows) and bilinear weights on the four nodes of
/// the cell that contains it.
/// </summary>
public class FloodSceneConfig : MonoBehaviour
{
    [Header("Files (leave empty to load from Resources/<folder>)")]
    public TextAsset configFile;
    public TextAsset forcingFile;
    public string resourcesFolder = "FloodScene";
    public string configResourceName = "floodscene";

    public FloodSceneConfigData Config { get; private set; }
    public FloodSceneExportData Export { get; private set; }
    public bool Loaded { get; private set; }

    public int Rows => Export != null && Export.aoi != null ? Export.aoi.rows : 0;
    public int Cols => Export != null && Export.aoi != null ? Export.aoi.cols : 0;
    public int NodeCount => Export != null && Export.nodes != null ? Export.nodes.Length : 0;
    public int ExperimentCount => Config != null && Config.experiments != null ? Config.experiments.Length : 0;
    public int Steps => Export != null && Export.time_utc != null ? Export.time_utc.Length : 0;

    private Vector2[] nodeXZ;          // scene (x, z) of every node, row-major
    private Vector2 latticeOrigin, colVec, rowVec;
    private float det;
    private static FloodSceneConfig instance;
    private const double EarthRadius = 6371000.0;

    public static FloodSceneConfig Instance
    {
        get
        {
            if (instance == null) instance = FindFirstObjectByType<FloodSceneConfig>();
            if (instance == null)
            {
                var go = new GameObject("FloodScene Config");
                instance = go.AddComponent<FloodSceneConfig>();
            }
            instance.EnsureLoaded();
            return instance;
        }
    }

    void Awake() { if (instance == null) instance = this; EnsureLoaded(); }

    public void EnsureLoaded()
    {
        if (Loaded) return;
        TextAsset cfg = configFile != null ? configFile : Resources.Load<TextAsset>(resourcesFolder + "/" + configResourceName);
        if (cfg == null) { Debug.LogError($"[FloodScene] configuration not found: Resources/{resourcesFolder}/{configResourceName}.json"); return; }
        Config = JsonUtility.FromJson<FloodSceneConfigData>(cfg.text);
        if (Config == null || Config.schema != "floodscene-config-1") { Debug.LogError("[FloodScene] configuration file is not floodscene-config-1"); return; }
        if (Config.scene == null || Config.aoi == null || Config.export == null) { Debug.LogError("[FloodScene] configuration lacks scene, aoi or export"); return; }
        TextAsset frc = forcingFile != null ? forcingFile : LoadResource(Config.export.forcing_file.Replace("{location_id}", Config.location_id));
        if (frc == null) { Debug.LogError("[FloodScene] forcing file not found: " + Config.export.forcing_file); return; }
        Export = JsonUtility.FromJson<FloodSceneExportData>(frc.text);
        if (Export == null || Export.schema != "floodscene-export-1" || Export.nodes == null) { Debug.LogError("[FloodScene] forcing file is not floodscene-export-1"); return; }
        if (Export.aoi == null) Export.aoi = Config.aoi;
        if (Export.aoi.rows * Export.aoi.cols != Export.nodes.Length)
        {
            Debug.LogError($"[FloodScene] forcing file lists {Export.nodes.Length} nodes for a {Export.aoi.rows}x{Export.aoi.cols} block");
            return;
        }
        if (Export.location_id != Config.location_id)
            Debug.LogWarning($"[FloodScene] configuration is for {Config.location_id} but the forcing file is for {Export.location_id}");
        PlaceNodes();
        Loaded = true;
        Debug.Log($"[FloodScene] {Config.location_id}: {Rows}x{Cols} nodes, {Steps} hourly steps, datum {Export.vertical_datum}, {ExperimentCount} experiments");
    }

    TextAsset LoadResource(string fileName)
    {
        return Resources.Load<TextAsset>(resourcesFolder + "/" + Path.GetFileNameWithoutExtension(fileName));
    }

    /// <summary>Hydrograph file of experiment i, by the name pattern of the configuration.</summary>
    public TextAsset LoadHydrograph(int i)
    {
        if (!Loaded || i < 0 || i >= ExperimentCount) return null;
        string name = Config.export.hydrograph_file.Replace("{name}", Config.experiments[i].name).Replace("{location_id}", Config.location_id);
        var t = LoadResource(name);
        if (t == null) Debug.LogError($"[FloodScene] hydrograph not found: Resources/{resourcesFolder}/{name}");
        return t;
    }

    public FloodSceneExperiment Experiment(int i) => (i >= 0 && i < ExperimentCount) ? Config.experiments[i] : null;

    /// <summary>Scene (x, z) of a geographic point by the transform of the configuration.</summary>
    public Vector2 SceneXZ(double lat, double lon)
    {
        var s = Config.scene;
        double e = (lon - s.origin_lon) * Math.PI / 180.0 * EarthRadius * Math.Cos(s.origin_lat * Math.PI / 180.0);
        double n = (lat - s.origin_lat) * Math.PI / 180.0 * EarthRadius;
        double th = s.rotation_deg * Math.PI / 180.0;
        double x = s.scale * (Math.Cos(th) * e - Math.Sin(th) * n) + s.origin_xz[0];
        double z = s.scale * (Math.Sin(th) * e + Math.Cos(th) * n) + s.origin_xz[1];
        return new Vector2((float)x, (float)z);
    }

    void PlaceNodes()
    {
        int rows = Rows, cols = Cols;
        nodeXZ = new Vector2[rows * cols];
        for (int k = 0; k < nodeXZ.Length; k++) nodeXZ[k] = SceneXZ(Export.nodes[k].lat, Export.nodes[k].lon);
        colVec = Vector2.zero; rowVec = Vector2.zero;
        for (int r = 0; r < rows; r++) colVec += (nodeXZ[r * cols + cols - 1] - nodeXZ[r * cols]) / (cols - 1);
        for (int c = 0; c < cols; c++) rowVec += (nodeXZ[(rows - 1) * cols + c] - nodeXZ[c]) / (rows - 1);
        colVec /= rows; rowVec /= cols;
        // origin so that the lattice passes through the centroid of the projected nodes
        Vector2 centroid = Vector2.zero;
        foreach (var p in nodeXZ) centroid += p;
        centroid /= nodeXZ.Length;
        latticeOrigin = centroid - 0.5f * (cols - 1) * colVec - 0.5f * (rows - 1) * rowVec;
        det = colVec.x * rowVec.y - colVec.y * rowVec.x;
        float rms = 0f;
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) rms += (LatticeXZ(c, r) - nodeXZ[r * cols + c]).sqrMagnitude;
        rms = Mathf.Sqrt(rms / nodeXZ.Length);
        Debug.Log($"[FloodScene] node lattice: column step {colVec.magnitude:F2} m, row step {rowVec.magnitude:F2} m, rms departure of the projected nodes from the lattice {rms * 1000f:F1} mm");
    }

    public Vector2 LatticeXZ(float u, float v) => latticeOrigin + u * colVec + v * rowVec;
    /// <summary>Scene position (y = 0) of fractional grid coordinates (u along columns, v along rows).</summary>
    public Vector3 WorldOfGrid(float u, float v) { var p = LatticeXZ(u, v); return new Vector3(p.x, 0f, p.y); }
    /// <summary>Scene position of node k (row-major index).</summary>
    public Vector3 NodeWorld(int k) => WorldOfGrid(k % Cols, k / Cols);
    public float NodeTerrain(int k) => Export.nodes[k].terrain_m;

    /// <summary>Fractional grid coordinates of a scene point (not clamped).</summary>
    public void GridCoord(Vector3 world, out float u, out float v)
    {
        Vector2 d = new Vector2(world.x, world.z) - latticeOrigin;
        u = (d.x * rowVec.y - d.y * rowVec.x) / det;
        v = (colVec.x * d.y - colVec.y * d.x) / det;
    }

    /// <summary>The four nodes of the cell containing (u, v) and their bilinear weights; outside the block the
    /// coordinates are clamped to its edge. Returns the largest weight (1 at a node, used to zero the perturbation there).</summary>
    public float CellWeights(float u, float v, int[] idx, float[] w)
    {
        u = Mathf.Clamp(u, 0f, Cols - 1); v = Mathf.Clamp(v, 0f, Rows - 1);
        int c0 = Mathf.Min(Mathf.FloorToInt(u), Cols - 2), r0 = Mathf.Min(Mathf.FloorToInt(v), Rows - 2);
        float fu = u - c0, fv = v - r0;
        idx[0] = r0 * Cols + c0; idx[1] = idx[0] + 1; idx[2] = idx[0] + Cols; idx[3] = idx[2] + 1;
        w[0] = (1f - fu) * (1f - fv); w[1] = fu * (1f - fv); w[2] = (1f - fu) * fv; w[3] = fu * fv;
        return Mathf.Max(Mathf.Max(w[0], w[1]), Mathf.Max(w[2], w[3]));
    }

    public float CellWeightsAtWorld(Vector3 world, int[] idx, float[] w)
    {
        GridCoord(world, out float u, out float v);
        return CellWeights(u, v, idx, w);
    }
}
