using CarExpert.Player;
using CarExpert.Repair;
using CarExpert.Surface;
using CarExpert.Tools;
using UnityEditor;
using UnityEngine;

namespace CarExpert.Editor
{
    /// <summary>
    /// Editor helpers for the paint gun and car washer:
    ///  - Tools > CarExpert > Wash &amp; Paint > Add Tools To Player
    ///  - Tools > CarExpert > Wash &amp; Paint > Add Test Sedan To Scene
    ///  - Tools > CarExpert > Wash &amp; Paint > Add Car Surface To Selected Car
    /// </summary>
    public static class WashPaintTools
    {
        public const string TestSedanName = "Sedan_WashPaintTest";
        public static readonly Vector3 TestSedanPosition = new(5.5f, 0f, 0f);
        public const string RustSedanName = "Sedan_RustRepairTest";
        public static readonly Vector3 RustSedanPosition = new(-5.5f, 0f, 0f);

        // ------------------------------------------------------------------ menus

        [MenuItem("Tools/CarExpert/Wash & Paint/Add Tools To Player")]
        private static void AddToolsMenu()
        {
            var player = Object.FindFirstObjectByType<FirstPersonController>();
            var cam = player != null ? player.GetComponentInChildren<Camera>() : null;
            if (cam == null)
            {
                EditorUtility.DisplayDialog("CarExpert", "No player (FirstPersonController with a camera) in the open scene.", "OK");
                return;
            }
            int added = CreateTools(player.gameObject, cam.transform);
            if (added == 0)
            {
                EditorUtility.DisplayDialog("CarExpert", "The player already has all tools.", "OK");
                return;
            }
            EditorUtility.SetDirty(player.gameObject);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        }

        [MenuItem("Tools/CarExpert/Wash & Paint/Add Test Sedan To Scene")]
        private static void AddTestSedanMenu()
        {
            var existing = GameObject.Find(TestSedanName);
            if (existing != null)
            {
                Selection.activeGameObject = existing;
                EditorUtility.DisplayDialog("CarExpert", $"'{TestSedanName}' is already in the scene.", "OK");
                return;
            }
            var car = CreateTestSedan();
            if (car == null) return;
            Undo.RegisterCreatedObjectUndo(car, "Add Test Sedan");
            Selection.activeGameObject = car;
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(car.scene);
        }

        [MenuItem("Tools/CarExpert/Wash & Paint/Make All Sedans Paintable (Clean)")]
        private static void MakeAllPaintableMenu()
        {
            int added = 0;
            foreach (var go in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (go.parent != null) continue; // scene roots only
                if (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go.gameObject) != SedanPrefabBuilder.OutputPath) continue;
                if (go.GetComponent<CarSurface>() != null) continue;
                Undo.RecordObject(go.gameObject, "Make Sedans Paintable");
                AddCarSurface(go.gameObject, 0f);
                added++;
            }
            EditorUtility.DisplayDialog("CarExpert", added > 0
                ? $"Added a clean Car Surface to {added} sedan(s). Save the scene to keep it."
                : "Every sedan in the scene can already be painted.", "OK");
            if (added > 0) UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        }

        /// <summary>Adds a CarSurface (paint / dirt / foam state) to a car. startDirt 0 = clean car that can still be painted and washed.</summary>
        public static CarSurface AddCarSurface(GameObject car, float startDirt)
        {
            var surface = car.GetComponent<CarSurface>();
            if (surface == null) surface = Undo.AddComponent<CarSurface>(car);
            var so = new SerializedObject(surface);
            so.FindProperty("startDirt").floatValue = startDirt;
            so.ApplyModifiedPropertiesWithoutUndo();
            return surface;
        }

        [MenuItem("Tools/CarExpert/Wash & Paint/Add Car Surface To Selected Car")]
        private static void AddSurfaceMenu()
        {
            var go = Selection.activeGameObject;
            if (go == null)
            {
                EditorUtility.DisplayDialog("CarExpert", "Select a car root first.", "OK");
                return;
            }
            if (go.GetComponent<CarSurface>() == null) Undo.AddComponent<CarSurface>(go);
        }

        public const string PlayerRustSedanName = "Sedan_RustTest_ByPlayer";

        [MenuItem("Tools/CarExpert/Rust Repair/Add Clean Rusty Sedan By The Player")]
        private static void AddRustSedanByPlayerMenu()
        {
            var player = Object.FindFirstObjectByType<FirstPersonController>();
            var cam = player != null ? player.GetComponentInChildren<Camera>() : null;
            if (player == null || cam == null)
            {
                EditorUtility.DisplayDialog("CarExpert", "No player (FirstPersonController with a camera) in the open scene.", "OK");
                return;
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SedanPrefabBuilder.OutputPath);
            if (prefab == null)
            {
                EditorUtility.DisplayDialog("CarExpert", $"Sedan prefab not found at {SedanPrefabBuilder.OutputPath}.\nRun Tools > CarExpert > Create Sedan Prefab first.", "OK");
                return;
            }

            var old = GameObject.Find(PlayerRustSedanName);
            if (old != null) Undo.DestroyObjectImmediate(old);

            // Find a free spot ~4.5 m from the player: in front first, then behind, left, right.
            Physics.SyncTransforms();
            Vector3 p = player.transform.position;
            Vector3 fwd = Vector3.ProjectOnPlane(player.transform.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            Vector3[] dirs = { fwd, -fwd, Vector3.Cross(Vector3.up, fwd), -Vector3.Cross(Vector3.up, fwd) };

            Vector3 chosenDir = fwd, center = p + fwd * 4.5f;
            Quaternion rot = Quaternion.identity;
            foreach (var dir in dirs)
            {
                Vector3 c = p + dir * 4.5f;
                // The car's right side (+X, front right door) faces back toward the player.
                Vector3 right = -dir;
                Quaternion r = Quaternion.LookRotation(Vector3.Cross(right, Vector3.up), Vector3.up);
                // Car footprint ~2.2 x 5 m, checked above the ground so the floor doesn't count.
                bool blocked = Physics.CheckBox(c + Vector3.up * 0.9f, new Vector3(1.2f, 0.6f, 2.7f), r, ~0, QueryTriggerInteraction.Ignore);
                if (blocked) continue;
                chosenDir = dir; center = c; rot = r;
                break;
            }
            if (rot == Quaternion.identity) // nothing free: use the front anyway
                rot = Quaternion.LookRotation(Vector3.Cross(-chosenDir, Vector3.up), Vector3.up);

            var car = (GameObject)PrefabUtility.InstantiatePrefab(prefab, player.gameObject.scene);
            car.name = PlayerRustSedanName;
            car.transform.SetPositionAndRotation(new Vector3(center.x, 0f, center.z), rot);
            AddRustSpot(car.transform);
            AddCarSurface(car, 0f);
            Undo.RegisterCreatedObjectUndo(car, "Add Rusty Sedan By Player");

            // Turn the player to face the car, looking level.
            Undo.RecordObject(player.transform, "Face Rusty Sedan");
            player.transform.rotation = Quaternion.LookRotation(chosenDir, Vector3.up);
            var pivot = cam.transform.parent;
            if (pivot != null && pivot != player.transform)
            {
                Undo.RecordObject(pivot, "Face Rusty Sedan");
                pivot.localRotation = Quaternion.identity;
            }

            CreateTools(player.gameObject, cam.transform); // make sure the sander and paint gun are there
            Selection.activeGameObject = car;
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        }

        [MenuItem("Tools/CarExpert/Rust Repair/Add Clean Rust Test Sedan To Scene")]
        private static void AddRustSedanMenu()
        {
            var car = GameObject.Find(RustSedanName);
            if (car == null)
            {
                car = CreateRustTestSedan();
                if (car == null) return;
                Undo.RegisterCreatedObjectUndo(car, "Add Rust Test Sedan");
            }

            // Make sure the player can sand and paint.
            var player = Object.FindFirstObjectByType<FirstPersonController>();
            var cam = player != null ? player.GetComponentInChildren<Camera>() : null;
            if (cam != null) CreateTools(player.gameObject, cam.transform);

            Selection.activeGameObject = car;
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(car.scene);
        }

        /// <summary>
        /// A clean sedan (no CarSurface, so no dirt) with a rust patch on its front right door,
        /// placed on the other side of the UV demo sedan. For testing sand → bare metal → paint.
        /// </summary>
        public static GameObject CreateRustTestSedan()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SedanPrefabBuilder.OutputPath);
            if (prefab == null)
            {
                EditorUtility.DisplayDialog("CarExpert", $"Sedan prefab not found at {SedanPrefabBuilder.OutputPath}.\nRun Tools > CarExpert > Create Sedan Prefab first.", "OK");
                return null;
            }
            var car = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            car.name = RustSedanName;
            car.transform.SetPositionAndRotation(RustSedanPosition, Quaternion.identity);
            AddRustSpot(car.transform);
            AddCarSurface(car, 0f); // clean, but can be painted any colour around the rust patch
            return car;
        }

        [MenuItem("Tools/CarExpert/Rust Repair/Add Rust Spot To Test Sedan")]
        private static void AddRustToTestSedanMenu()
        {
            var car = GameObject.Find(TestSedanName);
            if (car == null)
            {
                EditorUtility.DisplayDialog("CarExpert", $"'{TestSedanName}' not found. Add it with Tools > CarExpert > Wash & Paint > Add Test Sedan To Scene.", "OK");
                return;
            }
            var spot = AddRustSpot(car.transform);
            if (spot == null) return;
            Undo.RegisterCreatedObjectUndo(spot.gameObject, "Add Rust Spot");
            Selection.activeGameObject = spot.gameObject;
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(car.scene);
        }

        [MenuItem("GameObject/CarExpert/Add Rust Repair Spot", false, 22)]
        private static void AddRustToSelectionMenu()
        {
            var sel = Selection.activeTransform;
            var r = sel != null ? sel.GetComponent<Renderer>() : null;
            if (r == null)
            {
                EditorUtility.DisplayDialog("CarExpert", "Select a body panel (a GameObject with a MeshRenderer).", "OK");
                return;
            }
            var go = new GameObject("Rust Repair Spot");
            Undo.RegisterCreatedObjectUndo(go, "Add Rust Repair Spot");
            go.transform.SetParent(sel, false);
            go.transform.position = r.bounds.center;
            // Face the panel from the Scene view camera: +Z points into the panel.
            var view = SceneView.lastActiveSceneView;
            if (view != null && view.camera != null) go.transform.rotation = view.camera.transform.rotation;
            SetWorldScale(go.transform, new Vector3(0.4f, 0.3f, 0.4f));
            go.AddComponent<RustRepairSpot>();
            Selection.activeGameObject = go;
        }

        // ------------------------------------------------------------------ builders

        /// <summary>A rust patch on the front right door of a sedan instance.</summary>
        public static RustRepairSpot AddRustSpot(Transform car)
        {
            Transform door = null;
            foreach (var t in car.GetComponentsInChildren<Transform>(true))
                if (t.name == "SM_Veh_Sedan_01_Door_RF") { door = t; break; }
            if (door == null)
            {
                Debug.LogWarning("[CarExpert] SM_Veh_Sedan_01_Door_RF not found; no rust spot added.");
                return null;
            }
            var existing = door.GetComponentInChildren<RustRepairSpot>(true);
            if (existing != null) return existing;

            var go = new GameObject("Rust Repair Spot");
            go.transform.SetParent(door, false);
            go.transform.localPosition = new Vector3(-0.1f, -0.08f, -0.5f);       // lower middle of the door
            go.transform.localRotation = Quaternion.LookRotation(Vector3.left, Vector3.up); // +Z into the right-hand door
            go.transform.localScale = new Vector3(0.5f, 0.34f, 0.5f);

            var spot = go.AddComponent<RustRepairSpot>();
            var so = new SerializedObject(spot);
            so.FindProperty("displayName").stringValue = "Front Right Door";
            so.ApplyModifiedPropertiesWithoutUndo();
            return spot;
        }

        private static void SetWorldScale(Transform t, Vector3 world)
        {
            var parent = t.parent != null ? t.parent.lossyScale : Vector3.one;
            t.localScale = new Vector3(world.x / parent.x, world.y / parent.y, world.z / parent.z);
        }

        /// <summary>A second sedan instance with its own CarSurface (dirty at start) for wash/paint testing.</summary>
        public static GameObject CreateTestSedan()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SedanPrefabBuilder.OutputPath);
            if (prefab == null)
            {
                EditorUtility.DisplayDialog("CarExpert", $"Sedan prefab not found at {SedanPrefabBuilder.OutputPath}.\nRun Tools > CarExpert > Create Sedan Prefab first.", "OK");
                return null;
            }
            var car = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            car.name = TestSedanName;
            car.transform.SetPositionAndRotation(TestSedanPosition, Quaternion.identity);
            AddCarSurface(car, 0.8f); // starts dirty, for washing
            return car;
        }

        /// <summary>
        /// Adds a toolbelt to the player and whichever of paint gun, pressure washer and orbital sander
        /// it doesn't have yet (under the camera). Returns how many tools were added.
        /// </summary>
        public static int CreateTools(GameObject player, Transform camera)
        {
            if (player.GetComponent<PlayerToolbelt>() == null) player.AddComponent<PlayerToolbelt>();
            int added = 0;

            var dark = GetMaterial("Demo_ToolDark", new Color(0.08f, 0.08f, 0.09f));
            var orange = GetMaterial("Demo_ToolOrange", new Color(0.9f, 0.4f, 0.05f));
            var yellow = GetMaterial("Demo_ToolYellow", new Color(0.95f, 0.75f, 0.1f));

            // Paint gun
            if (player.GetComponentInChildren<PaintSprayGun>(true) == null)
            {
            added++;
            var gun = ToolRoot("Paint Spray Gun", camera, out var gunModel);
            Part(PrimitiveType.Cube, "Body", gunModel, new Vector3(0f, 0f, 0f), new Vector3(0.05f, 0.07f, 0.14f), Vector3.zero, orange);
            Part(PrimitiveType.Cube, "Grip", gunModel, new Vector3(0f, -0.07f, -0.03f), new Vector3(0.035f, 0.1f, 0.04f), new Vector3(15f, 0f, 0f), dark);
            Part(PrimitiveType.Cylinder, "Cup", gunModel, new Vector3(0f, 0.065f, 0.02f), new Vector3(0.05f, 0.03f, 0.05f), Vector3.zero, dark);
            Part(PrimitiveType.Cylinder, "Nozzle", gunModel, new Vector3(0f, 0f, 0.09f), new Vector3(0.015f, 0.02f, 0.015f), new Vector3(90f, 0f, 0f), dark);
            var gunFx = Particles(gunModel, new Vector3(0f, 0f, 0.11f), 0.03f, 8f, 10f);
            var paintGun = gun.AddComponent<PaintSprayGun>();
            Configure(paintGun, "Paint Gun", gunModel, gunFx);
            var gunSo = new SerializedObject(paintGun);
            gunSo.FindProperty("spreadPerMeter").floatValue = 0.08f;
            gunSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // Pressure washer
            if (player.GetComponentInChildren<CarWasher>(true) == null)
            {
            added++;
            var washer = ToolRoot("Pressure Washer", camera, out var washerModel);
            Part(PrimitiveType.Cube, "Handle", washerModel, new Vector3(0f, -0.03f, -0.04f), new Vector3(0.04f, 0.1f, 0.05f), new Vector3(15f, 0f, 0f), yellow);
            Part(PrimitiveType.Cylinder, "Lance", washerModel, new Vector3(0f, 0f, 0.15f), new Vector3(0.018f, 0.18f, 0.018f), new Vector3(90f, 0f, 0f), dark);
            Part(PrimitiveType.Cylinder, "Foam Cannon", washerModel, new Vector3(0f, 0f, 0.36f), new Vector3(0.04f, 0.04f, 0.04f), new Vector3(90f, 0f, 0f), dark);
            var washerFx = Particles(washerModel, new Vector3(0f, 0f, 0.41f), 0.06f, 12f, 16f);
            var carWasher = washer.AddComponent<CarWasher>();
            Configure(carWasher, "Washer", washerModel, washerFx);
            var washerSo = new SerializedObject(carWasher);
            washerSo.FindProperty("spreadPerMeter").floatValue = 0.08f;
            washerSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // Orbital sander (pad faces local -Y)
            if (player.GetComponentInChildren<OrbitalSander>(true) == null)
            {
                added++;
                var sander = ToolRoot("Orbital Sander", camera, out var sanderModel);
                Part(PrimitiveType.Cylinder, "Pad", sanderModel, new Vector3(0f, -0.03f, 0f), new Vector3(0.13f, 0.008f, 0.13f), Vector3.zero, dark);
                Part(PrimitiveType.Cylinder, "Body", sanderModel, new Vector3(0f, 0.005f, 0f), new Vector3(0.1f, 0.03f, 0.1f), Vector3.zero, yellow);
                Part(PrimitiveType.Sphere, "Knob", sanderModel, new Vector3(0f, 0.05f, 0f), new Vector3(0.07f, 0.05f, 0.07f), Vector3.zero, dark);
                Part(PrimitiveType.Cube, "Handle", sanderModel, new Vector3(0f, 0.03f, -0.08f), new Vector3(0.03f, 0.03f, 0.09f), Vector3.zero, dark);
                var dust = Particles(sanderModel, new Vector3(0f, -0.03f, 0.07f), 0.015f, 1.5f, 50f);
                var dustMain = dust.main;
                dustMain.startColor = new Color(0.55f, 0.27f, 0.1f, 0.9f);
                dustMain.gravityModifier = 1f;
                var sanderTool = sander.AddComponent<OrbitalSander>();
                Configure(sanderTool, "Sander", sanderModel, null);
                var sso = new SerializedObject(sanderTool);
                sso.FindProperty("dust").objectReferenceValue = dust;
                sso.ApplyModifiedPropertiesWithoutUndo();
            }
            return added;
        }

        private static GameObject ToolRoot(string name, Transform camera, out GameObject model)
        {
            var root = new GameObject(name);
            root.transform.SetParent(camera, false);
            root.transform.localPosition = new Vector3(0.2f, -0.2f, 0.35f);

            model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            model.SetActive(false);
            return root;
        }

        private static GameObject Part(PrimitiveType type, string name, GameObject parent, Vector3 pos, Vector3 scale, Vector3 euler, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private static ParticleSystem Particles(GameObject parent, Vector3 pos, float size, float speed, float coneAngle)
        {
            var go = new GameObject("Spray FX");
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.startLifetime = 0.35f;
            main.startSpeed = speed;
            main.startSize = size;
            main.maxParticles = 600;
            main.gravityModifier = 0.4f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.playOnAwake = true;

            var emission = ps.emission;
            emission.rateOverTime = 300f;
            emission.enabled = false;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneAngle;
            shape.radius = 0.005f;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Packages/com.unity.render-pipelines.universal/Runtime/Materials/ParticlesUnlit.mat");
            if (mat != null) renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        private static void Configure(PlayerTool tool, string displayName, GameObject model, ParticleSystem fx)
        {
            var so = new SerializedObject(tool);
            so.FindProperty("displayName").stringValue = displayName;
            so.FindProperty("model").objectReferenceValue = model;
            var fxProp = so.FindProperty("sprayParticles");
            if (fxProp != null) fxProp.objectReferenceValue = fx;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Material GetMaterial(string name, Color color)
        {
            string path = $"Assets/CarExpert/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            mat = new Material(shader);
            mat.SetColor(mat.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", color);
            System.IO.Directory.CreateDirectory("Assets/CarExpert/Materials");
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
