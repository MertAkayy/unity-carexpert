using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// A bus stop: put it on the sign next to the road. The bus stops with its front door at the sign, on the lane next to it.
    /// People wait here, at places on the sidewalk that are found when the game starts.
    /// </summary>
    public class BusStop : MonoBehaviour
    {
        private sealed class Spot
        {
            public Vector3 P;
            public TownWalker Who;
        }

        private static readonly float[] Along = { 1.1f, -1.1f, 1.9f, -1.9f, 2.7f, -2.7f };
        private readonly List<Spot> _spots = new();
        private TownLife _town;
        private Vector3 _dir, _right;

        /// <summary>The road it is at, in driving direction.</summary>
        public RoadNode From { get; private set; }
        public RoadNode To { get; private set; }
        /// <summary>Metres from <see cref="From"/> to the place of the front door.</summary>
        public float Door { get; private set; }
        /// <summary>How often a bus has planned to come here.</summary>
        public int Planned { get; set; }
        /// <summary>How often a bus has been here (for tests).</summary>
        public int Served { get; set; }
        public int Places => _spots.Count;

        /// <summary>Finds the lane and the sidewalk. False when there is none, or too little road for a bus to stop.</summary>
        public bool Open(TownLife town, IReadOnlyList<RoadNode> nodes)
        {
            _town = town;
            _spots.Clear();
            From = To = null;
            float best = 10f;
            Vector3 at = Flat(transform.position);
            foreach (var a in nodes) foreach (var b in a.Neighbours)
            {
                Vector3 d = Flat(b.Position - a.Position), p = at - Flat(a.Position);
                float length = d.magnitude;
                d /= length;
                Vector3 right = new(d.z, 0f, -d.x);
                float along = Vector3.Dot(p, d), side = Vector3.Dot(p, right) * Mathf.Sign(town.LaneOffset);
                if (along < 0f || along > length || side < 0f || side > best) continue;
                best = side;
                From = a; To = b; Door = along; _dir = d; _right = right * Mathf.Sign(town.LaneOffset);
            }
            if (From == null || !From.OnLoop || !To.OnLoop) return false; // a bus can't turn around at a dead end
            float road = Flat(To.Position - From.Position).magnitude;
            if (Door < 24f || Door > road - 15f)
            {
                Debug.LogWarning($"[CarExpert] {name}: too close to a junction for a bus. Keep 24 m after a junction and 15 m before the next one.", this);
                return false;
            }
            foreach (float a in Along) if (Sidewalk(a, out var p)) _spots.Add(new Spot { P = p });
            return _spots.Count > 0;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>The sidewalk at the kerb, some metres before (+) or behind the front door.</summary>
        public bool Sidewalk(float along, out Vector3 place)
        {
            Vector3 middle = From.Position + _dir * (Door + along);
            for (float off = 4.5f; off < 9f; off += 0.25f)
            {
                place = middle + _right * off;
                if (_town.Walks.KindAt(place) != WalkMap.Sidewalk || _town.Walks.KindAt(place + _right * 0.5f) != WalkMap.Sidewalk) continue;
                place += _right * 0.4f;
                place.y = _town.GroundHeight(place, transform.position.y);
                return true;
            }
            place = middle;
            return false;
        }

        public Vector3 Road => From.Position + _dir * Door;
        public Vector3 Coming => Road - _dir * 30f;

        public bool HasRoom
        {
            get { foreach (var s in _spots) if (s.Who == null) return true; return false; }
        }

        /// <summary>Keeps a place to wait for somebody.</summary>
        public bool Reserve(TownWalker who, out Vector3 place)
        {
            foreach (var s in _spots)
            {
                if (s.Who != null) continue;
                s.Who = who;
                place = s.P;
                return true;
            }
            place = default;
            return false;
        }

        public void Release(TownWalker who)
        {
            foreach (var s in _spots) if (s.Who == who) s.Who = null;
        }

        public bool IsPlaceOf(TownWalker who, Vector3 at)
        {
            foreach (var s in _spots) if (s.Who == who) return Flat(s.P - at).sqrMagnitude < 0.36f;
            return false;
        }

        /// <summary>The next one who is really here and wants to get on.</summary>
        public TownWalker NextWaiting()
        {
            foreach (var s in _spots) if (s.Who != null && s.Who.WaitsForBus) return s.Who;
            return null;
        }

        public int WaitingCount
        {
            get { int n = 0; foreach (var s in _spots) if (s.Who != null && s.Who.WaitsForBus) n++; return n; }
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.2f, 0.6f, 1f);
            Gizmos.DrawSphere(transform.position + Vector3.up * 3f, 0.35f);
            foreach (var s in _spots) Gizmos.DrawWireSphere(s.P, 0.25f);
        }
    }
}
