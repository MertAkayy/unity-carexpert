using System.Collections.Generic;
using System.Text.RegularExpressions;
using CarExpert.Core;
using CarExpert.Player;
using UnityEngine;

namespace CarExpert.Placement
{
    /// <summary>
    /// A garage prop the player can pick up with E and put somewhere else inside the <see cref="GarageArea"/>
    /// (see <see cref="PlayerPlacer"/>). Mark props with Tools > CarExpert > Garage > Make Garage Props Movable.
    /// Needs a collider (to be aimed at) and must not be Static (batched meshes can't move).
    /// </summary>
    [DisallowMultipleComponent]
    public class PlaceableItem : Interactable
    {
        public static readonly List<PlaceableItem> All = new();

        private readonly List<Collider> _colliders = new();
        private readonly List<bool> _colliderWasOn = new();
        private Renderer[] _renderers;
        private Rigidbody _body;
        private bool _bodyWasKinematic, _moving;
        private Bounds _localBounds;

        /// <summary>Box around the item's meshes, in its own space.</summary>
        public Bounds LocalBounds => _localBounds;
        public Renderer[] Renderers => _renderers;
        public bool IsMoving => _moving;

        /// <summary>Lies around (see <see cref="Cleanup.AbandonedGarage"/>) until the player puts it somewhere.</summary>
        public bool IsMessy { get; private set; }
        /// <summary>It fell over: picking it up stands it up again (<see cref="Upright"/>).</summary>
        public bool IsTipped { get; private set; }
        public Quaternion Upright { get; private set; }

        public void MarkMessy(Quaternion upright, bool tipped)
        {
            IsMessy = true;
            IsTipped = tipped;
            Upright = upright;
        }

        /// <summary>The player put it down somewhere.</summary>
        public void MarkPlaced() => IsMessy = IsTipped = false;

        /// <summary>From a saved game.</summary>
        internal void Restore(Vector3 position, Quaternion rotation, bool messy, bool tipped, Quaternion upright)
        {
            transform.SetPositionAndRotation(position, rotation);
            IsMessy = messy;
            IsTipped = tipped;
            Upright = upright;
        }

        public override string GetPrompt() => $"Move {DisplayName}";

        public override bool CanInteract => base.CanInteract && !_moving;

        public override bool OutlineAllParts => true;

        public override void Interact(PlayerInteractor interactor) => PlayerPlacer.For(interactor).Begin(this);

        private void Reset() => DisplayName = PrettyName(name);

        private void Awake()
        {
            if (DisplayName == "Object") DisplayName = PrettyName(name);
            _renderers = GetComponentsInChildren<Renderer>();
            _localBounds = LocalBoundsOf(transform, _renderers);
            _body = GetComponent<Rigidbody>();
            UseExactShape(gameObject);
            foreach (var c in GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger) _colliders.Add(c);
            if (_colliders.Count == 0)
                Debug.LogWarning($"[CarExpert] Movable prop '{name}' has no collider, so it can't be aimed at.", this);
            foreach (var r in _renderers)
                if (r.isPartOfStaticBatch)
                {
                    Debug.LogWarning($"[CarExpert] '{name}' is marked Static, so it can't be seen moving. Untick Static on it.", this);
                    break;
                }
        }

        private void OnEnable() => All.Add(this);

        protected override void OnDisable()
        {
            base.OnDisable();
            All.Remove(this);
        }

        /// <summary>While moving: no collisions and can't be aimed at.</summary>
        public void SetMoving(bool moving)
        {
            if (moving == _moving) return;
            _moving = moving;
            Focusable = !moving;
            if (moving)
            {
                _colliderWasOn.Clear();
                foreach (var c in _colliders)
                {
                    _colliderWasOn.Add(c != null && c.enabled);
                    if (c != null) c.enabled = false;
                }
                if (_body != null)
                {
                    _bodyWasKinematic = _body.isKinematic;
                    if (!_body.isKinematic) { _body.linearVelocity = Vector3.zero; _body.angularVelocity = Vector3.zero; }
                    _body.isKinematic = true;
                }
            }
            else
            {
                for (int i = 0; i < _colliders.Count; i++)
                    if (_colliders[i] != null) _colliders[i].enabled = i >= _colliderWasOn.Count || _colliderWasOn[i];
                if (_body != null) _body.isKinematic = _bodyWasKinematic;
            }
        }

        /// <summary>
        /// Gives the prop colliders shaped exactly like what you see. Asset packs give props a simple block-shaped
        /// collider (a "_Convex" hull): a shelf unit becomes one solid block, so the things on its shelves are inside
        /// it and nothing can be put on the middle shelves. Every visible mesh gets a mesh collider with that same
        /// mesh (not convex: fine, the prop doesn't fall). Box/sphere/capsule colliders and triggers are kept.
        /// A build can't make them while playing (it can't read the meshes of the packs), so BuildPreparer calls this for
        /// every scene that goes into a build. A prop it missed keeps its block shape, or gets a box.
        /// In the editor pass <paramref name="add"/> / <paramref name="record"/> for undo.
        /// </summary>
        public static void UseExactShape(GameObject prop, System.Func<GameObject, MeshCollider> add = null, System.Action<Object> record = null)
        {
            if (prop.TryGetComponent<Rigidbody>(out var body) && !body.isKinematic) return;
            foreach (var mf in prop.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null || !mf.TryGetComponent<MeshRenderer>(out var r) || r.isPartOfStaticBatch) continue;
                if (mf.TryGetComponent<MeshCollider>(out var mc))
                {
                    if (mc.isTrigger || (!mc.convex && mc.sharedMesh == mesh)) continue;
                    if (!CanRead(mesh)) continue;
                }
                else
                {
                    if (mf.TryGetComponent<Collider>(out _)) continue; // a box etc. someone set up
                    if (!CanRead(mesh)) { mf.gameObject.AddComponent<BoxCollider>(); continue; }
                    mc = add != null ? add(mf.gameObject) : mf.gameObject.AddComponent<MeshCollider>();
                }
                record?.Invoke(mc);
                mc.convex = false;
                mc.sharedMesh = mesh;
            }
        }

        private static bool CanRead(Mesh mesh) => Application.isEditor || mesh.isReadable;

        /// <summary>World box around the meshes (axis-aligned).</summary>
        public Bounds WorldBounds()
        {
            bool any = false;
            var b = new Bounds(transform.position, Vector3.zero);
            foreach (var r in _renderers)
            {
                if (r == null || !r.enabled) continue;
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }

        /// <summary>Box around the meshes of <paramref name="renderers"/> in <paramref name="root"/>'s space.</summary>
        public static Bounds LocalBoundsOf(Transform root, IEnumerable<Renderer> renderers)
        {
            bool any = false;
            var result = new Bounds(Vector3.zero, Vector3.zero);
            foreach (var r in renderers)
            {
                if (r == null) continue;
                Bounds lb;
                Matrix4x4 m;
                if (r is SkinnedMeshRenderer s) { lb = s.localBounds; m = s.transform.localToWorldMatrix; }
                else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null && !r.isPartOfStaticBatch)
                { lb = mf.sharedMesh.bounds; m = r.transform.localToWorldMatrix; }
                else if (r is MeshRenderer) { lb = r.bounds; m = Matrix4x4.identity; }
                else continue; // particles, lines, trails
                for (int i = 0; i < 8; i++)
                {
                    var c = lb.center + Vector3.Scale(lb.extents, Corner(i));
                    var p = root.InverseTransformPoint(m.MultiplyPoint3x4(c));
                    if (!any) { result = new Bounds(p, Vector3.zero); any = true; }
                    else result.Encapsulate(p);
                }
            }
            if (!any) result = new Bounds(Vector3.zero, Vector3.one * 0.2f);
            return result;
        }

        public static Vector3 Corner(int i) => new((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);

        /// <summary>"SM_Prop_DeskChair_01 (2)" → "Desk Chair", "armchair-modern" → "Armchair Modern".</summary>
        public static string PrettyName(string n)
        {
            n = Regex.Replace(n, @"\s*\(\d+\)$", "");
            n = Regex.Replace(n, @"^SM_(Prop_|Env_|Bld_|Veh_|Item_)?", "");
            n = Regex.Replace(n, @"[_\s-]*\d+$", "");
            n = Regex.Replace(n, @"(?<=[a-z])(?=[A-Z])", " ");
            n = n.Replace('_', ' ').Replace('-', ' ').Trim();
            var words = n.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
                words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
            return words.Length > 0 ? string.Join(" ", words) : "Item";
        }
    }
}
