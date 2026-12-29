using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// A junction, bend or dead end of the town's roads, in the middle of the road. Link it to the nodes its roads lead to
    /// (one direction is enough). Move it in the Scene view to move the road's route. Used by <see cref="TownLife"/>.
    /// </summary>
    public class RoadNode : MonoBehaviour
    {
        [SerializeField] private List<RoadNode> links = new();

        /// <summary>Every node a road leads to from here (both directions). Filled by <see cref="Connect"/>.</summary>
        public readonly List<RoadNode> Neighbours = new();
        /// <summary>Part of a loop: vehicles too long to turn around at a dead end stay on these.</summary>
        public bool OnLoop { get; private set; }
        /// <summary>The vehicle that may use the junction (or turning place) now.</summary>
        public TownVehicle Owner { get; private set; }
        private readonly List<TownVehicle> _waiting = new();

        public List<RoadNode> Links => links;
        public bool IsDeadEnd => Neighbours.Count == 1;
        public bool IsJunction => Neighbours.Count > 2;
        public Vector3 Position => transform.position;

        public static void Connect(IReadOnlyList<RoadNode> nodes)
        {
            foreach (var n in nodes) { n.Neighbours.Clear(); n.OnLoop = true; n.Owner = null; n._waiting.Clear(); }
            foreach (var n in nodes)
                foreach (var other in n.links)
                {
                    if (other == null || other == n) continue;
                    if (!n.Neighbours.Contains(other)) n.Neighbours.Add(other);
                    if (!other.Neighbours.Contains(n)) other.Neighbours.Add(n);
                }
            // cut off dead ends again and again: what stays are the loops
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (var n in nodes)
                {
                    if (!n.OnLoop) continue;
                    int open = 0;
                    foreach (var other in n.Neighbours) if (other.OnLoop) open++;
                    if (open < 2) { n.OnLoop = false; changed = true; }
                }
            }
        }

        /// <summary>
        /// Asks to use the junction: first come, first served, one at a time. Only the first vehicle of a row may ask.
        /// Somebody who can't go yet, because the road behind the junction is full, lets the next one go first.
        /// </summary>
        public bool Ask(TownVehicle vehicle, bool canGo)
        {
            if (Owner == vehicle) return true;
            _waiting.RemoveAll(v => v == null);
            if (!_waiting.Contains(vehicle)) _waiting.Add(vehicle);
            vehicle.CanGo = canGo;
            if (Owner != null || !canGo) return false;
            foreach (var other in _waiting)
            {
                if (other == vehicle) break;
                if (other.CanGo) return false;
            }
            _waiting.Remove(vehicle);
            Owner = vehicle;
            return true;
        }

        public void Leave(TownVehicle vehicle)
        {
            _waiting.Remove(vehicle);
            if (Owner == vehicle) Owner = null;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.1f);
            Gizmos.DrawSphere(transform.position + Vector3.up * 0.5f, 0.8f);
            foreach (var other in links)
                if (other != null) Gizmos.DrawLine(transform.position + Vector3.up * 0.5f, other.transform.position + Vector3.up * 0.5f);
        }
    }
}
