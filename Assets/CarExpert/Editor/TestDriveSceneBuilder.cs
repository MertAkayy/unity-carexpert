using System.Collections.Generic;
using System.Linq;
using CarExpert.Driving;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CarExpert.Editor
{
    /// <summary>
    /// Builds TestDriveScene: a ~2 km closed test track (long straight, gentle left/right bends, wide curves)
    /// with roadside posts, trees, cones and a start gantry, plus the SAME sedan prefab as the garage,
    /// set up for driving: Rigidbody + WheelColliders, driver's-seat camera, steering wheel and gauge animation, HUD.
    ///
    /// Also puts the garage and the test drive scene into the build settings, so T in the garage can load it.
    /// </summary>
    public static class TestDriveSceneBuilder
    {
        public const string ScenePath = "Assets/CarExpert/Scenes/TestDriveScene.unity";
        private const string GarageScenePath = "Assets/CarExpert/Scenes/CarExpertDemo.unity";
        private const string MaterialFolder = "Assets/CarExpert/Materials/TestDrive";

        private const float RoadHalfWidth = 4f;
        private const float ShoulderWidth = 1.6f;

        // Rough layout (metres, x/z). Rounded with Chaikin smoothing: tightest curve ~60 m radius.
        private static readonly Vector2[] TrackPoints =
        {
            new(0, 0), new(0, 250), new(30, 330), new(110, 370), new(200, 360), new(260, 300), new(300, 230),
            new(370, 180), new(450, 180), new(520, 230), new(580, 270), new(650, 240), new(680, 150), new(660, 40),
            new(610, -60), new(520, -120), new(400, -140), new(250, -130), new(120, -110), new(40, -70),
        };

        // ------------------------------------------------------------------ menus

        [MenuItem("Tools/CarExpert/Test Drive/Build Test Drive Scene", false, 0)]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            string previous = SceneManager.GetActiveScene().path;

            Build();

            AddScenesToBuildSettings();
            if (!string.IsNullOrEmpty(previous) && previous != ScenePath && System.IO.File.Exists(previous))
                EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);

            EditorUtility.DisplayDialog("CarExpert",
                "Test drive scene built:\n" + ScenePath +
                "\n\nIn the garage, look at a sedan and press T to take it for a test drive." +
                "\n(You can also open the scene and press Play directly.)", "OK");
        }

        [MenuItem("Tools/CarExpert/Test Drive/Open Test Drive Scene", false, 1)]
        private static void OpenMenu()
        {
            if (!System.IO.File.Exists(ScenePath))
            {
                EditorUtility.DisplayDialog("CarExpert", "Build it first: Tools > CarExpert > Test Drive > Build Test Drive Scene.", "OK");
                return;
            }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        // ------------------------------------------------------------------ build

        public static void Build()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SedanPrefabBuilder.OutputPath);
            if (prefab == null)
            {
                EditorUtility.DisplayDialog("CarExpert", $"Sedan prefab not found at {SedanPrefabBuilder.OutputPath}.\nRun Tools > CarExpert > Create Sedan Prefab first.", "OK");
                return;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) Object.DestroyImmediate(cam.gameObject);
            SetupLighting();

            var track = BuildTrackPath();
            var env = new GameObject("Environment");
            BuildGround(env.transform, track);
            BuildRoad(env.transform, track);
            BuildRoadside(env.transform, track);

            // Car on the start straight, facing along the road.
            int startIndex = NearestSample(track, new Vector3(0f, 0f, 40f));
            Vector3 startPos = track[startIndex];
            Vector3 startDir = (track[(startIndex + 3) % track.Count] - track[startIndex]).normalized;
            BuildStartGantry(env.transform, track, NearestSample(track, new Vector3(0f, 0f, 70f)));
            BuildTestCentre(env.transform, startPos, startDir);

            var car = BuildCar(prefab, out var controller);
            car.transform.SetPositionAndRotation(startPos + Vector3.up * 0.05f, Quaternion.LookRotation(startDir, Vector3.up));

            var eye = car.transform.Find("Driver Eye");
            var camGo = new GameObject("Driver Camera", typeof(Camera), typeof(AudioListener), typeof(DriverCamera));
            camGo.tag = "MainCamera";
            var camera = camGo.GetComponent<Camera>();
            camera.nearClipPlane = 0.02f;
            camera.farClipPlane = 1500f;
            camera.fieldOfView = 66f;
            camGo.GetComponent<DriverCamera>().Configure(controller, eye);
            camGo.transform.SetPositionAndRotation(eye.position, eye.rotation);

            var hud = new GameObject("Test Drive HUD", typeof(TestDriveHud));
            hud.GetComponent<TestDriveHud>().Configure(controller);

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[CarExpert] Test drive scene saved: {ScenePath}");
        }

        private static void AddScenesToBuildSettings()
        {
            var list = EditorBuildSettings.scenes.ToList();
            foreach (var path in new[] { GarageScenePath, ScenePath })
                if (System.IO.File.Exists(path) && list.All(s => s.path != path))
                    list.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        private static void SetupLighting()
        {
            var sun = Object.FindFirstObjectByType<Light>();
            if (sun != null)
            {
                sun.name = "Sun";
                sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
                sun.intensity = 1.25f;
                sun.color = new Color(1f, 0.96f, 0.9f);
                sun.shadows = LightShadows.Soft;
            }
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 250f;
            RenderSettings.fogEndDistance = 1100f;
            RenderSettings.fogColor = new Color(0.72f, 0.78f, 0.84f);
        }

        // ------------------------------------------------------------------ car

        private static GameObject BuildCar(GameObject prefab, out VehicleDriveController controller)
        {
            var car = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            PrefabUtility.UnpackPrefabInstance(car, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            car.name = "Sedan (Test Drive)";
            controller = MakeDrivable(car);
            return car;
        }

        /// <summary>
        /// Sets up a car (unpacked, any Polygon Street Racer car) for driving: Rigidbody, WheelColliders, one body
        /// box collider, VehicleDriveController + input, steering wheel and gauge animation, and a "Driver Eye".
        /// Parts are found by name: body "*_Main_Body" or "*_Body", rims "*_Wheel_fl/fr/rl/rr" (plus the nearest
        /// "SM_Veh_Attach_Wheel_*"), steering wheel "*_SteeringW" or "SM_Veh_Attach_Steering_Wheel_*" (the visible one),
        /// gauges "SM_Veh_Attach_Speedometer_01*" (left = rev counter, right = speed).
        /// </summary>
        public static VehicleDriveController MakeDrivable(GameObject car)
        {
            car.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); // measure in car space

            // The garage uses per-part mesh colliders (doors, glass...). A driving car needs one convex body.
            foreach (var c in car.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

            var t = car.transform;
            var all = t.GetComponentsInChildren<Transform>(true);
            var bodyPart = all.FirstOrDefault(x => x.name.EndsWith("_Main_Body")) ?? all.FirstOrDefault(x => x.name.EndsWith("_Body"));
            Bounds body = LocalBounds(t, bodyPart);

            // ---- wheels: the rim object + the nearby wheel/tyre attachment, per corner
            var corners = new[] { ("FL", "fl", true), ("FR", "fr", true), ("RL", "rl", false), ("RR", "rr", false) };
            var attachments = all.Where(x => x.name.StartsWith("SM_Veh_Attach_Wheel_") && x.gameObject.activeSelf).ToList();

            var rb = car.GetComponent<Rigidbody>();
            if (rb == null) rb = car.AddComponent<Rigidbody>();
            rb.mass = 1300f;
            rb.isKinematic = false;

            const float suspension = 0.2f, spring = 55000f, damper = 4500f, target = 0.5f;
            float sag = 1300f * 9.81f / 4f / spring; // compression under the car's weight

            var wheels = new List<VehicleDriveController.Wheel>();
            float wheelRadius = 0.4f, lowestWheel = 0f;
            foreach (var (label, suffix, front) in corners)
            {
                var rim = all.FirstOrDefault(x => x.name.EndsWith("_Wheel_" + suffix));
                if (rim == null) { Debug.LogWarning($"[CarExpert] {car.name}: wheel '{suffix}' not found."); continue; }
                var visuals = new List<Transform> { rim };
                var near = attachments.OrderBy(a => Vector3.Distance(Flat(a.position), Flat(rim.position))).FirstOrDefault();
                if (near != null && Vector3.Distance(Flat(near.position), Flat(rim.position)) < 0.35f) visuals.Add(near);

                // size from the visible parts (the stock rim is often switched off under a custom wheel)
                var shown = visuals.Where(v => v.gameObject.activeSelf).ToList();
                if (shown.Count == 0) shown = visuals;
                var wb = new Bounds();
                bool any = false;
                foreach (var v in shown)
                    foreach (var mf in v.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var b = LocalBounds(t, mf.transform);
                        if (!any) { wb = b; any = true; } else wb.Encapsulate(b);
                    }
                wheelRadius = wb.extents.y;
                lowestWheel = wb.center.y - wb.extents.y;

                var wcGo = new GameObject("WheelCollider " + label);
                wcGo.transform.SetParent(t, false);
                wcGo.transform.localPosition = wb.center + Vector3.up * (suspension * (1f - target) + sag);
                var wc = wcGo.AddComponent<WheelCollider>();
                wc.mass = 20f;
                wc.radius = wheelRadius;
                wc.suspensionDistance = suspension;
                wc.forceAppPointDistance = 0.15f;
                wc.suspensionSpring = new JointSpring { spring = spring, damper = damper, targetPosition = target };
                wc.forwardFriction = Friction(0.4f, 1f, 0.8f, 0.6f, 1.6f);
                wc.sidewaysFriction = Friction(0.25f, 1f, 0.5f, 0.75f, front ? 1.5f : 1.75f);

                wheels.Add(new VehicleDriveController.Wheel
                {
                    collider = wc, visuals = visuals.ToArray(), steer = front, drive = front, handbrake = !front,
                });
            }

            // ---- body collider: the shell above the wheels' lower half (the wheels touch the road, not the box)
            var box = car.AddComponent<BoxCollider>();
            float bottom = lowestWheel + wheelRadius * 0.8f;
            box.center = new Vector3(body.center.x, (bottom + body.max.y) * 0.5f, body.center.z);
            box.size = new Vector3(body.size.x * 0.96f, body.max.y - bottom, body.size.z * 0.97f);

            var controller = car.AddComponent<VehicleDriveController>();
            var so = new SerializedObject(controller);
            var arr = so.FindProperty("wheels");
            arr.arraySize = wheels.Count;
            for (int i = 0; i < wheels.Count; i++)
            {
                var e = arr.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("collider").objectReferenceValue = wheels[i].collider;
                var vis = e.FindPropertyRelative("visuals");
                vis.arraySize = wheels[i].visuals.Length;
                for (int k = 0; k < wheels[i].visuals.Length; k++) vis.GetArrayElementAtIndex(k).objectReferenceValue = wheels[i].visuals[k];
                e.FindPropertyRelative("steer").boolValue = wheels[i].steer;
                e.FindPropertyRelative("drive").boolValue = wheels[i].drive;
                e.FindPropertyRelative("handbrake").boolValue = wheels[i].handbrake;
            }
            so.FindProperty("centerOfMass").vector3Value = new Vector3(body.center.x, lowestWheel + 0.5f, body.center.z + 0.15f);
            so.ApplyModifiedPropertiesWithoutUndo();
            car.AddComponent<VehicleDriveInput>();

            // ---- steering wheel: pivot + column axis from the wheel mesh (principal axes)
            var steeringMeshes = all.Where(x => (x.name.EndsWith("_SteeringW") || x.name.StartsWith("SM_Veh_Attach_Steering_Wheel_"))
                                                && x.GetComponent<MeshFilter>() != null).ToList();
            var steeringMesh = steeringMeshes.FirstOrDefault(x => x.gameObject.activeSelf) ?? steeringMeshes.FirstOrDefault();
            Vector3 wheelCenter = new(-0.41f, 1.05f, 0.39f);
            if (steeringMesh != null)
            {
                Vector3 axis = FaceNormal(t, steeringMesh, out wheelCenter, new Vector3(0f, 0.34f, -0.94f));
                var parts = new List<Transform>(steeringMeshes); // the hidden stock wheel too, in case it's switched on later
                var column = all.FirstOrDefault(x => x.name == "steering_wheel");
                if (column != null)
                    foreach (var name in new[] { "horn", "Cylinder" })
                    {
                        var p = column.Find(name);
                        if (p != null) parts.Add(p);
                    }
                var anim = car.AddComponent<SteeringWheelAnimator>();
                anim.Configure(controller, parts.ToArray(), wheelCenter, axis);
                Debug.Log($"[CarExpert] {car.name}: steering wheel pivot {wheelCenter:F3}, column axis {axis:F2}, parts: {string.Join(", ", parts.Select(p => p.name))}");
            }
            else Debug.LogWarning($"[CarExpert] {car.name}: no steering wheel found; it won't turn.");

            // ---- gauges: left dial = rev counter, right dial = speedometer
            var dials = all.Where(x => x.name.StartsWith("SM_Veh_Attach_Speedometer_01") && x.gameObject.activeInHierarchy)
                .OrderBy(x => x.position.x).ToList();
            if (dials.Count >= 2)
            {
                Transform Needle(Transform d) => d.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name.StartsWith("SM_Veh_Attach_Speedometer_Needle"));
                Vector3 rpmAxis = FaceNormal(t, dials[0], out _, new Vector3(0f, 0.2f, -0.98f));
                Vector3 speedAxis = FaceNormal(t, dials[1], out _, new Vector3(0f, 0.2f, -0.98f));
                car.AddComponent<DashboardGauges>().Configure(controller, Needle(dials[1]), speedAxis, Needle(dials[0]), rpmAxis);
            }

            // ---- driver's eye: behind the wheel, at head height, looking down the road
            var eye = new GameObject("Driver Eye").transform;
            eye.SetParent(t, false);
            eye.localPosition = new Vector3(wheelCenter.x, wheelCenter.y + 0.27f, wheelCenter.z - 0.5f);
            eye.localRotation = Quaternion.Euler(5f, 0f, 0f);

            return controller;
        }

        private static WheelFrictionCurve Friction(float exSlip, float exVal, float asSlip, float asVal, float stiffness) => new()
        {
            extremumSlip = exSlip, extremumValue = exVal, asymptoteSlip = asSlip, asymptoteValue = asVal, stiffness = stiffness,
        };

        private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        private static Transform Find(Transform root, string name) =>
            root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == name);

        /// <summary>Bounds of a renderer's mesh vertices in the car's local space.</summary>
        private static Bounds LocalBounds(Transform car, Transform part)
        {
            var b = new Bounds(Vector3.zero, new Vector3(1.9f, 1.5f, 4.6f));
            if (part == null) return b;
            var mf = part.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return b;
            var v = mf.sharedMesh.vertices;
            b = new Bounds(car.InverseTransformPoint(part.TransformPoint(v[0])), Vector3.zero);
            foreach (var p in v) b.Encapsulate(car.InverseTransformPoint(part.TransformPoint(p)));
            return b;
        }

        /// <summary>
        /// Normal of a roughly flat, round part (steering wheel rim, gauge face), car-local, pointing toward the
        /// driver (-Z), from the principal axes of its vertices. Also returns the part's centre (mid-range).
        /// </summary>
        private static Vector3 FaceNormal(Transform car, Transform part, out Vector3 center, Vector3 fallback)
        {
            center = car.InverseTransformPoint(part.position);
            var mf = part.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return fallback.normalized;
            var verts = mf.sharedMesh.vertices.Select(v => car.InverseTransformPoint(part.TransformPoint(v))).ToArray();
            if (verts.Length < 8) return fallback.normalized;

            Vector3 mean = Vector3.zero;
            foreach (var v in verts) mean += v;
            mean /= verts.Length;
            var cov = new float[3, 3];
            foreach (var v in verts)
            {
                Vector3 d = v - mean;
                for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++) cov[i, j] += d[i] * d[j];
            }
            Jacobi(cov, out var values, out var vectors);

            int smallest = 0;
            for (int i = 1; i < 3; i++) if (values[i] < values[smallest]) smallest = i;
            Vector3 n = vectors[smallest].normalized;
            if (Vector3.Dot(n, Vector3.back) < 0f) n = -n;
            if (Vector3.Dot(n, Vector3.back) < 0.5f)
            {
                Debug.LogWarning($"[CarExpert] {part.name}: face normal {n:F2} doesn't face the driver; using {fallback.normalized:F2}.");
                n = fallback.normalized;
            }

            // centre: mid-range along each principal axis (robust to spokes / uneven vertex density)
            Vector3 c = Vector3.zero;
            for (int k = 0; k < 3; k++)
            {
                Vector3 ax = vectors[k].normalized;
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (var v in verts) { float d = Vector3.Dot(v - mean, ax); lo = Mathf.Min(lo, d); hi = Mathf.Max(hi, d); }
                c += ax * ((lo + hi) * 0.5f);
            }
            center = mean + c;
            return n;
        }

        /// <summary>Eigen decomposition of a symmetric 3x3 matrix (Jacobi rotations).</summary>
        private static void Jacobi(float[,] a, out float[] values, out Vector3[] vectors)
        {
            var m = (float[,])a.Clone();
            var v = new float[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (int sweep = 0; sweep < 50; sweep++)
            {
                float off = Mathf.Abs(m[0, 1]) + Mathf.Abs(m[0, 2]) + Mathf.Abs(m[1, 2]);
                if (off < 1e-9f) break;
                for (int p = 0; p < 2; p++)
                for (int q = p + 1; q < 3; q++)
                {
                    if (Mathf.Abs(m[p, q]) < 1e-12f) continue;
                    float theta = (m[q, q] - m[p, p]) / (2f * m[p, q]);
                    float t = Mathf.Sign(theta) / (Mathf.Abs(theta) + Mathf.Sqrt(theta * theta + 1f));
                    if (theta == 0f) t = 1f;
                    float c = 1f / Mathf.Sqrt(t * t + 1f), s = t * c;
                    for (int k = 0; k < 3; k++)
                    {
                        float mkp = m[k, p], mkq = m[k, q];
                        m[k, p] = c * mkp - s * mkq;
                        m[k, q] = s * mkp + c * mkq;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        float mpk = m[p, k], mqk = m[q, k];
                        m[p, k] = c * mpk - s * mqk;
                        m[q, k] = s * mpk + c * mqk;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        float vkp = v[k, p], vkq = v[k, q];
                        v[k, p] = c * vkp - s * vkq;
                        v[k, q] = s * vkp + c * vkq;
                    }
                }
            }
            values = new[] { m[0, 0], m[1, 1], m[2, 2] };
            vectors = new[] { new Vector3(v[0, 0], v[1, 0], v[2, 0]), new Vector3(v[0, 1], v[1, 1], v[2, 1]), new Vector3(v[0, 2], v[1, 2], v[2, 2]) };
        }

        // ------------------------------------------------------------------ track

        /// <summary>Closed centre line, sampled every ~1.5 m.</summary>
        private static List<Vector3> BuildTrackPath()
        {
            var pts = TrackPoints.ToList();
            for (int it = 0; it < 4; it++) // Chaikin corner cutting -> smooth, gentle curves
            {
                var q = new List<Vector2>();
                for (int i = 0; i < pts.Count; i++)
                {
                    Vector2 a = pts[i], b = pts[(i + 1) % pts.Count];
                    q.Add(Vector2.Lerp(a, b, 0.25f));
                    q.Add(Vector2.Lerp(a, b, 0.75f));
                }
                pts = q;
            }
            // resample at even spacing
            var result = new List<Vector3>();
            const float step = 1.5f;
            float carry = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[i], b = pts[(i + 1) % pts.Count];
                float len = Vector2.Distance(a, b);
                float d = carry;
                while (d < len)
                {
                    var p = Vector2.Lerp(a, b, d / len);
                    result.Add(new Vector3(p.x, 0f, p.y));
                    d += step;
                }
                carry = d - len;
            }
            return result;
        }

        private static int NearestSample(List<Vector3> track, Vector3 p)
        {
            int best = 0;
            float bd = float.MaxValue;
            for (int i = 0; i < track.Count; i++)
            {
                float d = (track[i] - p).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        private static Vector3 Right(List<Vector3> track, int i)
        {
            int n = track.Count;
            Vector3 tangent = (track[(i + 1) % n] - track[(i - 1 + n) % n]).normalized;
            return Vector3.Cross(Vector3.up, tangent).normalized;
        }

        /// <summary>A flat strip following the track between two lateral offsets.</summary>
        private static Mesh Strip(List<Vector3> track, float from, float to, float height, float uvScale, int step = 1,
                                  System.Func<float, bool> include = null)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            int n = track.Count;
            float dist = 0f;
            for (int i = 0; i <= n; i += step)
            {
                int k = i % n;
                if (i > 0) dist += Vector3.Distance(track[(i - step + n) % n], track[k]);
                Vector3 r = Right(track, k);
                verts.Add(track[k] + r * from + Vector3.up * height);
                verts.Add(track[k] + r * to + Vector3.up * height);
                uvs.Add(new Vector2(0f, dist * uvScale));
                uvs.Add(new Vector2(1f, dist * uvScale));
                int v = verts.Count;
                if (i > 0 && (include == null || include(dist)))
                {
                    tris.AddRange(new[] { v - 4, v - 2, v - 3, v - 3, v - 2, v - 1 });
                }
            }
            var mesh = new Mesh { name = "Track Strip", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material mat, bool collider)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            go.isStatic = true;
            return go;
        }

        private static void BuildGround(Transform parent, List<Vector3> track)
        {
            var b = new Bounds(track[0], Vector3.zero);
            foreach (var p in track) b.Encapsulate(p);
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(parent, false);
            ground.transform.position = new Vector3(b.center.x, 0f, b.center.z);
            float size = Mathf.Max(b.size.x, b.size.z) + 900f;
            ground.transform.localScale = new Vector3(size / 10f, 1f, size / 10f);
            ground.GetComponent<Renderer>().sharedMaterial = Mat("Grass", new Color(0.29f, 0.42f, 0.2f), 0.05f);
            ground.isStatic = true;
        }

        private static void BuildRoad(Transform parent, List<Vector3> track)
        {
            var road = new GameObject("Road").transform;
            road.SetParent(parent, false);
            var asphalt = Mat("Asphalt", new Color(0.2f, 0.2f, 0.21f), 0.18f);
            var shoulder = Mat("Shoulder", new Color(0.5f, 0.46f, 0.38f), 0.05f);
            var white = Mat("Road Paint", new Color(0.92f, 0.92f, 0.9f), 0.3f);

            MeshObject("Asphalt", road, Strip(track, -RoadHalfWidth, RoadHalfWidth, 0.03f, 0.125f), asphalt, true);
            MeshObject("Shoulder Left", road, Strip(track, -RoadHalfWidth - ShoulderWidth, -RoadHalfWidth, 0.02f, 0.2f), shoulder, true);
            MeshObject("Shoulder Right", road, Strip(track, RoadHalfWidth, RoadHalfWidth + ShoulderWidth, 0.02f, 0.2f), shoulder, true);
            MeshObject("Edge Line Left", road, Strip(track, -RoadHalfWidth + 0.25f, -RoadHalfWidth + 0.4f, 0.035f, 1f), white, false);
            MeshObject("Edge Line Right", road, Strip(track, RoadHalfWidth - 0.4f, RoadHalfWidth - 0.25f, 0.035f, 1f), white, false);
            // dashed centre line: 3 m paint, 6 m gap
            MeshObject("Centre Line", road, Strip(track, -0.07f, 0.07f, 0.035f, 1f, 1, d => d % 9f < 3f), white, false);
        }

        private static void BuildRoadside(Transform parent, List<Vector3> track)
        {
            var root = new GameObject("Roadside").transform;
            root.SetParent(parent, false);
            var post = Mat("Reflector Post", new Color(0.95f, 0.95f, 0.95f), 0.4f);
            var reflector = Mat("Reflector", new Color(1f, 0.45f, 0.05f), 0.6f);
            var trunk = Mat("Tree Trunk", new Color(0.33f, 0.24f, 0.16f), 0.05f);
            var leaves = new[] { Mat("Leaves A", new Color(0.18f, 0.36f, 0.14f), 0.05f), Mat("Leaves B", new Color(0.24f, 0.42f, 0.16f), 0.05f), Mat("Leaves C", new Color(0.3f, 0.38f, 0.12f), 0.05f) };
            var cone = Mat("Traffic Cone", new Color(1f, 0.38f, 0.05f), 0.3f);

            // reflector posts every ~24 m on both sides (good sense of speed)
            var posts = new GameObject("Reflector Posts").transform;
            posts.SetParent(root, false);
            for (int i = 0; i < track.Count; i += 16)
            {
                Vector3 r = Right(track, i);
                foreach (float side in new[] { -1f, 1f })
                {
                    var p = Cube("Post", posts, track[i] + r * side * (RoadHalfWidth + ShoulderWidth + 0.5f) + Vector3.up * 0.5f,
                                 new Vector3(0.12f, 1f, 0.12f), post, false);
                    p.transform.rotation = Quaternion.LookRotation(r);
                    Cube("Reflector", p.transform, p.transform.position + Vector3.up * 0.32f, new Vector3(0.13f, 0.12f, 0.13f), reflector, false)
                        .transform.rotation = p.transform.rotation;
                }
            }

            // trees, kept well clear of the road
            var trees = new GameObject("Trees").transform;
            trees.SetParent(root, false);
            var rng = new System.Random(1234);
            var b = new Bounds(track[0], Vector3.zero);
            foreach (var p in track) b.Encapsulate(p);
            b.Expand(260f);
            int placed = 0;
            for (int attempt = 0; attempt < 4000 && placed < 420; attempt++)
            {
                var pos = new Vector3(Mathf.Lerp(b.min.x, b.max.x, (float)rng.NextDouble()), 0f, Mathf.Lerp(b.min.z, b.max.z, (float)rng.NextDouble()));
                if (DistanceToTrack(track, pos) < 16f) continue;
                float h = 4f + (float)rng.NextDouble() * 5f;
                var tree = new GameObject("Tree").transform;
                tree.SetParent(trees, false);
                tree.position = pos;
                var tr = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tr.name = "Trunk";
                tr.transform.SetParent(tree, false);
                tr.transform.localPosition = new Vector3(0f, h * 0.25f, 0f);
                tr.transform.localScale = new Vector3(0.35f, h * 0.25f, 0.35f);
                tr.GetComponent<Renderer>().sharedMaterial = trunk;
                var crown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                crown.name = "Crown";
                crown.transform.SetParent(tree, false);
                crown.transform.localPosition = new Vector3(0f, h * 0.62f, 0f);
                float w = h * (0.45f + (float)rng.NextDouble() * 0.2f);
                crown.transform.localScale = new Vector3(w, h * 0.65f, w);
                crown.GetComponent<Renderer>().sharedMaterial = leaves[rng.Next(leaves.Length)];
                Object.DestroyImmediate(crown.GetComponent<Collider>());
                tree.gameObject.isStatic = tr.isStatic = crown.isStatic = true;
                placed++;
            }

            // traffic cones on the outside of a few curves (they can be knocked over)
            var cones = new GameObject("Traffic Cones").transform;
            cones.SetParent(root, false);
            var coneMesh = ConeMesh();
            for (int i = 0; i < track.Count; i += 90)
            {
                int n = track.Count;
                Vector3 a = track[(i - 10 + n) % n], m = track[i], c = track[(i + 10) % n];
                float turn = Vector3.SignedAngle(m - a, c - m, Vector3.up);
                if (Mathf.Abs(turn) < 4f) continue; // only on curves
                Vector3 r = Right(track, i);
                float side = turn > 0f ? -1f : 1f; // outside of the curve
                for (int k = -2; k <= 2; k++)
                {
                    int j = (i + k * 6 + n) % n;
                    Vector3 rp = Right(track, j);
                    var go = MeshObject("Cone", cones, coneMesh, cone, false);
                    go.isStatic = false;
                    go.transform.position = track[j] + rp * side * (RoadHalfWidth + 0.9f) + Vector3.up * 0.03f;
                    var col = go.AddComponent<MeshCollider>();
                    col.sharedMesh = coneMesh;
                    col.convex = true;
                    go.AddComponent<Rigidbody>().mass = 4f;
                }
            }
        }

        private static void BuildStartGantry(Transform parent, List<Vector3> track, int i)
        {
            var root = new GameObject("Start Gantry").transform;
            root.SetParent(parent, false);
            Vector3 r = Right(track, i);
            Vector3 p = track[i];
            var frame = Mat("Gantry", new Color(0.85f, 0.85f, 0.85f), 0.5f);
            var banner = Mat("Gantry Banner", new Color(0.1f, 0.35f, 0.75f), 0.3f);
            var white = Mat("Road Paint", new Color(0.92f, 0.92f, 0.9f), 0.3f);
            float half = RoadHalfWidth + ShoulderWidth + 0.6f;
            var rot = Quaternion.LookRotation(r);
            Cube("Pillar L", root, p - r * half + Vector3.up * 2.75f, new Vector3(0.4f, 5.5f, 0.4f), frame, true).transform.rotation = rot;
            Cube("Pillar R", root, p + r * half + Vector3.up * 2.75f, new Vector3(0.4f, 5.5f, 0.4f), frame, true).transform.rotation = rot;
            Cube("Banner", root, p + Vector3.up * 5.2f, new Vector3(half * 2f + 0.4f, 1.0f, 0.25f), banner, false).transform.rotation = rot;
            Cube("Start Line", root, p + Vector3.up * 0.036f, new Vector3(RoadHalfWidth * 2f, 0.002f, 0.5f), white, false).transform.rotation = rot;
        }

        private static void BuildTestCentre(Transform parent, Vector3 start, Vector3 dir)
        {
            var root = new GameObject("Test Centre").transform;
            root.SetParent(parent, false);
            Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
            Vector3 basePos = start - right * 32f + dir * 10f;
            var rot = Quaternion.LookRotation(dir);
            var wall = Mat("Building", new Color(0.82f, 0.8f, 0.76f), 0.2f);
            var roof = Mat("Building Roof", new Color(0.35f, 0.37f, 0.4f), 0.3f);
            var concrete = Mat("Concrete", new Color(0.55f, 0.55f, 0.53f), 0.1f);
            Cube("Hall", root, basePos + Vector3.up * 3.5f, new Vector3(16f, 7f, 30f), wall, true).transform.rotation = rot;
            Cube("Hall Roof", root, basePos + Vector3.up * 7.15f, new Vector3(16.6f, 0.3f, 30.6f), roof, false).transform.rotation = rot;
            Cube("Office", root, basePos - dir * 22f + Vector3.up * 2f, new Vector3(10f, 4f, 10f), wall, true).transform.rotation = rot;
            Cube("Apron", root, start - right * 17f + dir * 5f + Vector3.up * 0.015f, new Vector3(22f, 0.02f, 50f), concrete, true).transform.rotation = rot;
        }

        private static GameObject Cube(string name, Transform parent, Vector3 pos, Vector3 size, Material mat, bool collider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            go.isStatic = true;
            return go;
        }

        private static float DistanceToTrack(List<Vector3> track, Vector3 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < track.Count; i += 4)
                best = Mathf.Min(best, (track[i] - p).sqrMagnitude);
            return Mathf.Sqrt(best);
        }

        private static Mesh ConeMesh()
        {
            const int seg = 14;
            const float h = 0.7f, r0 = 0.18f, r1 = 0.035f, baseHalf = 0.24f, baseH = 0.03f;
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v.Add(d * r0 + Vector3.up * baseH);
                v.Add(d * r1 + Vector3.up * h);
            }
            for (int i = 0; i < seg; i++)
            {
                int k = i * 2;
                t.AddRange(new[] { k, k + 1, k + 2, k + 2, k + 1, k + 3 });
            }
            // square base
            int b = v.Count;
            v.Add(new Vector3(-baseHalf, baseH, -baseHalf)); v.Add(new Vector3(baseHalf, baseH, -baseHalf));
            v.Add(new Vector3(baseHalf, baseH, baseHalf)); v.Add(new Vector3(-baseHalf, baseH, baseHalf));
            v.Add(new Vector3(-baseHalf, 0f, -baseHalf)); v.Add(new Vector3(baseHalf, 0f, -baseHalf));
            v.Add(new Vector3(baseHalf, 0f, baseHalf)); v.Add(new Vector3(-baseHalf, 0f, baseHalf));
            t.AddRange(new[] { b, b + 3, b + 1, b + 1, b + 3, b + 2 });
            for (int i = 0; i < 4; i++)
            {
                int a0 = b + i, a1 = b + (i + 1) % 4, l0 = b + 4 + i, l1 = b + 4 + (i + 1) % 4;
                t.AddRange(new[] { a0, a1, l0, l0, a1, l1 });
            }
            var m = new Mesh { name = "Traffic Cone" };
            m.SetVertices(v);
            m.SetTriangles(t, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        // ------------------------------------------------------------------ materials

        private static Material Mat(string name, Color color, float smoothness)
        {
            string path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                System.IO.Directory.CreateDirectory(MaterialFolder);
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            mat.color = color;
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
