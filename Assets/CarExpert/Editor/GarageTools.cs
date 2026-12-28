using System.Collections.Generic;
using System.Linq;
using CarExpert.Cleanup;
using CarExpert.Core;
using CarExpert.Driving;
using CarExpert.Placement;
using CarExpert.Player;
using CarExpert.Surface;
using CarExpert.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CarExpert.Editor
{
    /// <summary>
    /// Garage props the player can move:
    ///  - Tools > CarExpert > Garage > Add Garage Area: the box moved props have to stay in (sized to the selected
    ///    garage building, if one is selected);
    ///  - Tools > CarExpert > Garage > Make Garage Props Movable...: lists the loose props inside the garage area,
    ///    tick the ones to make movable (adds <see cref="PlaceableItem"/>, colliders shaped like the visible meshes so
    ///    shelves can hold things, and unticks Static);
    ///  - Tools > CarExpert > Garage > Start With Abandoned Garage: Play starts dirty and messy (<see cref="AbandonedGarage"/>).
    /// </summary>
    public static class GarageTools
    {
        [MenuItem("Tools/CarExpert/Garage/Add Garage Area", false, 0)]
        private static void AddGarageAreaMenu()
        {
            var existing = Object.FindFirstObjectByType<GarageArea>();
            var selected = Selection.gameObjects.Where(g => g.scene.IsValid()).ToArray();
            if (existing != null && selected.Length == 0)
            {
                Selection.activeGameObject = existing.gameObject;
                SceneView.lastActiveSceneView?.FrameSelected();
                EditorUtility.DisplayDialog("CarExpert",
                    "There already is a Garage Area (selected). Change its Size in the Inspector so the cyan box covers the inside of the garage.\n\n" +
                    "To add another one sized to a building, select the building first.", "OK");
                return;
            }

            var go = new GameObject("Garage Area");
            Undo.RegisterCreatedObjectUndo(go, "Add Garage Area");
            var area = go.AddComponent<GarageArea>();
            if (selected.Length > 0 && RendererBounds(selected, out var b))
            {
                go.transform.position = b.center;
                area.Size = b.size;
            }
            else
            {
                var view = SceneView.lastActiveSceneView;
                Vector3 p = view != null ? view.pivot : Vector3.zero;
                if (Physics.Raycast(p + Vector3.up * 20f, Vector3.down, out var hit, 60f)) p = hit.point;
                go.transform.position = p + Vector3.up * area.Size.y * 0.5f;
            }
            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go;
            SceneView.lastActiveSceneView?.FrameSelected();
            Debug.Log("[CarExpert] Garage Area added. Change its Size (and turn it) so the cyan box covers the inside of the garage, then save the scene.", go);
        }

        [MenuItem("Tools/CarExpert/Garage/Make Garage Props Movable...", false, 1)]
        private static void OpenWindow() => GaragePropsWindow.Open();

        [MenuItem("Tools/CarExpert/Garage/Start With Abandoned Garage", false, 20)]
        private static void AddAbandonedGarage()
        {
            var area = Object.FindFirstObjectByType<GarageArea>();
            if (area == null)
            {
                EditorUtility.DisplayDialog("CarExpert", "There is no Garage Area in the scene yet. Select the garage building and use " +
                                                         "Tools > CarExpert > Garage > Add Garage Area first.", "OK");
                return;
            }
            var garage = Object.FindFirstObjectByType<AbandonedGarage>(FindObjectsInactive.Include);
            if (garage == null)
            {
                garage = Undo.AddComponent<AbandonedGarage>(area.gameObject);
                EditorSceneManager.MarkSceneDirty(area.gameObject.scene);
                Debug.Log("[CarExpert] The garage starts dirty and messy when you press Play. Save the scene to keep it; " +
                          "untick Abandoned Garage on the Garage Area to start tidy.", garage);
            }
            Selection.activeGameObject = garage.gameObject;
        }

        private static bool RendererBounds(IEnumerable<GameObject> objects, out Bounds bounds)
        {
            bool any = false;
            bounds = default;
            foreach (var g in objects)
                foreach (var r in g.GetComponentsInChildren<Renderer>())
                {
                    if (!r.enabled || r is ParticleSystemRenderer) continue;
                    if (!any) { bounds = r.bounds; any = true; }
                    else bounds.Encapsulate(r.bounds);
                }
            return any;
        }

        // ------------------------------------------------------------------ finding props

        /// <summary>Biggest prop size (m); bigger things are the building, cars, lifts...</summary>
        private const float MaxWidth = 3.5f, MaxHeight = 3f;

        public sealed class Candidate
        {
            public GameObject Go;
            public Bounds Bounds;
            public bool Tick;
            public string Note;
        }

        /// <summary>Loose props inside the garage areas of the open scene that aren't movable yet.</summary>
        public static List<Candidate> FindProps(out int alreadyMovable)
        {
            alreadyMovable = 0;
            var result = new List<Candidate>();
            var areas = Object.FindObjectsByType<GarageArea>(FindObjectsSortMode.None);
            if (areas.Length == 0) return result;
            var scene = EditorSceneManager.GetActiveScene();
            int movable = 0;
            foreach (var root in scene.GetRootGameObjects()) Walk(root.transform, areas, result, ref movable);
            alreadyMovable = movable;
            return result.OrderBy(c => c.Go.name).ToList();
        }

        private static void Walk(Transform t, GarageArea[] areas, List<Candidate> result, ref int movable)
        {
            var go = t.gameObject;
            if (!go.activeInHierarchy || IsExcluded(go)) return;
            if (go.GetComponent<PlaceableItem>() != null) { movable++; return; }

            bool isUnit = PrefabUtility.IsOutermostPrefabInstanceRoot(go) ||
                          go.GetComponent<MeshRenderer>() != null || go.GetComponent<SkinnedMeshRenderer>() != null;
            if (!isUnit)
            {
                foreach (Transform child in t) Walk(child, areas, result, ref movable);
                return;
            }

            // a prop: whole, not part of something interactive, small enough, inside the garage
            if (go.GetComponentsInChildren<Component>(true).Any(IsExcludedComponent)) return;
            if (go.GetComponentsInChildren<PlaceableItem>(true).Length > 0) return;
            if (!RendererBounds(new[] { go }, out var b)) return;
            var size = b.size;
            if (Mathf.Max(size.x, size.z) > MaxWidth || size.y > MaxHeight) return;
            // (an area drawn by eye can stop short of a wall: props up to 1 m outside it are listed, unticked)
            if (!areas.Any(a => a.Contains(b.center, GarageArea.NearMargin))) return;

            var c = new Candidate { Go = go, Bounds = b, Tick = true };
            if (size.y < 0.03f) { c.Tick = false; c.Note = "flat (floor piece?)"; }
            else if (!areas.Any(a => Inside(a, b)))
            {
                c.Tick = false;
                c.Note = areas.Any(a => a.Contains(b.center, 0f))
                    ? "pokes out of the garage area"
                    : "outside the garage area (if it's inside the garage, make the area bigger or tick it)";
            }
            else if (b.min.y > LowestFloor(areas) + 1.6f && !Physics.Raycast(new Vector3(b.center.x, b.min.y - 0.01f, b.center.z), Vector3.down, 0.15f))
            { c.Tick = false; c.Note = "hangs up high (lamp?)"; }
            result.Add(c);
        }

        private static float LowestFloor(GarageArea[] areas) =>
            areas.Min(a => a.transform.position.y - a.Size.y * 0.5f);

        private static bool Inside(GarageArea a, Bounds b)
        {
            for (int i = 0; i < 8; i++)
                if (!a.Contains(b.center + Vector3.Scale(b.extents, PlaceableItem.Corner(i)), 0.05f)) return false;
            return true;
        }

        private static bool IsExcluded(GameObject go) =>
            go.GetComponent<GarageArea>() != null || go.GetComponent<Camera>() != null ||
            go.GetComponent<PlayerInteractor>() != null || go.GetComponent<CharacterController>() != null ||
            go.GetComponent<CarModel>() != null || go.GetComponent<CarSurface>() != null ||
            go.GetComponent<CarTestBay>() != null || go.GetComponent<VehicleDriveController>() != null;

        /// <summary>Cars, trash, skips, doors and anything else that already does something.</summary>
        private static bool IsExcludedComponent(Component c) =>
            c is CarModel or CarSurface or VehicleDriveController or WheelCollider or CarTestBay or TrashItem or TrashSkip
                or Camera or CharacterController or Painting.PaintableWall
            || (c is Interactable && c is not PlaceableItem);

        // ------------------------------------------------------------------ making props movable

        public static int MakeMovable(IEnumerable<GameObject> objects)
        {
            Undo.SetCurrentGroupName("Make Garage Props Movable");
            int group = Undo.GetCurrentGroup();
            int done = 0;
            foreach (var go in objects)
            {
                if (go == null || go.GetComponent<PlaceableItem>() != null) continue;

                // batched (Static) meshes can't move
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                {
                    var flags = GameObjectUtility.GetStaticEditorFlags(t.gameObject);
                    if ((flags & StaticEditorFlags.BatchingStatic) == 0) continue;
                    Undo.RecordObject(t.gameObject, "Make Garage Props Movable");
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags & ~StaticEditorFlags.BatchingStatic);
                }

                // something to aim at and put things on, shaped like what you see, so shelves can be used
                PlaceableItem.UseExactShape(go, Undo.AddComponent<MeshCollider>, o => Undo.RecordObject(o, "Make Garage Props Movable"));

                var item = Undo.AddComponent<PlaceableItem>(go);
                item.DisplayName = PlaceableItem.PrettyName(go.name);
                EditorUtility.SetDirty(item);
                done++;
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return done;
        }
    }

    public class GaragePropsWindow : EditorWindow
    {
        private List<GarageTools.Candidate> _props = new();
        private int _already;
        private Vector2 _scroll;

        public static void Open()
        {
            var w = GetWindow<GaragePropsWindow>(true, "Garage Props", true);
            w.minSize = new Vector2(460f, 360f);
            w.Scan();
        }

        private void OnFocus() => Scan();
        private void OnHierarchyChange() => Scan();

        private void Scan()
        {
            var ticks = _props.Where(p => p.Go != null).ToDictionary(p => p.Go, p => p.Tick);
            _props = GarageTools.FindProps(out _already);
            foreach (var p in _props)
                if (ticks.TryGetValue(p.Go, out bool t)) p.Tick = t;
            Repaint();
        }

        private void OnGUI()
        {
            if (Object.FindFirstObjectByType<GarageArea>() == null)
            {
                EditorGUILayout.HelpBox("There is no Garage Area in the scene yet. Select the garage building and add one " +
                                        "(it is sized to the building), then adjust it so it covers the inside of the garage.", MessageType.Info);
                if (GUILayout.Button("Add Garage Area")) EditorApplication.ExecuteMenuItem("Tools/CarExpert/Garage/Add Garage Area");
                return;
            }

            EditorGUILayout.LabelField($"Props inside the garage area: {_props.Count} found, {_already} already movable.", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Tick the ones the player can move. Click a name to select it.", EditorStyles.miniLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Tick all")) _props.ForEach(p => p.Tick = true);
                if (GUILayout.Button("Untick all")) _props.ForEach(p => p.Tick = false);
                if (GUILayout.Button("Rescan")) Scan();
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var p in _props)
            {
                if (p.Go == null) continue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    p.Tick = EditorGUILayout.Toggle(p.Tick, GUILayout.Width(18f));
                    if (GUILayout.Button(p.Go.name, EditorStyles.label, GUILayout.MinWidth(150f)))
                    {
                        Selection.activeGameObject = p.Go;
                        EditorGUIUtility.PingObject(p.Go);
                    }
                    var s = p.Bounds.size;
                    GUILayout.Label($"{s.x:0.0}×{s.y:0.0}×{s.z:0.0} m", EditorStyles.miniLabel, GUILayout.Width(90f));
                    GUILayout.Label(p.Note ?? "", EditorStyles.miniLabel, GUILayout.Width(150f));
                }
            }
            EditorGUILayout.EndScrollView();

            int ticked = _props.Count(p => p.Tick && p.Go != null);
            using (new EditorGUI.DisabledScope(ticked == 0))
                if (GUILayout.Button($"Make {ticked} Movable", GUILayout.Height(28f)))
                {
                    int n = GarageTools.MakeMovable(_props.Where(p => p.Tick).Select(p => p.Go).ToList());
                    Debug.Log($"[CarExpert] {n} garage props are movable now. Save the scene to keep it.");
                    Scan();
                }
        }
    }
}
