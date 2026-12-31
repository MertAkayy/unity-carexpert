using CarExpert.Placement;
using CarExpert.Town;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CarExpert.Editor
{
    /// <summary>
    /// Runs for every scene that goes into a build, on a copy: the scene in the project doesn't change.
    /// A built game can't read the meshes of the asset packs, so what is made from them while playing in the editor
    /// is made here: the exact colliders of the movable props (without them they can't be aimed at) and the height of the
    /// roofs of the town's vehicles.
    /// </summary>
    public sealed class BuildPreparer : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null) return; // pressing Play
            int props = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var item in root.GetComponentsInChildren<PlaceableItem>(true))
                {
                    PlaceableItem.UseExactShape(item.gameObject);
                    props++;
                }
                foreach (var town in root.GetComponentsInChildren<TownLife>(true)) town.StoreRoofs();
            }
            if (props > 0) Debug.Log($"[CarExpert] {scene.name}: {props} movable props are ready for the build.");
        }
    }
}
