using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Core
{
    /// <summary>
    /// Draws an outline around an <see cref="Interactable"/> by temporarily appending two materials
    /// (stencil mask + outline) to its renderers. Renderers that belong to another focusable
    /// Interactable (e.g. a door handle inside a door) are left out, so only the target is outlined.
    /// </summary>
    public sealed class Highlighter
    {
        private static Material _maskMaterial;
        private static Material _outlineMaterial;
        private static readonly int CenterId = Shader.PropertyToID("_CenterOS");

        private readonly Interactable _owner;
        private readonly Dictionary<Renderer, Material[]> _originalMaterials = new();
        private List<Renderer> _renderers;
        private MaterialPropertyBlock _block;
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

            if (on)
            {
                CollectRenderers();
                _block ??= new MaterialPropertyBlock();
                _originalMaterials.Clear();

                foreach (var r in _renderers)
                {
                    if (r == null) continue;
                    var original = r.sharedMaterials;
                    _originalMaterials[r] = original;

                    var mats = new Material[original.Length + 2];
                    original.CopyTo(mats, 0);
                    mats[^2] = _maskMaterial;
                    mats[^1] = _outlineMaterial;
                    r.sharedMaterials = mats;

                    _block.Clear();
                    _block.SetVector(CenterId, LocalCenter(r));
                    r.SetPropertyBlock(_block, mats.Length - 1);
                }
            }
            else
            {
                foreach (var pair in _originalMaterials)
                {
                    if (pair.Key == null) continue;
                    pair.Key.sharedMaterials = pair.Value;
                }
                _originalMaterials.Clear();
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
