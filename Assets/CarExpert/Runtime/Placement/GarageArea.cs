using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Placement
{
    /// <summary>
    /// The inside of the garage: a box (centred on this object, turned with it; scale is ignored) that moved
    /// <see cref="PlaceableItem"/>s have to stay in. Several areas can be used for an odd-shaped garage; an item has
    /// to fit completely inside one of them. Add one with Tools > CarExpert > Garage > Add Garage Area. In Play mode
    /// an area grows to cover the movable props that stand in it but stick out of it a bit, so a prop can always
    /// be put back where it was.
    /// </summary>
    [DisallowMultipleComponent]
    public class GarageArea : MonoBehaviour
    {
        [Tooltip("Size of the box in metres (width, height, depth), centred on this object.")]
        [SerializeField] private Vector3 size = new(12f, 4f, 10f);

        public static readonly List<GarageArea> All = new();

        /// <summary>A prop whose middle is this close (m) outside an area still counts as in it (areas are drawn by eye).</summary>
        public const float NearMargin = 1f;
        private static bool _covered;

        /// <summary>Middle of the box relative to this object (moves when the area grows in Play mode).</summary>
        private Vector3 _centre;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _covered = false;

        public Vector3 Size
        {
            get => size;
            set => size = new Vector3(Mathf.Max(0.1f, value.x), Mathf.Max(0.1f, value.y), Mathf.Max(0.1f, value.z));
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);
        private void OnDestroy() => _covered = false; // a new game loads the scene again

        public bool Contains(Vector3 world, float margin = 0.01f)
        {
            Vector3 p = Quaternion.Inverse(transform.rotation) * (world - transform.position) - _centre;
            Vector3 h = size * 0.5f + Vector3.one * margin;
            return Mathf.Abs(p.x) <= h.x && Mathf.Abs(p.y) <= h.y && Mathf.Abs(p.z) <= h.z;
        }

        public bool ContainsAll(List<Vector3> points)
        {
            foreach (var p in points)
                if (!Contains(p)) return false;
            return true;
        }

        /// <summary>True if all the points are inside one garage area (or there is no garage area at all).</summary>
        public static bool AnyContainsAll(List<Vector3> points)
        {
            if (All.Count == 0) return true;
            foreach (var area in All)
                if (area.ContainsAll(points)) return true;
            return false;
        }

        /// <summary>
        /// Once per Play: grows each area to cover the props whose middle is inside it (or less than
        /// <see cref="NearMargin"/> outside it): the garage was set up with them there, so where they stand is
        /// inside the garage.
        /// </summary>
        public static void CoverPlacedItems()
        {
            if (_covered) return;
            _covered = true;
            foreach (var item in PlaceableItem.All)
            {
                if (item == null) continue;
                var b = item.WorldBounds();
                foreach (var area in All)
                {
                    if (!area.Contains(b.center, NearMargin)) continue;
                    if (area.Cover(b))
                        Debug.Log($"[CarExpert] {item.DisplayName} sticks out of {area.name}: the area now reaches over it " +
                                  $"(size {area.size}). Make the area fit the garage to set this for good.", area);
                    break;
                }
            }
        }

        /// <summary>How the garage at a point is turned (degrees around the vertical), so props can be lined up with its walls.</summary>
        public static float YawAt(Vector3 world)
        {
            foreach (var area in All)
                if (area.Contains(world, NearMargin)) return area.transform.eulerAngles.y;
            return All.Count > 0 ? All[0].transform.eulerAngles.y : 0f;
        }

        /// <summary>The areas around this room reach up to its walls, so props can stand right against them.</summary>
        public static void CoverRoom(Bounds room)
        {
            foreach (var area in All)
                if (area.Contains(room.center, NearMargin)) area.Cover(room);
        }

        /// <summary>Grows the box (keeping its turn) so it covers <paramref name="world"/>. True if it grew.</summary>
        private bool Cover(Bounds world)
        {
            var inv = Quaternion.Inverse(transform.rotation);
            Vector3 min = _centre - size * 0.5f, max = _centre + size * 0.5f;
            bool grew = false;
            for (int i = 0; i < 8; i++)
            {
                var corner = world.center + Vector3.Scale(world.extents, PlaceableItem.Corner(i));
                var p = inv * (corner - transform.position);
                if (p.x < min.x || p.y < min.y || p.z < min.z || p.x > max.x || p.y > max.y || p.z > max.z) grew = true;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            if (!grew) return false;
            _centre = (min + max) * 0.5f;
            size = max - min + Vector3.one * 0.02f;
            return true;
        }

        private void OnDrawGizmos() => Draw(new Color(0.2f, 0.8f, 1f, 0.8f), false);
        private void OnDrawGizmosSelected() => Draw(new Color(0.2f, 0.8f, 1f, 0.08f), true);

        private void Draw(Color color, bool solid)
        {
            Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
            Gizmos.color = color;
            if (solid) Gizmos.DrawCube(_centre, size);
            else Gizmos.DrawWireCube(_centre, size);
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
