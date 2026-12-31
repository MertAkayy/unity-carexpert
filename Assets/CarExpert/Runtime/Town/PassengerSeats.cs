using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// The seats and doors of a bus. Put this on the prefab of a vehicle: when <see cref="TownLife"/> brings it on the road,
    /// random people sit on some of the seats, and it stops at every <see cref="BusStop"/> on its way.
    /// </summary>
    public class PassengerSeats : MonoBehaviour
    {
        [System.Serializable]
        public struct Place
        {
            [Tooltip("Top of the cushion where somebody sits, seen from the vehicle.")]
            public Vector3 position;
            [Tooltip("Where they look: 0 = forward, 180 = backward, 90 = to the right.")]
            public float facing;
        }

        [SerializeField] private Place[] places = new Place[0];
        [Tooltip("How many of the seats are taken when the game starts. A little more or less every time.")]
        [SerializeField, Range(0f, 1f)] private float full = 0.6f;
        [Header("Doors (a point on the floor just inside, seen from the vehicle)")]
        [SerializeField] private Vector3 getOn = new(0.95f, 0.69f, 5.13f);
        [SerializeField] private Vector3 getOff = new(0.95f, 0.69f, 0.12f);

        public Place[] Places { get => places; set => places = value; }
        public Vector3 GetOn => getOn;
        public Vector3 GetOff => getOff;

        /// <summary>The numbers of the seats that are taken this time, in random order.</summary>
        public List<int> Choose()
        {
            var chosen = new List<int>();
            for (int i = 0; i < places.Length; i++) chosen.Add(i);
            int count = Mathf.Clamp(Mathf.RoundToInt(places.Length * full * Random.Range(0.85f, 1.15f)), 0, places.Length);
            for (int i = 0; i < count; i++)
            {
                int j = Random.Range(i, chosen.Count);
                (chosen[i], chosen[j]) = (chosen[j], chosen[i]);
            }
            chosen.RemoveRange(count, chosen.Count - count);
            return chosen;
        }

        /// <summary>Where somebody stands in the aisle to sit down on a seat.</summary>
        public Vector3 Beside(int place)
        {
            var p = places[place];
            return new Vector3(0f, getOn.y, p.position.z + 0.3f * Mathf.Cos(p.facing * Mathf.Deg2Rad));
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.3f, 0.9f, 0.4f);
            foreach (var p in places)
            {
                Gizmos.DrawWireCube(p.position, new Vector3(0.35f, 0.03f, 0.35f));
                Gizmos.DrawRay(p.position, Quaternion.Euler(0f, p.facing, 0f) * Vector3.forward * 0.4f);
            }
            Gizmos.color = new Color(0.2f, 0.6f, 1f);
            Gizmos.DrawWireSphere(getOn, 0.2f);
            Gizmos.DrawWireSphere(getOff, 0.2f);
        }
    }
}
