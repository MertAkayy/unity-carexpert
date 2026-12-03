using CarExpert.Player;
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
            if (player.GetComponentInChildren<PlayerTool>(true) != null)
            {
                EditorUtility.DisplayDialog("CarExpert", "The player already has tools.", "OK");
                return;
            }
            CreateTools(player.gameObject, cam.transform);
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

        // ------------------------------------------------------------------ builders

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
            car.AddComponent<CarSurface>(); // scene-only override: the UV demo sedan stays clean
            return car;
        }

        /// <summary>Adds a toolbelt to the player and a paint gun + pressure washer under the camera.</summary>
        public static void CreateTools(GameObject player, Transform camera)
        {
            if (player.GetComponent<PlayerToolbelt>() == null) player.AddComponent<PlayerToolbelt>();

            var dark = GetMaterial("Demo_ToolDark", new Color(0.08f, 0.08f, 0.09f));
            var orange = GetMaterial("Demo_ToolOrange", new Color(0.9f, 0.4f, 0.05f));
            var yellow = GetMaterial("Demo_ToolYellow", new Color(0.95f, 0.75f, 0.1f));

            // Paint gun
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

            // Pressure washer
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
