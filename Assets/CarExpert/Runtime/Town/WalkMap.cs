using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// Where people can walk in the town: a grid of sidewalk, crossing and grass strip cells, scanned in the editor with
    /// Tools > CarExpert > Town > Scan Sidewalks, and the search for a way from one place to another.
    /// </summary>
    public class WalkMap : MonoBehaviour
    {
        public const byte Blocked = 0, Sidewalk = 1, Crossing = 2, Grass = 3;
        public const float TownCell = 0.5f, ShopCell = 0.25f;

        [SerializeField, HideInInspector] private byte[] packed; // four cells per byte
        [SerializeField, HideInInspector] private int width, depth;
        [SerializeField, HideInInspector] private Vector3 origin;
        [SerializeField, HideInInspector] private float cell = TownCell; // metres

        // not kept when the editor compiles: they would come back empty
        [System.NonSerialized] private byte[] _cells, _tight;
        [System.NonSerialized] private int[] _from, _stamp, _heap, _area;
        [System.NonSerialized] private float[] _cost, _rank;
        private int _round, _heapCount;
        private readonly List<int> _places = new(); // cells people can start from and walk to

        public bool IsReady => _cells != null && _places.Count > 0;
        public int PlaceCount => _places.Count;

        public void Store(byte[] cells, int w, int d, Vector3 corner, float size = TownCell)
        {
            packed = new byte[(cells.Length + 3) / 4];
            for (int i = 0; i < cells.Length; i++) packed[i >> 2] |= (byte)(cells[i] << ((i & 3) * 2));
            width = w; depth = d; origin = corner; cell = size;
            _cells = null;
        }

        /// <param name="smallest">Pieces with fewer cells lead nowhere and aren't used.</param>
        public void Prepare(int smallest = 400)
        {
            if (_cells != null || packed == null || width * depth == 0) return;
            int n = width * depth;
            _cells = new byte[n];
            for (int i = 0; i < n; i++) _cells[i] = (byte)((packed[i >> 2] >> ((i & 3) * 2)) & 3);

            _tight = new byte[n]; // right next to something: people keep a little away from it
            for (int z = 0; z < depth; z++)
            for (int x = 0; x < width; x++)
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (At(x + dx, z + dz) == Blocked) _tight[z * width + x] = 1;

            _from = new int[n]; _stamp = new int[n]; _heap = new int[n + 1]; _cost = new float[n]; _rank = new float[n];

            // connected pieces; tiny ones that lead nowhere aren't used
            _area = new int[n];
            var queue = new List<int>();
            int area = 0;
            for (int i = 0; i < n; i++)
            {
                if (_cells[i] == Blocked || _area[i] != 0) continue;
                area++;
                queue.Clear(); queue.Add(i); _area[i] = area;
                for (int q = 0; q < queue.Count; q++)
                {
                    int x = queue[q] % width, z = queue[q] / width;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (At(nx, nz) == Blocked) continue;
                        int j = nz * width + nx;
                        if (_area[j] == 0) { _area[j] = area; queue.Add(j); }
                    }
                }
                if (queue.Count < smallest) continue;
                foreach (int c in queue) if (_cells[c] == Sidewalk && _tight[c] == 0) _places.Add(c);
            }
        }

        private byte At(int x, int z) => x < 0 || z < 0 || x >= width || z >= depth ? Blocked : _cells[z * width + x];
        private Vector3 Centre(int i) => origin + new Vector3((i % width + 0.5f) * cell, 0f, (i / width + 0.5f) * cell);

        private int CellOf(Vector3 p)
        {
            int x = Mathf.FloorToInt((p.x - origin.x) / cell), z = Mathf.FloorToInt((p.z - origin.z) / cell);
            return x < 0 || z < 0 || x >= width || z >= depth ? -1 : z * width + x;
        }

        public byte KindAt(Vector3 p) { int i = CellOf(p); return i < 0 ? Blocked : _cells[i]; }
        public Vector3 RandomPlace() => Centre(_places[Random.Range(0, _places.Count)]);

        /// <summary>A random place to walk to, at a distance that makes a nice walk, that can be reached from here.</summary>
        public bool RandomPlaceNear(Vector3 from, float min, float max, out Vector3 place)
        {
            place = from;
            int a = Nearest(from);
            if (a < 0) return false;
            for (int tries = 0; tries < 60; tries++)
            {
                int i = _places[Random.Range(0, _places.Count)];
                if (_area[i] != _area[a]) continue;
                float d = (Centre(i) - Centre(a)).magnitude;
                if (d < min || d > max) continue;
                place = Centre(i);
                return true;
            }
            return false;
        }

        private int Nearest(Vector3 p)
        {
            int i = CellOf(p);
            if (i >= 0 && _cells[i] != Blocked) return i;
            int cx = Mathf.FloorToInt((p.x - origin.x) / cell), cz = Mathf.FloorToInt((p.z - origin.z) / cell);
            for (int r = 1; r < 8; r++)
                for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) == r && At(cx + dx, cz + dz) != Blocked) return (cz + dz) * width + cx + dx;
            return -1;
        }

        /// <summary>Finds a way (A*). The corners of the way are put in <paramref name="way"/>.</summary>
        public bool FindWay(Vector3 from, Vector3 to, List<Vector3> way)
        {
            way.Clear();
            int start = Nearest(from), goal = Nearest(to);
            if (start < 0 || goal < 0 || _area[start] != _area[goal]) return false;
            _round++;
            _heapCount = 0;
            _cost[start] = 0f; _from[start] = -1; _stamp[start] = _round;
            Push(start, 0f);
            int gx = goal % width, gz = goal / width;
            while (_heapCount > 0)
            {
                int i = Pop();
                if (i == goal) break;
                int x = i % width, z = i / width;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if ((dx | dz) == 0 || At(x + dx, z + dz) == Blocked) continue;
                    if (dx != 0 && dz != 0 && (At(x + dx, z) == Blocked || At(x, z + dz) == Blocked)) continue;
                    int j = (z + dz) * width + x + dx;
                    float step = (dx != 0 && dz != 0 ? 1.414f : 1f) * (_tight[j] != 0 ? 2.5f : 1f) * (_cells[j] == Crossing ? 1.3f : _cells[j] == Grass ? 4f : 1f);
                    float cost = _cost[i] + step;
                    if (_stamp[j] == _round && cost >= _cost[j]) continue;
                    _stamp[j] = _round; _cost[j] = cost; _from[j] = i;
                    int ax = Mathf.Abs(x + dx - gx), az = Mathf.Abs(z + dz - gz);
                    Push(j, cost + Mathf.Max(ax, az) + 0.414f * Mathf.Min(ax, az));
                }
            }
            if (_stamp[goal] != _round) return false;

            var cells = new List<int>();
            for (int i = goal; i >= 0; i = _from[i]) cells.Add(i);
            cells.Reverse();
            // keep only the corners that are needed to get around things
            int at = 0;
            way.Add(Centre(cells[0]));
            while (at < cells.Count - 1)
            {
                int next = at + 1;
                for (int k = Mathf.Min(cells.Count - 1, at + 60); k > next; k--)
                    if (CanSee(cells[at], cells[k])) { next = k; break; }
                way.Add(Centre(cells[next]));
                at = next;
            }
            return way.Count > 1;
        }

        /// <summary>A straight walk that stays on the same kind of ground and away from things.</summary>
        private bool CanSee(int a, int b)
        {
            Vector2 p = new(a % width, a / width), q = new(b % width, b / width);
            int steps = Mathf.CeilToInt((q - p).magnitude * 2f);
            byte kind = _cells[a];
            for (int i = 1; i <= steps; i++)
            {
                var c = Vector2.Lerp(p, q, i / (float)steps);
                int j = Mathf.RoundToInt(c.y) * width + Mathf.RoundToInt(c.x);
                if (_cells[j] != kind || (_tight[j] != 0 && i < steps)) return false;
            }
            return true;
        }

        private void Push(int cell, float rank)
        {
            if (_heapCount + 1 >= _heap.Length) return;
            _rank[cell] = rank;
            int i = ++_heapCount;
            while (i > 1 && _rank[_heap[i >> 1]] > rank) { _heap[i] = _heap[i >> 1]; i >>= 1; }
            _heap[i] = cell;
        }

        private int Pop()
        {
            int top = _heap[1], last = _heap[_heapCount--];
            int i = 1;
            while (i * 2 <= _heapCount)
            {
                int c = i * 2;
                if (c < _heapCount && _rank[_heap[c + 1]] < _rank[_heap[c]]) c++;
                if (_rank[_heap[c]] >= _rank[last]) break;
                _heap[i] = _heap[c];
                i = c;
            }
            _heap[i] = last;
            return top;
        }

        private void OnDrawGizmosSelected()
        {
            Prepare();
            if (_cells == null) return;
            var cam = Camera.current;
            for (int i = 0; i < _cells.Length; i++)
            {
                if (_cells[i] == Blocked) continue;
                var p = Centre(i);
                if (cam != null && (p - cam.transform.position).sqrMagnitude > 3600f) continue;
                Gizmos.color = _cells[i] == Crossing ? new Color(1f, 1f, 1f, 0.6f) : _cells[i] == Grass ? new Color(0.2f, 0.9f, 0.2f, 0.3f) : new Color(1f, 0.6f, 0.1f, 0.5f);
                Gizmos.DrawCube(p + Vector3.up * 0.1f, new Vector3(cell * 0.8f, 0.02f, cell * 0.8f));
            }
        }
    }
}
