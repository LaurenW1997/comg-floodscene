using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 菜单 Chapter3 → Restyle scenario sign (在编辑模式下运行, 不要在 Play 里).
/// 把场景里的情景牌子 (ScenarioSwitcher.pinchTarget) 换成圆角半透明深色底板 + 两行文字:
/// 上面一行小字 "EXPERIMENT 1 OF 4", 下面一行实验名. 四个实验用同一个字号 (按最长的一行定), 不再自动缩放.
/// 位置和朝向不动, 只改外观、碰撞体大小和 ScenarioSwitcher.labels.
/// </summary>
public static class ScenarioSignStyler
{
    const float Width = 0.64f, Height = 0.20f, Radius = 0.06f;      // 米
    const string MeshPath = "Assets/Mat_files/ScenarioSignPanel_mesh.asset";
    const string MatPath = "Assets/Mat_files/ScenarioSignPanel.mat";
    static readonly string[] Names = { "Full forcing", "Wind removed", "Precipitation removed", "Both removed" };

    [MenuItem("Chapter3/Restyle scenario sign")]
    public static void Run()
    {
        if (Application.isPlaying) { Debug.LogError("[Sign] 先退出 Play 再运行, 否则改动不会保存"); return; }
        var switcher = Object.FindFirstObjectByType<ScenarioSwitcher>();
        if (switcher == null || switcher.pinchTarget == null || switcher.label == null)
        {
            Debug.LogWarning("[Sign] 场景里没有带牌子的 ScenarioSwitcher (pinchTarget 或 label 为空), 不需要处理");
            return;
        }
        GameObject sign = switcher.pinchTarget.gameObject;
        TMP_Text label = switcher.label;

        // 1. 底板: 圆角矩形网格 + 半透明 Unlit 材质
        MeshFilter panel = null;
        foreach (var mf in sign.GetComponentsInChildren<MeshFilter>(true))
            if (mf.GetComponent<TMP_Text>() == null) { panel = mf; break; }
        if (panel == null) { Debug.LogError("[Sign] 牌子下面没有底板 (Quad)"); return; }

        Mesh mesh = RoundedRect(Width, Height, Radius, 12);
        AssetDatabase.DeleteAsset(MeshPath);
        AssetDatabase.CreateAsset(mesh, MeshPath);

        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) { Debug.LogError("[Sign] 找不到 URP Unlit shader"); return; }
        var mat = new Material(shader) { name = "ScenarioSignPanel" };
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.SetFloat("_Cull", 0f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = 2999;                                        // 先于文字 (3000) 画
        mat.SetColor("_BaseColor", new Color(0.06f, 0.08f, 0.10f, 0.82f));
        AssetDatabase.DeleteAsset(MatPath);
        AssetDatabase.CreateAsset(mat, MatPath);

        Undo.RecordObject(panel, "Restyle scenario sign");
        Undo.RecordObject(panel.transform, "Restyle scenario sign");
        panel.sharedMesh = mesh;
        panel.transform.localScale = Vector3.one;
        panel.transform.localPosition = new Vector3(0f, 0f, 0.02f);
        var mr = panel.GetComponent<MeshRenderer>();
        Undo.RecordObject(mr, "Restyle scenario sign");
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;

        var box = sign.GetComponent<BoxCollider>();
        if (box != null) { Undo.RecordObject(box, "Restyle scenario sign"); box.size = new Vector3(Width, Height, 0.05f); box.center = Vector3.zero; }

        // 2. 文字: 两行, 居中, 不换行; 字号按最长的一行定, 四个实验一致
        Undo.RecordObject(switcher, "Restyle scenario sign");
        var labels = new string[Names.Length];
        for (int i = 0; i < Names.Length; i++)
            labels[i] = $"<size=50%><cspace=0.12em><color=#A8B8C8>EXPERIMENT {i + 1} OF {Names.Length}</color></cspace></size>\n<b>{Names[i]}</b>";
        switcher.labels = labels;

        Undo.RecordObject(label, "Restyle scenario sign");
        Undo.RecordObject(label.rectTransform, "Restyle scenario sign");
        float s = Mathf.Approximately(label.transform.localScale.x, 0f) ? 1f : label.transform.localScale.x;
        label.rectTransform.sizeDelta = new Vector2((Width - 0.08f) / s, (Height - 0.05f) / s);
        label.rectTransform.localPosition = Vector3.zero;
        label.richText = true;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.color = Color.white;
        label.lineSpacing = 10f;

        float size = float.MaxValue;
        label.enableAutoSizing = true; label.fontSizeMin = 1f; label.fontSizeMax = 72f;
        foreach (var t in labels)
        {
            label.text = t; label.ForceMeshUpdate();
            size = Mathf.Min(size, label.fontSize);
        }
        label.enableAutoSizing = false;
        label.fontSize = size;
        label.text = labels[0];
        label.ForceMeshUpdate();

        EditorUtility.SetDirty(switcher); EditorUtility.SetDirty(label); EditorUtility.SetDirty(panel); EditorUtility.SetDirty(mr);
        EditorSceneManager.MarkSceneDirty(sign.scene);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Sign] 牌子已换成 {Width} × {Height} m 圆角底板, 字号 {size:F1}. 记得保存场景.");
    }

    // 圆角矩形, 在 xy 平面, 朝 −z (和 Unity 的 Quad 同向)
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
        for (int i = 0; i < verts.Count; i++)
        {
            uvs[i] = new Vector2(verts[i].x / w + 0.5f, verts[i].y / h + 0.5f);
            normals[i] = Vector3.back;
        }
        var mesh = new Mesh { name = "ScenarioSignPanel" };
        mesh.SetVertices(verts); mesh.SetTriangles(tris, 0); mesh.uv = uvs; mesh.normals = normals;
        mesh.RecalculateBounds();
        return mesh;
    }
}
