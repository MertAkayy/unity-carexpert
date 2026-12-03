using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Core
{
    /// <summary>
    /// Temporarily layers extra materials (outline, UV fluorescence...) on top of a renderer's own
    /// materials without editing them. Several systems can add overlays to the same renderer at once;
    /// when the last one is removed the renderer gets exactly its original materials back.
    /// Each overlay can carry its own MaterialPropertyBlock (applied to that material slot only),
    /// so one shared overlay material serves every renderer — no material instances are created.
    /// </summary>
    public static class RendererOverlays
    {
        private sealed class Overlay
        {
            public object Owner;
            public Material Material;
            public MaterialPropertyBlock Block;
        }

        private sealed class Entry
        {
            public Material[] BaseMaterials;
            public readonly List<Overlay> Overlays = new();
        }

        private static readonly Dictionary<Renderer, Entry> Entries = new();
        private static MaterialPropertyBlock _emptyBlock;

        /// <summary>Adds an overlay material owned by <paramref name="owner"/>.</summary>
        public static void Add(Renderer renderer, object owner, Material material, MaterialPropertyBlock block = null)
        {
            if (renderer == null || material == null) return;

            if (!Entries.TryGetValue(renderer, out var entry))
            {
                entry = new Entry { BaseMaterials = renderer.sharedMaterials };
                Entries.Add(renderer, entry);
            }

            entry.Overlays.Add(new Overlay { Owner = owner, Material = material, Block = block });
            Rebuild(renderer, entry);
        }

        /// <summary>Removes every overlay that <paramref name="owner"/> added to this renderer.</summary>
        public static void Remove(Renderer renderer, object owner)
        {
            if (renderer == null || !Entries.TryGetValue(renderer, out var entry)) return;

            if (entry.Overlays.RemoveAll(o => o.Owner == owner) == 0) return;

            if (entry.Overlays.Count == 0)
            {
                renderer.sharedMaterials = entry.BaseMaterials;
                Entries.Remove(renderer);
            }
            else
            {
                Rebuild(renderer, entry);
            }
        }

        /// <summary>Re-applies the owner's property block(s) after changing their values (no allocations).</summary>
        public static void RefreshBlocks(Renderer renderer, object owner)
        {
            if (renderer == null || !Entries.TryGetValue(renderer, out var entry)) return;

            int baseCount = entry.BaseMaterials.Length;
            for (int i = 0; i < entry.Overlays.Count; i++)
            {
                var o = entry.Overlays[i];
                if (o.Owner == owner)
                    renderer.SetPropertyBlock(o.Block ?? EmptyBlock, baseCount + i);
            }
        }

        private static MaterialPropertyBlock EmptyBlock => _emptyBlock ??= new MaterialPropertyBlock();

        private static void Rebuild(Renderer renderer, Entry entry)
        {
            int baseCount = entry.BaseMaterials.Length;
            var mats = new Material[baseCount + entry.Overlays.Count];
            entry.BaseMaterials.CopyTo(mats, 0);
            for (int i = 0; i < entry.Overlays.Count; i++)
                mats[baseCount + i] = entry.Overlays[i].Material;
            renderer.sharedMaterials = mats;

            // Slot indices may have shifted: re-apply every overlay's block to its current slot.
            for (int i = 0; i < entry.Overlays.Count; i++)
                renderer.SetPropertyBlock(entry.Overlays[i].Block ?? EmptyBlock, baseCount + i);
        }
    }
}
