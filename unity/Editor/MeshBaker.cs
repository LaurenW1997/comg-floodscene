using UnityEngine;
using UnityEditor;
using System.IO;

public static class MeshBaker
{
    // ==============================================================================
    // 提示：执行脚本前，请确保 Rain_Rod_MESH 的 Transform 已设置为 X=90 度旋转，Y=5 缩放
    // ==============================================================================

    [MenuItem("CONTEXT/MeshFilter/01 - Save Baked Mesh Asset", true)]
    private static bool ValidateSaveMeshAsset(MenuCommand menuCommand)
    {
        // 只有当物体有 MeshFilter 且 Mesh 不是空的，才显示菜单
        return ((MeshFilter)menuCommand.context).sharedMesh != null;
    }

    [MenuItem("CONTEXT/MeshFilter/01 - Save Baked Mesh Asset")]
    private static void SaveMeshAsset(MenuCommand menuCommand)
    {
        MeshFilter mf = menuCommand.context as MeshFilter;
        Mesh mesh = mf.sharedMesh;
        
        // --- 资产创建准备 ---
        string path = "Assets/RainRodMeshFinal.asset";
        path = AssetDatabase.GenerateUniqueAssetPath(path);

        // 1. 创建原始 Mesh 的一个克隆，我们将在克隆体上操作
        Mesh meshToSave = Mesh.Instantiate(mesh);

        // 2. 获取整个变换矩阵 (包含缩放和旋转)
        // localToWorldMatrix 在这里包含了局部的旋转和缩放信息
        Matrix4x4 matrix = mf.transform.localToWorldMatrix;
        
        // 3. 将 Transform 的【缩放和旋转】应用到 Mesh 的每个顶点上 (烘焙过程)
        Vector3[] vertices = meshToSave.vertices;
        for (int i = 0; i < vertices.Length; i++)
        {
            // 使用矩阵乘法，将缩放和旋转一次性应用到顶点
            vertices[i] = matrix.MultiplyPoint(vertices[i]);
        }
        meshToSave.vertices = vertices;
        
        // 4. 重置原始物体的 Transform (重要：以免在场景中被双重缩放)
        mf.transform.localScale = Vector3.one;
        mf.transform.localRotation = Quaternion.identity; // 移除旋转
        mf.transform.localPosition = Vector3.zero;        // 移除位置

        // 5. 重新计算 Mesh 的边界和法线
        meshToSave.RecalculateBounds();
        meshToSave.RecalculateNormals();
        
        // 6. 保存 Mesh 资产
        meshToSave.name = Path.GetFileNameWithoutExtension(path);
        AssetDatabase.CreateAsset(meshToSave, path);
        AssetDatabase.SaveAssets();

        Debug.Log("成功创建烘焙 Mesh 资产: " + path);
        EditorGUIUtility.PingObject(meshToSave);
    }
}
