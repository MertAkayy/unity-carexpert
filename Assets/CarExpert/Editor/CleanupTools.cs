using System.Collections.Generic;
using System.IO;
using CarExpert.Cleanup;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CarExpert.Editor
{
    /// <summary>
    /// Turns props into trash the player can carry, and into skips to throw it in:
    ///  - Tools > CarExpert > Cleanup > Make Trash Item / Make Skip (also in the Hierarchy and Project right-click menus)
    /// Works on what is selected:
    ///  - a prefab from an asset pack: a prefab variant with the components is saved in <see cref="VariantFolder"/>
    ///    (the asset pack itself is never changed, so updating it is safe);
    ///  - a scene instance of such a prefab: it is switched to that variant, keeping its position and overrides;
    ///  - one of our own prefabs, or a scene object that is not a prefab: the components are added to it directly.
    /// </summary>
    public static class CleanupTools
    {
        public const string VariantFolder = "Assets/CarExpert/Prefabs/Cleanup";
        private const string OpeningName = "Opening";

        private enum Kind { TrashItem, Skip }

        // ------------------------------------------------------------------ menus

        [MenuItem("Tools/CarExpert/Cleanup/Make Trash Item", false, 0)]
        [MenuItem("GameObject/CarExpert/Make Trash Item", false, 30)]
        [MenuItem("Assets/CarExpert/Make Trash Item", false, 30)]
        private static void MakeTrashItemMenu(MenuCommand command) => Run(command, Kind.TrashItem);

        [MenuItem("Tools/CarExpert/Cleanup/Make Skip", false, 1)]
        [MenuItem("GameObject/CarExpert/Make Skip", false, 31)]
        [MenuItem("Assets/CarExpert/Make Skip", false, 31)]
        private static void MakeSkipMenu(MenuCommand command) => Run(command, Kind.Skip);

        [MenuItem("Tools/CarExpert/Cleanup/Make Trash Item", true)]
        [MenuItem("GameObject/CarExpert/Make Trash Item", true)]
        [MenuItem("Assets/CarExpert/Make Trash Item", true)]
        [MenuItem("Tools/CarExpert/Cleanup/Make Skip", true)]
        [MenuItem("GameObject/CarExpert/Make Skip", true)]
        [MenuItem("Assets/CarExpert/Make Skip", true)]
        private static bool HasSelection() => Selection.gameObjects.Length > 0;

        private static void Run(MenuCommand command, Kind kind)
        {
            // the Hierarchy menu calls once per selected object: do them all on the first call
            if (command.context != null && Selection.gameObjects.Length > 1 && command.context != Selection.gameObjects[0]) return;

            var selected = new List<GameObject>(Selection.gameObjects);
            int done = 0;
            Undo.SetCurrentGroupName(kind == Kind.Skip ? "Make Skip" : "Make Trash Item");
            int group = Undo.GetCurrentGroup();
            foreach (var go in selected)
                if (Make(go, kind)) done++;
            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CarExpert] {(kind == Kind.Skip ? "Skip" : "Trash item")} set up on {done} of {selected.Count} selected object(s).");
        }

        private static bool Make(GameObject go, Kind kind)
        {
            // prefab asset selected in the Project window
            if (EditorUtility.IsPersistent(go))
            {
                go = go.transform.root.gameObject;
                string path = AssetDatabase.GetAssetPath(go);
                if (IsOurs(path)) return EditPrefab(path, kind);
                return VariantOf(go, kind) != null;
            }

            // object in a scene
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            if (root != null)
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(root);
                string path = AssetDatabase.GetAssetPath(source);
                ClearStatic(root);
                if (IsOurs(path)) return EditPrefab(path, kind);
                var variant = VariantOf(source, kind);
                if (variant == null) return false;
                PrefabUtility.ReplacePrefabAssetOfPrefabInstance(root, variant, InteractionMode.UserAction);
                ClearStatic(root); // a Static override in the scene would keep it from moving
                EditorSceneManager.MarkSceneDirty(root.scene);
                return true;
            }

            Setup(go, kind, true);
            EditorSceneManager.MarkSceneDirty(go.scene);
            return true;
        }

        private static bool IsOurs(string assetPath) => assetPath.StartsWith("Assets/CarExpert/");

        // ------------------------------------------------------------------ prefabs

        private static bool EditPrefab(string path, Kind kind)
        {
            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Setup(contents, kind, false);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
            return true;
        }

        /// <summary>The variant of an asset-pack prefab with the components (made if missing).</summary>
        private static GameObject VariantOf(GameObject source, Kind kind)
        {
            string path = $"{VariantFolder}/{source.name}.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                bool ready = kind == Kind.Skip ? existing.TryGetComponent(out TrashSkip _) : existing.TryGetComponent(out TrashItem _);
                if (!ready) EditPrefab(path, kind);
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }

            Directory.CreateDirectory(VariantFolder);
            AssetDatabase.Refresh();
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            try
            {
                Setup(instance, kind, false);
                return PrefabUtility.SaveAsPrefabAsset(instance, path); // saving an instance makes a variant
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        // ------------------------------------------------------------------ components

        private static void Setup(GameObject go, Kind kind, bool undo)
        {
            ClearStatic(go);
            if (kind == Kind.TrashItem) SetupItem(go, undo);
            else SetupSkip(go, undo);
            EditorUtility.SetDirty(go);
        }

        private static void SetupItem(GameObject go, bool undo)
        {
            if (go.TryGetComponent(out TrashSkip skip)) Remove(skip, undo);
            var item = Get<TrashItem>(go, undo);
            var body = Get<Rigidbody>(go, undo);
            if (undo) Undo.RecordObjects(new Object[] { item, body }, "Make Trash Item");
            if (string.IsNullOrEmpty(item.DisplayName) || item.DisplayName == "Trash" || item.DisplayName == "Object")
                item.DisplayName = NiceName(go.name);
            body.isKinematic = true;

            // moving objects need convex colliders
            bool any = false;
            foreach (var c in go.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) continue;
                if (c is MeshCollider mc && !mc.convex)
                {
                    if (undo) Undo.RecordObject(mc, "Make Trash Item");
                    mc.convex = true;
                }
                any = true;
            }
            if (any) return;
            var bounds = LocalBounds(go);
            var box = Add<BoxCollider>(go, undo);
            box.center = bounds.center;
            box.size = bounds.size;
        }

        private static void SetupSkip(GameObject go, bool undo)
        {
            if (go.TryGetComponent(out TrashItem item)) Remove(item, undo);
            var skip = Get<TrashSkip>(go, undo);
            var body = Get<Rigidbody>(go, undo);
            if (undo) Undo.RecordObjects(new Object[] { skip, body }, "Make Skip");
            if (string.IsNullOrEmpty(skip.DisplayName) || skip.DisplayName == "Skip" || skip.DisplayName == "Object")
                skip.DisplayName = go.name.ToLowerInvariant().Contains("dumpster") ? "Dumpster" : "Skip";
            body.isKinematic = true;

            // Running it again sets the lids, body collider and opening up afresh.
            skip.Lids = FindLids(go);

            // something solid to aim at and to bump into (models imported without colliders)
            var bodyBounds = LocalBounds(go, skip.Lids);
            BoxCollider hull = null;
            bool otherSolid = false;
            foreach (var c in go.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) continue;
                if (c is BoxCollider bc && c.gameObject == go && hull == null) hull = bc;
                else otherSolid = true;
            }
            if (!otherSolid)
            {
                if (hull == null) hull = Add<BoxCollider>(go, undo);
                else if (undo) Undo.RecordObject(hull, "Make Skip");
                hull.center = bodyBounds.center;
                hull.size = bodyBounds.size;
            }

            var box = skip.Opening;
            if (box == null)
            {
                var child = new GameObject(OpeningName) { layer = 2 }; // Ignore Raycast: tools aim through it
                if (undo) Undo.RegisterCreatedObjectUndo(child, "Make Skip");
                child.transform.SetParent(go.transform, false);
                box = child.AddComponent<BoxCollider>();
                skip.Opening = box;
            }
            else if (undo) Undo.RecordObject(box, "Make Skip");
            box.isTrigger = true;
            GuessOpening(go, skip.Lids, out var centre, out var size);
            box.center = centre;
            box.size = size;
        }

        /// <summary>
        /// Lids: child meshes named "lid" as a word (lid, Lid_L, dumpster-lid_B; not "dumpster-lids-base"),
        /// never the biggest mesh, which is the body. Their pivot must be on the hinge. Check the list on TrashSkip.
        /// </summary>
        private static Transform[] FindLids(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<MeshRenderer>(true);
            MeshRenderer biggest = null;
            float biggestVolume = -1f;
            foreach (var r in renderers)
            {
                var e = r.bounds.size;
                if (e.x * e.y * e.z > biggestVolume) { biggestVolume = e.x * e.y * e.z; biggest = r; }
            }
            var lids = new List<Transform>();
            foreach (var r in renderers)
                if (r != biggest && r.transform != go.transform && LidWord.IsMatch(r.name)) lids.Add(r.transform);
            return lids.ToArray();
        }

        private static readonly System.Text.RegularExpressions.Regex LidWord =
            new(@"(^|[^a-z])lid([^a-z]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// A starting size for the opening trigger (local space of the skip): adjust the box in the prefab if needed.
        /// Its top is a little above the rim so thrown items are caught; its bottom is where items disappear.
        /// </summary>
        private static void GuessOpening(GameObject go, Transform[] lids, out Vector3 centre, out Vector3 size)
        {
            const float aboveRim = 0.25f;
            var mf = go.GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null && mf.sharedMesh.name.StartsWith("SM_Prop_Skip_01") && mf.transform == go.transform)
            {
                // Polygon City skip: one lid is open, the other closed; rim at 1.5 m, 0.95 m deep
                centre = new Vector3(0.52f, 1.5f + (aboveRim - 0.95f) * 0.5f, 0.05f);
                size = new Vector3(0.95f, 0.95f + aboveRim, 0.9f);
                return;
            }
            var b = LocalBounds(go, lids); // the body only: lids swing open
            float depth = b.size.y * 0.6f;
            centre = new Vector3(b.center.x, b.max.y + (aboveRim - depth) * 0.5f, b.center.z);
            size = new Vector3(b.size.x * 0.8f, depth + aboveRim, b.size.z * 0.8f);
        }

        // ------------------------------------------------------------------ helpers

        private static T Get<T>(GameObject go, bool undo) where T : Component =>
            go.TryGetComponent(out T c) ? c : Add<T>(go, undo);

        private static T Add<T>(GameObject go, bool undo) where T : Component =>
            undo ? Undo.AddComponent<T>(go) : go.AddComponent<T>();

        private static void Remove(Component c, bool undo)
        {
            if (undo) Undo.DestroyObjectImmediate(c);
            else Object.DestroyImmediate(c, true);
        }

        private static void ClearStatic(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) != 0)
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
        }

        /// <summary>Bounds of all meshes, in the local space of <paramref name="go"/>.</summary>
        private static Bounds LocalBounds(GameObject go, Transform[] skip = null)
        {
            var root = go.transform;
            bool has = false;
            var result = new Bounds(Vector3.zero, Vector3.one * 0.3f);
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || (skip != null && System.Array.IndexOf(skip, mf.transform) >= 0)) continue;
                var b = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2f - 1));
                    var p = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!has) { result = new Bounds(p, Vector3.zero); has = true; }
                    else result.Encapsulate(p);
                }
            }
            return result;
        }

        /// <summary>"SM_Prop_TrashBag_01" → "Trash Bag" (default prompt text; edit it on the component).</summary>
        private static string NiceName(string objectName)
        {
            string n = objectName;
            int paren = n.IndexOf(" (");
            if (paren > 0) n = n.Substring(0, paren);
            foreach (var prefix in new[] { "SM_Prop_", "SM_", "Prop_" })
                if (n.StartsWith(prefix)) n = n.Substring(prefix.Length);
            n = n.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '_', ' ');
            n = n.Replace("Carboard", "Cardboard"); // Polygon packs' spelling
            n = ObjectNames.NicifyVariableName(n.Replace('_', ' '));
            return string.IsNullOrWhiteSpace(n) ? "Trash" : n;
        }
    }
}
