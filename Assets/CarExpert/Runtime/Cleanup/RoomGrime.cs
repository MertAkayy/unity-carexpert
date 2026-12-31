using System.Collections.Generic;
using CarExpert.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace CarExpert.Cleanup
{
    /// <summary>
    /// The dirt on the inside of a building, and washing it off. How dirty every spot is lives in a 3D grid over the
    /// room, so it works on any walls (no UVs or readable meshes needed) and the building's own materials are never
    /// changed. The grid belongs to the air just in FRONT of a surface: both sides of a thin wall are separate.
    /// Made and owned by <see cref="AbandonedGarage"/>.
    /// </summary>
    public sealed class RoomGrime
    {
        /// <summary>A place on a wall or the floor that was seen from inside the room (used to measure progress).</summary>
        public struct Spot { public Vector3 Point, Normal; }

        private const float Cell = 0.07f;        // metres
        private const float InFront = 0.08f;     // the grid is read this far in front of a surface
        private const float Reach = 0.14f;       // a wash cleans this far off that...
        private const float FrontFade = 0.32f;   // ...and fades out up to here (on a wall next to the floor, say)
        private const float SpotSize = 0.3f;     // one spot per this many metres
        private const float MaxCells = 4e6f;
        private const float UploadEvery = 1f / 40f, DryUploadEvery = 0.1f;
        private const float EyeHeight = 1.2f, BodyRadius = 0.28f;

        private readonly List<Collider> _colliders = new();
        private readonly List<Renderer> _overlaid = new();
        private readonly List<GameObject> _copies = new();
        private readonly byte[] _cells;          // two bytes per cell: dirt, wetness
        private readonly float[] _driedAt;       // per layer (z)
        private readonly Texture3D _tex;
        private readonly Material _material;
        private readonly Vector3 _min, _size;
        private readonly float _cell;
        private readonly int _nx, _ny, _nz;
        private readonly float _dryTime;
        private bool _changed, _dried, _fadeAll;
        private float _strength;
        private int _dryLayer;
        private float _uploadedAt = -1f, _wetUntil;

        public readonly List<Spot> Floor = new(), Walls = new();
        /// <summary>The inside of the room.</summary>
        public Bounds Inside { get; }
        public bool IsReady { get; }

        public RoomGrime(IReadOnlyList<Renderer> building, float strength, float dryTime)
        {
            _strength = strength;
            _dryTime = Mathf.Max(0.5f, dryTime);
            foreach (var r in building)
                foreach (var c in r.GetComponents<Collider>())
                    if (c.enabled && !c.isTrigger) _colliders.Add(c);

            if (!LookAround(building, out var inside)) return;
            // a little smaller than what was seen: the underside of a roof edge outside stays clean
            _min = inside.min + new Vector3(0.01f, 0f, 0.01f);
            _size = inside.size - new Vector3(0.02f, 0f, 0.02f);
            inside.Expand(0.06f);
            Inside = inside;
            _cell = Mathf.Max(Cell, Mathf.Pow(_size.x * _size.y * _size.z / MaxCells, 1f / 3f));
            _nx = Mathf.Max(2, Mathf.CeilToInt(_size.x / _cell));
            _ny = Mathf.Max(2, Mathf.CeilToInt(_size.y / _cell));
            _nz = Mathf.Max(2, Mathf.CeilToInt(_size.z / _cell));

            var shader = Resources.Load<Shader>("CarExpertGrime");
            if (shader == null) { Debug.LogWarning("[CarExpert] Grime shader missing (Resources/CarExpertGrime)."); return; }

            int n = _nx * _ny * _nz;
            _cells = new byte[n * 2];
            for (int i = 0; i < n; i++) _cells[i * 2] = 255;
            _driedAt = new float[_nz];
            _tex = new Texture3D(_nx, _ny, _nz, TextureFormat.RG16, false)
            { name = "Room Dirt (Runtime)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            Upload();

            _material = new Material(shader) { name = "CarExpert Grime (Runtime)" };
            _material.SetTexture("_GrimeTex", _tex);
            _material.SetVector("_GrimeCells", new Vector4(_nx, _ny, _nz, 0f));
            _material.SetFloat("_GrimeStrength", strength);
            _material.SetVector("_GrimeMin", _min);
            _material.SetVector("_GrimeSize", new Vector4(_size.x, _size.y, _size.z, InFront));
            foreach (var r in building) Cover(r);
            IsReady = true;
        }

        /// <summary>Lays the dirt over a piece of the building.</summary>
        private void Cover(Renderer r)
        {
            if (r.sharedMaterials.Length == 1 || !r.TryGetComponent<MeshFilter>(out var mf) || r.isPartOfStaticBatch)
            {
                RendererOverlays.Add(r, this, _material);
                _overlaid.Add(r);
                return;
            }
            // an extra material would only cover the last part of a mesh with several materials: use a copy
            var go = new GameObject("Grime") { hideFlags = HideFlags.DontSave, layer = r.gameObject.layer };
            go.transform.SetParent(r.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var copy = go.AddComponent<MeshRenderer>();
            var mats = new Material[mf.sharedMesh.subMeshCount];
            for (int i = 0; i < mats.Length; i++) mats[i] = _material;
            copy.sharedMaterials = mats;
            copy.shadowCastingMode = ShadowCastingMode.Off;
            _copies.Add(go);
        }

        // ------------------------------------------------------------------ finding the inside

        /// <summary>
        /// Looks in all directions from every place a person can stand on the building's floor. What is seen is the
        /// inside; the outside walls and the floor under the walls are never seen.
        /// </summary>
        private bool LookAround(IReadOnlyList<Renderer> building, out Bounds inside)
        {
            inside = default;
            if (_colliders.Count == 0) return false;
            var all = building[0].bounds;
            foreach (var r in building) all.Encapsulate(r.bounds);

            const int directions = 400;
            var seen = new HashSet<(int, int, int, int)>();
            bool any = false;
            for (float x = all.min.x + 0.4f; x < all.max.x; x += 0.8f)
            for (float z = all.min.z + 0.4f; z < all.max.z; z += 0.8f)
            {
                if (!StandingAt(new Vector3(x, all.min.y, z), all.max.y, out var eye)) continue;
                for (int k = 0; k < directions; k++)
                {
                    float y = 1f - 2f * (k + 0.5f) / directions, a = k * 2.399963f + x * 7f + z * 13f;
                    float s = Mathf.Sqrt(1f - y * y);
                    if (!Raycast(new Ray(eye, new Vector3(Mathf.Cos(a) * s, y, Mathf.Sin(a) * s)), 40f, out var hit)) continue;
                    if (!any) { inside = new Bounds(hit.point, Vector3.zero); any = true; }
                    else inside.Encapsulate(hit.point);

                    int side = hit.normal.y > 0.6f ? 0 : hit.normal.y < -0.6f ? 1 : 2 + Mathf.RoundToInt(Mathf.Atan2(hit.normal.z, hit.normal.x) / (Mathf.PI * 0.25f));
                    if (side == 1) continue; // the ceiling doesn't have to be washed
                    var p = hit.point / SpotSize;
                    if (!seen.Add((Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y), Mathf.FloorToInt(p.z), side))) continue;
                    // flat tops higher up (ledges, window sills) belong to the walls: nothing lies on them
                    bool floor = side == 0 && hit.point.y < eye.y - EyeHeight + 0.15f;
                    (floor ? Floor : Walls).Add(new Spot { Point = hit.point, Normal = hit.normal });
                }
            }
            return any && Floor.Count > 0;
        }

        private bool StandingAt(Vector3 p, float top, out Vector3 eye)
        {
            eye = default;
            // the lowest floor with room for a person: up through the building in small steps
            for (float y = p.y + 0.3f; y < top; y += 0.3f)
            {
                var from = new Vector3(p.x, y, p.z);
                if (!Raycast(new Ray(from, Vector3.down), 0.6f, out var hit) || hit.normal.y < 0.6f) continue;
                Vector3 a = hit.point + Vector3.up * (BodyRadius + 0.05f), b = hit.point + Vector3.up * 1.5f;
                bool free = true;
                foreach (var c in Physics.OverlapCapsule(a, b, BodyRadius, ~0, QueryTriggerInteraction.Ignore))
                    if (_colliders.Contains(c)) { free = false; break; }
                if (!free) return false;
                // under the building's roof
                if (!Raycast(new Ray(hit.point + Vector3.up * EyeHeight, Vector3.up), 40f, out _)) return false;
                eye = hit.point + Vector3.up * EyeHeight;
                return true;
            }
            return false;
        }

        /// <summary>Nearest hit on the building itself (furniture is ignored).</summary>
        private bool Raycast(Ray ray, float distance, out RaycastHit hit)
        {
            hit = default;
            bool any = false;
            foreach (var c in _colliders)
                if (c.Raycast(ray, out var h, distance)) { hit = h; distance = h.distance; any = true; }
            return any;
        }

        public bool IsPartOf(Collider c) => _colliders.Contains(c);

        // ------------------------------------------------------------------ dirt

        private bool CellAt(Vector3 surface, Vector3 normal, out int i)
        {
            Vector3 p = surface + normal * InFront - _min;
            int x = Mathf.FloorToInt(p.x / _size.x * _nx), y = Mathf.FloorToInt(p.y / _size.y * _ny), z = Mathf.FloorToInt(p.z / _size.z * _nz);
            i = (z * _ny + y) * _nx + x;
            return x >= 0 && y >= 0 && z >= 0 && x < _nx && y < _ny && z < _nz;
        }

        /// <summary>Is this a surface inside the room (clean or dirty), not the outside of the building?</summary>
        public bool IsInside(Vector3 point, Vector3 normal) => CellAt(point, normal, out _);

        /// <summary>How dirty the surface is at a point: 0 = clean, 1 = never washed.</summary>
        public float DirtAt(Vector3 point, Vector3 normal) => CellAt(point, normal, out int i) ? _cells[i * 2] / 255f : 0f;

        /// <summary>
        /// Washes a round patch of the surface at a point. However long it is sprayed, the patch keeps a soft edge
        /// (a wide ramp from clean to dirty), so the grid's cells never show as steps.
        /// </summary>
        public void Wash(Vector3 point, Vector3 normal, float radius, float amount, bool wets = true)
        {
            Vector3 centre = point + normal * InFront;
            float edge = Mathf.Max(radius * 0.4f, _cell * 3f); // at least three cells wide
            float outer = radius + edge * 0.25f, inner = Mathf.Max(0f, outer - edge);
            float reach = Mathf.Max(outer, FrontFade);
            Vector3 cell = new(_size.x / _nx, _size.y / _ny, _size.z / _nz);
            Vector3 lo = centre - Vector3.one * reach - _min, hi = centre + Vector3.one * reach - _min;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(lo.x / cell.x)), x1 = Mathf.Min(_nx - 1, Mathf.FloorToInt(hi.x / cell.x));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(lo.y / cell.y)), y1 = Mathf.Min(_ny - 1, Mathf.FloorToInt(hi.y / cell.y));
            int z0 = Mathf.Max(0, Mathf.FloorToInt(lo.z / cell.z)), z1 = Mathf.Min(_nz - 1, Mathf.FloorToInt(hi.z / cell.z));
            int step = Mathf.CeilToInt(amount * 255f);
            if (step <= 0) return;
            for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                Vector3 d = _min + new Vector3((x + 0.5f) * cell.x, (y + 0.5f) * cell.y, (z + 0.5f) * cell.z) - centre;
                float off = Vector3.Dot(d, normal);
                if (off < -Reach || off > FrontFade) continue; // (not the other side of a thin wall)
                // 0 = washed right through, 1 = not touched: across the patch, and up a wall next to it
                float left = Mathf.Max(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(inner, outer, (d - normal * off).magnitude)),
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Reach, FrontFade, off)));
                if (left >= 1f) continue;
                int i = ((z * _ny + y) * _nx + x) * 2;
                int dirt = Mathf.RoundToInt(left * 255f), wet = 255 - dirt;
                if (_cells[i] > dirt) _cells[i] = (byte)Mathf.Max(dirt, _cells[i] - step);
                if (wets && _cells[i + 1] < wet) _cells[i + 1] = (byte)Mathf.Min(wet, _cells[i + 1] + step * 2);
            }
            _changed = true;
            Version++;
            if (!wets) return;
            if (Time.time >= _wetUntil) System.Array.Fill(_driedAt, Time.time); // drying starts now
            _wetUntil = Time.time + _dryTime + 1f;
        }

        /// <summary>Washed spots dry evenly. A few layers of the grid per frame, so it costs next to nothing.</summary>
        private void Dry()
        {
            int layers = Mathf.Max(1, _nz / 12);
            float perStep = _dryTime / 255f;
            for (int k = 0; k < layers; k++)
            {
                _dryLayer = (_dryLayer + 1) % _nz;
                int steps = Mathf.Min(255, Mathf.FloorToInt((Time.time - _driedAt[_dryLayer]) / perStep));
                if (steps <= 0) continue;
                _driedAt[_dryLayer] += steps * perStep;
                int from = _dryLayer * _ny * _nx * 2 + 1, to = from + _ny * _nx * 2;
                for (int i = from; i < to; i += 2)
                    if (_cells[i] > 0) { _cells[i] = (byte)Mathf.Max(0, _cells[i] - steps); _dried = true; }
            }
        }

        // ------------------------------------------------------------------ progress and leftovers

        /// <summary>The floor or the walls: its spots, how dirty each is, and which ones are close together on one face.</summary>
        public sealed class Area
        {
            public readonly List<Spot> Spots;
            internal readonly float[] Dirt;
            internal readonly int[][] Near;
            internal readonly bool[] Fading;
            internal Area(List<Spot> spots, int[][] near)
            {
                Spots = spots;
                Near = near;
                Dirt = new float[spots.Count];
                Fading = new bool[spots.Count];
            }
        }

        private struct Leftover { public Spot Spot; public float ToGo; }

        private const float NearDistance = 0.75f;
        private const float SmallLeftover = 0.18f; // less dirt than this around a spot: a small leftover
        private const int FadesPerFrame = 4;
        private readonly List<Leftover> _fading = new();
        private int _fadeNext;

        public Area MakeArea(List<Spot> spots)
        {
            // sorted into boxes first, so only spots in neighbouring boxes are compared
            (int, int, int) Box(Vector3 p) => (Mathf.FloorToInt(p.x / NearDistance), Mathf.FloorToInt(p.y / NearDistance), Mathf.FloorToInt(p.z / NearDistance));
            var boxes = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < spots.Count; i++)
            {
                var key = Box(spots[i].Point);
                if (!boxes.TryGetValue(key, out var list)) boxes[key] = list = new List<int>();
                list.Add(i);
            }
            var near = new int[spots.Count][];
            var found = new List<int>();
            for (int i = 0; i < spots.Count; i++)
            {
                found.Clear();
                var (bx, by, bz) = Box(spots[i].Point);
                for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                for (int z = -1; z <= 1; z++)
                {
                    if (!boxes.TryGetValue((bx + x, by + y, bz + z), out var list)) continue;
                    foreach (int k in list)
                        if ((spots[k].Point - spots[i].Point).sqrMagnitude < NearDistance * NearDistance &&
                            Vector3.Dot(spots[k].Normal, spots[i].Normal) > 0.9f) found.Add(k);
                }
                near[i] = found.ToArray();
            }
            return new Area(spots, near);
        }

        /// <summary>
        /// Share of the area that is clean (0..1). Small leftovers with clean surface all around them start to fade
        /// away; bigger dirty patches stay until they are washed.
        /// </summary>
        public float Check(Area area)
        {
            int n = area.Spots.Count;
            if (n == 0) return 1f;
            float sum = 0f;
            for (int i = 0; i < n; i++) sum += area.Dirt[i] = DirtAt(area.Spots[i].Point, area.Spots[i].Normal);
            for (int i = 0; i < n; i++)
            {
                if (area.Fading[i])
                {
                    if (area.Dirt[i] < 0.02f) area.Fading[i] = false;
                    continue;
                }
                if (area.Dirt[i] < 0.02f) continue;
                float around = 0f;
                foreach (int k in area.Near[i]) around += area.Dirt[k];
                if (around < SmallLeftover * area.Near[i].Length) Fade(area, i);
            }
            return 1f - sum / n;
        }

        /// <summary>Fades out all that is left in the area.</summary>
        public void Finish(Area area)
        {
            for (int i = 0; i < area.Spots.Count; i++)
                if (!area.Fading[i] && area.Dirt[i] >= 0.02f) Fade(area, i);
        }

        private void Fade(Area area, int i)
        {
            area.Fading[i] = true;
            _fading.Add(new Leftover { Spot = area.Spots[i], ToGo = 1.2f });
        }

        /// <summary>Only a few leftovers per frame, a little at a time, so it never holds up the game.</summary>
        private void FadeLeftovers(float deltaTime)
        {
            if (_fading.Count == 0) return;
            int now = Mathf.Min(FadesPerFrame, _fading.Count);
            float amount = Mathf.Min(0.25f, deltaTime * 1.2f * _fading.Count / now);
            for (int k = 0; k < now && _fading.Count > 0; k++)
            {
                _fadeNext = (_fadeNext + 1) % _fading.Count;
                var f = _fading[_fadeNext];
                Wash(f.Spot.Point, f.Spot.Normal, 0.42f, amount, false);
                f.ToGo -= amount;
                if (f.ToGo > 0f) _fading[_fadeNext] = f;
                else { _fading[_fadeNext] = _fading[^1]; _fading.RemoveAt(_fading.Count - 1); }
            }
        }

        /// <summary>All dirt that is left (the ceiling) fades away in a few seconds.</summary>
        public void FadeAll() => _fadeAll = true;

        /// <summary>No dirt anywhere any more.</summary>
        public void FinishAll()
        {
            for (int i = 0; i < _cells.Length; i += 2) _cells[i] = 0;
            _changed = true;
            Version++;
        }

        // ------------------------------------------------------------------ showing it

        /// <summary>Goes up with every change of the dirt.</summary>
        internal int Version { get; private set; }

        internal void Save(System.IO.BinaryWriter w)
        {
            w.Write(_nx); w.Write(_ny); w.Write(_nz);
            var dirt = new byte[_cells.Length / 2];
            for (int i = 0; i < dirt.Length; i++) dirt[i] = _cells[i * 2];
            w.Write(dirt);
        }

        /// <summary>False if the building has changed since then: the dirt doesn't fit any more.</summary>
        internal bool Load(System.IO.BinaryReader r)
        {
            int nx = r.ReadInt32(), ny = r.ReadInt32(), nz = r.ReadInt32();
            if (nx != _nx || ny != _ny || nz != _nz) return false;
            var dirt = r.ReadBytes(nx * ny * nz);
            for (int i = 0; i < dirt.Length; i++) { _cells[i * 2] = dirt[i]; _cells[i * 2 + 1] = 0; }
            _changed = true;
            Version++;
            return true;
        }

        public void Update()
        {
            FadeLeftovers(Time.deltaTime);
            if (_fadeAll)
            {
                _strength = Mathf.MoveTowards(_strength, 0f, Time.deltaTime / 3f);
                _material.SetFloat("_GrimeStrength", _strength);
                if (_strength <= 0f) { _fadeAll = false; FinishAll(); }
            }
            // (while nothing is wet the layers' clocks stand still, see Wash)
            if (Time.time < _wetUntil) Dry();
            float every = _changed ? UploadEvery : DryUploadEvery;
            if ((!_changed && !_dried) || Time.unscaledTime < _uploadedAt + every) return;
            _uploadedAt = Time.unscaledTime;
            _changed = _dried = false;
            Upload();
        }

        private void Upload()
        {
            _tex.SetPixelData(_cells, 0);
            _tex.Apply(false);
        }

        public void Dispose()
        {
            foreach (var r in _overlaid) if (r != null) RendererOverlays.Remove(r, this);
            foreach (var g in _copies) if (g != null) Object.Destroy(g);
            if (_tex != null) Object.Destroy(_tex);
            if (_material != null) Object.Destroy(_material);
        }
    }
}
