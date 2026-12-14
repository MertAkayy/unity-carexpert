using System.Collections.Generic;
using CarExpert.Surface;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CarExpert.Washing
{
    /// <summary>
    /// The floor you actually see at a spot a ray hit. Physics alone is not enough: an imported garage often has a floor
    /// slab without a collider lying on the ground, so rays go through it and hit the hidden ground below. If such
    /// a slab covers the spot, this is the slab; otherwise it is the floor that was hit.
    /// </summary>
    public struct FloorSurface
    {
        public Renderer Renderer;
        public Vector3 Point;

        private const float MaxAbove = 0.4f;  // metres a slab may lie above the collider that was hit
        private const float MaxSlabHeight = 0.5f, MinSlabWidth = 1f;

        private static List<Renderer> _slabs;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Init()
        {
            _slabs = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => _slabs = null;

        /// <summary>Large flat objects (floor pieces), with or without a collider, in the loaded scenes (entries may have been destroyed since).</summary>
        public static IReadOnlyList<Renderer> Slabs
        {
            get
            {
                if (_slabs != null) return _slabs;
                _slabs = new List<Renderer>();
                foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                {
                    Vector3 size = r.bounds.size;
                    if (size.y > MaxSlabHeight || size.x < MinSlabWidth || size.z < MinSlabWidth) continue;
                    if (r.GetComponentInParent<CarSurface>() != null || r.GetComponentInParent<Rigidbody>() != null) continue;
                    _slabs.Add(r);
                }
                return _slabs;
            }
        }

        /// <summary>The visible floor for a ray from <paramref name="origin"/> that hit a floor collider. False if nothing is visible there.</summary>
        public static bool Resolve(RaycastHit hit, Vector3 origin, out FloorSurface floor)
        {
            floor = new FloorSurface { Renderer = hit.collider.GetComponent<Renderer>(), Point = hit.point };
            float best = floor.Renderer != null ? hit.point.y + 0.001f : hit.point.y - 0.02f;
            foreach (var r in Slabs)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                float top = r.bounds.max.y;
                if (top <= best || top > hit.point.y + MaxAbove || top >= origin.y) continue;
                if (r.TryGetComponent<Collider>(out var c) && c.enabled) continue; // the ray would have hit it

                // where the ray passes the slab's top
                float t = (origin.y - top) / Mathf.Max(1e-4f, origin.y - hit.point.y);
                Vector3 p = Vector3.LerpUnclamped(origin, hit.point, t);
                var local = r.localBounds;
                local.Expand(0.001f);
                if (!local.Contains(r.transform.InverseTransformPoint(new Vector3(p.x, r.bounds.center.y, p.z)))) continue;

                best = top;
                floor = new FloorSurface { Renderer = r, Point = new Vector3(p.x, top, p.z) };
            }
            return floor.Renderer != null;
        }
    }
}
