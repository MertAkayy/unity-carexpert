using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>Somebody walking around the town: to a random place, a short rest there, then on. Made by <see cref="TownLife"/>.</summary>
    public class TownWalker : MonoBehaviour
    {
        private const float Personal = 0.7f, BackSpeed = 0.8f;

        private readonly List<Vector3> _way = new();
        private TownLife _town;
        private PersonPose _pose;
        private Renderer[] _renderers;
        private int _next;
        private float _pace, _speed, _rest, _side, _stuck, _waited, _look, _lookUntil, _groundY, _squeeze;
        private Vector3 _line; // where the walker is on the way, without stepping aside
        private bool _crossing;
        private WalkMap _map;     // the sidewalks, or the floor of a shop
        private ShopVisit _visit;
        private Shop _lastShop;
        private BusStop _stop;
        private float _patience, _facing, _yield, _backed;
        private bool _backing;

        public Vector3 Velocity { get; private set; }
        /// <summary>On a crossing now: vehicles stop.</summary>
        public bool IsCrossing => _crossing;
        /// <summary>Lets vehicles pass first.</summary>
        public bool IsWaiting => _waited > 0f || _yield > 0f || WaitsForBus;
        public float Speed => _speed;
        public ShopVisit Visit => _visit;
        /// <summary>Stands at the bus stop and wants to get on.</summary>
        public bool WaitsForBus { get; private set; }

        // ------------------------------------------------------------------ for the visit to a shop
        public float Reach { set => _pose.Reach = value; }
        public bool Carry { set => _pose.Carry = value ? 1f : 0f; }

        public void Look(float angle)
        {
            _look = angle;
            _lookUntil = Time.time + 0.2f;
        }

        public bool IsAt(Vector3 p, float distance)
        {
            p -= _line;
            return p.x * p.x + p.z * p.z < distance * distance;
        }

        /// <summary>Turns on the spot; true when done.</summary>
        public bool FaceTo(Vector3 p, float dt)
        {
            p -= transform.position;
            p.y = 0f;
            if (p.sqrMagnitude < 0.01f) return true;
            Turn(p.normalized, dt);
            return Vector3.Angle(transform.forward, p) < 8f;
        }

        public void GoInside(Vector3 place)
        {
            if (!_town.MayPlan()) return;
            _next = 0;
            if (_map.FindWay(_line, place, _way)) { _way[^1] = new Vector3(place.x, _way[^1].y, place.z); _next = 1; }
            else { _way.Clear(); _line = new Vector3(place.x, _line.y, place.z); } // can't happen in a scanned shop; never get stuck
        }

        public void StartInShop(Shop shop)
        {
            _line = shop.StartPlace();
            _groundY = _town.GroundHeight(_line, shop.Door.y);
            _rest = 0f;
            _map = shop.Floor;
            _visit = new ShopVisit(shop, this, true);
        }

        public void StartAtStop(BusStop stop)
        {
            if (!stop.Reserve(this, out var place)) return;
            _stop = stop;
            _line = place;
            _groundY = place.y;
            _rest = 0f;
            _patience = Random.Range(200f, 320f);
        }

        /// <summary>Stops being a walker (gets on the bus). The body stays.</summary>
        public PersonPose TakeAway()
        {
            _town.RemoveWalker(this);
            _stop = null;
            WaitsForBus = false;
            enabled = false;
            if (TryGetComponent<Rigidbody>(out var body)) Destroy(body);
            if (TryGetComponent<CapsuleCollider>(out var capsule)) Destroy(capsule);
            Destroy(this);
            return _pose;
        }

        private void OnDestroy() { if (_stop != null) _stop.Release(this); }

        private void WaitForBus(float dt)
        {
            Slow(0f, dt);
            _side = Mathf.MoveTowards(_side, 0f, dt * 0.8f);
            _patience -= dt;
            if (_patience < 0f || !WaitsForBus && !_stop.IsPlaceOf(this, _line))
            {
                _stop.Release(this);
                _stop = null;
                WaitsForBus = false;
                return;
            }
            WaitsForBus = true;
            FaceTo(_stop.Road, dt);
            // is it coming?
            if (Mathf.PerlinNoise(Time.time * 0.2f, GetInstanceID() * 0.17f) > 0.55f)
                Look(Mathf.Clamp(Vector3.SignedAngle(transform.forward, _stop.Coming - transform.position, Vector3.up), -70f, 70f));
        }

        /// <param name="pose">For somebody who was in the bus before; else null.</param>
        public void Begin(TownLife town, Vector3 place, PersonPose pose = null)
        {
            _town = town;
            _map = town.Walks;
            bool isNew = pose == null;
            _pose = pose ?? new PersonPose(GetComponentInChildren<Animator>());
            _renderers = GetComponentsInChildren<Renderer>();
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            var body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var capsule = gameObject.AddComponent<CapsuleCollider>();
            capsule.height = 1.7f; capsule.radius = 0.25f; capsule.center = Vector3.up * 0.87f;
            _pace = Random.Range(1.05f, 1.6f);
            _rest = isNew ? Random.Range(0f, 4f) : 0f;
            _line = place;
            _groundY = place.y = town.GroundHeight(place, place.y);
            transform.SetPositionAndRotation(place, isNew ? Quaternion.Euler(0f, Random.value * 360f, 0f) : transform.rotation);
            if (isNew && _pose.IsValid) _pose.Tick(0f, 0f, 0f, 1f);
        }

        private void Update()
        {
            if (_town == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            Vector3 before = transform.position;
            _backing = false;

            if (_rest > 0f) { _rest -= dt; Slow(0f, dt); }
            else if (_visit != null && _visit.GoalChanged) { _next = _way.Count; Slow(0f, dt); _visit.Tick(dt); }
            else if (_next >= _way.Count) { if (_visit != null && !_visit.IsDone) Shopping(dt); else if (_stop != null) WaitForBus(dt); else ChooseWay(); }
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
            if (!seen) return;
            _pose.Tick(_backing ? -BackSpeed * Time.deltaTime : _speed * Time.deltaTime, _backing ? BackSpeed : _speed, _look, Time.deltaTime);
            _visit?.Hold(_pose.Palm, transform);
        }

        private void Shopping(float dt)
        {
            Slow(0f, dt);
            _side = Mathf.MoveTowards(_side, 0f, dt * 0.8f);
            if (!_visit.IsInside)
            {
                if (!IsAt(_visit.Shop.Door, 1f)) { _visit.Cancel(); _visit = null; _way.Clear(); _next = 0; return; } // gave up on the way
                _map = _visit.Shop.Floor;
            }
            _visit.Tick(dt);
            if (_visit.IsDone) _map = _town.Walks;
        }

        private void ChooseWay()
        {
            Slow(0f, Time.deltaTime);
            _next = 0;
            _way.Clear();
            if (!_town.MayPlan()) return; // somebody else is planning in this frame
            if (_visit != null) // was in a shop and has walked home with it
            {
                if (_lastShop == _visit.Shop) { _visit.PutAway(); _visit = null; Carry = false; }
                else _lastShop = _visit.Shop;
            }
            if (_visit == null)
            {
                _lastShop = null;
                var shop = _town.ChooseShop(_line);
                if (shop != null && _town.Walks.FindWay(_line, shop.Door, _way))
                {
                    _way[^1] = new Vector3(shop.Door.x, _way[^1].y, shop.Door.z);
                    _next = 1;
                    _visit = new ShopVisit(shop, this, false);
                    return;
                }
            }
            var stop = _visit == null ? _town.ChooseStop(_line) : null;
            if (stop != null && stop.Reserve(this, out var spot))
            {
                if (_town.Walks.FindWay(_line, spot, _way))
                {
                    _way[^1] = new Vector3(spot.x, _way[^1].y, spot.z);
                    _next = 1;
                    _stop = stop;
                    _patience = Random.Range(200f, 320f);
                    return;
                }
                stop.Release(this);
            }
            if (_town.Walks.RandomPlaceNear(_line, 15f, 70f, out var place) && _town.Walks.FindWay(_line, place, _way)) _next = 1;
            else _rest = 2f;
        }

        private void Walk(float dt)
        {
            Vector3 to = _way[_next] - _line;
            to.y = 0f;
            float left = to.magnitude;
            if (left < (_visit == null && _stop == null ? 0.25f : 0.12f))
            {
                if (++_next >= _way.Count && _stop == null && (_visit == null || _visit.IsDone)) _rest = Random.value < 0.6f ? Random.Range(3f, 12f) : 0.5f;
                return;
            }
            Vector3 dir = to / Mathf.Max(left, 0.001f);
            bool indoors = _map != _town.Walks;

            // look before stepping onto the road
            bool onCrossing = _map.KindAt(_line) == WalkMap.Crossing;
            if (!onCrossing && !_crossing && _map.KindAt(_line + dir * 0.7f) == WalkMap.Crossing)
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
            else if (_crossing && !onCrossing && _map.KindAt(_line + dir * 0.7f) != WalkMap.Crossing) _crossing = false;
            _waited = 0f;

            // somebody in the way: step aside to the right, stop if it gets too close
            float wanted = _crossing ? _pace * 1.15f : indoors ? _pace * 0.7f : _pace, aside = 0f;
            foreach (var other in _town.PeopleAround(this))
            {
                Vector3 d = other - transform.position;
                d.y = 0f;
                float ahead = Vector3.Dot(d, dir), across = Vector3.Dot(d, transform.right);
                if (ahead < 0f || ahead > (indoors ? 1.2f : 2.6f) || Mathf.Abs(across) > (indoors ? 0.6f : 1f) || ahead > left + 0.3f) continue;
                aside = indoors ? 0.25f : 0.55f;
                if (ahead < Personal && Mathf.Abs(across) < 0.5f) wanted = 0f;
            }
            if (aside > 0f && _map.KindAt(_line + transform.right * aside) == WalkMap.Blocked) aside = -aside;
            if (aside < 0f && _map.KindAt(_line + transform.right * aside) == WalkMap.Blocked) aside = 0f;
            _side = Mathf.MoveTowards(_side, aside, dt * 0.8f);

            // never walk into the side of a vehicle
            var car = _crossing ? _town.VehicleBefore(transform.position, dir) : null;
            bool vehicle = car != null;
            _stuck = wanted == 0f && !vehicle ? _stuck + dt : 0f;
            if (_stuck > 2.5f) { _stuck = 0f; if (!_crossing && _visit == null) { _next = _way.Count; return; } _squeeze = 1f; }
            if (_squeeze > 0f) { _squeeze -= dt; wanted = _pace * 0.5f; } // nobody moves: squeeze past
            if (vehicle) wanted = 0f;

            // it can't go on because somebody stands before it, or its long tail swings out: make room, let it pass
            _facing = vehicle && _speed < 0.1f ? _facing + dt : 0f;
            if (_yield <= 0f && vehicle && (_facing > 1.5f || car.IsLong && car.Speed > 0.3f && car.Distance(transform.position) < 0.9f))
            {
                _yield = 12f;
                _backed = 0f;
            }
            if (_yield > 0f) { Yield(dir, dt); return; }

            Turn(dir, dt);
            // slow down in sharp turns, so the feet don't go sideways
            wanted *= Mathf.Clamp01(1.2f - Vector3.Angle(transform.forward, dir) / 90f);
            Slow(wanted, dt);
            _line += dir * Mathf.Min(left, _speed * dt);
        }

        /// <summary>Steps out of the way of a vehicle and waits until it is gone.</summary>
        private void Yield(Vector3 dir, float dt)
        {
            _yield -= dt;
            Turn(dir, dt);
            Slow(0f, dt);
            if (_town.InTheWay(transform.position))
            {
                // to the side that is free first; mostly that is back
                float side = -1f;
                for (float far = 0.4f; far < 5f; far += 0.4f)
                {
                    if (!_town.InTheWay(transform.position - dir * far)) break;
                    if (_town.InTheWay(transform.position + dir * far)) continue;
                    side = 1f;
                    break;
                }
                if (_backed > 5f || _map.KindAt(_line + dir * (side * 0.4f)) == WalkMap.Blocked) return;
                _backing = side < 0f;
                float speed = _backing ? BackSpeed : 1.4f;
                if (!_backing) _speed = speed;
                _backed += speed * dt;
                _line += dir * (side * speed * dt);
            }
            else if (_town.VehicleBefore(transform.position, dir) == null && !_town.InTheWay(transform.position + dir * 1.2f)) _yield = 0f;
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
