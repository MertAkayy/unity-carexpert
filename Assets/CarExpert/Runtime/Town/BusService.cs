using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// Makes a <see cref="TownVehicle"/> with <see cref="PassengerSeats"/> a real bus: chooses the roads so that it comes to
    /// every stop in turn, opens the doors there, lets people off and then on, and drives on when all are inside.
    /// </summary>
    public class BusService : MonoBehaviour
    {
        private const float DoorTime = 0.9f;

        private struct Leaf
        {
            public Transform T;
            public Quaternion Shut;
            public float Open;
        }

        private readonly List<Leaf> _doors = new();
        private readonly List<BusStop> _route = new();
        private int _usual;
        private TownLife _town;
        private TownVehicle _bus;
        private PassengerSeats _seats;

        /// <summary>Stands at a stop.</summary>
        public bool IsBusy { get; private set; }
        /// <summary>0 = shut, 1 = open.</summary>
        public float Doors { get; private set; }
        public IReadOnlyList<BusStop> Route => _route;
        public int GotOn { get; private set; }
        public int GotOff { get; private set; }

        public void Begin(TownLife town, TownVehicle bus, PassengerSeats seats)
        {
            _town = town; _bus = bus; _seats = seats;
            foreach (Transform t in transform)
            {
                if (!t.name.Contains("Door") || !t.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;
                // the hinge is at the side the leaf doesn't reach to; it opens to the outside
                _doors.Add(new Leaf { T = t, Shut = t.localRotation, Open = Mathf.Sign(filter.sharedMesh.bounds.center.z) * 88f });
            }
        }

        // ------------------------------------------------------------------ the way

        /// <summary>The roads to start on: those from where the most stops can be reached without turning around.</summary>
        public List<(RoadNode, RoadNode)> StartRoads(List<(RoadNode, RoadNode)> roads, IReadOnlyList<BusStop> stops)
        {
            var best = new List<(RoadNode, RoadNode)>();
            foreach (var (a, b) in roads)
            {
                if (!a.OnLoop || !b.OnLoop) continue;
                var found = new List<BusStop>();
                foreach (var stop in stops) if (FirstStep(a, b, stop, out _, out _)) found.Add(stop);
                if (found.Count > _route.Count) { best.Clear(); _route.Clear(); _route.AddRange(found); }
                if (found.Count > 0 && found.Count == _route.Count && found.TrueForAll(_route.Contains)) best.Add((a, b));
            }
            return best.Count > 0 ? best : roads;
        }

        /// <summary>The road to take at a junction: to the stop where the bus hasn't been for the longest time.</summary>
        public RoadNode Next(RoadNode from, RoadNode at)
        {
            RoadNode next = null;
            int planned = int.MaxValue, roads = int.MaxValue;
            foreach (var stop in _route)
            {
                if (stop.Planned > planned || !FirstStep(from, at, stop, out var step, out int count)) continue;
                if (stop.Planned == planned && count >= roads) continue;
                planned = stop.Planned; roads = count; next = step;
            }
            return next;
        }

        private static bool FirstStep(RoadNode from, RoadNode at, BusStop stop, out RoadNode first, out int count)
        {
            var queue = new Queue<(RoadNode from, RoadNode to, RoadNode first, int count)>();
            var seen = new HashSet<(RoadNode, RoadNode)>();
            queue.Enqueue((from, at, null, 0));
            while (queue.Count > 0)
            {
                var q = queue.Dequeue();
                foreach (var n in q.to.Neighbours)
                {
                    if (n == q.from || !n.OnLoop || !q.to.OnLoop || !seen.Add((q.to, n))) continue;
                    first = q.first != null ? q.first : n;
                    count = q.count + 1;
                    if (q.to == stop.From && n == stop.To) return true;
                    queue.Enqueue((q.to, n, first, count));
                }
            }
            first = null; count = 0;
            return false;
        }

        // ------------------------------------------------------------------ at the stop

        public void Arrive(BusStop stop)
        {
            if (IsBusy) return;
            if (_usual == 0) _usual = _bus.Passengers.Count;
            IsBusy = true;
            StartCoroutine(Serve(stop));
        }

        private IEnumerator Serve(BusStop stop)
        {
            yield return new WaitForSeconds(0.4f);
            yield return Move(1f);

            // first people get off, through the door in the middle
            var sitting = new List<TownPassenger>();
            foreach (var p in _bus.Passengers) if (p.Sits) sitting.Add(p);
            // about as many as get on, so the bus stays as full as it was
            int off = Mathf.Clamp(stop.WaitingCount + Mathf.RoundToInt((sitting.Count - _usual) * 0.35f + Random.Range(-1f, 1f)), 0, 6);
            var leaving = new List<TownPassenger>();
            for (int i = 0; i < off && sitting.Count > 0; i++)
            {
                int k = Random.Range(0, sitting.Count);
                var p = sitting[k];
                sitting.RemoveAt(k);
                float along = _seats.GetOff.z - _seats.GetOn.z;
                if (!stop.Sidewalk(along - Random.Range(0f, 2.5f), out var place) && !stop.Sidewalk(along, out place)) break;
                p.GetOff(place);
                leaving.Add(p);
                GotOff++;
                yield return new WaitForSeconds(Random.Range(0.8f, 1.4f));
            }
            for (float t = 0f; t < 25f && leaving.Exists(p => p != null && p.transform.parent == transform); t += Time.deltaTime) yield return null;

            // then the others get on at the front
            var coming = new List<TownPassenger>();
            for (int i = 0; i < _seats.Places.Length; i++)
            {
                var walker = stop.NextWaiting();
                int seat = walker != null ? FreeSeat() : -1;
                if (seat < 0) break;
                stop.Release(walker);
                var p = TownPassenger.Board(_town, _bus, walker, _seats, seat);
                _bus.Add(p);
                coming.Add(p);
                GotOn++;
                yield return new WaitForSeconds(Random.Range(1.2f, 1.7f));
            }
            for (float t = 0f; t < 25f && coming.Exists(p => !p.IsInside); t += Time.deltaTime) yield return null;

            yield return new WaitForSeconds(0.5f);
            yield return Move(0f);
            yield return new WaitForSeconds(0.4f);
            stop.Served++;
            IsBusy = false;
        }

        private int FreeSeat()
        {
            var free = new List<int>();
            for (int i = 0; i < _seats.Places.Length; i++) free.Add(i);
            foreach (var p in _bus.Passengers) free.Remove(p.Place);
            return free.Count == 0 ? -1 : free[Random.Range(0, free.Count)];
        }

        private IEnumerator Move(float to)
        {
            while (!Mathf.Approximately(Doors, to))
            {
                Doors = Mathf.MoveTowards(Doors, to, Time.deltaTime / DoorTime);
                float t = Mathf.SmoothStep(0f, 1f, Doors);
                foreach (var d in _doors) d.T.localRotation = Quaternion.Euler(0f, d.Open * t, 0f) * d.Shut;
                yield return null;
            }
        }
    }
}
