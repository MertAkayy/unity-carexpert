using System.Collections.Generic;
using CarExpert.Player;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// Brings the town to life: puts random people on the sidewalks and random vehicles on the roads when the game starts.
    /// The roads are the <see cref="RoadNode"/>s below this object, the sidewalks are in the <see cref="WalkMap"/>.
    /// </summary>
    public class TownLife : MonoBehaviour
    {
        [Header("People")]
        [SerializeField] private GameObject[] people = new GameObject[0];
        [SerializeField, Range(0, 60)] private int peopleCount = 18;

        [Tooltip("How often somebody who chooses where to go next goes to a shop.")]
        [SerializeField, Range(0f, 1f)] private float shopping = 0.45f;

        [Header("Vehicles")]
        [SerializeField] private GameObject[] vehicles = new GameObject[0];
        [SerializeField, Range(0, 30)] private int vehicleCount = 12;
        [Tooltip("Metres from the middle of the road to the middle of the lane (right-hand traffic; negative = left-hand).")]
        [SerializeField] private float laneOffset = 2.5f;

        [Tooltip("Who sits at the wheel. Empty = the people from the list above.")]
        [SerializeField] private GameObject[] drivers = new GameObject[0];

        private readonly List<TownWalker> _walkers = new();
        private readonly List<TownVehicle> _cars = new();
        private readonly List<Shop> _shops = new();
        private readonly List<Vector3> _around = new();
        private static readonly RaycastHit[] Ground = new RaycastHit[12];
        private Transform _player;
        private int _plannedFrame = -1;

        public WalkMap Walks { get; private set; }
        public float LaneOffset => laneOffset;
        public IReadOnlyList<TownWalker> Walkers => _walkers;
        public IReadOnlyList<TownVehicle> Vehicles => _cars;
        public IReadOnlyList<Shop> Shops => _shops;
        public Vector3 PlayerPosition => _player != null ? _player.position : new Vector3(0f, -1000f, 0f);

        public GameObject[] PeoplePrefabs { get => people; set => people = value; }
        public GameObject[] DriverPrefabs { get => drivers; set => drivers = value; }
        public GameObject[] VehiclePrefabs { get => vehicles; set => vehicles = value; }

        private void Start()
        {
            var player = FindFirstObjectByType<FirstPersonController>();
            if (player != null) _player = player.transform;
            Walks = GetComponentInChildren<WalkMap>();
            Physics.SyncTransforms();
            AddVehicles();
            foreach (var shop in FindObjectsByType<Shop>(FindObjectsSortMode.None))
            {
                shop.Open(this);
                if (shop.IsOpen) _shops.Add(shop);
            }
            AddPeople();
        }

        private void AddPeople()
        {
            if (peopleCount == 0 || people.Length == 0) return;
            if (Walks != null) Walks.Prepare();
            if (Walks == null || !Walks.IsReady)
            {
                Debug.LogWarning("[CarExpert] Town Life: no sidewalks. Run Tools > CarExpert > Town > Scan Sidewalks.", this);
                return;
            }
            var kinds = new Deck(people);
            for (int i = 0; i < peopleCount; i++)
            {
                var prefab = kinds.Next();
                if (prefab == null) continue;
                Vector3 place = Walks.RandomPlace();
                for (int tries = 0; tries < 20 && PersonAt(place, 3f); tries++) place = Walks.RandomPlace();
                var walker = Instantiate(prefab, place, Quaternion.identity, transform).AddComponent<TownWalker>();
                walker.name = prefab.name;
                walker.Begin(this, place);
                _walkers.Add(walker);
                // somebody is shopping already when the game starts
                if (i < _shops.Count * 2 && _shops[i % _shops.Count].HasRoom) walker.StartInShop(_shops[i % _shops.Count]);
            }
        }

        private void AddVehicles()
        {
            var nodes = GetComponentsInChildren<RoadNode>();
            RoadNode.Connect(nodes);
            var roads = new List<(RoadNode, RoadNode)>();
            foreach (var n in nodes) foreach (var other in n.Neighbours)
                if (!TownVehicle.IsShort(n, other)) roads.Add((n, other));
            if (vehicleCount == 0 || vehicles.Length == 0 || roads.Count == 0) return;

            var kinds = new Deck(vehicles);
            var who = drivers.Length > 0 ? drivers : people;
            var atWheel = who.Length > 0 ? new Deck(who) : null;
            for (int i = 0; i < vehicleCount; i++)
            {
                var prefab = kinds.Next();
                if (prefab == null) continue;
                var car = Instantiate(prefab, new Vector3(0f, -50f, 0f), Quaternion.identity, transform).AddComponent<TownVehicle>();
                car.name = prefab.name;
                car.Measure(this);
                if (atWheel != null) car.AddDriver(atWheel.Next());
                bool placed = false;
                for (int tries = 0; tries < 60 && !placed; tries++)
                {
                    var (a, b) = roads[Random.Range(0, roads.Count)];
                    if (car.IsLong && !(a.OnLoop && b.OnLoop)) continue;
                    float length = Vector3.Distance(a.Position, b.Position);
                    car.Begin(a, b, Random.Range(8f, Mathf.Max(9f, length - 24f)));
                    placed = (car.Centre - PlayerPosition).magnitude > 12f;
                    foreach (var other in _cars)
                        if ((other.Centre - car.Centre).magnitude < other.HalfLength + car.HalfLength + 4f) { placed = false; break; }
                }
                if (placed) _cars.Add(car);
                else Destroy(car.gameObject); // no room left
            }
        }

        /// <summary>Every kind comes once, in random order, before one comes again.</summary>
        private sealed class Deck
        {
            private readonly GameObject[] _all;
            private readonly List<GameObject> _left = new();
            public Deck(GameObject[] all) => _all = all;

            public GameObject Next()
            {
                if (_left.Count == 0) _left.AddRange(_all);
                int i = Random.Range(0, _left.Count);
                var g = _left[i];
                _left.RemoveAt(i);
                return g;
            }
        }

        // ------------------------------------------------------------------ questions people and vehicles ask

        /// <summary>A shop to go to now: not too far, and not full.</summary>
        public Shop ChooseShop(Vector3 from)
        {
            if (_shops.Count == 0 || Random.value > shopping) return null;
            var shop = _shops[Random.Range(0, _shops.Count)];
            return shop.HasRoom && (shop.Door - from).sqrMagnitude < 120f * 120f ? shop : null;
        }

        /// <summary>One walker per frame may look for a way.</summary>
        public bool MayPlan()
        {
            if (_plannedFrame == Time.frameCount) return false;
            _plannedFrame = Time.frameCount;
            return true;
        }

        public bool IsAgent(Collider c) =>
            c.TryGetComponent<TownVehicle>(out _) || c.TryGetComponent<TownWalker>(out _) || (_player != null && c.transform.IsChildOf(_player));

        public bool VehicleAt(Vector3 p, float margin, TownVehicle except, float slowerThan = float.MaxValue)
        {
            foreach (var car in _cars)
                if (car != except && car != null && car.Speed <= slowerThan && car.Covers(p, margin)) return true;
            return false;
        }

        /// <summary>Is somebody on the road here, or about to step here?</summary>
        public bool PersonAt(Vector3 p, float radius)
        {
            float r = radius * radius;
            Vector3 d = PlayerPosition - p;
            if (Mathf.Abs(d.y) < 2f && d.x * d.x + d.z * d.z < r) return true;
            foreach (var w in _walkers)
            {
                if (w == null) continue;
                d = w.transform.position - p;
                if (d.x * d.x + d.z * d.z < r) return true;
                if (!w.IsCrossing) continue;
                d += w.Velocity * 1.5f;
                if (d.x * d.x + d.z * d.z < r) return true;
            }
            return false;
        }

        /// <summary>Would a vehicle come by, or have to brake hard, if somebody started to cross the road here?</summary>
        public bool VehicleComing(Vector3 kerb, Vector3 across, float waited)
        {
            // after a while people get impatient; a vehicle still has time to brake
            float seconds = waited > 6f ? 2f : 4f;
            foreach (var car in _cars)
            {
                if (car == null || (car.Centre - kerb).sqrMagnitude > 3600f) continue;
                for (float d = 1.5f; d < 11f; d += 1.5f)
                    if (car.WillPass(kerb + across * d, seconds, 0.4f)) return true;
            }
            return false;
        }

        /// <summary>Other people (and the player) near a walker.</summary>
        public List<Vector3> PeopleAround(TownWalker me)
        {
            _around.Clear();
            Vector3 at = me.transform.position;
            if ((PlayerPosition - at).sqrMagnitude < 12f) _around.Add(PlayerPosition);
            foreach (var w in _walkers)
                if (w != null && w != me && (w.transform.position - at).sqrMagnitude < 9f) _around.Add(w.transform.position);
            return _around;
        }

        /// <summary>Height of the ground (road, kerb, speed bump), not of things standing on it.</summary>
        public float GroundHeight(Vector3 p, float fallback)
        {
            int n = Physics.RaycastNonAlloc(new Vector3(p.x, fallback + 0.6f, p.z), Vector3.down, Ground, 1.6f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (Ground[i].normal.y < 0.7f || Ground[i].rigidbody != null || Ground[i].collider is CharacterController) continue;
                best = Mathf.Max(best, Ground[i].point.y);
            }
            return best > float.MinValue ? best : fallback;
        }
    }
}
