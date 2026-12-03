using CarExpert.Player;
using CarExpert.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace CarExpert.Editor
{
    /// <summary>
    /// Tools > CarExpert > Build Demo Scene
    /// Creates a playable scene with a first-person player and a placeholder box car whose
    /// doors, windows, trunk and hood can be opened. Swap the boxes for your real car model later.
    /// </summary>
    public static class DemoSceneBuilder
    {
        private const string Root = "Assets/CarExpert";
        private const string ScenePath = Root + "/Scenes/CarExpertDemo.unity";
        private const string MaterialFolder = Root + "/Materials";

        [MenuItem("Tools/CarExpert/Build Demo Scene")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var defaultCamera = Camera.main;
            if (defaultCamera != null) Object.DestroyImmediate(defaultCamera.gameObject);

            var paint = GetMaterial("Demo_Paint", new Color(0.65f, 0.08f, 0.08f), 0.7f);
            var trim = GetMaterial("Demo_Trim", new Color(0.12f, 0.12f, 0.12f), 0.3f);
            var glass = GetMaterial("Demo_Glass", new Color(0.35f, 0.5f, 0.6f), 0.95f);
            var tyre = GetMaterial("Demo_Tyre", new Color(0.05f, 0.05f, 0.05f), 0.1f);
            var ground = GetMaterial("Demo_Ground", new Color(0.45f, 0.45f, 0.47f), 0.15f);

            // Ground
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Ground";
            floor.transform.localScale = new Vector3(4f, 1f, 4f);
            floor.GetComponent<Renderer>().sharedMaterial = ground;

            BuildPlayer(new Vector3(-2.5f, 0.05f, -3.5f), Quaternion.Euler(0f, 35f, 0f));
            // Use the real sedan if available (creates the clean prefab on first run), else the box car.
            var sedan = AssetDatabase.LoadAssetAtPath<GameObject>(SedanPrefabBuilder.OutputPath);
            if (sedan == null && AssetDatabase.LoadAssetAtPath<GameObject>(SedanPrefabBuilder.SourcePath) != null)
                sedan = SedanPrefabBuilder.Create();

            if (sedan != null)
            {
                var car = (GameObject)PrefabUtility.InstantiatePrefab(sedan);
                car.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                WashPaintTools.AddCarSurface(car, 0f); // clean, but paintable

                // Second sedan (starts dirty) for the paint gun and washer.
                WashPaintTools.CreateTestSedan();
                // Third, clean sedan with a rusty door for sand -> bare metal -> paint.
                WashPaintTools.CreateRustTestSedan();
            }
            else
            {
                BuildCar(paint, trim, glass, tyre);
            }

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[CarExpert] Demo scene saved to {ScenePath}. Press Play: WASD move, mouse look, E interact, F UV light, 1-3 tools.");
        }

        // ------------------------------------------------------------------ Player

        private static void BuildPlayer(Vector3 position, Quaternion rotation)
        {
            var player = new GameObject("Player");
            player.transform.SetPositionAndRotation(position, rotation);

            var cc = player.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.3f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.stepOffset = 0.3f;

            var pivot = new GameObject("CameraPivot").transform;
            pivot.SetParent(player.transform, false);
            pivot.localPosition = new Vector3(0f, 1.68f, 0f);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.SetParent(pivot, false);
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.fieldOfView = 70f;
            camGo.AddComponent<AudioListener>();

            var fpc = player.AddComponent<FirstPersonController>();
            SetField(fpc, "cameraPivot", pivot);

            var interactor = player.AddComponent<PlayerInteractor>();
            SetField(interactor, "viewCamera", cam);

            // Hand-held UV flashlight (F) for paint inspection.
            UVInspectionTools.CreateUVFlashlight(camGo.transform);

            // Paint gun + pressure washer, switched with the number keys.
            WashPaintTools.CreateTools(player, camGo.transform);
        }

        // ------------------------------------------------------------------ Car
        // Rough sedan: 1.8 m wide, 4.4 m long. +Z is the front of the car, X- is the driver (left) side.

        private static void BuildCar(Material paint, Material trim, Material glass, Material tyre)
        {
            var car = new GameObject("DemoCar").transform;
            var audio = car.gameObject.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;

            Box("Body", car, new Vector3(0f, 0.65f, 0f), new Vector3(1.8f, 0.6f, 4.4f), paint);
            Box("Cabin", car, new Vector3(0f, 1.2f, -0.2f), new Vector3(1.6f, 0.5f, 2.2f), glass);
            Box("Roof", car, new Vector3(0f, 1.47f, -0.2f), new Vector3(1.62f, 0.05f, 2.0f), paint);

            foreach (var (x, z) in new[] { (-0.85f, 1.35f), (0.85f, 1.35f), (-0.85f, -1.35f), (0.85f, -1.35f) })
            {
                var wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = "Wheel";
                wheel.transform.SetParent(car, false);
                wheel.transform.localPosition = new Vector3(x, 0.35f, z);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wheel.transform.localScale = new Vector3(0.7f, 0.12f, 0.7f);
                wheel.GetComponent<Renderer>().sharedMaterial = tyre;
            }

            // Doors: hinge on the front edge, panel extends backwards (-Z).
            Door("Front Left Door", car, new Vector3(-0.92f, 0.65f, 0.9f), left: true, paint, glass, audio);
            Door("Rear Left Door", car, new Vector3(-0.92f, 0.65f, -0.15f), left: true, paint, glass, audio);
            Door("Front Right Door", car, new Vector3(0.92f, 0.65f, 0.9f), left: false, paint, glass, audio);
            Door("Rear Right Door", car, new Vector3(0.92f, 0.65f, -0.15f), left: false, paint, glass, audio);

            // Trunk: hinge at the cabin end, lid extends backwards, rear edge lifts.
            var trunk = Hinge("Trunk", car, new Vector3(0f, 0.95f, -1.3f), Vector3.right, 75f, audio);
            Box("TrunkLid", trunk.transform, new Vector3(0f, 0.03f, -0.45f), new Vector3(1.75f, 0.06f, 0.9f), paint);

            // Hood: hinge at the windshield, lid extends forwards, front edge lifts.
            var hood = Hinge("Hood", car, new Vector3(0f, 0.95f, 0.9f), Vector3.right, -60f, audio);
            Box("HoodLid", hood.transform, new Vector3(0f, 0.03f, 0.65f), new Vector3(1.75f, 0.06f, 1.3f), paint);
        }

        private static void Door(string name, Transform car, Vector3 hingePos, bool left,
            Material paint, Material glass, AudioSource audio)
        {
            float side = left ? -1f : 1f;
            var door = Hinge(name, car, hingePos, Vector3.up, left ? 70f : -70f, audio);

            Box("Panel", door.transform, new Vector3(0f, 0f, -0.52f), new Vector3(0.08f, 0.6f, 1.0f), paint);
            var handle = Box("Handle", door.transform, new Vector3(0.045f * side, 0.15f, -0.85f), new Vector3(0.03f, 0.04f, 0.15f), null);

            // Glass sits above the panel. It's driven from the handle, so it isn't aimed at directly.
            var glassGo = Box($"{name} Window", door.transform, new Vector3(0f, 0.53f, -0.52f),
                new Vector3(0.03f, 0.45f, 0.92f), glass);
            var window = glassGo.AddComponent<VehicleWindow>();
            window.DisplayName = name.Replace("Door", "Window");
            window.TravelDistance = 0.48f;
            window.LowerDirection = Vector3.down;
            window.Focusable = false;
            SetField(window, "audioSource", audio);

            var sw = handle.AddComponent<VehiclePartSwitch>();
            sw.DisplayName = $"{window.DisplayName} Switch";
            sw.Target = window;
        }

        private static VehicleHingedPart Hinge(string name, Transform parent, Vector3 localPos,
            Vector3 axis, float angle, AudioSource audio)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var part = go.AddComponent<VehicleHingedPart>();
            part.DisplayName = name;
            part.HingeAxis = axis;
            part.OpenAngle = angle;
            SetField(part, "audioSource", audio);
            return part;
        }

        private static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        // ------------------------------------------------------------------ Helpers

        private static Material GetMaterial(string name, Color color, float smoothness)
        {
            string path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;

            var shader = GraphicsSettings.currentRenderPipeline != null
                ? Shader.Find("Universal Render Pipeline/Lit")
                : Shader.Find("Standard");
            mat = new Material(shader);
            mat.SetColor(mat.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", color);
            mat.SetFloat(mat.HasProperty("_Smoothness") ? "_Smoothness" : "_Glossiness", smoothness);

            System.IO.Directory.CreateDirectory(MaterialFolder);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static void SetField(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null)
            {
                Debug.LogWarning($"[CarExpert] Field '{field}' not found on {target.GetType().Name}");
                return;
            }
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
