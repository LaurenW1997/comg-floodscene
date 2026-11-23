using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Menu Chapter3 -> Create or restyle scenario sign (edit mode, not Play).
/// Creates the in-scene sign if the scene has none (a rounded translucent panel with a TextMeshPro label and a
/// box collider, assigned to ScenarioSwitcher.pinchTarget and .label, with a SceneInfoPanel), or restyles the
/// existing one. The label carries the experiment name (ScenarioSwitcher.labels), the model date and hour, the
/// water depth at the user's position and a fixed caption (SceneInfoPanel). In a scene with joystick
/// locomotion (an object named "Right Hand Move" or "Locomotion System") the sign follows the user; otherwise it is world-locked.
/// </summary>
public static class ScenarioSignStyler
{
    const float Width = 0.64f, Height = 0.30f, Radius = 0.05f;      // metres
    const string MeshPath = "Assets/Mat_files/ScenarioSignPanel_mesh.asset";
    const string MatPath = "Assets/Mat_files/ScenarioSignPanel.mat";
    static readonly Vector3 DefaultPosition = new Vector3(0.5f, 1.3f, 1.8f);

    [MenuItem("Chapter3/Create or restyle scenario sign")]
    public static void Run()
    {
        if (Application.isPlaying) { Debug.LogError("[Sign] exit Play mode first, otherwise the change is not saved"); return; }
        var switcher = Object.FindFirstObjectByType<ScenarioSwitcher>();
        if (switcher == null) { Debug.LogError("[Sign] no ScenarioSwitcher in the scene"); return; }
        var cfg = Object.FindFirstObjectByType<FloodSceneConfig>();
        FloodSceneConfigData config = null;
        if (cfg != null) { cfg.EnsureLoaded(); config = cfg.Config; }
        else
        {
            var ta = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Resources/FloodScene/floodscene.json");
            if (ta != null) config = JsonUtility.FromJson<FloodSceneConfigData>(ta.text);
        }
        string[] names = config != null && config.experiments != null && config.experiments.Length > 0
            ? System.Array.ConvertAll(config.experiments, e => Capitalize(e.label))
            : new[] { "Full forcing", "Wind removed", "Precipitation removed", "Both removed" };

        GameObject sign; TMP_Text label; MeshFilter panel;
        bool created = false;
        if (switcher.pinchTarget != null && switcher.label != null)
        {
            sign = switcher.pinchTarget.gameObject; label = switcher.label;
            panel = null;
            foreach (var mf in sign.GetComponentsInChildren<MeshFilter>(true))
                if (mf.GetComponent<TMP_Text>() == null) { panel = mf; break; }
            if (panel == null) { Debug.LogError("[Sign] the sign has no panel mesh"); return; }
        }
        else
        {
            created = true;
            sign = new GameObject("Scenario Sign");
            Undo.RegisterCreatedObjectUndo(sign, "Create scenario sign");
            sign.transform.position = DefaultPosition;
            sign.AddComponent<BoxCollider>();
            var panelGo = new GameObject("Panel"); panelGo.transform.SetParent(sign.transform, false);
            panel = panelGo.AddComponent<MeshFilter>(); panelGo.AddComponent<MeshRenderer>();
            var labelGo = new GameObject("Label"); labelGo.transform.SetParent(sign.transform, false);
            var tmp = labelGo.AddComponent<TextMeshPro>();
            tmp.transform.localScale = Vector3.one * 0.01f;      // TMP 3D text: 1 unit = 1 cm at this scale
            label = tmp;
            Undo.RecordObject(switcher, "Create scenario sign");
            switcher.pinchTarget = sign.GetComponent<BoxCollider>();
            switcher.label = label;
        }

        // 1. panel: rounded rectangle + translucent unlit material
        Mesh mesh = RoundedRect(Width, Height, Radius, 12);
        AssetDatabase.DeleteAsset(MeshPath);
        if (!AssetDatabase.IsValidFolder("Assets/Mat_files")) AssetDatabase.CreateFolder("Assets", "Mat_files");
        AssetDatabase.CreateAsset(mesh, MeshPath);
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) { Debug.LogError("[Sign] URP Unlit shader not found"); return; }
        var mat = new Material(shader) { name = "ScenarioSignPanel" };
        mat.SetFloat("_Surface", 1f); mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", 0f);
        mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = 2999;
        mat.SetColor("_BaseColor", new Color(0.06f, 0.08f, 0.10f, 0.82f));
        AssetDatabase.DeleteAsset(MatPath);
        AssetDatabase.CreateAsset(mat, MatPath);

        Undo.RecordObject(panel, "Restyle scenario sign"); Undo.RecordObject(panel.transform, "Restyle scenario sign");
        panel.sharedMesh = mesh;
        panel.transform.localScale = Vector3.one;
        panel.transform.localPosition = new Vector3(0f, 0f, 0.02f);
        var mr = panel.GetComponent<MeshRenderer>();
        Undo.RecordObject(mr, "Restyle scenario sign");
        mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
        var box = sign.GetComponent<BoxCollider>();
        if (box != null) { Undo.RecordObject(box, "Restyle scenario sign"); box.size = new Vector3(Width, Height, 0.05f); box.center = Vector3.zero; }

        // 2. experiment labels: small header line + name, one font size for all
        Undo.RecordObject(switcher, "Restyle scenario sign");
        var labels = new string[names.Length];
        for (int i = 0; i < names.Length; i++)
            labels[i] = $"<size=65%><cspace=0.12em><color=#A8B8C8>EXPERIMENT {i + 1} OF {names.Length}</color></cspace></size>\n<b>{names[i]}</b>";
        switcher.labels = labels;

        Undo.RecordObject(label, "Restyle scenario sign"); Undo.RecordObject(label.rectTransform, "Restyle scenario sign");
        float s = Mathf.Approximately(label.transform.localScale.x, 0f) ? 1f : label.transform.localScale.x;
        label.rectTransform.sizeDelta = new Vector2((Width - 0.08f) / s, (Height - 0.05f) / s);
        label.rectTransform.localPosition = Vector3.zero;
        label.richText = true; label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap; label.color = Color.white; label.lineSpacing = 10f;

        // 3. info panel (time, depth, caption); follows the user where the scene has joystick locomotion
        var info = sign.GetComponent<SceneInfoPanel>();
        if (info == null) { info = Undo.AddComponent<SceneInfoPanel>(sign); }
        Undo.RecordObject(info, "Restyle scenario sign");
        info.text = label; info.switcher = switcher;
        info.detailSize = "72%"; info.captionSize = "58%";
        info.followCamera = GameObject.Find("Right Hand Move") != null || GameObject.Find("Locomotion System") != null;

        // font size: the longest composed text must fit
        string sample = $"\n<size={info.detailSize}>30 Aug 2021, 00:00 UTC</size>\n<size={info.detailSize}>rain 34.6 mm/h, wind 13.3 m/s</size>\n<size={info.detailSize}>no standing water here</size>\n<size={info.captionSize}><color=#A8B8C8>{info.caption}</color></size>";
        float size = float.MaxValue;
        label.enableAutoSizing = true; label.fontSizeMin = 1f; label.fontSizeMax = 72f;
        foreach (var t in labels) { label.text = t + sample; label.ForceMeshUpdate(); size = Mathf.Min(size, label.fontSize); }
        label.enableAutoSizing = false; label.fontSize = size;
        label.text = labels[0] + sample; label.ForceMeshUpdate();

        EditorUtility.SetDirty(switcher); EditorUtility.SetDirty(label); EditorUtility.SetDirty(panel); EditorUtility.SetDirty(mr); EditorUtility.SetDirty(info);
        EditorSceneManager.MarkSceneDirty(sign.scene);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Sign] {(created ? "created" : "restyled")} the scenario sign: {Width} x {Height} m, font {size:F1}, follow camera = {info.followCamera}. Save the scene.");
    }

    static string Capitalize(string t) => string.IsNullOrEmpty(t) ? t : char.ToUpper(t[0]) + t.Substring(1);

    static Mesh RoundedRect(float w, float h, float r, int seg)
    {
        r = Mathf.Min(r, Mathf.Min(w, h) * 0.5f);
        var verts = new List<Vector3> { Vector3.zero };
        var centers = new[] { new Vector2(w / 2 - r, h / 2 - r), new Vector2(-w / 2 + r, h / 2 - r),
                              new Vector2(-w / 2 + r, -h / 2 + r), new Vector2(w / 2 - r, -h / 2 + r) };
        for (int c = 0; c < 4; c++)
            for (int k = 0; k <= seg; k++)
            {
                float a = Mathf.Deg2Rad * (c * 90f + 90f * k / seg);
                verts.Add(new Vector3(centers[c].x + r * Mathf.Cos(a), centers[c].y + r * Mathf.Sin(a), 0f));
            }
        int n = verts.Count - 1;
        var tris = new List<int>();
        for (int i = 1; i <= n; i++) { tris.Add(0); tris.Add(i); tris.Add(i == n ? 1 : i + 1); }
        var uvs = new Vector2[verts.Count]; var normals = new Vector3[verts.Count];
        for (int i = 0; i < verts.Count; i++) { uvs[i] = new Vector2(verts[i].x / w + 0.5f, verts[i].y / h + 0.5f); normals[i] = Vector3.back; }
        var mesh = new Mesh { name = "ScenarioSignPanel" };
        mesh.SetVertices(verts); mesh.SetTriangles(tris, 0); mesh.uv = uvs; mesh.normals = normals;
        mesh.RecalculateBounds();
        return mesh;
    }
}
