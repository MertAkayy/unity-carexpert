using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Core
{
    /// <summary>
    /// Draws an outline around an <see cref="Interactable"/> by layering two shared materials
    /// (stencil mask + outline) on its renderers via <see cref="RendererOverlays"/>. Renderers that
    /// belong to another focusable Interactable (e.g. a door handle inside a door) are left out.
    /// </summary>
    public sealed class Highlighter
    {
        private static Material _maskMaterial;
        private static Material _outlineMaterial;
        private static readonly int CenterId = Shader.PropertyToID("_CenterOS");

        private readonly Interactable _owner;
        private List<Renderer> _renderers;
        private readonly Dictionary<Renderer, MaterialPropertyBlock> _blocks = new();
        private bool _isOn;

        public Highlighter(Interactable owner)
        {
            _owner = owner;
        }

        /// <summary>The shared outline material, e.g. to change color/width at runtime.</summary>
        public static Material OutlineMaterial
        {
            get
            {
                EnsureMaterials();
                return _outlineMaterial;
            }
        }

        private static bool EnsureMaterials()
        {
            if (_maskMaterial != null && _outlineMaterial != null) return true;

            var mask = Resources.Load<Shader>("CarExpertOutlineMask");
            var outline = Resources.Load<Shader>("CarExpertOutline");
            if (mask == null || outline == null)
            {
                Debug.LogWarning("[CarExpert] Outline shaders not found in a Resources folder.");
                return false;
            }

            _maskMaterial = new Material(mask) { name = "CarExpert Outline Mask (Runtime)" };
            _outlineMaterial = new Material(outline) { name = "CarExpert Outline (Runtime)" };
            return true;
        }

        public void Set(bool on)
        {
            if (on == _isOn) return;
            _isOn = on;
            if (!EnsureMaterials()) return;

            CollectRenderers();
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                if (on)
                {
                    if (!_blocks.TryGetValue(r, out var block))
                    {
                        block = new MaterialPropertyBlock();
                        block.SetVector(CenterId, LocalCenter(r));
                        _blocks[r] = block;
                    }
                    RendererOverlays.Add(r, this, _maskMaterial);
                    RendererOverlays.Add(r, this, _outlineMaterial, block);
                }
                else
                {
                    RendererOverlays.Remove(r, this);
                }
            }
        }

        private static Vector3 LocalCenter(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null) return smr.sharedMesh.bounds.center;
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) return mf.sharedMesh.bounds.center;
            return r.transform.InverseTransformPoint(r.bounds.center);
        }

        private void CollectRenderers()
        {
            if (_renderers != null) return;

            _renderers = new List<Renderer>();
            foreach (var r in _owner.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (Interactable.FindFocusable(r.transform) == _owner)
                    _renderers.Add(r);
            }
        }
    }
}
