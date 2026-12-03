using System.Linq;
using CarExpert.Core;
using CarExpert.Vehicle;
using UnityEditor;
using UnityEngine;

namespace CarExpert.Editor
{
    /// <summary>
    /// Tools > CarExpert > Create Sedan Prefab
    /// Makes a clean copy of "SM_Veh_Sedan_Preset_05 1" for the new system:
    ///  - strips every script that isn't part of CarExpert (old Vehicle/Issue/Glass scripts etc.)
    ///  - adds VehicleHingedPart to the 4 doors, the hood (bonnet) and the trunk (boot)
    ///  - adds VehicleWindow to the 4 door glasses, using your existing *EndPosition markers
    /// The original prefab is NOT modified. Output: Assets/CarExpert/Vehicles/CarExpert_Sedan.prefab
    /// </summary>
    public static class SedanPrefabBuilder
    {
        public const string SourcePath = "Assets/Vehicles/SM_Veh_Sedan_Preset_05 1.prefab";
        public const string OutputPath = "Assets/CarExpert/Vehicles/CarExpert_Sedan.prefab";

        // Model space: +Z = front of the car, -X = left (driver) side.
        private const float DoorAngle = 68f;
        private const float HoodAngle = -60f;   // front edge lifts
        private const float TrunkAngle = 70f;   // rear edge lifts

        private struct DoorSpec
        {
            public string Door, Glass, LoweredMarker, Label;
            public bool Left;
        }

        private static readonly DoorSpec[] Doors =
        {
            new() { Label = "Front Left",  Left = true,  Door = "SM_Veh_Sedan_01_Door_LF", Glass = "SM_Veh_Sedan_01_Door_LF_Glass",   LoweredMarker = "LF_DoorGlassEndPosition" },
            new() { Label = "Rear Left",   Left = true,  Door = "SM_Veh_Sedan_01_Door_LR", Glass = "SM_Veh_Sedan_01_Door_LR_Glass_1", LoweredMarker = "LR_DoorEndPosition" },
            new() { Label = "Front Right", Left = false, Door = "SM_Veh_Sedan_01_Door_RF", Glass = "SM_Veh_Sedan_01_Door_RF_Glass",   LoweredMarker = "RF_Door_Glass_Closed_Position" },
            new() { Label = "Rear Right",  Left = false, Door = "SM_Veh_Sedan_01_Door_RR", Glass = "SM_Veh_Sedan_01_Door_RR_Glass_1", LoweredMarker = "RR_DoorEndPosition" },
        };

        [MenuItem("Tools/CarExpert/Create Sedan Prefab")]
        public static void CreateFromMenu()
        {
            var prefab = Create();
            if (prefab != null)
            {
                EditorGUIUtility.PingObject(prefab);
                Selection.activeObject = prefab;
            }
        }

        public static GameObject Create()
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
            if (source == null)
            {
                EditorUtility.DisplayDialog("CarExpert", $"Source car not found:\n{SourcePath}", "OK");
                return null;
            }

            var car = Object.Instantiate(source);
            car.name = "CarExpert_Sedan";
            try
            {
                car.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                StripLegacyScripts(car);

                var audio = car.GetComponent<AudioSource>();
                if (audio == null) audio = car.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 1f;

                foreach (var spec in Doors)
                    SetupDoor(car.transform, spec, audio);

                SetupHinged(car.transform, "SM_Veh_Sedan_01_Bonnet_01", "Hood", Vector3.right, HoodAngle, audio);
                SetupHinged(car.transform, "SM_Veh_Sedan_01_Boot", "Trunk", Vector3.right, TrunkAngle, audio);

                // UV paint inspection demo: factory hood, local repaint FL door, full repaint FR fender,
                // body filler + repaint RL door.
                UVInspectionTools.ApplyDemoPaintConditions(car.transform);

                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(OutputPath));
                var prefab = PrefabUtility.SaveAsPrefabAsset(car, OutputPath, out bool ok);
                if (!ok) Debug.LogError($"[CarExpert] Failed to save {OutputPath}");
                else Debug.Log($"[CarExpert] Sedan prefab created: {OutputPath}", prefab);
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(car);
            }
        }

        // ------------------------------------------------------------------

        private static void StripLegacyScripts(GameObject car)
        {
            var ours = typeof(Interactable).Assembly;
            int removed = 0;

            // Remove repeatedly: a script can block removal of another via [RequireComponent].
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (var mb in car.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null || mb.GetType().Assembly == ours) continue;
                    Object.DestroyImmediate(mb);
                    removed++;
                }
            }
            foreach (var t in car.GetComponentsInChildren<Transform>(true))
                removed += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);

            Debug.Log($"[CarExpert] Removed {removed} legacy script components from the sedan copy.");
        }

        private static void SetupDoor(Transform car, DoorSpec spec, AudioSource audio)
        {
            var door = SetupHinged(car, spec.Door, $"{spec.Label} Door", Vector3.up,
                spec.Left ? DoorAngle : -DoorAngle, audio);
            if (door == null) return;

            var glass = Find(door.transform, spec.Glass);
            if (glass == null)
            {
                Debug.LogWarning($"[CarExpert] Glass '{spec.Glass}' not found under {spec.Door}");
                return;
            }

            EnsureCollider(glass.gameObject);
            var window = glass.gameObject.AddComponent<VehicleWindow>();
            window.DisplayName = $"{spec.Label} Window";
            SetObject(window, "audioSource", audio);

            // The window is operated from the door handle (a lowered glass hides inside the door).
            var handle = Find(door.transform, spec.Door + "_Handle");
            if (handle != null)
            {
                EnsureCollider(handle.gameObject);
                var sw = handle.gameObject.AddComponent<VehiclePartSwitch>();
                sw.DisplayName = $"{spec.Label} Window Switch";
                sw.Target = window;
                window.Focusable = false; // aiming at the glass now targets the door
            }
            else
            {
                Debug.LogWarning($"[CarExpert] Handle '{spec.Door}_Handle' not found; window stays directly interactable.");
            }

            var marker = Find(door.transform, spec.LoweredMarker);
            if (marker != null)
            {
                // Markers are just poses; some had a copy of the glass mesh on them. Make them invisible/non-solid.
                foreach (var c in marker.GetComponents<Collider>()) Object.DestroyImmediate(c);
                foreach (var r in marker.GetComponents<Renderer>()) Object.DestroyImmediate(r);
                foreach (var f in marker.GetComponents<MeshFilter>()) Object.DestroyImmediate(f);
                window.LoweredPose = marker;
            }
            else
            {
                window.LowerDirection = Vector3.down;
                window.TravelDistance = 0.42f;
            }
        }

        private static VehicleHingedPart SetupHinged(Transform car, string objectName, string label,
            Vector3 axis, float angle, AudioSource audio)
        {
            var t = Find(car, objectName);
            if (t == null)
            {
                Debug.LogWarning($"[CarExpert] '{objectName}' not found in sedan");
                return null;
            }

            EnsureCollider(t.gameObject);
            var part = t.gameObject.AddComponent<VehicleHingedPart>();
            part.DisplayName = label;
            part.HingeAxis = axis;
            part.OpenAngle = angle;
            SetObject(part, "audioSource", audio);
            return part;
        }

        private static void EnsureCollider(GameObject go)
        {
            if (go.GetComponent<Collider>() != null) return;
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                go.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
        }

        private static Transform Find(Transform root, string name) =>
            root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        private static void SetObject(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) return;
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
