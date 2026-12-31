using System.Collections.Generic;
using CarExpert.Core;
using CarExpert.Player;
using UnityEngine;

namespace CarExpert.Cleanup
{
    /// <summary>
    /// Something the player can pick up with E, carry and throw into a <see cref="TrashSkip"/> (trash bag, cardboard box).
    /// Set up with Tools > CarExpert > Cleanup > Make Trash Item (or add it by hand: it needs a convex collider, not Static).
    /// The object stays where it was placed (kinematic) until it is first touched, then it falls and collides normally.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public class TrashItem : Interactable
    {
        [SerializeField] private float mass = 3f;

        public static readonly List<TrashItem> All = new();

        private readonly List<Collider> _colliders = new();
        private Renderer[] _renderers;
        private Rigidbody _body;
        private Quaternion _upright;
        private bool _asPlaced = true;

        /// <summary>True while the player carries it or it is falling into a skip.</summary>
        public bool IsBusy { get; private set; }
        /// <summary>The player has carried it at least once.</summary>
        public bool WasCarried { get; private set; }
        /// <summary>The rotation it was placed with, so it's carried the right way up.</summary>
        public Quaternion Upright => _upright;

        public override string GetPrompt() => $"Pick up {DisplayName}";

        public override void Interact(PlayerInteractor interactor) => PlayerCarry.For(interactor).PickUp(this);

        private void Reset()
        {
            DisplayName = "Trash";
            if (TryGetComponent(out Rigidbody body)) body.isKinematic = true;
        }

        private void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>();
            _upright = transform.rotation;
            if (!TryGetComponent(out _body)) _body = gameObject.AddComponent<Rigidbody>();
            _body.isKinematic = true; // stays as placed until touched
            _body.interpolation = RigidbodyInterpolation.None;

            // moving objects need simple (convex) colliders
            foreach (var c in GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || !c.enabled) continue;
                if (c is MeshCollider { convex: false }) c.enabled = false;
                else _colliders.Add(c);
            }
            if (_colliders.Count == 0)
                Debug.LogWarning($"[CarExpert] Trash item '{name}' has no convex collider, so it can't be aimed at or land anywhere.", this);

            foreach (var r in _renderers)
                if (r.isPartOfStaticBatch)
                    Debug.LogWarning($"[CarExpert] '{name}' is marked Static, so it can't be seen moving. Untick Static on it.", this);
        }

        private void OnEnable() => All.Add(this);

        protected override void OnDisable()
        {
            base.OnDisable();
            All.Remove(this);
        }

        public Bounds WorldBounds()
        {
            if (_renderers.Length == 0) return new Bounds(transform.position, Vector3.one * 0.3f);
            var b = _renderers[0].bounds;
            for (int i = 1; i < _renderers.Length; i++) b.Encapsulate(_renderers[i].bounds);
            return b;
        }

        /// <summary>Taken by the player or a skip: no physics, can't be aimed at.</summary>
        public void Take()
        {
            if (!IsBusy) WakeItemsOnTop();
            IsBusy = true;
            WasCarried = true;
            Focusable = false;
            if (!_body.isKinematic) { _body.linearVelocity = Vector3.zero; _body.angularVelocity = Vector3.zero; }
            _body.interpolation = RigidbodyInterpolation.None;
            _body.isKinematic = true;
            foreach (var c in _colliders) if (c != null) c.enabled = false;
        }

        /// <summary>Put down: falls from where it is now.</summary>
        public void Release(Vector3 velocity)
        {
            IsBusy = false;
            Focusable = true;
            foreach (var c in _colliders) if (c != null) c.enabled = true;
            Fall();
            _body.linearVelocity = velocity;
        }

        public float Mass => mass;
        internal bool IsFalling => !_body.isKinematic && _body.linearVelocity.sqrMagnitude > 0.0025f;

        /// <summary>Sets the spin of a released item.</summary>
        public void Spin(Vector3 angularVelocity)
        {
            _body.angularVelocity = angularVelocity;
        }

        private void Fall()
        {
            _asPlaced = false;
            _body.mass = mass;
            _body.isKinematic = false;
            _body.useGravity = true;
            _body.angularDamping = 1f;
            _body.maxDepenetrationVelocity = 2f;
            _body.interpolation = RigidbodyInterpolation.Interpolate;
            _body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }

        /// <summary>Boxes stacked on this one fall down instead of floating.</summary>
        private void WakeItemsOnTop()
        {
            var b = WorldBounds();
            var touch = b;
            touch.Expand(0.1f);
            foreach (var other in All)
            {
                if (other == this || other.IsBusy || !other._asPlaced) continue;
                var o = other.WorldBounds();
                if (o.center.y <= b.center.y || !o.Intersects(touch)) continue;
                other.Fall();
                other.WakeItemsOnTop();
            }
        }
    }
}
