using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using CarExpert.Vehicle;

namespace CarExpert.Editor
{
    /// <summary>
    /// Turns polyperfect Poly Universal Pack cars into CarExpert cars, like <see cref="CarPrefabBuilder"/> does for the
    /// Polygon Street Racer presets (Tools > CarExpert > Cars > Build Poly Universal Cars).
    ///
    /// The pack's cars differ from the Polygon ones, so each car is first rearranged into the Polygon layout:
    ///  - the window glass and the lights are submeshes of the door, trunk and body meshes: they become child objects
    ///    of their own ("_Door_LF_Glass", "_Body_Glass", "_Body_Lights"), so windows can go down and be tinted and the
    ///    paint stays off them;
    ///  - parts get the names the garage looks for (_Body, _Door_LF..., _Bonnet_01, _Boot, _Wheel_fl..., _SteeringW).
    ///    Sides and front / rear come from where each part is, not from its name (the pack mixes up some names);
    ///  - side doors and the trunk / tailgate get their pivot on the hinge edge, wheels in their middle. There is no
    ///    opening hood: a lid at the front (the roadster's front trunk) stays shut, and so do sliding, folding and rear
    ///    doors. Parts that stay shut are named "_Body_..." so they still take paint, dirt and wash;
    ///  - the faces that show the body colour are marked in the mesh (UV3.x = 1), so paint, rust and vinyl go
    ///    exactly there and not on the black trim, like the body-colour area of the Polygon cars' texture.
    ///    The body colour is the part of the texture that changes between the pack's colour variants (-a, -b...).
    ///    The colour picker (<see cref="CarBodyColor"/>) recolours that colour in a copy of the texture for this car.
    /// The meshes are copies saved in <see cref="MeshFolder"/>; the pack itself is never changed.
    /// </summary>
    public static class UniversalCarBuilder
    {
        public const string SourceFolder = "Assets/polyperfect/Poly Universal Pack/- Prefabs/Cars/Cars City";
        public const string MeshFolder = CarPrefabBuilder.OutputFolder + "/Meshes";

        /// <summary>The pack's cars that are built (prefab names in <see cref="SourceFolder"/>).</summary>
        // (Taxi, Police, Cargo Van, Ambulance, Firetruck and School Bus work too, but aren't wanted in the game.)
        private static readonly string[] Cars = { "Car_Modern", "Car_Sport_Modern", "Car_Roadster_Cabrio_Modern", "Car_Pickup_Modern" };

        /// <summary>Doors that don't swing on a front hinge (sliding, folding, rear doors): they stay shut.</summary>
        private static readonly Regex FixedDoorRx = new("side|entrance|back", RegexOptions.IgnoreCase);

        private static readonly Regex LightsMaterialRx = new("night", RegexOptions.IgnoreCase);
        private static readonly Regex GlassMaterialRx = new("glass", RegexOptions.IgnoreCase);

        [MenuItem("Tools/CarExpert/Cars/Build Poly Universal Cars", false, 3)]
        private static void BuildMenu()
        {
            var built = BuildAll();
            EditorUtility.DisplayDialog("CarExpert",
                built.Count == 0
                    ? $"No cars built. Are {string.Join(", ", Cars)} in {SourceFolder}?"
                    : $"Built {built.Count} car(s) in {CarPrefabBuilder.OutputFolder}:\n{string.Join("\n", built.Select(b => b.name))}\n\n" +
                      "To see them in the test bay: Tools > CarExpert > Cars > Add Car Test Bay To Scene.",
                "OK");
            if (built.Count > 0) EditorGUIUtility.PingObject(built[0]);
        }

        public static List<GameObject> BuildAll()
        {
            var built = new List<GameObject>();
            try
            {
                for (int i = 0; i < Cars.Length; i++)
                {
                    EditorUtility.DisplayProgressBar("CarExpert", $"Building {Cars[i]}", (float)i / Cars.Length);
                    var source = AssetDatabase.LoadAssetAtPath<GameObject>($"{SourceFolder}/{Cars[i]}.prefab");
                    if (source == null)
                    {
                        Debug.LogWarning($"[CarExpert] {SourceFolder}/{Cars[i]}.prefab not found; skipped.");
                        continue;
                    }
                    var prefab = Build(source);
                    if (prefab != null) built.Add(prefab);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            AssetDatabase.SaveAssets();
            return built;
        }

        private enum Kind { Body, Door, Lid, Wheel, Steering, Other }

        private class Part
        {
            public Transform T;
            public Kind Kind;
            public Bounds CarBounds; // of its painted (non-glass, non-light) mesh, in car space
            public Mesh Main, Glass, Lights;
            public Material[] MainMats, GlassMats, LightsMats;
            public string Name;
        }

        public static GameObject Build(GameObject source)
        {
            string type = Regex.Replace(source.name, @"^Car_|_Modern$", ""); // "Car_Sport_Modern" -> "Sport"
            string fileName = "Universal_" + type;
            string displayName = "Universal " + type.Replace('_', ' ');
            string prefix = "SM_Veh_Universal" + Regex.Replace(type, "[^A-Za-z]", "") + "_01";

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            instance.transform.localScale = Vector3.one;
            var car = new GameObject("CarExpert_" + fileName);
            try
            {
                var parts = new List<Part>();
                foreach (var mf in instance.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null || !mf.TryGetComponent<MeshRenderer>(out var mr)) continue;
                    var part = Split(mf, mr);
                    part.Kind = KindOf(mf.name);
                    if (part.Kind is not (Kind.Wheel or Kind.Steering))
                    {
                        part.Main = MarkPaint(part.Main, part.MainMats, out int painted, out int total);
                        Debug.Log($"[CarExpert] {source.name}/{mf.name}: {painted} of {total} faces take paint.");
                    }
                    parts.Add(part);
                }
                var body = parts.FirstOrDefault(p => p.Kind == Kind.Body);
                if (body == null || body.Main == null)
                {
                    Debug.LogWarning($"[CarExpert] {source.name}: no body (\"-base\") mesh found; skipped.");
                    return null;
                }

                foreach (var p in parts)
                {
                    foreach (var c in p.T.GetComponents<Collider>()) Object.DestroyImmediate(c);
                    p.T.SetParent(car.transform, true);
                }
                Name(parts, prefix);
                foreach (var p in parts) Rebuild(p);
                body.T.SetAsFirstSibling();

                SaveMeshes(fileName, parts);
                return CarPrefabBuilder.SaveCar(car, body.T.gameObject, prefix, fileName, displayName, SetupBodyColor);
            }
            finally
            {
                Object.DestroyImmediate(car);
                if (instance != null) Object.DestroyImmediate(instance);
                foreach (var set in Variants.Values)
                    if (set != null) foreach (var t in set) Object.DestroyImmediate(t);
                Variants.Clear();
                _bodyTexture = null;
            }
        }

        private static Kind KindOf(string name)
        {
            string n = name.ToLowerInvariant();
            if (n.Contains("steering")) return Kind.Steering;
            if (n.Contains("wheel")) return Kind.Wheel;
            if (n.Contains("door")) return FixedDoorRx.IsMatch(n.Replace("door", "")) ? Kind.Other : Kind.Door;
            if (n.Contains("trunk") || n.Contains("hood") || n.Contains("bonnet") || n.Contains("tailgate")) return Kind.Lid;
            if (n.EndsWith("base") || n.EndsWith("body")) return Kind.Body;
            return Kind.Other;
        }

        // ------------------------------------------------------------------ meshes

        /// <summary>Splits a part's mesh by material: paint, window glass and lights (submeshes), as readable copies.</summary>
        private static Part Split(MeshFilter mf, MeshRenderer mr)
        {
            var mesh = mf.sharedMesh;
            var mats = mr.sharedMaterials;
            var main = new List<int>();
            var glass = new List<int>();
            var lights = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var m = s < mats.Length ? mats[s] : null;
                string n = m != null ? m.name : "";
                (LightsMaterialRx.IsMatch(n) ? lights : GlassMaterialRx.IsMatch(n) ? glass : main).Add(s);
            }
            if (main.Count == 0) // all glass: keep it as one piece
            {
                main.AddRange(glass);
                main.AddRange(lights);
                glass.Clear();
                lights.Clear();
            }

            var part = new Part { T = mf.transform, Name = mf.name };
            part.Main = Extract(mesh, main);
            part.MainMats = main.Select(s => s < mats.Length ? mats[s] : null).ToArray();
            if (glass.Count > 0)
            {
                part.Glass = Extract(mesh, glass);
                part.GlassMats = glass.Select(s => mats[s]).ToArray();
            }
            if (lights.Count > 0)
            {
                part.Lights = Extract(mesh, lights);
                part.LightsMats = lights.Select(s => mats[s]).ToArray();
            }

            var b = new Bounds(mf.transform.TransformPoint(part.Main.vertices[0]), Vector3.zero);
            foreach (var v in part.Main.vertices) b.Encapsulate(mf.transform.TransformPoint(v));
            part.CarBounds = b;
            return part;
        }

        /// <summary>A copy of some of a mesh's submeshes, with only the vertices they use.</summary>
        private static Mesh Extract(Mesh src, List<int> submeshes)
        {
            var map = new Dictionary<int, int>();
            var tris = new List<int[]>();
            foreach (int s in submeshes)
            {
                var t = src.GetTriangles(s);
                for (int i = 0; i < t.Length; i++)
                {
                    if (!map.TryGetValue(t[i], out int n)) map[t[i]] = n = map.Count;
                    t[i] = n;
                }
                tris.Add(t);
            }
            var order = new int[map.Count];
            foreach (var kv in map) order[kv.Value] = kv.Key;

            var m = CopyVertices(src, order);
            m.subMeshCount = tris.Count;
            for (int k = 0; k < tris.Count; k++) m.SetTriangles(tris[k], k);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A new mesh with the given vertices of src (all their attributes), in that order; no triangles.</summary>
        private static Mesh CopyVertices(Mesh src, int[] order)
        {
            var m = new Mesh { name = src.name };
            if (order.Length > 65535) m.indexFormat = IndexFormat.UInt32;
            var verts = src.vertices;
            m.vertices = order.Select(i => verts[i]).ToArray();
            if (src.HasVertexAttribute(VertexAttribute.Normal)) { var a = src.normals; m.normals = order.Select(i => a[i]).ToArray(); }
            if (src.HasVertexAttribute(VertexAttribute.Tangent)) { var a = src.tangents; m.tangents = order.Select(i => a[i]).ToArray(); }
            if (src.HasVertexAttribute(VertexAttribute.Color)) { var a = src.colors; m.colors = order.Select(i => a[i]).ToArray(); }
            var uvs = new List<Vector4>();
            for (int ch = 0; ch < 8; ch++)
            {
                if (!src.HasVertexAttribute(VertexAttribute.TexCoord0 + ch)) continue;
                src.GetUVs(ch, uvs);
                m.SetUVs(ch, order.Select(i => uvs[i]).ToList());
            }
            return m;
        }

        // ------------------------------------------------------------------ paint mask

        /// <summary>Colour variants of each base texture (by asset path), loaded from the image files; null = none.</summary>
        private static readonly Dictionary<string, Texture2D[]> Variants = new();

        /// <summary>The texture and UV of one body-colour face, for the colour picker.</summary>
        private static Texture _bodyTexture;
        private static Vector2 _bodyUv;

        /// <summary>
        /// The colour picker recolours the texels with the body colour (the colour at the recorded UV) in a copy of
        /// this car's texture.
        /// </summary>
        private static void SetupBodyColor(GameObject car)
        {
            var color = car.GetComponent<CarBodyColor>();
            if (color == null || _bodyTexture == null)
            {
                Debug.LogWarning($"[CarExpert] {car.name}: no body colour found; the colour picker won't change it.");
                return;
            }
            var so = new SerializedObject(color);
            so.FindProperty("texturePattern").stringValue = "^" + Regex.Escape(_bodyTexture.name) + "$";
            so.FindProperty("matchBodyColor").boolValue = true;
            so.FindProperty("bodyUv").vector2Value = _bodyUv;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Marks the faces that show the body colour: UV3.x = 1 there, 0 elsewhere. A vertex shared by a body-colour
        /// face and a trim face is doubled, so the mark doesn't bleed. Returns the mesh unchanged if nothing is found.
        /// </summary>
        private static Mesh MarkPaint(Mesh mesh, Material[] mats, out int painted, out int total)
        {
            painted = total = 0;
            var uv = new List<Vector2>();
            mesh.GetUVs(0, uv);
            if (uv.Count == 0) return mesh;

            int n = mesh.vertexCount;
            var flag = Enumerable.Repeat(-1, n).ToArray();
            var order = Enumerable.Range(0, n).ToList(); // new vertex -> source vertex
            var copyOf = new Dictionary<int, int>();       // source vertex -> its copy with the other mark
            var tris = new List<int[]>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var variants = VariantsOf(s < mats.Length ? mats[s] : null);
                var t = mesh.GetTriangles(s);
                for (int k = 0; k < t.Length; k += 3)
                {
                    total++;
                    var c = (uv[t[k]] + uv[t[k + 1]] + uv[t[k + 2]]) / 3f;
                    int f = variants != null && IsBodyColour(variants, c) ? 1 : 0;
                    painted += f;
                    if (f == 1 && _bodyTexture == null)
                    {
                        var bodyMat = mats[s];
                        _bodyTexture = bodyMat.HasProperty("_BaseMap") ? bodyMat.GetTexture("_BaseMap") : bodyMat.mainTexture;
                        _bodyUv = c;
                    }
                    for (int j = k; j < k + 3; j++)
                    {
                        int v = t[j];
                        if (flag[v] == -1) flag[v] = f;
                        else if (flag[v] != f)
                        {
                            if (!copyOf.TryGetValue(v, out int d)) { d = order.Count; order.Add(v); copyOf[v] = d; }
                            t[j] = d;
                        }
                    }
                }
                tris.Add(t);
            }
            if (painted == 0) return mesh;

            var m = CopyVertices(mesh, order.ToArray());
            m.SetUVs(3, order.Select((src, i) => new Vector2(i < n ? Mathf.Max(0, flag[i]) : 1 - flag[src], 0f)).ToList());
            m.subMeshCount = tris.Count;
            for (int k = 0; k < tris.Count; k++) m.SetTriangles(tris[k], k);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Does the texture's colour here change between the colour variants?</summary>
        private static bool IsBodyColour(Texture2D[] variants, Vector2 uv)
        {
            Color32 first = Sample(variants[0], uv);
            for (int i = 1; i < variants.Length; i++)
            {
                Color32 c = Sample(variants[i], uv);
                if (Mathf.Abs(c.r - first.r) + Mathf.Abs(c.g - first.g) + Mathf.Abs(c.b - first.b) > 24) return true;
            }
            return false;
        }

        private static Color32 Sample(Texture2D t, Vector2 uv)
        {
            float u = uv.x - Mathf.Floor(uv.x), v = uv.y - Mathf.Floor(uv.y);
            return t.GetPixel(Mathf.Min(t.width - 1, (int)(u * t.width)), Mathf.Min(t.height - 1, (int)(v * t.height)));
        }

        /// <summary>
        /// The material's base texture and its colour variants: image files in the same folder whose names differ only
        /// in the last part ("atlas-universal-albedo-a", "-b", ...). Null if there are fewer than two.
        /// </summary>
        private static Texture2D[] VariantsOf(Material mat)
        {
            if (mat == null) return null;
            var tex = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : mat.mainTexture;
            string path = tex != null ? AssetDatabase.GetAssetPath(tex) : null;
            if (string.IsNullOrEmpty(path)) return null;
            if (Variants.TryGetValue(path, out var found)) return found;

            string stem = Regex.Replace(Path.GetFileNameWithoutExtension(path), "[A-Za-z0-9]+$", "");
            var rx = new Regex("^" + Regex.Escape(stem) + "[A-Za-z0-9]+$");
            var list = new List<Texture2D>();
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".png" or ".jpg" or ".jpeg") || !rx.IsMatch(Path.GetFileNameWithoutExtension(file))) continue;
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                if (t.LoadImage(File.ReadAllBytes(file))) list.Add(t);
                else Object.DestroyImmediate(t);
            }
            if (list.Count < 2)
            {
                Debug.LogWarning($"[CarExpert] {path}: no colour variants next to it, so the body colour can't be found; " +
                                 "paint goes by part name instead.");
                foreach (var t in list) Object.DestroyImmediate(t);
                list = null;
            }
            Variants[path] = list?.ToArray();
            return Variants[path];
        }

        // ------------------------------------------------------------------ names and pivots

        /// <summary>Gives each part its Polygon-style name, worked out from where it is on the car.</summary>
        private static void Name(List<Part> parts, string prefix)
        {
            foreach (var p in parts.Where(p => p.Kind == Kind.Body)) p.Name = prefix + "_Body";
            foreach (var p in parts.Where(p => p.Kind == Kind.Steering)) p.Name = prefix + "_SteeringW";

            var wheels = parts.Where(p => p.Kind == Kind.Wheel).ToList();
            float midZ = wheels.Count > 0 ? wheels.Average(w => w.CarBounds.center.z) : 0f;
            foreach (var w in wheels)
                w.Name = $"{prefix}_Wheel_{(w.CarBounds.center.z > midZ ? "f" : "r")}{(w.CarBounds.center.x < 0f ? "l" : "r")}";

            // side doors: front to back on each side. Other doors (van back doors...) keep their own name.
            foreach (bool left in new[] { true, false })
            {
                var side = parts.Where(p => p.Kind == Kind.Door && (p.CarBounds.center.x < 0f) == left
                                            && p.CarBounds.size.z > p.CarBounds.size.x) // lies along the car's side
                    .OrderByDescending(p => p.CarBounds.center.z).ToList();
                string l = left ? "L" : "R";
                if (side.Count == 1) side[0].Name = $"{prefix}_Door_{l}";
                else
                    for (int i = 0; i < Mathf.Min(2, side.Count); i++)
                        side[i].Name = $"{prefix}_Door_{l}{(i == 0 ? "F" : "R")}";
            }

            // trunk or tailgate at the back (a tailgate stands upright); a lid at the front is a hood: it stays shut
            foreach (var lid in parts.Where(p => p.Kind == Kind.Lid && p.CarBounds.center.z < 0f))
                lid.Name = lid.Name.ToLowerInvariant().Contains("tailgate") || lid.CarBounds.size.y > 1.5f * lid.CarBounds.size.z
                    ? $"{prefix}_Tailgate" : $"{prefix}_Boot";

            // everything else (front lid, sliding / rear doors, a third door) stays shut, as part of the body
            foreach (var p in parts.Where(p => !p.Name.StartsWith(prefix)))
            {
                p.Kind = Kind.Other;
                string label = Regex.Replace(Regex.Replace(p.Name, @"^.*?modern[-_]", "", RegexOptions.IgnoreCase), @"[^A-Za-z0-9]+", "_");
                p.Name = $"{prefix}_Body_{label}";
            }
            var dup = parts.GroupBy(p => p.Name).Where(g => g.Count() > 1);
            foreach (var g in dup)
            {
                int i = 0;
                foreach (var p in g) p.Name += $"_{++i}";
            }
        }

        /// <summary>Hinge (or middle) of a part in car space, or null to keep its pivot.</summary>
        private static Vector3? Pivot(Part p)
        {
            var b = p.CarBounds;
            switch (p.Kind)
            {
                case Kind.Door: return p.Name.Contains("_Door_") ? new Vector3(b.center.x, b.center.y, b.max.z) : null; // front edge
                case Kind.Wheel: return b.center;
                case Kind.Lid:
                    if (p.Name.EndsWith("_Bonnet_01")) return new Vector3(b.center.x, b.max.y, b.min.z);  // rear edge, by the windscreen
                    if (p.Name.EndsWith("_Tailgate")) return new Vector3(b.center.x, b.min.y, b.center.z); // bottom edge
                    return new Vector3(b.center.x, b.max.y, b.max.z);                                    // trunk: top front edge
                default: return null;
            }
        }

        /// <summary>Puts the split meshes back on the part (pivot moved to the hinge) with glass / lights as children.</summary>
        private static void Rebuild(Part p)
        {
            var t = p.T;
            t.name = p.Name;
            var pivot = Pivot(p);
            if (pivot.HasValue)
            {
                Vector3 shift = t.InverseTransformPoint(pivot.Value); // in the mesh's own space
                foreach (var m in new[] { p.Main, p.Glass, p.Lights })
                {
                    if (m == null) continue;
                    m.vertices = m.vertices.Select(v => v - shift).ToArray();
                    m.RecalculateBounds();
                }
                t.position = pivot.Value;
            }

            t.GetComponent<MeshFilter>().sharedMesh = p.Main;
            t.GetComponent<MeshRenderer>().sharedMaterials = p.MainMats;
            p.Main.name = p.Name;
            if (p.Glass != null) Child(t, p.Name + "_Glass", p.Glass, p.GlassMats, collider: true);
            if (p.Lights != null) Child(t, p.Name + "_Lights", p.Lights, p.LightsMats, collider: true);
            // the garage's tools aim with raycasts: wheels need a collider too (doors, hood, trunk and body get theirs later)
            if (p.Kind == Kind.Wheel) t.gameObject.AddComponent<MeshCollider>().sharedMesh = p.Main;
        }

        private static void Child(Transform parent, string name, Mesh mesh, Material[] mats, bool collider)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats;
            mesh.name = name;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        /// <summary>The copied meshes go into one asset per car (replaced on every build).</summary>
        private static void SaveMeshes(string fileName, List<Part> parts)
        {
            Directory.CreateDirectory(MeshFolder);
            string path = $"{MeshFolder}/{fileName}_Meshes.asset";
            if (AssetDatabase.LoadMainAssetAtPath(path) != null) AssetDatabase.DeleteAsset(path);
            var meshes = parts.SelectMany(p => new[] { p.Main, p.Glass, p.Lights }).Where(m => m != null).ToList();
            AssetDatabase.CreateAsset(meshes[0], path);
            foreach (var m in meshes.Skip(1)) AssetDatabase.AddObjectToAsset(m, path);
            AssetDatabase.SaveAssets();
        }
    }
}
