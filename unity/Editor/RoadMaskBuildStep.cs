using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Before a scene goes into a player build (and before Play mode in the editor), keeps the UV frame of the road mesh in
/// every FloodTextureController of the scene. Static batching replaces the mesh of a static road by a combined mesh
/// that a player cannot read; it runs at callback order 0, so this step runs before it.
/// </summary>
public class RoadMaskBuildStep : IProcessSceneWithReport
{
    public int callbackOrder => -1000;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        foreach (var root in scene.GetRootGameObjects())
            foreach (var mask in root.GetComponentsInChildren<FloodTextureController>(true))
            {
                bool read = mask.StoreRoadUvFrame();
                if (report == null) continue;          // Play mode in the editor: no log line
                if (read) Debug.Log($"[RoadMaskBuildStep] {scene.name}: road UV frame {mask.RoadUvFrameText()}");
                else Debug.LogWarning($"[RoadMaskBuildStep] {scene.name}: the road mesh of '{mask.name}' could not be read ({mask.RoadUvFrameText()})");
            }
    }
}
