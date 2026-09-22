using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 菜单 Chapter3 → Report street relief in AOI.
/// 在 RisingWater 的 100 m × 100 m 范围内, 收集所有朝上的网格顶点 (法线 y > 0.9) 的世界高度,
/// 只保留离水面基准 1.5 m 以内的 (排除屋顶/阳台), 输出高差统计和分布到 Chapter3/scripts/street_relief.csv.
/// 用来回答 TBD-24: 城市资产的街道高差是多少, 和模式的 0.63 m 比.
/// </summary>
public static class StreetReliefReport
{
    [MenuItem("Chapter3/Report street relief in AOI")]
    public static void Run()
    {
        var mover = Object.FindFirstObjectByType<FloodLevelMover>();
        if (mover == null) { Debug.LogError("[Relief] 场景里没有 FloodLevelMover (RisingWater)"); return; }
        Vector3 c = mover.transform.position;
        float half = 50f;                       // RisingWater: Unity Plane 10 m × scale 10 = 100 m
        var ys = new List<float>();
        var perObject = new Dictionary<string, List<float>>();

        foreach (var mf in Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
        {
            var mesh = mf.sharedMesh; if (mesh == null) continue;          // 编辑器里不可读的 mesh 也能取顶点
            var r = mf.GetComponent<Renderer>(); if (r == null || !r.enabled) continue;
            string nm = mf.gameObject.name;
            if (nm.Contains("Water") || nm.Contains("Sky") || nm.Contains("Rain") || nm.Contains("Flood")) continue;   // 排除水面/天空/雨
            var b = r.bounds;
            if (b.max.x < c.x - half || b.min.x > c.x + half || b.max.z < c.z - half || b.min.z > c.z + half) continue;
            var v = mesh.vertices; var n = mesh.normals; if (n == null || n.Length != v.Length) continue;
            var t = mf.transform; var lst = new List<float>();
            for (int i = 0; i < v.Length; i++)
            {
                if (t.TransformDirection(n[i]).y < 0.9f) continue;
                Vector3 w = t.TransformPoint(v[i]);
                if (Mathf.Abs(w.x - c.x) > half || Mathf.Abs(w.z - c.z) > half) continue;
                lst.Add(w.y);
            }
            if (lst.Count == 0) continue;
            perObject[mf.gameObject.name + " (" + mf.GetInstanceID() + ")"] = lst;
            ys.AddRange(lst);
        }
        if (ys.Count == 0) { Debug.LogError("[Relief] AOI 内没有可读的朝上顶点; 检查 mesh 的 Read/Write 是否启用"); return; }

        // 地面基准 = Road 平面的高度 (它是喂湿度掩膜的那块路面); 只统计基准以上 1.5 m 以内的 (街道/人行道/台阶)
        ys.Sort();
        float ground = ys[(int)(ys.Count * 0.05f)];
        var road = perObject.FirstOrDefault(k => k.Key.StartsWith("Road"));
        if (road.Value != null) ground = road.Value.Min();
        var byObj = perObject.OrderBy(k => k.Value.Min()).Select(k => $"{k.Key}: n={k.Value.Count}, y {k.Value.Min():F2}..{k.Value.Max():F2}");
        Debug.Log("[Relief] objects in AOI:\n" + string.Join("\n", byObj));
        var street = ys.Where(y => y <= ground + 1.5f).ToList();
        float p50 = street[street.Count / 2], p95 = street[(int)(street.Count * 0.95f)], p99 = street[(int)(street.Count * 0.99f)];
        Debug.Log($"[Relief] AOI centre {c}, upward-facing vertices {ys.Count}, within 1.5 m of ground: {street.Count}\n" +
                  $"ground (p5) = {ground:F3} m | street p50 = {p50:F3}, p95 = {p95:F3}, p99 = {p99:F3}, max = {street.Last():F3}\n" +
                  $"=> relief p5→p95 = {p95 - ground:F2} m, p5→p99 = {p99 - ground:F2} m   (model: 0.63 m across the block)");

        string dir = "/Users/com/Desktop/Chapter3/scripts";
        Directory.CreateDirectory(dir);
        using (var w = new StreamWriter(Path.Combine(dir, "street_relief.csv")))
        {
            w.WriteLine("object,n_vertices,min_y,p50_y,max_y");
            foreach (var kv in perObject.OrderBy(k => k.Value.Min()))
            {
                var l = kv.Value; l.Sort();
                w.WriteLine($"\"{kv.Key}\",{l.Count},{l[0]:F3},{l[l.Count / 2]:F3},{l[l.Count - 1]:F3}");
            }
            w.WriteLine(); w.WriteLine("summary,ground_p5,street_p50,street_p95,street_p99,street_max");
            w.WriteLine($"all,{ground:F3},{p50:F3},{p95:F3},{p99:F3},{street.Last():F3}");
        }
        Debug.Log("[Relief] 写出 " + Path.Combine(dir, "street_relief.csv"));
    }
}
