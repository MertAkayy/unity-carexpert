using System.Collections.Generic;
using CarExpert.Core;
using UnityEngine;

namespace CarExpert.Inspection
{
    /// <summary>
    /// Paint inspection data for one body panel (door, hood, fender...). Put it on the panel's
    /// GameObject (the one with the MeshRenderer). For Local Repaint / Body Filler, add child
    /// objects with <see cref="PaintMaskRegion"/> over the affected areas.
    ///
    /// Nothing is rendered or allocated while the UV flashlight is off.
    /// </summary>
    [DisallowMultipleComponent]
    public class PanelPaintInspection : MonoBehaviour
    {
        public const int MaxRegions = 8;

        [Tooltip("Identifier for game logic / reports, e.g. \"door_front_left\".")]
        [SerializeField] private string panelId;
        [SerializeField] private PaintCondition condition = PaintCondition.FactoryPaint;

        [Tooltip("Body Filler + Repaint only: is the whole panel repainted (on), or only the Repaint regions (off)?")]
        [SerializeField] private bool fillerRepaintWholePanel = true;

        [Tooltip("Multiplies this panel's glow (fine-tune per panel).")]
        [Min(0)] [SerializeField] private float intensityMultiplier = 1f;

        [Header("Optional texture masks (UV0, red channel)")]
        [Tooltip("Only useful on meshes with a proper UV unwrap. Atlas-textured low-poly cars should use PaintMaskRegion children instead.")]
        [SerializeField] private Texture2D localRepaintMask;
        [SerializeField] private Texture2D fillerMask;

        [Header("Renderers")]
        [Tooltip("Renderers that make up this panel. Empty = the Renderer on this GameObject.")]
        [SerializeField] private Renderer[] renderers;

        private static readonly int RepaintFullId = Shader.PropertyToID("_RepaintFull");
        private static readonly int RepaintLocalId = Shader.PropertyToID("_RepaintLocal");
        private static readonly int FillerId = Shader.PropertyToID("_Filler");
        private static readonly int RegionCountId = Shader.PropertyToID("_RegionCount");
        private static readonly int RegionsId = Shader.PropertyToID("_Regions");
        private static readonly int RegionParamsId = Shader.PropertyToID("_RegionParams");
        private static readonly int LocalTexId = Shader.PropertyToID("_LocalMaskTex");
        private static readonly int FillerTexId = Shader.PropertyToID("_FillerMaskTex");
        private static readonly int UseLocalTexId = Shader.PropertyToID("_UseLocalTex");
        private static readonly int UseFillerTexId = Shader.PropertyToID("_UseFillerTex");

        private readonly List<PaintMaskRegion> _regions = new();
        private readonly Matrix4x4[] _matrices = new Matrix4x4[MaxRegions];
        private readonly Vector4[] _params = new Vector4[MaxRegions];
        private Renderer[] _activeRenderers;
        private MaterialPropertyBlock[] _blocks;
        private bool _attached;

        public string PanelId { get => panelId; set => panelId = value; }
        public PaintCondition Condition { get => condition; set { condition = value; Reattach(); } }
        public bool FillerRepaintWholePanel { get => fillerRepaintWholePanel; set { fillerRepaintWholePanel = value; Reattach(); } }
        public float IntensityMultiplier { get => intensityMultiplier; set { intensityMultiplier = Mathf.Max(0f, value); Reattach(); } }
        public Texture2D LocalRepaintMask { get => localRepaintMask; set { localRepaintMask = value; Reattach(); } }
        public Texture2D FillerMask { get => fillerMask; set { fillerMask = value; Reattach(); } }

        /// <summary>True if this panel has been repainted or filled (i.e. it glows under UV).</summary>
        public bool IsRepaired => condition != PaintCondition.FactoryPaint;

        private static readonly HashSet<Renderer> Covered = new();
        private static readonly List<PanelPaintInspection> Live = new();

        private void OnEnable() { UVInspection.Register(this); Live.Add(this); }
        private void OnDisable() { UVInspection.Unregister(this); Live.Remove(this); }

        /// <summary>
        /// A film (vinyl wrap) covers this renderer: the paint underneath can't glow under the UV light.
        /// </summary>
        public static void SetCovered(Renderer r, bool covered)
        {
            if (r == null) return;
            if (covered ? !Covered.Add(r) : !Covered.Remove(r)) return;
            var light = UVInspection.ActiveLight;
            if (light == null) return;
            foreach (var p in Live)
                if (p._attached && System.Array.IndexOf(p._activeRenderers, r) >= 0) p.Refresh(light.Settings);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (Application.isPlaying && isActiveAndEnabled) Reattach();
        }
#endif

        // ------------------------------------------------------------------ called by UVInspection

        internal void Attach(UVInspectionSettings settings, Material overlay)
        {
            if (_attached || overlay == null) return;
            if (condition == PaintCondition.FactoryPaint) return; // factory paint: leave the panel untouched

            _activeRenderers = renderers != null && renderers.Length > 0
                ? renderers
                : GetComponents<Renderer>();
            if (_activeRenderers.Length == 0) return;

            CollectRegions();

            if (_blocks == null || _blocks.Length != _activeRenderers.Length)
            {
                _blocks = new MaterialPropertyBlock[_activeRenderers.Length];
                for (int i = 0; i < _blocks.Length; i++) _blocks[i] = new MaterialPropertyBlock();
            }

            FillBlocks(settings);
            for (int i = 0; i < _activeRenderers.Length; i++)
                RendererOverlays.Add(_activeRenderers[i], this, overlay, _blocks[i]);

            _attached = true;
        }

        internal void Detach()
        {
            if (!_attached) return;
            foreach (var r in _activeRenderers) RendererOverlays.Remove(r, this);
            _attached = false;
        }

        /// <summary>Re-sends masks / strengths without re-adding the overlay (no allocations).</summary>
        internal void Refresh(UVInspectionSettings settings)
        {
            if (!_attached) return;
            FillBlocks(settings);
            for (int i = 0; i < _activeRenderers.Length; i++)
                RendererOverlays.RefreshBlocks(_activeRenderers[i], this);
        }

        private void Reattach()
        {
            if (!isActiveAndEnabled) return;
            var light = UVInspection.ActiveLight;
            Detach();
            if (light != null) Attach(light.Settings, UVInspection.Overlay);
        }

        // ------------------------------------------------------------------

        private void CollectRegions()
        {
            _regions.Clear();
            foreach (var region in GetComponentsInChildren<PaintMaskRegion>(true))
            {
                if (region.GetComponentInParent<PanelPaintInspection>(true) != this) continue;
                if (_regions.Count == MaxRegions)
                {
                    Debug.LogWarning($"[CarExpert] '{name}' has more than {MaxRegions} paint mask regions; extra ones are ignored.", this);
                    break;
                }
                _regions.Add(region);
            }
        }

        private void FillBlocks(UVInspectionSettings s)
        {
            bool filler = condition == PaintCondition.BodyFillerAndRepaint;
            float full = condition == PaintCondition.FullRepaint || (filler && fillerRepaintWholePanel) ? s.fullRepaint : 0f;
            float local = condition == PaintCondition.LocalRepaint || (filler && !fillerRepaintWholePanel) ? s.localRepaint : 0f;
            float fill = filler ? s.bodyFiller : 0f;

            for (int r = 0; r < _activeRenderers.Length; r++)
            {
                var block = _blocks[r];
                var rt = _activeRenderers[r].transform;

                int count = 0;
                foreach (var region in _regions)
                {
                    if (region == null || !region.isActiveAndEnabled) continue;
                    _matrices[count] = region.ObjectToRegion(rt);
                    _params[count] = new Vector4((int)region.Kind, (int)region.Shape, region.Softness, 0f);
                    count++;
                }

                float k = intensityMultiplier * (Covered.Contains(_activeRenderers[r]) ? 0f : 1f);
                block.SetFloat(RepaintFullId, full * k);
                block.SetFloat(RepaintLocalId, local * k);
                block.SetFloat(FillerId, fill * k);
                block.SetFloat(RegionCountId, count);
                block.SetMatrixArray(RegionsId, _matrices);   // always full length: array size is fixed on first set
                block.SetVectorArray(RegionParamsId, _params);

                block.SetFloat(UseLocalTexId, localRepaintMask != null ? 1f : 0f);
                if (localRepaintMask != null) block.SetTexture(LocalTexId, localRepaintMask);
                block.SetFloat(UseFillerTexId, fillerMask != null ? 1f : 0f);
                if (fillerMask != null) block.SetTexture(FillerTexId, fillerMask);
            }
        }
    }
}
