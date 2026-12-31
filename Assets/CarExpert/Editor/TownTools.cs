using System.Collections.Generic;
using CarExpert.Economy;
using CarExpert.Town;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CarExpert.Editor
{
    /// <summary>Tools > CarExpert > Town: finds the sidewalks and crossings people can walk on.</summary>
    public static class TownTools
    {
        [MenuItem("Tools/CarExpert/Town/Scan Sidewalks")]
        public static void ScanSidewalks()
        {
            var life = Object.FindFirstObjectByType<TownLife>();
            if (life == null) { Debug.LogWarning("[CarExpert] No Town Life in this scene."); return; }
            var map = life.GetComponentInChildren<WalkMap>();
            if (map == null) map = Undo.AddComponent<WalkMap>(life.gameObject);
            Undo.RecordObject(map, "Scan Sidewalks");
            Physics.SyncTransforms();

            var sidewalks = new List<Bounds>();
            var crossings = new List<Bounds>();
            var pieces = new List<MeshRenderer>();
            var area = new Bounds();
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                bool crossing = r.name.Contains("Road_Crossing"), sidewalk = r.name.Contains("Sidewalk");
                if (!crossing && !sidewalk) continue;
                if (sidewalks.Count + crossings.Count == 0) area = r.bounds; else area.Encapsulate(r.bounds);
                (crossing ? crossings : sidewalks).Add(r.bounds);
                if (sidewalk) pieces.Add(r);
            }
            if (sidewalks.Count == 0) { Debug.LogWarning("[CarExpert] No sidewalks found (objects with 'Sidewalk' in their name)."); return; }

            int w = Mathf.CeilToInt(area.size.x / WalkMap.TownCell), d = Mathf.CeilToInt(area.size.z / WalkMap.TownCell);
            var corner = new Vector3(area.min.x, 0f, area.min.z);
            var cells = new byte[w * d];
            void Fill(List<Bounds> tiles, byte kind)
            {
                foreach (var b in tiles)
                    for (float z = b.min.z + WalkMap.TownCell * 0.5f; z < b.max.z; z += WalkMap.TownCell)
                    for (float x = b.min.x + WalkMap.TownCell * 0.5f; x < b.max.x; x += WalkMap.TownCell)
                    {
                        int i = Mathf.FloorToInt((z - corner.z) / WalkMap.TownCell) * w + Mathf.FloorToInt((x - corner.x) / WalkMap.TownCell);
                        if (i >= 0 && i < cells.Length) cells[i] = kind;
                    }
            }
            Fill(sidewalks, WalkMap.Sidewalk);
            FindGrass(pieces, cells, w, corner);
            Fill(crossings, WalkMap.Crossing);

            int free = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] == WalkMap.Blocked) continue;
                var p = corner + new Vector3((i % w + 0.5f) * WalkMap.TownCell, 0f, (i / w + 0.5f) * WalkMap.TownCell);
                // the round corner of a sidewalk piece can be road
                bool road = cells[i] != WalkMap.Crossing && Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out var hit, 0.6f) &&
                            hit.collider.name.Contains("_Road_") && !hit.collider.name.Contains("Crossing");
                if (road || Blocked(p)) { cells[i] = WalkMap.Blocked; continue; }
                free++;
            }
            map.Store(cells, w, d, corner);
            EditorUtility.SetDirty(map);
            EditorSceneManager.MarkSceneDirty(map.gameObject.scene);
            Debug.Log($"[CarExpert] Sidewalks scanned: {free * WalkMap.TownCell * WalkMap.TownCell:F0} square metres to walk on ({sidewalks.Count} sidewalk and {crossings.Count} crossing pieces).", map);
        }

        /// <summary>
        /// Puts the invisible wall at the foot of the mountains around the town: looks outwards from the middle of the roads
        /// in every direction until something with 'Mountain' in its name rises out of the ground.
        /// </summary>
        [MenuItem("Tools/CarExpert/Town/Make Border")]
        public static void MakeBorder()
        {
            var nodes = Object.FindObjectsByType<RoadNode>(FindObjectsSortMode.None);
            if (nodes.Length == 0) { Debug.LogWarning("[CarExpert] No roads in this scene: the border goes around the roads."); return; }
            var town = new Bounds(nodes[0].Position, Vector3.zero);
            foreach (var n in nodes) town.Encapsulate(n.Position);
            Physics.SyncTransforms();

            const int directions = 90;
            var corners = new List<Vector3>();
            int open = 0;
            for (int i = 0; i < directions; i++)
            {
                var dir = Quaternion.Euler(0f, i * 360f / directions, 0f) * Vector3.forward;
                float found = -1f;
                for (float d = 20f; d < 250f && found < 0f; d += 0.5f)
                    foreach (var hit in Physics.RaycastAll(town.center + dir * d + Vector3.up * 100f, Vector3.down, 100f - 1.2f - town.center.y, ~0, QueryTriggerInteraction.Ignore))
                        if (hit.collider.name.Contains("Mountain")) { found = d; break; }
                if (found < 0f) { open++; continue; }
                corners.Add(town.center + dir * found);
            }
            if (corners.Count < 8) { Debug.LogWarning("[CarExpert] No ring of mountains found around the roads (objects with 'Mountain' in their name)."); return; }
            var border = Object.FindFirstObjectByType<TownBorder>();
            if (border == null)
            {
                var go = new GameObject("Town Border");
                Undo.RegisterCreatedObjectUndo(go, "Make Border");
                border = go.AddComponent<TownBorder>();
            }
            Undo.RecordObject(border, "Make Border");
            border.Corners = corners.ToArray();
            EditorUtility.SetDirty(border);
            EditorSceneManager.MarkSceneDirty(border.gameObject.scene);
            Debug.Log($"[CarExpert] Border made with {corners.Count} corners{(open > 0 ? $"; {open} directions have no mountain, the wall goes straight there" : "")}.", border);
        }

        /// <summary>Makes every bus stop sign (an object with 'BusStop' in its name) a stop where the bus stops.</summary>
        [MenuItem("Tools/CarExpert/Town/Add Day, Night and HUD")]
        public static void AddDayAndHud()
        {
            var day = Object.FindFirstObjectByType<DayCycle>(FindObjectsInactive.Include);
            if (day == null)
            {
                var go = new GameObject("Day and HUD", typeof(DayCycle), typeof(TownLights), typeof(Hud.GameHud), typeof(Hud.DayTasks));
                Undo.RegisterCreatedObjectUndo(go, "Add Day, Night and HUD");
                day = go.GetComponent<DayCycle>();
                Debug.Log("[CarExpert] Day, night, clock and tasks added. The times are on the Day Cycle.", go);
            }
            Selection.activeObject = day.gameObject;
        }

        [MenuItem("Tools/CarExpert/Town/Add Money and Saving")]
        public static void AddMoneyAndSaving()
        {
            var wallet = Object.FindFirstObjectByType<Wallet>(FindObjectsInactive.Include);
            if (wallet == null)
            {
                var go = new GameObject("Money and Saving", typeof(Wallet), typeof(Saving.SaveGame), typeof(Hud.PauseMenu));
                Undo.RegisterCreatedObjectUndo(go, "Add Money and Saving");
                wallet = go.GetComponent<Wallet>();
                EditorSceneManager.MarkSceneDirty(go.scene);
                foreach (var shop in Object.FindObjectsByType<Shop>(FindObjectsSortMode.None))
                {
                    if (shop.Sells.Length > 0) continue;
                    Undo.RecordObject(shop, "Add Money and Saving");
                    shop.Sells = shop.name.Contains("Hardware")
                        ? new[] { Supply.CarPaint, Supply.Sandpaper, Supply.WallPaint }
                        : new[] { Supply.Shampoo, Supply.Vinyl, Supply.Tint };
                    EditorUtility.SetDirty(shop);
                }
                Debug.Log("[CarExpert] Money, supplies in the shops, and saving added. Prices for work are on the Wallet.", go);
            }
            Selection.activeObject = wallet.gameObject;
        }

        [MenuItem("Tools/CarExpert/Town/Delete Saved Game")]
        public static void DeleteSavedGame()
        {
            string scene = EditorSceneManager.GetActiveScene().name, path = Saving.SaveGame.PathFor(scene);
            if (Application.isPlaying) { Debug.LogWarning("[CarExpert] Stop Play mode first: the game saves when it stops."); return; }
            if (!System.IO.File.Exists(path)) { Debug.Log($"[CarExpert] {scene} has no saved game in the editor."); return; }
            Saving.SaveGame.Delete(path);
            Debug.Log($"[CarExpert] The next Play of {scene} starts a new game. (The deleted one is kept as {path}.old)");
        }

        [MenuItem("Tools/CarExpert/Town/Add Bus Stops")]
        public static void AddBusStops()
        {
            int added = 0, all = 0;
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (!t.name.Contains("BusStop") || t.parent != null && t.parent.name.Contains("BusStop")) continue;
                all++;
                if (t.TryGetComponent<BusStop>(out _)) continue;
                Undo.AddComponent<BusStop>(t.gameObject);
                EditorSceneManager.MarkSceneDirty(t.gameObject.scene);
                added++;
            }
            Debug.Log($"[CarExpert] {all} bus stop signs, {added} of them are new bus stops.");
        }

        /// <summary>Finds the floor people can walk on in every shop, from the shelves to the sidewalk in front of the door.</summary>
        [MenuItem("Tools/CarExpert/Town/Scan Shops")]
        public static void ScanShops()
        {
            Physics.SyncTransforms();
            foreach (var shop in Object.FindObjectsByType<Shop>(FindObjectsSortMode.None))
            {
                if (!shop.TryGetComponent<WalkMap>(out var map)) map = Undo.AddComponent<WalkMap>(shop.gameObject);
                Undo.RecordObject(map, "Scan Shops");
                const float size = WalkMap.ShopCell;
                var area = shop.Area;
                int w = Mathf.CeilToInt(area.size.x / size), d = Mathf.CeilToInt(area.size.z / size), free = 0;
                var cells = new byte[w * d];
                for (int i = 0; i < cells.Length; i++)
                {
                    var p = new Vector3(area.min.x + (i % w + 0.5f) * size, shop.Door.y, area.min.z + (i / w + 0.5f) * size);
                    // the floor, not the top of a box or of a counter
                    if (!Physics.Raycast(p + Vector3.up * 1f, Vector3.down, out var hit, 1.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (hit.normal.y < 0.7f || hit.point.y > p.y + 0.4f) continue;
                    p.y = hit.point.y;
                    if (Physics.CheckCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.5f, 0.22f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    cells[i] = WalkMap.Sidewalk;
                    free++;
                }
                map.Store(cells, w, d, area.min, size);
                EditorUtility.SetDirty(map);
                EditorSceneManager.MarkSceneDirty(shop.gameObject.scene);
                Debug.Log($"[CarExpert] {shop.name} scanned: {free * size * size:F0} square metres to walk on.", shop);
            }
        }

        /// <summary>Sidewalk pieces can have a grass strip in the same mesh: people keep to the paving. Told apart by the colour in the texture.</summary>
        private static void FindGrass(List<MeshRenderer> pieces, byte[] cells, int w, Vector3 corner)
        {
            var colours = new Dictionary<Texture, Texture2D>();
            var top = new Dictionary<int, float>(); // the highest triangle over a cell is the one you see
            foreach (var r in pieces)
            {
                if (!r.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;
                var mesh = filter.sharedMesh;
                var points = mesh.vertices;
                var uv = mesh.uv;
                if (uv.Length != points.Length) continue;
                for (int i = 0; i < points.Length; i++) points[i] = r.transform.TransformPoint(points[i]);
                for (int part = 0; part < mesh.subMeshCount; part++)
                {
                    var material = r.sharedMaterials[Mathf.Min(part, r.sharedMaterials.Length - 1)];
                    var texture = material != null ? material.mainTexture : null;
                    if (texture == null) continue;
                    if (!colours.TryGetValue(texture, out var picture)) colours[texture] = picture = Readable(texture);
                    var t = mesh.GetTriangles(part);
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        Vector3 a = points[t[i]], b = points[t[i + 1]], c = points[t[i + 2]];
                        float area = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
                        if (Mathf.Abs(area) < 1e-4f) continue;
                        Vector2 middle = (uv[t[i]] + uv[t[i + 1]] + uv[t[i + 2]]) / 3f;
                        var colour = picture.GetPixelBilinear(middle.x, middle.y);
                        bool grass = colour.g > colour.r * 1.12f && colour.g > colour.b * 1.12f;
                        int x0 = Mathf.FloorToInt((Mathf.Min(a.x, b.x, c.x) - corner.x) / WalkMap.TownCell), x1 = Mathf.FloorToInt((Mathf.Max(a.x, b.x, c.x) - corner.x) / WalkMap.TownCell);
                        int z0 = Mathf.FloorToInt((Mathf.Min(a.z, b.z, c.z) - corner.z) / WalkMap.TownCell), z1 = Mathf.FloorToInt((Mathf.Max(a.z, b.z, c.z) - corner.z) / WalkMap.TownCell);
                        for (int z = z0; z <= z1; z++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = corner.x + (x + 0.5f) * WalkMap.TownCell, pz = corner.z + (z + 0.5f) * WalkMap.TownCell;
                            float u = ((px - a.x) * (c.z - a.z) - (c.x - a.x) * (pz - a.z)) / area;
                            float v = ((b.x - a.x) * (pz - a.z) - (px - a.x) * (b.z - a.z)) / area;
                            int cell = z * w + x;
                            if (u < 0f || v < 0f || u + v > 1f || x < 0 || x >= w || cell < 0 || cell >= cells.Length || cells[cell] == WalkMap.Blocked) continue;
                            float y = a.y + u * (b.y - a.y) + v * (c.y - a.y);
                            if (top.TryGetValue(cell, out float high) && high > y) continue;
                            top[cell] = y;
                            cells[cell] = grass ? WalkMap.Grass : WalkMap.Sidewalk;
                        }
                    }
                }
            }
            foreach (var picture in colours.Values) Object.DestroyImmediate(picture);
        }

        private static Texture2D Readable(Texture texture)
        {
            var target = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(texture, target);
            var before = RenderTexture.active;
            RenderTexture.active = target;
            var copy = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            copy.Apply();
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            return copy;
        }

        /// <summary>Something stands here (a lamp, a tree, a fence).</summary>
        private static bool Blocked(Vector3 p) =>
            Physics.CheckCapsule(p + Vector3.up * 0.65f, p + Vector3.up * 1.5f, 0.3f, ~0, QueryTriggerInteraction.Ignore);
    }
}
