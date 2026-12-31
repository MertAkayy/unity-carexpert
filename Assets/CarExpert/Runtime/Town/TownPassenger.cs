using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// Somebody in a bus. Sits with the hands on the legs, looks out of the window, at the player when close, and leans a
    /// little in the curves. Walks through the bus to a seat after getting on, and to the door to get off. Everything is
    /// measured from the bus, so it may drive meanwhile.
    /// </summary>
    public class TownPassenger : MonoBehaviour
    {
        private enum State { Sits, SitsDown, StandsUp, Walks }

        private const float HipsOverSeat = 0.1f, WalkSpeed = 1.25f, ChangeTime = 0.9f;

        private static readonly HumanBodyBones[] Used =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
        };

        /// <summary>How somebody sits or stands: place in the bus and all bones.</summary>
        private sealed class Posture
        {
            public Vector3 Place, Hips;
            public Quaternion Turn;
            public readonly Quaternion[] Bones = new Quaternion[15];
        }

        private readonly Transform[] _bones = new Transform[15];
        private readonly Posture _a = new(), _b = new();
        private readonly List<Vector3> _path = new();
        private TownVehicle _car;
        private TownLife _town;
        private PersonPose _pose;
        private PassengerSeats _seats;
        private Quaternion _spineRest, _headRest; // relative to this
        private Renderer[] _renderers;
        private State _state;
        private float _look, _wanted, _nextLook, _lean, _t, _speed;
        private bool _getsOff;

        /// <summary>The number of the seat.</summary>
        public int Place { get; private set; }
        public bool Sits => _state == State.Sits;
        /// <summary>In the bus: it may drive on.</summary>
        public bool IsInside => _state != State.Walks || transform.localPosition.x < _seats.GetOn.x - 0.1f && transform.localPosition.y > _seats.GetOn.y - 0.1f;

        /// <summary>Puts a new person on a seat. The vehicle must stand unturned.</summary>
        public static TownPassenger Seat(TownLife town, TownVehicle car, GameObject person, PassengerSeats seats, int place)
        {
            if (person == null) return null;
            var passenger = Instantiate(person, car.transform).AddComponent<TownPassenger>();
            passenger.name = person.name;
            foreach (var c in passenger.GetComponentsInChildren<Collider>()) c.enabled = false;
            if (!passenger.Enter(town, car, seats, place, new PersonPose(passenger.GetComponentInChildren<Animator>())))
            {
                Destroy(passenger.gameObject);
                return null;
            }
            passenger.TakeSeat();
            passenger._state = State.Sits;
            return passenger;
        }

        /// <summary>Somebody from the bus stop gets on, and walks to a seat.</summary>
        public static TownPassenger Board(TownLife town, TownVehicle car, TownWalker walker, PassengerSeats seats, int place)
        {
            var pose = walker.TakeAway();
            walker.transform.SetParent(car.transform, true);
            var passenger = walker.gameObject.AddComponent<TownPassenger>();
            passenger.Enter(town, car, seats, place, pose);
            var door = seats.GetOn;
            passenger._path.Add(new Vector3(2.2f, passenger.transform.localPosition.y, door.z));
            passenger._path.Add(new Vector3(1.6f, passenger.transform.localPosition.y, door.z));
            passenger._path.Add(door);
            passenger._path.Add(new Vector3(0.35f, door.y, door.z - 0.5f));
            passenger._path.Add(new Vector3(0f, door.y, door.z - 0.95f));
            passenger._path.Add(seats.Beside(place));
            passenger._state = State.Walks;
            return passenger;
        }

        /// <summary>Stands up, walks to the door and to a place on the sidewalk (in the world), and is a walker again there.</summary>
        public void GetOff(Vector3 sidewalk)
        {
            if (_state != State.Sits) return;
            _getsOff = true;
            var door = _seats.GetOff;
            Vector3 to = _car.transform.InverseTransformPoint(sidewalk), aisle = _seats.Beside(Place);
            _path.Clear();
            _path.Add(new Vector3(0f, door.y, door.z));
            _path.Add(door);
            _path.Add(new Vector3(1.6f, to.y, door.z));
            _path.Add(new Vector3(2.2f, to.y, door.z));
            _path.Add(to);

            Read(_a);
            _pose.Reset();
            transform.localPosition = aisle;
            transform.localRotation = Quaternion.LookRotation(new Vector3(0f, 0f, door.z > aisle.z ? 1f : -1f));
            _pose.Tick(0f, 0f, 0f, 1f);
            Read(_b);
            Show(0f);
            _t = 0f;
            _state = State.StandsUp;
        }

        private bool Enter(TownLife town, TownVehicle car, PassengerSeats seats, int place, PersonPose pose)
        {
            _town = town; _car = car; _seats = seats; _pose = pose;
            Place = place;
            if (pose == null || !pose.IsValid) return false;
            var animator = GetComponentInChildren<Animator>();
            for (int i = 0; i < Used.Length; i++)
                if ((_bones[i] = animator.GetBoneTransform(Used[i])) == null) return false;
            _renderers = GetComponentsInChildren<Renderer>();
            TownDriver.Brighten(_renderers);
            foreach (var r in _renderers) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; // the bus has a shadow
            return true;
        }

        private void TakeSeat()
        {
            var place = _seats.Places[Place];
            _pose.Reset();
            transform.localRotation = Quaternion.Euler(0f, place.facing, 0f);
            transform.position += _car.transform.TransformPoint(place.position + Vector3.up * HipsOverSeat) - _bones[0].position;

            // leans against the back of the seat
            Transform spine = _bones[1], head = _bones[2];
            spine.rotation = Quaternion.AngleAxis(-7f, transform.right) * spine.rotation;
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                Transform thigh = _bones[3 + i * 3], shin = _bones[4 + i * 3], foot = _bones[5 + i * 3];
                Quaternion flat = foot.rotation;
                TownDriver.Aim(thigh, shin, transform.TransformDirection(new Vector3(side * 0.08f, 0.02f, 1f)));
                TownDriver.Aim(shin, foot, transform.TransformDirection(new Vector3(0f, -1f, Random.Range(-0.05f, 0.2f))));
                foot.rotation = flat;
                Vector3 leg = Vector3.Lerp(thigh.position, shin.position, Random.Range(0.55f, 0.8f)) + transform.up * 0.12f;
                TownDriver.Reach(_bones[9 + i * 3], _bones[10 + i * 3], _bones[11 + i * 3], leg,
                    transform.TransformDirection(new Vector3(side * 0.5f, -0.6f, -0.7f)));
            }
            _spineRest = Quaternion.Inverse(transform.rotation) * spine.rotation;
            _headRest = Quaternion.Inverse(transform.rotation) * Quaternion.AngleAxis(7f, transform.right) * head.rotation;
            head.rotation = transform.rotation * _headRest;
            _look = _lean = 0f;
        }

        private void Read(Posture p)
        {
            p.Place = transform.localPosition;
            p.Turn = transform.localRotation;
            p.Hips = _bones[0].localPosition;
            for (int i = 0; i < _bones.Length; i++) p.Bones[i] = _bones[i].localRotation;
        }

        /// <summary>Between the two postures.</summary>
        private void Show(float t)
        {
            t = Mathf.SmoothStep(0f, 1f, t);
            transform.localPosition = Vector3.Lerp(_a.Place, _b.Place, t);
            transform.localRotation = Quaternion.Slerp(_a.Turn, _b.Turn, t);
            _bones[0].localPosition = Vector3.Lerp(_a.Hips, _b.Hips, t);
            for (int i = 0; i < _bones.Length; i++) _bones[i].localRotation = Quaternion.Slerp(_a.Bones[i], _b.Bones[i], t);
        }

        private void LateUpdate()
        {
            if (_car == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            switch (_state)
            {
                case State.Walks: Walk(dt); break;
                case State.SitsDown:
                case State.StandsUp:
                    _t += dt / ChangeTime;
                    Show(Mathf.Clamp01(_t));
                    if (_t >= 1f) { _state = _state == State.SitsDown ? State.Sits : State.Walks; _speed = 0f; }
                    break;
                default: Sit(dt); break;
            }
        }

        private void Walk(float dt)
        {
            if (_path.Count == 0)
            {
                if (_getsOff) { BeWalker(); return; }
                Read(_a);
                TakeSeat();
                Read(_b);
                Show(0f);
                _t = 0f;
                _state = State.SitsDown;
                return;
            }
            Vector3 at = transform.localPosition, to = _path[0] - at, flat = new(to.x, 0f, to.z);
            float left = flat.magnitude;
            if (left < 0.06f) { _path.RemoveAt(0); return; }
            var turn = Quaternion.LookRotation(flat);
            transform.localRotation = Quaternion.RotateTowards(transform.localRotation, turn, 300f * dt);
            float wanted = WalkSpeed * Mathf.Clamp01(1.2f - Quaternion.Angle(transform.localRotation, turn) / 90f);
            _speed = Mathf.MoveTowards(_speed, Mathf.Max(0.15f, wanted), dt * 3f);
            float step = Mathf.Min(left, _speed * dt);
            transform.localPosition = at + to * (step / left);
            _pose.Tick(step, _speed, 0f, dt);
        }

        /// <summary>Has got off: goes on through the town like everybody else.</summary>
        private void BeWalker()
        {
            foreach (var r in _renderers)
            {
                r.SetPropertyBlock(null);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            transform.SetParent(_town.transform, true);
            transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            _car.Remove(this);
            _car = null;
            _town.AddWalker(gameObject.AddComponent<TownWalker>(), transform.position, _pose);
            Destroy(this);
        }

        private void Sit(float dt)
        {
            bool seen = false;
            foreach (var r in _renderers) if (r != null && r.isVisible) { seen = true; break; }
            if (!seen) return;
            if (Time.time > _nextLook)
            {
                _nextLook = Time.time + Random.Range(2f, 7f);
                _wanted = Random.value < 0.4f ? Random.Range(-10f, 10f) : Random.Range(-65f, 65f);
            }
            Vector3 d = transform.InverseTransformPoint(_town.PlayerPosition) - transform.InverseTransformPoint(_bones[2].position);
            float angle = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            d.y = 0f;
            float to = d.magnitude < 7f && Mathf.Abs(angle) < 95f ? Mathf.Clamp(angle, -70f, 70f) : _wanted;
            _look = Mathf.Lerp(_look, to, 1f - Mathf.Exp(-3f * dt));
            // out of the curve
            _lean = Mathf.Lerp(_lean, _car.Steering * Mathf.Clamp01(_car.Speed / 4f) * 0.15f, 1f - Mathf.Exp(-2f * dt));
            Quaternion lean = Quaternion.AngleAxis(_lean, _car.transform.forward);
            _bones[1].rotation = lean * transform.rotation * Quaternion.AngleAxis(_look * 0.12f, Vector3.up) * _spineRest;
            _bones[2].rotation = lean * transform.rotation * Quaternion.AngleAxis(_look, Vector3.up) * _headRest;
        }
    }
}
