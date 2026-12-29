using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>Somebody walking around the town: to a random place, a short rest there, then on. Made by <see cref="TownLife"/>.</summary>
    public class TownWalker : MonoBehaviour
    {
        private const float Personal = 0.7f;

        private readonly List<Vector3> _way = new();
        private TownLife _town;
        private PersonPose _pose;
        private Renderer[] _renderers;
        private int _next;
        private float _pace, _speed, _rest, _side, _stuck, _waited, _look, _lookUntil, _groundY;
        private Vector3 _line; // where the walker is on the way, without stepping aside
        private bool _crossing;

        public Vector3 Velocity { get; private set; }
        /// <summary>On a crossing now: vehicles stop.</summary>
        public bool IsCrossing => _crossing;
        public bool IsWaiting => _waited > 0f;
        public float Speed => _speed;

        public void Begin(TownLife town, Vector3 place)
        {
            _town = town;
            _pose = new PersonPose(GetComponentInChildren<Animator>());
            _renderers = GetComponentsInChildren<Renderer>();
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            var body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var capsule = gameObject.AddComponent<CapsuleCollider>();
            capsule.height = 1.7f; capsule.radius = 0.25f; capsule.center = Vector3.up * 0.87f;
            _pace = Random.Range(1.05f, 1.6f);
            _rest = Random.Range(0f, 4f);
            _line = place;
            _groundY = place.y = town.GroundHeight(place, place.y);
            transform.SetPositionAndRotation(place, Quaternion.Euler(0f, Random.value * 360f, 0f));
            if (_pose.IsValid) _pose.Tick(0f, 0f, 0f, 1f);
        }

        private void Update()
        {
            if (_town == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            Vector3 before = transform.position;

            if (_rest > 0f) { _rest -= dt; Slow(0f, dt); }
            else if (_next >= _way.Count) ChooseWay();
            else Walk(dt);

            var p = _line + transform.right * _side;
            _groundY = Mathf.MoveTowards(_groundY, _town.GroundHeight(p, _groundY), dt * 1.5f);
            p.y = _groundY;
            transform.position = p;
            Velocity = dt > 0f ? (p - before) / dt : Vector3.zero;
            LookAround();
        }

        private void LateUpdate()
        {
            if (_pose == null || !_pose.IsValid) return;
            bool seen = false;
            foreach (var r in _renderers) if (r != null && r.isVisible) { seen = true; break; }
            if (seen) _pose.Tick(_speed * Time.deltaTime, _speed, _look, Time.deltaTime);
        }

        private void ChooseWay()
        {
            Slow(0f, Time.deltaTime);
            _next = 0;
            _way.Clear();
            if (!_town.MayPlan()) return; // somebody else is planning in this frame
            if (_town.Walks.RandomPlaceNear(_line, 15f, 70f, out var place) && _town.Walks.FindWay(_line, place, _way)) _next = 1;
            else _rest = 2f;
        }

        private void Walk(float dt)
        {
            Vector3 to = _way[_next] - _line;
            to.y = 0f;
            float left = to.magnitude;
            if (left < 0.25f)
            {
                if (++_next >= _way.Count) _rest = Random.value < 0.6f ? Random.Range(3f, 12f) : 0.5f;
                return;
            }
            Vector3 dir = to / left;

            // look before stepping onto the road
            bool onCrossing = _town.Walks.KindAt(_line) == WalkMap.Crossing;
            if (!onCrossing && !_crossing && _town.Walks.KindAt(_line + dir * 0.7f) == WalkMap.Crossing)
            {
                if (_town.VehicleComing(_line, dir, _waited))
                {
                    _waited += dt;
                    Turn(dir, dt);
                    Slow(0f, dt);
                    _look = Mathf.Sin(Time.time * 1.8f) * 55f; // left, right, left
                    _lookUntil = Time.time + 0.3f;
                    return;
                }
                _crossing = true;
            }
            else if (_crossing && !onCrossing && _town.Walks.KindAt(_line + dir * 0.7f) != WalkMap.Crossing) _crossing = false;
            _waited = 0f;

            // somebody in the way: step aside to the right, stop if it gets too close
            float wanted = _crossing ? _pace * 1.15f : _pace, aside = 0f;
            foreach (var other in _town.PeopleAround(this))
            {
                Vector3 d = other - transform.position;
                d.y = 0f;
                float ahead = Vector3.Dot(d, dir), across = Vector3.Dot(d, transform.right);
                if (ahead < 0f || ahead > 2.6f || Mathf.Abs(across) > 1f) continue;
                aside = 0.55f;
                if (ahead < Personal && Mathf.Abs(across) < 0.5f) wanted = 0f;
            }
            if (aside > 0f && _town.Walks.KindAt(_line + transform.right * aside) == WalkMap.Blocked) aside = -aside;
            if (aside < 0f && _town.Walks.KindAt(_line + transform.right * aside) == WalkMap.Blocked) aside = 0f;
            _side = Mathf.MoveTowards(_side, aside, dt * 0.8f);

            // never walk into the side of a vehicle
            bool vehicle = _crossing && _town.VehicleAt(transform.position + dir * 0.9f, 0.35f, null);
            _stuck = wanted == 0f && !vehicle ? _stuck + dt : 0f;
            if (_stuck > 2.5f) { _stuck = 0f; if (!_crossing) { _next = _way.Count; return; } wanted = _pace * 0.5f; }
            if (vehicle) wanted = 0f;

            Turn(dir, dt);
            // slow down in sharp turns, so the feet don't go sideways
            wanted *= Mathf.Clamp01(1.2f - Vector3.Angle(transform.forward, dir) / 90f);
            Slow(wanted, dt);
            _line += dir * Mathf.Min(left, _speed * dt);
        }

        private void Slow(float wanted, float dt) => _speed = Mathf.MoveTowards(_speed, wanted, dt * 3f);

        private void Turn(Vector3 dir, float dt)
        {
            // stepping aside is measured across the body: keep it steady while turning
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), 260f * dt);
        }

        private void LookAround()
        {
            if (Time.time < _lookUntil) return;
            var player = _town.PlayerPosition;
            Vector3 d = player - transform.position;
            d.y = 0f;
            float angle = Vector3.SignedAngle(transform.forward, d, Vector3.up);
            // neighbours look at "Bob" when he is close
            _look = d.magnitude < 5f && Mathf.Abs(angle) < 100f ? Mathf.Clamp(angle, -65f, 65f)
                : _speed < 0.1f ? Mathf.PerlinNoise(Time.time * 0.25f, GetInstanceID() * 0.13f) * 100f - 50f : 0f;
        }
    }
}
