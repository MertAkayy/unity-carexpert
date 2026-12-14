using System.Collections.Generic;
using CarExpert.Surface;
using UnityEngine;

namespace CarExpert.Washing
{
    /// <summary>
    /// The water that runs off a car while it is washed. It keeps a rough copy of how dirty each part of the car
    /// still is (the real dirt lives on the GPU), so rinsing a dirty spot sends brown water to the floor and
    /// rinsing a clean spot only clear water. The water drips off under the car a moment later and pools on the
    /// floor (<see cref="DirtyWaterFloor"/>). Added to the car automatically by the washer.
    /// </summary>
    [DisallowMultipleComponent]
    public class WashRunoff : MonoBehaviour
    {
        [Tooltip("Water reaching the floor per second of rinsing (foam: a third of it).")]
        [SerializeField] private float waterPerSecond = 110f;
        [Tooltip("How much of the dirt washed off ends up in the water on the floor.")]
        [SerializeField] private float dirtToFloor = 150f;
        [Tooltip("Seconds before the rinsed water reaches the floor (min, max).")]
        [SerializeField] private Vector2 dripDelay = new(0.6f, 1.5f);

        private const float CellSize = 0.15f; // metres, car-local
        private const float FoamFilm = 0.01f; // same as in CarSurfaceBrush.compute

        private struct Drop { public float Time; public Vector3 Local; public float Water, Dirt; }

        private CarSurface _car;
        private readonly Dictionary<Vector3Int, Vector3> _cells = new(); // (dirt, foam, time foam was last set)
        private readonly List<Drop> _drops = new();
        private Bounds _localBounds;          // car-local, from its renderers
        private Vector3 _accPos;
        private float _accWater, _accDirt, _accWeight, _accTimer;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        public static WashRunoff For(CarSurface car)
        {
            if (car == null) return null;
            var r = car.GetComponent<WashRunoff>();
            return r != null ? r : car.gameObject.AddComponent<WashRunoff>();
        }

        private void Awake()
        {
            _car = GetComponent<CarSurface>();
            if (_car != null) _car.SurfaceReset += _cells.Clear;

            bool any = false;
            foreach (var r in GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                var b = r.bounds;
                // world AABB corners -> car-local AABB
                for (int k = 0; k < 8; k++)
                {
                    var c = new Vector3((k & 1) == 0 ? b.min.x : b.max.x, (k & 2) == 0 ? b.min.y : b.max.y, (k & 4) == 0 ? b.min.z : b.max.z);
                    var l = transform.InverseTransformPoint(c);
                    if (!any) { _localBounds = new Bounds(l, Vector3.zero); any = true; }
                    else _localBounds.Encapsulate(l);
                }
            }
            if (!any) _localBounds = new Bounds(Vector3.zero, new Vector3(1.8f, 1.4f, 4.5f));
        }

        private void OnDestroy()
        {
            if (_car != null) _car.SurfaceReset -= _cells.Clear;
        }

        /// <summary>The washer hits the car: work out how much dirt this washes off and send the water to the floor.</summary>
        public void Wash(Vector3 worldPoint, in SurfaceBrush brush, bool rinsing, float deltaTime)
        {
            Vector3 local = transform.InverseTransformPoint(worldPoint);
            float r = Mathf.Max(0.05f, brush.RadiusMeters);
            float start = _car != null ? _car.StartDirt : 0.8f;
            float settle = _car != null && _car.FoamSettleTime > 0f ? 1f / _car.FoamSettleTime : 0f;
            float now = Time.time;

            // same maths as the GPU brush, on a coarse grid
            int rc = Mathf.CeilToInt(r / CellSize);
            var centre = Vector3Int.FloorToInt(local / CellSize);
            float removed = 0f;
            int count = 0;
            for (int z = -rc; z <= rc; z++)
            for (int y = -rc; y <= rc; y++)
            for (int x = -rc; x <= rc; x++)
            {
                var key = new Vector3Int(centre.x + x, centre.y + y, centre.z + z);
                Vector3 p = ((Vector3)key + Vector3.one * 0.5f) * CellSize;
                float d = Vector3.Distance(p, local) / r;
                if (d > 1f) continue;
                float f = 1f - Smooth(0.45f, 1f, d);
                if (!_cells.TryGetValue(key, out var s)) s = new Vector3(start, 0f, now);
                float foam = Mathf.Max(0f, s.y - (now - s.z) * settle);
                if (s.x > 0f) foam = Mathf.Max(foam, Mathf.Min(s.y, FoamFilm));
                float dirt = Mathf.Clamp01(s.x - (brush.DirtRemove + brush.DirtRemoveFoamBoost * foam) * deltaTime * f);
                float newFoam = Mathf.Clamp01(foam + (brush.FoamAdd - brush.FoamRemove) * deltaTime * f);
                if (brush.FoamRemove > 0f && foam > 0.0005f)
                {
                    // foamed dirt leaves together with the foam
                    dirt = Mathf.Min(Mathf.Clamp01(dirt - brush.FoamRemove * deltaTime * f), s.x * Mathf.Clamp01(newFoam / foam));
                    if (dirt > 0f) newFoam = Mathf.Max(newFoam, Mathf.Min(foam, FoamFilm));
                }
                removed += s.x - dirt;
                _cells[key] = new Vector3(dirt, newFoam, now);
                count++;
            }
            float dirtMass = count > 0 ? removed / count * Mathf.PI * r * r : 0f;

            float water = waterPerSecond * deltaTime * (rinsing ? 1f : 0.35f);
            _accWater += water;
            _accDirt += dirtMass * dirtToFloor;
            _accPos += local * water;
            _accWeight += water;
            _accTimer += deltaTime;
            if (_accTimer >= 0.1f) FlushAccumulated();
        }

        private void FlushAccumulated()
        {
            if (_accWeight <= 0f) { _accTimer = 0f; return; }
            Vector3 local = _accPos / _accWeight;
            // the water runs down the body and drips off underneath it, a little in from where it was sprayed
            Vector3 c = _localBounds.center, e = _localBounds.extents;
            local.x = Mathf.Clamp(local.x, c.x - e.x + 0.25f, c.x + e.x - 0.25f);
            local.z = Mathf.Clamp(local.z, c.z - e.z + 0.25f, c.z + e.z - 0.25f);
            local.x = Mathf.Lerp(local.x, c.x, 0.25f);
            local.z = Mathf.Lerp(local.z, c.z, 0.15f);
            local.y = _localBounds.min.y + 0.4f;
            _drops.Add(new Drop
            {
                Time = Time.time + Random.Range(dripDelay.x, dripDelay.y),
                Local = local, Water = _accWater, Dirt = _accDirt,
            });
            _accPos = Vector3.zero;
            _accWater = _accDirt = _accWeight = _accTimer = 0f;
        }

        private void Update()
        {
            // a short burst of spraying still sends what it collected
            if (_accWeight > 0f && (_accTimer += Time.deltaTime) >= 0.25f) FlushAccumulated();

            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                if (_drops[i].Time > Time.time) continue;
                var drop = _drops[i];
                _drops.RemoveAt(i);
                Pour(drop);
            }
        }

        private void Pour(Drop drop)
        {
            Vector3 from = transform.TransformPoint(drop.Local);
            if (!FindFloor(from, out var hit)) return;
            if (!FloorSurface.Resolve(hit, from, out var floor)) return;
            var area = DirtyWaterFloor.Get(floor, WorldBounds());
            if (area != null) area.AddWater(floor.Point, 0.3f, drop.Water, drop.Dirt);
        }

        private bool FindFloor(Vector3 from, out RaycastHit floor)
        {
            floor = default;
            int n = Physics.RaycastNonAlloc(new Ray(from, Vector3.down), _hits, 4f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                if (h.collider.transform.IsChildOf(transform) || h.collider.attachedRigidbody != null) continue;
                if (h.normal.y < 0.6f || h.distance >= best) continue;
                best = h.distance;
                floor = h;
            }
            return best < float.MaxValue;
        }

        private Bounds WorldBounds()
        {
            var b = new Bounds(transform.TransformPoint(_localBounds.center), Vector3.zero);
            Vector3 c = _localBounds.center, e = _localBounds.extents;
            for (int k = 0; k < 8; k++)
                b.Encapsulate(transform.TransformPoint(c + new Vector3((k & 1) == 0 ? -e.x : e.x, (k & 2) == 0 ? -e.y : e.y, (k & 4) == 0 ? -e.z : e.z)));
            return b;
        }

        private static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }
    }
}
