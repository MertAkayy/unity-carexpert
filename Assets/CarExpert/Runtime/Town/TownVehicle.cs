using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// A vehicle driving around the town by itself. It follows a line along its lane, takes a random road at every
    /// junction, waits for its turn there, and brakes for vehicles, people, the player and things on the road.
    /// Its axles both stay on the line, so it turns like a real car. Made by <see cref="TownLife"/>.
    /// </summary>
    public class TownVehicle : MonoBehaviour
    {
        private struct Point
        {
            public Vector3 P;
            public float S;          // metres along the line
            public float MaxSpeed;
        }

        private struct Turn
        {
            public RoadNode Node;
            public float Enter, Leave; // metres along the line
            public RoadNode Exit;
        }

        private struct Wheel
        {
            public Transform T;
            public Quaternion Rest;
            public float Radius;
            public bool Front;
        }

        private const float PointStep = 0.6f, StopLine = 11f, CurveStart = 7.5f, TurnRadius = 3f;
        private const float Accelerate = 2.2f, Brake = 3.5f, HardBrake = 9f, TurnSpeed = 3.4f;

        private readonly List<Point> _line = new();
        private readonly List<Turn> _turns = new();
        private readonly List<Wheel> _wheels = new();
        private readonly HashSet<Collider> _own = new();
        private readonly List<TownPassenger> _passengers = new();
        private readonly List<(float s, BusStop stop)> _halts = new(); // metres along the line for the front axle
        private PassengerSeats _seats;
        private static readonly Collider[] Hits = new Collider[16];
        private TownLife _town;
        private Rigidbody _body;
        private RoadNode _from, _to;
        private float _s, _speed, _cruise, _spin, _steer, _blockedAt = float.MaxValue, _nextCheck, _exitClearAt;
        private string _blockedBy = "";
        private float _frontAxle, _rearAxle, _front, _rear, _middle;

        public float Speed => _speed;
        /// <summary>Degrees the front wheels are turned (to the right is plus).</summary>
        public float Steering => _steer;
        public TownDriver Driver { get; private set; }
        public IReadOnlyList<TownPassenger> Passengers => _passengers;
        /// <summary>Only a bus has one.</summary>
        public BusService Service { get; private set; }
        public float HalfWidth { get; private set; }
        public float HalfLength { get; private set; }
        public Vector3 Centre => transform.position + transform.forward * _middle;
        public bool IsLong => HalfLength > 3.2f;
        /// <summary>Why it is not driving at full speed (for tests).</summary>
        public string Reason { get; private set; } = "";
        /// <summary>It waits at a junction and there is room for it behind the junction.</summary>
        public bool CanGo { get => _canGo && Time.time - _askedAt < 0.5f; set { _canGo = value; _askedAt = Time.time; } }
        private bool _canGo;
        private float _askedAt;

        /// <summary>Gets the model ready. Call before <see cref="Begin"/>, while it stands unturned.</summary>
        public void Measure(TownLife town)
        {
            _town = town;
            transform.rotation = Quaternion.identity;
            var renderers = GetComponentsInChildren<MeshRenderer>();
            var all = renderers[0].bounds;
            foreach (var r in renderers) all.Encapsulate(r.bounds);
            Vector3 at = transform.position;
            HalfWidth = Mathf.Min(1.3f, all.extents.x);
            _front = all.max.z - at.z; _rear = all.min.z - at.z;
            HalfLength = (_front - _rear) * 0.5f;
            _middle = (_front + _rear) * 0.5f;

            foreach (var t in GetComponentsInChildren<Transform>())
            {
                string n = t.name.ToLowerInvariant();
                if (!n.Contains("wheel") || n.Contains("steering") || n.Contains("strap") || t == transform) continue;
                Vector3 p = t.position - at;
                if (Mathf.Abs(p.x) < 0.4f || p.y > 1f) continue; // a spare wheel
                bool inner = false;
                foreach (var w in _wheels) if (t.IsChildOf(w.T)) inner = true;
                var r = t.GetComponentInChildren<Renderer>();
                if (inner || r == null) continue;
                _wheels.Add(new Wheel { T = t, Rest = t.rotation, Radius = Mathf.Max(0.15f, r.bounds.extents.y) });
            }
            _frontAxle = _front * 0.6f; _rearAxle = _rear * 0.6f;
            if (_wheels.Count > 1)
            {
                _frontAxle = float.MinValue; _rearAxle = float.MaxValue;
                foreach (var w in _wheels)
                {
                    float z = w.T.position.z - at.z;
                    _frontAxle = Mathf.Max(_frontAxle, z);
                    _rearAxle = Mathf.Min(_rearAxle, z);
                }
                for (int i = 0; i < _wheels.Count; i++)
                {
                    var w = _wheels[i];
                    w.Front = w.T.position.z - at.z > _frontAxle - 0.5f;
                    _wheels[i] = w;
                }
            }

            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            var box = gameObject.AddComponent<BoxCollider>();
            box.center = transform.InverseTransformPoint(all.center + Vector3.up * 0.12f);
            box.size = new Vector3(HalfWidth * 2f, all.size.y - 0.24f, HalfLength * 2f);
            _own.Add(box);
            _body = gameObject.AddComponent<Rigidbody>();
            _body.isKinematic = true;
        }

        /// <summary>Puts a person at the wheel. Call after <see cref="Measure"/> and before <see cref="Begin"/>.</summary>
        public void AddDriver(GameObject person, float? roof = null)
        {
            Driver = TownDriver.Seat(_town, this, person, roof ?? RoofAtSeat(transform));
            if (Driver != null) ClearWindows();
        }

        /// <summary>Fills some of the <see cref="PassengerSeats"/>, if the vehicle has them. Call when <see cref="AddDriver"/> is called.</summary>
        public void AddPassengers(System.Func<GameObject> next)
        {
            if (!TryGetComponent<PassengerSeats>(out var seats)) return;
            _seats = seats;
            Service = gameObject.AddComponent<BusService>();
            Service.Begin(_town, this, seats);
            foreach (int place in seats.Choose())
            {
                var passenger = TownPassenger.Seat(_town, this, next(), seats, place);
                if (passenger != null) _passengers.Add(passenger);
            }
            if (_passengers.Count > 0 && Driver == null) ClearWindows();
        }

        public void Add(TownPassenger p) => _passengers.Add(p);
        public void Remove(TownPassenger p) => _passengers.Remove(p);

        private static readonly Dictionary<Material, Material> Clear = new();

        /// <summary>The windows of the models are so shiny that you can't see who is in: use clearer copies of the glass.</summary>
        private void ClearWindows()
        {
            foreach (var r in GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.name.Contains("Glass")) continue;
                var parts = r.sharedMaterials;
                for (int i = 0; i < parts.Length; i++)
                {
                    var glass = parts[i];
                    if (glass == null || glass.renderQueue < 2900) continue;
                    if (!Clear.TryGetValue(glass, out var clear) || clear == null)
                    {
                        clear = new Material(glass) { name = glass.name + " (clear)" };
                        foreach (var id in new[] { "_BaseColor", "_Color" })
                        {
                            if (!clear.HasProperty(id)) continue;
                            var c = clear.GetColor(id);
                            clear.SetColor(id, new Color(c.r * 0.5f, c.g * 0.5f, c.b * 0.5f, 0.05f));
                        }
                        foreach (var id in new[] { "_Smoothness", "_Glossiness" }) if (clear.HasProperty(id)) clear.SetFloat(id, 0.2f);
                        if (clear.HasProperty("_Metallic")) clear.SetFloat("_Metallic", 0f);
                        if (clear.HasProperty("_EnvironmentReflections")) clear.SetFloat("_EnvironmentReflections", 0f);
                        clear.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); // the sky in the glass hides the driver
                        Clear[glass] = clear;
                    }
                    parts[i] = clear;
                }
                r.sharedMaterials = parts;
            }
        }

        /// <summary>Height of the roof over the driver, from the parts of the model; high when there is no roof.</summary>
        internal static float RoofAtSeat(Transform car)
        {
            Transform wheel = null;
            foreach (var t in car.GetComponentsInChildren<Transform>()) if (TownDriver.IsSteeringWheel(t)) { wheel = t; break; }
            if (wheel == null) return 10f;
            var ray = new Ray(wheel.position - car.forward * 0.55f + Vector3.up * 5f, Vector3.down);
            float roof = float.MinValue;
            foreach (var r in car.GetComponentsInChildren<MeshFilter>())
            {
                if (r.sharedMesh == null || !r.TryGetComponent<MeshRenderer>(out var shown) || !shown.enabled || r.transform.IsChildOf(wheel)) continue;
                var probe = r.gameObject.AddComponent<MeshCollider>();
                probe.sharedMesh = r.sharedMesh;
                if (probe.Raycast(ray, out var hit, 10f)) roof = Mathf.Max(roof, hit.point.y);
                DestroyImmediate(probe);
            }
            float over = roof - wheel.position.y;
            return over < 0.25f ? 10f : roof - car.position.y; // that was the seat: an open car
        }

        /// <summary>Puts the vehicle on the road between two nodes, <paramref name="along"/> metres after the first.</summary>
        public void Begin(RoadNode from, RoadNode to, float along)
        {
            _from = from; _to = to;
            _line.Clear(); _turns.Clear(); _halts.Clear();
            _cruise = Random.Range(6.5f, 9f) * (IsLong ? 0.8f : 1f);
            Vector3 dir = Flat(to.Position - from.Position).normalized;
            AddLane(from, to, LaneStart(from, to), LaneEnd(from, to));
            Extend();
            _s = Mathf.Clamp(along, _frontAxle - _rear, _turns[0].Enter - 0.5f);
            _halts.RemoveAll(h => h.s < _s + 8f);
            transform.rotation = Quaternion.LookRotation(dir);
            Place(0f);
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
        private static float EndOf(RoadNode n) => n.IsDeadEnd ? 0f : CurveStart;

        private Vector3 LaneStart(RoadNode a, RoadNode b) => InLane(a, b, a.Position, EndOf(a));
        private Vector3 LaneEnd(RoadNode a, RoadNode b) => InLane(a, b, b.Position, -EndOf(b));

        /// <summary>A point of the lane from a to b, some metres along the road from <paramref name="p"/>.</summary>
        private Vector3 InLane(RoadNode a, RoadNode b, Vector3 p, float along)
        {
            Vector3 d = Flat(b.Position - a.Position).normalized, right = new(d.z, 0f, -d.x);
            return p + d * along + right * _town.LaneOffset;
        }

        // ------------------------------------------------------------------ the line to follow

        private void Add(Vector3 p, float maxSpeed)
        {
            p.y = _town.GroundHeight(p, _line.Count > 0 ? _line[^1].P.y : p.y);
            float s = 0f;
            if (_line.Count > 0)
            {
                float step = Flat(p - _line[^1].P).magnitude;
                if (step < 0.05f) return;
                s = _line[^1].S + step;
            }
            _line.Add(new Point { P = p, S = s, MaxSpeed = maxSpeed });
        }

        private void AddStraight(Vector3 a, Vector3 b, float speed)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(Flat(b - a).magnitude / PointStep));
            for (int i = 0; i <= n; i++) Add(Vector3.Lerp(a, b, i / (float)n), speed);
        }

        /// <summary>The lane of a road. A bus drives to the kerb at its stops, and stands parallel to it.</summary>
        private void AddLane(RoadNode from, RoadNode to, Vector3 a, Vector3 b)
        {
            if (Service == null) { AddStraight(a, b, _cruise); return; }
            const float ramp = 9f, toKerb = 0.9f;
            Vector3 d = Flat(to.Position - from.Position).normalized, right = new Vector3(d.z, 0f, -d.x) * Mathf.Sign(_town.LaneOffset);
            float door = _seats.GetOn.z - _frontAxle; // the door is this far before the front axle
            var stops = new List<BusStop>();
            foreach (var stop in Service.Route) if (stop.From == from && stop.To == to) stops.Add(stop);
            stops.Sort((x, y) => x.Door.CompareTo(y.Door));
            int next = 0;
            int n = Mathf.Max(1, Mathf.CeilToInt(Flat(b - a).magnitude / PointStep));
            for (int i = 0; i <= n; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, i / (float)n);
                float along = Vector3.Dot(Flat(p - from.Position), d), pull = 0f;
                foreach (var stop in stops)
                {
                    float at = along - (stop.Door - door);
                    float outside = at > 1f ? at - 1f : at < rearFree() ? rearFree() - at : 0f;
                    pull = Mathf.Max(pull, Mathf.SmoothStep(1f, 0f, outside / ramp));
                }
                Add(p + right * (pull * toKerb), _cruise);
                if (next < stops.Count && along >= stops[next].Door - door)
                {
                    stops[next].Planned++;
                    _halts.Add((_line[^1].S, stops[next++]));
                }
            }

            float rearFree() => -(_frontAxle - _rearAxle) - 1f;
        }

        /// <summary>Chooses a road at the end of this one and adds the way through the junction and along that road.</summary>
        private void Extend()
        {
            var node = _to;
            RoadNode next = null;
            int options = 0;
            foreach (var n in node.Neighbours)
            {
                if (n == _from && !node.IsDeadEnd) continue;
                if (IsLong && node.OnLoop && !n.OnLoop) continue; // too long to turn around at a dead end
                if (Random.Range(0, ++options) == 0) next = n;
            }
            if (Service != null)
            {
                var way = Service.Next(_from, node);
                if (way != null) next = way;
            }
            next ??= _from;

            float end = _line[^1].S;
            Vector3 din = Flat(node.Position - _from.Position).normalized, dout = Flat(next.Position - node.Position).normalized;
            Vector3 rin = new(din.z, 0f, -din.x);
            Vector3 a = _line[^1].P;
            if (next == _from)
            {
                // a wide turn at the end of the road
                float off = _town.LaneOffset;
                for (int i = 1; i <= 24; i++)
                {
                    float t = i / 24f, angle = t * Mathf.PI;
                    float r = Mathf.Lerp(off, TurnRadius, Mathf.Clamp01(Mathf.Sin(angle) * 2f));
                    Add(node.Position + rin * (Mathf.Cos(angle) * r) + din * (Mathf.Sin(angle) * r), 2.4f);
                }
            }
            else
            {
                Vector3 b = LaneStart(node, next);
                bool straight = Vector3.Dot(din, dout) > 0.95f;
                Vector3 middle = a + din * Vector3.Dot(b - a, din);
                int n = Mathf.CeilToInt(Flat(b - a).magnitude / PointStep) + 2;
                for (int i = 1; i <= n; i++)
                {
                    float t = i / (float)n;
                    Add(straight ? Vector3.Lerp(a, b, t) : Vector3.Lerp(Vector3.Lerp(a, middle, t), Vector3.Lerp(middle, b, t), t),
                        straight ? _cruise * 0.8f : TurnSpeed);
                }
            }
            float before = node.IsDeadEnd ? 6f : StopLine - CurveStart;
            _turns.Add(new Turn { Node = node, Exit = next, Enter = end - before, Leave = _line[^1].S + before });
            AddLane(node, next, _line[^1].P, LaneEnd(node, next));
            _from = node; _to = next;
        }

        private Vector3 At(float s, out Vector3 dir)
        {
            int lo = 0, hi = _line.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (_line[mid].S <= s) lo = mid; else hi = mid;
            }
            dir = (_line[hi].P - _line[lo].P).normalized;
            return Vector3.LerpUnclamped(_line[lo].P, _line[hi].P, (s - _line[lo].S) / (_line[hi].S - _line[lo].S));
        }

        // ------------------------------------------------------------------ driving

        private void Update()
        {
            if (_town == null || _line.Count < 2) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            // far enough ahead to know the way back out of a short road end
            while (_line[^1].S - _s < 60f || _turns.Count < 3) Extend();
            if (_s > 120f) Forget(_s - 40f);
            if (_halts.Count > 0 && _halts[0].s - _s < 0.12f && Service != null && !Service.IsBusy)
            {
                _speed = 0f;
                Service.Arrive(_halts[0].stop);
                _halts.RemoveAt(0);
            }

            float allowed = AllowedSpeed();
            float change = allowed < _speed ? (_speed - allowed > 2.5f || allowed == 0f && _speed < 1f ? HardBrake : Brake * 1.3f) : Accelerate * (IsLong ? 0.6f : 1f);
            _speed = Mathf.MoveTowards(_speed, allowed, change * dt);
            float moved = _speed * dt;
            _s += moved;

            for (int i = 0; i < _turns.Count;)
            {
                if (_s - _frontAxle + _rear < _turns[i].Leave) { i++; continue; }
                if (!ComesBack(i)) _turns[i].Node.Leave(this);
                _turns.RemoveAt(i);
            }
            if (moved > 0f) Place(moved);
        }

        /// <summary>
        /// Into a road end too short to wait in: keep the junction until it is out again. Otherwise somebody who wants in
        /// and somebody who wants out would wait for each other forever.
        /// </summary>
        private bool ComesBack(int turn) =>
            _turns[turn].Exit.IsDeadEnd && IsShort(_turns[turn].Node, _turns[turn].Exit) && turn + 2 < _turns.Count && _turns[turn + 2].Node == _turns[turn].Node;

        public static bool IsShort(RoadNode a, RoadNode b) => Flat(a.Position - b.Position).magnitude < 26f;

        private void OnDestroy() { foreach (var t in _turns) if (t.Node != null) t.Node.Leave(this); }

        private void Forget(float before)
        {
            int n = 0;
            while (n < _line.Count - 2 && _line[n + 1].S < before) n++;
            if (n == 0) return;
            float shift = _line[n].S;
            _line.RemoveRange(0, n);
            for (int i = 0; i < _line.Count; i++) { var p = _line[i]; p.S -= shift; _line[i] = p; }
            for (int i = 0; i < _turns.Count; i++) { var t = _turns[i]; t.Enter -= shift; t.Leave -= shift; _turns[i] = t; }
            for (int i = 0; i < _halts.Count; i++) _halts[i] = (_halts[i].s - shift, _halts[i].stop);
            _s -= shift;
            if (_blockedAt < float.MaxValue) _blockedAt -= shift;
        }

        private static float SpeedToStopIn(float metres) => metres <= 0.05f ? 0f : Mathf.Sqrt(2f * Brake * metres);

        private float AllowedSpeed()
        {
            float nose = _s + _front - _frontAxle; // the bumper, along the line
            float look = _speed * _speed / (2f * Brake) + 9f;
            float allowed = _cruise;
            Reason = "";

            void Limit(float v, string why) { if (v < allowed) { allowed = v; Reason = why; } }

            if (Service != null && Service.IsBusy) { Reason = "bus stop"; return 0f; }
            if (_halts.Count > 0) Limit(SpeedToStopIn(_halts[0].s - _s), "to bus stop");

            float vehicleAt = float.MaxValue;
            int first = 0;
            while (first < _line.Count - 1 && _line[first + 1].S < _s) first++;
            for (int i = first; i < _line.Count && _line[i].S < _s + look; i++)
            {
                float d = Mathf.Max(0f, _line[i].S - _s);
                float v = Mathf.Sqrt(_line[i].MaxSpeed * _line[i].MaxSpeed + 2f * Brake * d);
                Limit(v, "curve");
                float ahead = _line[i].S - nose;
                if (ahead < -0.3f) continue;
                if (_town.VehicleAt(_line[i].P, HalfWidth + 0.25f, this)) { vehicleAt = _line[i].S; Limit(SpeedToStopIn(ahead - 2f), "vehicle"); break; }
                if (_town.PersonAt(_line[i].P, HalfWidth + 0.55f)) { Limit(SpeedToStopIn(ahead - 1.6f), "person"); break; }
            }

            // the nose of a long vehicle swings out in a curve
            if (NoseSwings)
                for (int side = -1; side <= 1; side++)
                    if (_town.PersonAt(Nose(side), 0.95f)) Limit(0f, "person");
            // and its tail to the other side
            if (IsLong && Mathf.Abs(_steer) > 2f)
                for (float along = 0f; along < 3f; along += 0.9f)
                    if (_town.PersonAt(Centre - transform.forward * (HalfLength - along) - transform.right * (Mathf.Sign(_steer) * HalfWidth), 0.8f)) Limit(0f, "person");

            // the junction: one vehicle at a time, and only the first one of the row asks
            foreach (var t in _turns)
            {
                float d = t.Enter - nose;
                if (t.Node.Owner == this) continue;
                if (d > look) break;
                if (_halts.Count > 0 && _halts[0].s - _s < t.Enter - nose + 0.5f) break; // first the bus stop; don't keep the junction meanwhile
                if (vehicleAt < t.Enter || !t.Node.Ask(this, RoomAfter(t))) Limit(SpeedToStopIn(d - 0.3f), "junction");
                break;
            }

            // things without a brain: a parked car, a box
            if (Time.time >= _nextCheck)
            {
                _nextCheck = Time.time + Random.Range(0.18f, 0.26f);
                _blockedAt = float.MaxValue;
                for (float s = nose + 0.4f; s < nose + look && s < _line[^1].S; s += 1.2f)
                {
                    int n = Physics.OverlapSphereNonAlloc(At(s, out _) + Vector3.up * 1.05f, 0.7f, Hits, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < n; i++)
                        if (!_own.Contains(Hits[i]) && !_town.IsAgent(Hits[i])) { _blockedAt = s; _blockedBy = Hits[i].name; break; }
                    if (_blockedAt < float.MaxValue) break;
                }
            }
            if (_blockedAt < float.MaxValue) Limit(SpeedToStopIn(_blockedAt - nose - 1.6f), _blockedBy);
            return allowed;
        }

        /// <summary>Is the start of the road behind the junction free, so nobody has to stop on the junction?</summary>
        private bool RoomAfter(in Turn turn)
        {
            // a small dead end: one at a time, else those who want in and those who want out block each other
            if (turn.Exit.IsDeadEnd && Flat(turn.Exit.Position - turn.Node.Position).magnitude < 40f && _town.VehicleOnRoad(turn.Node, turn.Exit, this)) return false;
            float need = HalfLength * 2f + 2.5f;
            for (float s = turn.Leave - 5f; s < turn.Leave + need && s < _line[^1].S; s += 1.5f)
                if (_town.VehicleAt(At(s, out _), HalfWidth, this, 1.5f)) return false;
            return true;
        }

        private void Place(float moved)
        {
            Vector3 front = At(_s, out var lineDir), rear = At(Mathf.Max(0f, _s - (_frontAxle - _rearAxle)), out _);
            Vector3 forward = front - rear;
            if (forward.sqrMagnitude < 0.01f) forward = lineDir;
            var rotation = Quaternion.LookRotation(forward.normalized);
            transform.SetPositionAndRotation(rear - rotation * Vector3.forward * _rearAxle, rotation);

            _spin += moved;
            _steer = Mathf.Lerp(_steer, Mathf.Clamp(Vector3.SignedAngle(Flat(forward), Flat(lineDir), Vector3.up), -35f, 35f), 0.25f);
            foreach (var w in _wheels)
                w.T.rotation = rotation * Quaternion.Euler(0f, w.Front ? _steer : 0f, 0f) * Quaternion.Euler(_spin / w.Radius * Mathf.Rad2Deg % 360f, 0f, 0f) * w.Rest;
        }

        /// <summary>Will this vehicle be at a place in the next seconds (or is it there now)? Follows its way around corners.</summary>
        public bool WillPass(Vector3 p, float seconds, float margin)
        {
            if (Covers(p, margin)) return true;
            if (_speed < 0.3f) return false; // it stands, and will see people before it drives on
            float r = HalfWidth + margin, to = _s + _front - _frontAxle + _speed * seconds + 1f;
            foreach (var point in _line)
            {
                if (point.S < _s - (_frontAxle - _rearAxle)) continue;
                if (point.S > to) break;
                if (Flat(point.P - p).sqrMagnitude < r * r) return true;
            }
            return false;
        }

        /// <summary>Metres from a point to the body.</summary>
        public float Distance(Vector3 p)
        {
            Vector3 d = p - Centre;
            float x = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(d, transform.right)) - HalfWidth), z = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(d, transform.forward)) - HalfLength);
            return Mathf.Sqrt(x * x + z * z);
        }

        private bool NoseSwings => IsLong && Mathf.Abs(_steer) > 4f;
        private Vector3 Nose(int side) => Centre + transform.forward * (HalfLength + 0.9f) + transform.right * (side * 0.9f);

        /// <summary>Is this place (nearly) under it, or on the next metres of its way?</summary>
        public bool Needs(Vector3 p)
        {
            if (Distance(p) < (IsLong ? 0.9f : 0.4f)) return true;
            if (NoseSwings)
                for (int side = -1; side <= 1; side++)
                    if (Flat(Nose(side) - p).sqrMagnitude < 1.1f) return true;
            float r = HalfWidth + 0.65f, to = _s + _front - _frontAxle + 5f;
            foreach (var point in _line)
            {
                if (point.S < _s) continue;
                if (point.S > to) break;
                if (Flat(point.P - p).sqrMagnitude < r * r) return true;
            }
            return false;
        }

        /// <summary>Is a point on (or within <paramref name="margin"/> of) this vehicle?</summary>
        public bool Covers(Vector3 p, float margin)
        {
            Vector3 d = p - Centre;
            return Mathf.Abs(Vector3.Dot(d, transform.right)) < HalfWidth + margin && Mathf.Abs(Vector3.Dot(d, transform.forward)) < HalfLength + 0.3f;
        }
    }
}
