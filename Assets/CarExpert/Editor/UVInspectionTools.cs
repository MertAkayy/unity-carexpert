using System.Linq;
using CarExpert.Inspection;
using CarExpert.Player;
using UnityEditor;
using UnityEngine;

namespace CarExpert.Editor
{
    /// <summary>
    /// Editor helpers for the UV paint inspection feature:
    ///  - Tools > CarExpert > UV Inspection > Add UV Flashlight To Player
    ///  - Tools > CarExpert > UV Inspection > Apply Demo Paint Conditions (Selected Sedan)
    ///  - GameObject menu entries to add mask regions to the selected panel
    /// </summary>
    public static class UVInspectionTools
    {
        // ------------------------------------------------------------------ Flashlight

        [MenuItem("Tools/CarExpert/UV Inspection/Add UV Flashlight To Player")]
        private static void AddFlashlightMenu()
        {
            var player = Object.FindFirstObjectByType<FirstPersonController>();
            var cam = player != null ? player.GetComponentInChildren<Camera>() : Camera.main;
            if (cam == null)
            {
                EditorUtility.DisplayDialog("CarExpert", "No player camera found in the open scene.", "OK");
                return;
            }
            if (cam.GetComponentInChildren<UVFlashlight>(true) != null)
            {
                EditorUtility.DisplayDialog("CarExpert", "The player already has a UV flashlight.", "OK");
                return;
            }
            var light = CreateUVFlashlight(cam.transform);
            Undo.RegisterCreatedObjectUndo(light.gameObject, "Add UV Flashlight");
            Selection.activeObject = light.gameObject;
        }

        /// <summary>Creates a hand-held UV flashlight (simple model + violet spot light) under the camera.</summary>
        public static UVFlashlight CreateUVFlashlight(Transform camera)
        {
            var root = new GameObject("UV Flashlight");
            root.transform.SetParent(camera, false);
            root.transform.localPosition = new Vector3(0.22f, -0.2f, 0.35f);
            root.transform.localRotation = Quaternion.identity;

            // Body: a short cylinder pointing forward (visual only, no collider so it never blocks rays).
            var body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            body.name = "Body";
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            body.transform.localScale = new Vector3(0.035f, 0.09f, 0.035f);
            var bodyRenderer = body.GetComponent<Renderer>();
            bodyRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bodyRenderer.sharedMaterial = GetFlashlightMaterial();

            // Beam
            var beamGo = new GameObject("UV Beam");
            beamGo.transform.SetParent(root.transform, false);
            beamGo.transform.localPosition = new Vector3(0f, 0f, 0.1f);
            var light = beamGo.AddComponent<Light>();
            light.type = LightType.Spot;
            light.color = new Color(0.45f, 0.2f, 1f);
            light.intensity = 3f;
            light.range = 4f;
            light.spotAngle = 38f;
            light.innerSpotAngle = 22f;
            light.shadows = LightShadows.None;
            light.enabled = false;

            var uv = root.AddComponent<UVFlashlight>();
            var so = new SerializedObject(uv);
            so.FindProperty("beam").objectReferenceValue = light;
            so.ApplyModifiedPropertiesWithoutUndo();
            return uv;
        }

        private static Material GetFlashlightMaterial()
        {
            const string path = "Assets/CarExpert/Materials/Demo_Flashlight.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            mat = new Material(shader);
            mat.SetColor(mat.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", new Color(0.08f, 0.08f, 0.09f));
            System.IO.Directory.CreateDirectory("Assets/CarExpert/Materials");
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // ------------------------------------------------------------------ Demo paint conditions

        [MenuItem("Tools/CarExpert/UV Inspection/Apply Demo Paint Conditions (Selected Sedan)")]
        private static void ApplyDemoMenu()
        {
            var go = Selection.activeGameObject;
            if (go == null)
            {
                EditorUtility.DisplayDialog("CarExpert", "Select the sedan (scene object or prefab root) first.", "OK");
                return;
            }
            Undo.RegisterFullObjectHierarchyUndo(go, "Apply Demo Paint Conditions");
            ApplyDemoPaintConditions(go.transform);
            EditorUtility.SetDirty(go);
        }

        /// <summary>
        /// Demo setup for SM_Veh_Sedan_01 (Polygon Street Racer):
        /// Hood = Factory, Front Left Door = Local Repaint, Front Right Fender = Full Repaint,
        /// Rear Left Door = Body Filler + Repaint. Every other body panel = Factory.
        /// </summary>
        public static void ApplyDemoPaintConditions(Transform car)
        {
            // Factory panels (explicit, so they appear in data / reports).
            foreach (var (obj, id) in new[]
                     {
                         ("SM_Veh_Sedan_01_Door_RF", "door_front_right"),
                         ("SM_Veh_Sedan_01_Door_RR", "door_rear_right"),
                         ("SM_Veh_Sedan_01_FL_Fender", "fender_front_left"),
                         ("SM_Veh_Sedan_01_RL_Fender", "fender_rear_left"),
                         ("SM_Veh_Sedan_01_RR_Fender", "fender_rear_right"),
                         ("SM_Veh_Sedan_01_Boot", "trunk"),
                         ("SM_Veh_Sedan_01_Hood", "roof"),
                     })
                Panel(car, obj, id, PaintCondition.FactoryPaint);

            // A. Factory paint
            Panel(car, "SM_Veh_Sedan_01_Bonnet_01", "hood", PaintCondition.FactoryPaint);

            // B. Local repaint: a patch in the lower-middle of the front left door.
            var fl = Panel(car, "SM_Veh_Sedan_01_Door_LF", "door_front_left", PaintCondition.LocalRepaint);
            if (fl != null)
                Region(fl.transform, "UV_LocalRepaint", PaintMaskKind.Repaint, PaintMaskShape.Ellipsoid,
                    new Vector3(0.1f, -0.05f, -0.55f), new Vector3(0.7f, 0.42f, 0.55f), 0.45f);

            // C. Full repaint: the whole front right fender.
            Panel(car, "SM_Veh_Sedan_01_FR_Fender", "fender_front_right", PaintCondition.FullRepaint);

            // D. Body filler + repaint: door repainted, with a filler patch (dent repair) in the lower middle.
            var rl = Panel(car, "SM_Veh_Sedan_01_Door_LR", "door_rear_left", PaintCondition.BodyFillerAndRepaint);
            if (rl != null)
                Region(rl.transform, "UV_BodyFiller", PaintMaskKind.BodyFiller, PaintMaskShape.Ellipsoid,
                    new Vector3(0.1f, -0.12f, -0.42f), new Vector3(0.7f, 0.24f, 0.3f), 0.5f);
        }

        private static PanelPaintInspection Panel(Transform car, string objectName, string id, PaintCondition condition)
        {
            var t = car.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == objectName);
            if (t == null)
            {
                Debug.LogWarning($"[CarExpert] Panel '{objectName}' not found.");
                return null;
            }
            if (t.GetComponent<Renderer>() == null)
            {
                Debug.LogWarning($"[CarExpert] Panel '{objectName}' has no Renderer.");
                return null;
            }

            var panel = t.GetComponent<PanelPaintInspection>();
            if (panel == null) panel = t.gameObject.AddComponent<PanelPaintInspection>();
            panel.PanelId = id;
            panel.Condition = condition;

            // Remove old demo regions so re-applying doesn't stack them.
            foreach (var r in t.GetComponentsInChildren<PaintMaskRegion>(true))
                if (r.name.StartsWith("UV_")) Object.DestroyImmediate(r.gameObject);
            return panel;
        }

        private static void Region(Transform panel, string name, PaintMaskKind kind, PaintMaskShape shape,
            Vector3 localPos, Vector3 size, float softness)
        {
            var go = new GameObject(name);
            go.transform.SetParent(panel, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            var region = go.AddComponent<PaintMaskRegion>();
            region.Kind = kind;
            region.Shape = shape;
            region.Softness = softness;
        }

        // ------------------------------------------------------------------ Authoring helpers

        [MenuItem("GameObject/CarExpert/Add Repaint Mask Region", false, 20)]
        private static void AddRepaintRegion() => AddRegionToSelection(PaintMaskKind.Repaint);

        [MenuItem("GameObject/CarExpert/Add Body Filler Mask Region", false, 21)]
        private static void AddFillerRegion() => AddRegionToSelection(PaintMaskKind.BodyFiller);

        private static void AddRegionToSelection(PaintMaskKind kind)
        {
            var sel = Selection.activeTransform;
            var panel = sel != null ? sel.GetComponentInParent<PanelPaintInspection>(true) : null;
            if (panel == null)
            {
                EditorUtility.DisplayDialog("CarExpert", "Select a panel that has a PanelPaintInspection component.", "OK");
                return;
            }

            var go = new GameObject(kind == PaintMaskKind.BodyFiller ? "BodyFiller Region" : "Repaint Region");
            Undo.RegisterCreatedObjectUndo(go, "Add Paint Mask Region");
            go.transform.SetParent(panel.transform, false);
            var bounds = panel.GetComponent<Renderer>() != null ? panel.GetComponent<Renderer>().bounds : new Bounds(panel.transform.position, Vector3.one * 0.3f);
            go.transform.position = bounds.center;
            go.transform.localScale = Vector3.one * 0.3f;
            var region = go.AddComponent<PaintMaskRegion>();
            region.Kind = kind;
            Selection.activeGameObject = go;
        }
    }
}
