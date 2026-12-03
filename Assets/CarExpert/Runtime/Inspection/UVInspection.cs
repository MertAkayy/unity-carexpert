using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Inspection
{
    /// <summary>
    /// Connects UV flashlights with paint panels. While a UV flashlight is on, every registered
    /// non-factory panel gets the shared fluorescence overlay; when it turns off the overlay is
    /// removed and panels render exactly as before.
    /// </summary>
    public static class UVInspection
    {
        private const string ShaderResource = "CarExpertUVFluorescence";

        private static readonly List<PanelPaintInspection> Panels = new();
        private static Material _overlay;

        public static UVFlashlight ActiveLight { get; private set; }
        public static IReadOnlyList<PanelPaintInspection> RegisteredPanels => Panels;

        internal static Material Overlay
        {
            get
            {
                if (_overlay != null) return _overlay;
                var shader = Resources.Load<Shader>(ShaderResource);
                if (shader == null)
                {
                    Debug.LogWarning($"[CarExpert] UV shader '{ShaderResource}' not found in a Resources folder.");
                    return null;
                }
                _overlay = new Material(shader) { name = "CarExpert UV Fluorescence (Runtime)" };
                return _overlay;
            }
        }

        internal static void Register(PanelPaintInspection panel)
        {
            if (Panels.Contains(panel)) return;
            Panels.Add(panel);
            if (ActiveLight != null) panel.Attach(ActiveLight.Settings, Overlay);
        }

        internal static void Unregister(PanelPaintInspection panel)
        {
            panel.Detach();
            Panels.Remove(panel);
        }

        internal static void SetActiveLight(UVFlashlight light)
        {
            if (ActiveLight == light) return;
            ActiveLight = light;

            var overlay = light != null ? Overlay : null;
            foreach (var p in Panels)
            {
                p.Detach();
                if (light != null && overlay != null) p.Attach(light.Settings, overlay);
            }
        }

        /// <summary>Re-sends panel data to the GPU (after changing conditions, masks or settings).</summary>
        public static void RefreshAll()
        {
            if (ActiveLight == null) return;
            foreach (var p in Panels) p.Refresh(ActiveLight.Settings);
        }
    }
}
