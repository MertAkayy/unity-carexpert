using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Core
{
    /// <summary>
    /// Draws an outline around an <see cref="Interactable"/> by layering two shared materials
    /// (stencil mask + outline) on its renderers via <see cref="RendererOverlays"/>. Renderers that
    /// belong to another focusable Interactable (e.g. a door handle inside a door) are left out.
    /// An extra material slot only draws a mesh's last part (submesh), so with OutlineAllParts a mesh with several parts (a sofa
    /// with three materials) gets two hidden copies instead, mask and outline, with the material on every part.
    /// </summary>
    public sealed class Highlighter
    {
        private static Material _maskMaterial;
        private static Material _outlineMaterial;
        private static readonly int CenterId = Shader.PropertyToID("_CenterOS");

        private readonly Interactable _owner;
        private List<Renderer> _renderers;
        private readonly Dictionary<Renderer, MaterialPropertyBlock> _blocks = new();
        private readonly Dictionary<Renderer, MeshRenderer[]> _copies = new();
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
                    if (Copies(r, block) is { } copies)
                        foreach (var c in copies) { if (c != null) c.enabled = true; }
                    else
                    {
                        RendererOverlays.Add(r, this, _maskMaterial);
                        RendererOverlays.Add(r, this, _outlineMaterial, block);
                    }
                }
                else
                {
                    RendererOverlays.Remove(r, this);
                    if (_copies.TryGetValue(r, out var copies))
                        foreach (var c in copies) { if (c != null) c.enabled = false; }
                }
            }
        }

        /// <summary>Mask and outline copies for a mesh with several parts (null for a one-part mesh).</summary>
        private MeshRenderer[] Copies(Renderer r, MaterialPropertyBlock block)
        {
            if (_copies.TryGetValue(r, out var copies)) return copies;
            if (!_owner.OutlineAllParts) return null;
            if (r is not MeshRenderer || !r.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null ||
                mf.sharedMesh.subMeshCount < 2) return null;

            copies = new[] { Copy(r, mf.sharedMesh, _maskMaterial, null), Copy(r, mf.sharedMesh, _outlineMaterial, block) };
            _copies[r] = copies;
            return copies;
        }

        private static MeshRenderer Copy(Renderer r, Mesh mesh, Material material, MaterialPropertyBlock block)
        {
            var go = new GameObject(material.name) { hideFlags = HideFlags.DontSave, layer = r.gameObject.layer };
            go.transform.SetParent(r.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var copy = go.AddComponent<MeshRenderer>();
            var mats = new Material[mesh.subMeshCount];
            for (int i = 0; i < mats.Length; i++) mats[i] = material;
            copy.sharedMaterials = mats;
            copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            copy.receiveShadows = false;
            copy.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            copy.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            if (block != null) copy.SetPropertyBlock(block);
            copy.enabled = false;
            return copy;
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
