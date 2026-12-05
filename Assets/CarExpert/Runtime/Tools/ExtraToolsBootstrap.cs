using UnityEngine;
using UnityEngine.SceneManagement;

namespace CarExpert.Tools
{
    /// <summary>
    /// Gives every player with a toolbelt the customisation tools at runtime (no scene changes needed):
    /// Vinyl Wrap, Heat Gun, Window Tint and the wall Paint Brush, after the tools already in the scene.
    /// Their models are built from simple primitives.
    /// </summary>
    public static class ExtraToolsBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            AddToPlayers();
        }

        private static void OnSceneLoaded(Scene s, LoadSceneMode m) => AddToPlayers();

        private static void AddToPlayers()
        {
            foreach (var belt in Object.FindObjectsByType<PlayerToolbelt>(FindObjectsSortMode.None))
            {
                var cam = belt.GetComponentInChildren<Camera>(true);
                if (cam == null) continue;
                bool added = false;
                if (belt.GetComponentInChildren<VinylWrapTool>(true) == null) { CreateWrapTool(cam.transform); added = true; }
                if (belt.GetComponentInChildren<HeatGun>(true) == null) { CreateHeatGun(cam.transform); added = true; }
                if (belt.GetComponentInChildren<WindowTintTool>(true) == null) { CreateTintTool(cam.transform); added = true; }
                if (belt.GetComponentInChildren<PaintBrushTool>(true) == null) { CreateBrush(cam.transform); added = true; }
                if (added) belt.Refresh();
            }
        }

        private static void CreateWrapTool(Transform cam)
        {
            var root = Root("Vinyl Wrap", cam, out var model);
            var roll = Part(PrimitiveType.Cylinder, "Roll", model, new Vector3(0f, 0f, 0.05f), new Vector3(0.07f, 0.11f, 0.07f), new Vector3(0f, 0f, 90f), Mat(new Color(0.1f, 0.1f, 0.1f)));
            Part(PrimitiveType.Cylinder, "Core", model, new Vector3(0f, 0f, 0.05f), new Vector3(0.025f, 0.125f, 0.025f), new Vector3(0f, 0f, 90f), Mat(new Color(0.75f, 0.68f, 0.5f)));
            Part(PrimitiveType.Cube, "Squeegee", model, new Vector3(0f, -0.06f, 0.0f), new Vector3(0.09f, 0.05f, 0.006f), new Vector3(20f, 0f, 0f), Mat(new Color(0.1f, 0.45f, 0.9f)));
            var tool = root.AddComponent<VinylWrapTool>();
            tool.Setup("Vinyl Wrap", model);
            tool.SetRoll(roll.GetComponent<Renderer>());
        }

        private static void CreateHeatGun(Transform cam)
        {
            var root = Root("Heat Gun", cam, out var model);
            var body = Mat(new Color(0.85f, 0.2f, 0.1f));
            var dark = Mat(new Color(0.08f, 0.08f, 0.09f));
            Part(PrimitiveType.Cylinder, "Barrel", model, new Vector3(0f, 0f, 0.05f), new Vector3(0.05f, 0.09f, 0.05f), new Vector3(90f, 0f, 0f), body);
            Part(PrimitiveType.Cylinder, "Nozzle", model, new Vector3(0f, 0f, 0.155f), new Vector3(0.032f, 0.025f, 0.032f), new Vector3(90f, 0f, 0f), Mat(new Color(0.6f, 0.6f, 0.62f)));
            Part(PrimitiveType.Cube, "Grip", model, new Vector3(0f, -0.065f, -0.0f), new Vector3(0.035f, 0.1f, 0.04f), new Vector3(15f, 0f, 0f), dark);
            var tool = root.AddComponent<HeatGun>();
            tool.Setup("Heat Gun", model);
        }

        private static void CreateTintTool(Transform cam)
        {
            var root = Root("Window Tint", cam, out var model);
            var sheet = Part(PrimitiveType.Cube, "Film Sheet", model, new Vector3(0f, 0.01f, 0.05f), new Vector3(0.16f, 0.11f, 0.003f), new Vector3(-10f, 0f, 0f), Mat(new Color(0.15f, 0.15f, 0.17f)));
            Part(PrimitiveType.Cube, "Squeegee", model, new Vector3(0f, -0.06f, 0.02f), new Vector3(0.1f, 0.045f, 0.008f), new Vector3(20f, 0f, 0f), Mat(new Color(0.95f, 0.75f, 0.1f)));
            var tool = root.AddComponent<WindowTintTool>();
            tool.Setup("Window Tint", model);
            tool.SetSheet(sheet.GetComponent<Renderer>());
        }

        private static void CreateBrush(Transform cam)
        {
            var root = Root("Paint Brush", cam, out var model);
            // a wide wall brush (about as wide as the strokes it leaves)
            Part(PrimitiveType.Cylinder, "Handle", model, new Vector3(0f, -0.09f, -0.03f), new Vector3(0.03f, 0.08f, 0.03f), new Vector3(-25f, 0f, 0f), Mat(new Color(0.55f, 0.36f, 0.2f)));
            Part(PrimitiveType.Cube, "Ferrule", model, new Vector3(0f, 0.0f, 0.012f), new Vector3(0.17f, 0.045f, 0.03f), new Vector3(-25f, 0f, 0f), Mat(new Color(0.72f, 0.72f, 0.74f)));
            var bristles = Part(PrimitiveType.Cube, "Bristles", model, new Vector3(0f, 0.045f, 0.033f), new Vector3(0.165f, 0.06f, 0.024f), new Vector3(-25f, 0f, 0f), Mat(Color.white));
            var tool = root.AddComponent<PaintBrushTool>();
            tool.Setup("Paint Brush", model);
            tool.SetBristles(bristles.GetComponent<Renderer>());
        }

        private static GameObject Root(string name, Transform cam, out GameObject model)
        {
            var root = new GameObject(name);
            root.transform.SetParent(cam, false);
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
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.transform.localRotation = Quaternion.Euler(euler);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private static Material Mat(Color c)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = new Material(shader) { name = "Tool (Runtime)" };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            m.color = c;
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.4f);
            return m;
        }
    }
}
