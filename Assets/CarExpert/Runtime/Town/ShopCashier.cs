using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>Stands behind the counter of a <see cref="Shop"/>, scans what customers buy and looks at who is near.</summary>
    public class ShopCashier : MonoBehaviour
    {
        private TownLife _town;
        private PersonPose _pose;
        private Renderer[] _renderers;
        private Transform _customer;
        private float _busyUntil;

        public void Begin(TownLife town)
        {
            _town = town;
            _pose = new PersonPose(GetComponentInChildren<Animator>());
            _renderers = GetComponentsInChildren<Renderer>();
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            var body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var capsule = gameObject.AddComponent<CapsuleCollider>();
            capsule.height = 1.7f; capsule.radius = 0.25f; capsule.center = Vector3.up * 0.87f;
            var p = transform.position;
            p.y = town.GroundHeight(p, p.y);
            transform.position = p;
            if (_pose.IsValid) _pose.Tick(0f, 0f, 0f, 1f);
        }

        /// <summary>Reach for the goods of this customer for a while.</summary>
        public void Serve(Transform customer, float seconds)
        {
            _customer = customer;
            _busyUntil = Time.time + seconds;
        }

        private void LateUpdate()
        {
            if (_pose == null || !_pose.IsValid) return;
            bool seen = false;
            foreach (var r in _renderers) if (r != null && r.isVisible) { seen = true; break; }
            if (!seen) return;
            bool busy = Time.time < _busyUntil;
            Vector3 at = busy && _customer != null ? _customer.position : _town.PlayerPosition;
            Vector3 d = at - transform.position;
            d.y = 0f;
            float angle = Vector3.SignedAngle(transform.forward, d, Vector3.up);
            float look = d.magnitude < 5f && Mathf.Abs(angle) < 100f ? Mathf.Clamp(angle, -65f, 65f) : Mathf.PerlinNoise(Time.time * 0.2f, 3.7f) * 80f - 40f;
            _pose.Reach = busy ? 1f : 0f;
            _pose.Tick(0f, 0f, look, Time.deltaTime);
        }
    }
}
