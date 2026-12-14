using System.Collections.Generic;
using CarExpert.Core;
using UnityEngine;

namespace CarExpert.Washing
{
    /// <summary>
    /// Dirty wash water on the floor around one car. Water rinsed off the car drips onto the floor
    /// (see <see cref="WashRunoff"/>), collects under the car and slowly spreads outwards as a brown puddle
    /// with irregular edges. The pressure washer cleans it again: the water jet flushes the dirt away and
    /// leaves only a wet, clean film that dries.
    ///
    /// The water lives in a small grid over the floor (a few metres around the car) and is simulated on the
    /// CPU only while something is happening. It is shown by an overlay material on the floor renderer, so
    /// the floor's own material is never changed. Created on demand; nothing has to be set up in the scene.
    /// </summary>
    public class DirtyWaterFloor : MonoBehaviour
    {
        // water/dirt units are arbitrary: "stick" is the film that stays put; only water above it flows
        private const float Cell = 0.04f;         // metres
        private const float Stick = 0.5f;         // water that clings to the floor (stops spreading)
        private const float BumpAmount = 0.4f;    // floor unevenness: gives the puddle its irregular edge
        private const float FlowRate = 0.12f;     // share of a level difference that moves per step
        private const float StepTime = 1f / 30f;
        private const float MaxWater = 3f, MaxDirt = 1.5f; // texture ranges
        private const float CleanEvaporate = 0.03f;  // per second: clean water dries in ~20 s
        private const float DirtyEvaporate = 0.004f; // per second: muddy puddles stay for minutes
        private const float SameFloor = 0.02f;       // metres: floor pieces this level belong together
        private const float WetFilm = 0.3f;          // what the washer's jet leaves behind

        private static readonly List<DirtyWaterFloor> All = new();
        private static Material _material;
        private static readonly int TexId = Shader.PropertyToID("_DirtyWaterTex");
        private static readonly int RectId = Shader.PropertyToID("_DirtyWaterRect");
        private static readonly int HeightId = Shader.PropertyToID("_DirtyWaterY");

        private readonly List<Renderer> _floors = new(); // usually one; more when the floor is made of several pieces
        private Vector2 _origin, _size;   // world xz
        private float _y;
        private int _w, _h;
        private float[] _water, _dirt, _bump, _dWater, _dDirt;
        private byte[] _pixels;
        private Texture2D _tex;
        private MaterialPropertyBlock _block;

        private int _x0, _y0, _x1, _y1;   // cells that may hold water (inclusive), empty when _x0 > _x1
        private bool _flowing, _changed, _anyWater;
        private float _stepTimer, _evapTimer, _uploadTimer;

        // ------------------------------------------------------------------ find / create

        /// <summary>The dirty-water area on this floor that contains the point, created around the car if there is none.</summary>
        public static DirtyWaterFloor Get(in FloorSurface floor, Bounds carBounds)
        {
            var found = Find(floor, 0.5f);
            if (found != null) return found;
            // next piece of the same floor: let the puddle run on over it
            foreach (var a in All)
            {
                if (Mathf.Abs(a._y - floor.Point.y) > SameFloor || !a.Covers(floor.Point, 0.5f)) continue;
                a.Attach(floor.Renderer);
                return a;
            }
            if (!LoadMaterial()) return null;

            var go = new GameObject($"Dirty Water ({carBounds.center.x:F1}, {carBounds.center.z:F1})");
            var area = go.AddComponent<DirtyWaterFloor>();
            area.Init(floor, carBounds);
            return area;
        }

        /// <summary>The dirty-water area that covers this point of this floor (null if none).</summary>
        public static DirtyWaterFloor Find(in FloorSurface floor, float inset = 0f)
        {
            foreach (var a in All)
                if (a._floors.Contains(floor.Renderer) && a.Covers(floor.Point, inset)) return a;
            return null;
        }

        private bool Covers(Vector3 point, float inset)
        {
            float u = point.x - _origin.x, v = point.z - _origin.y;
            return u >= inset && v >= inset && u <= _size.x - inset && v <= _size.y - inset;
        }

        private void Attach(Renderer floor)
        {
            if (floor == null || _floors.Contains(floor)) return;
            _floors.Add(floor);
            RendererOverlays.Add(floor, this, _material, _block);
        }

        private static bool LoadMaterial()
        {
            if (_material != null) return true;
            var s = Resources.Load<Shader>("CarExpertDirtyWater");
            if (s == null) { Debug.LogWarning("[CarExpert] Dirty water shader missing (Resources/CarExpertDirtyWater)."); return false; }
            _material = new Material(s) { name = "CarExpert Dirty Water (Runtime)" };
            return true;
        }

        private void Init(in FloorSurface floor, Bounds car)
        {
            _y = floor.Point.y;
            const float margin = 3.5f;
            _origin = new Vector2(car.min.x - margin, car.min.z - margin);
            _size = new Vector2(car.size.x + margin * 2f, car.size.z + margin * 2f);
            _w = Mathf.Clamp(Mathf.CeilToInt(_size.x / Cell), 8, 512);
            _h = Mathf.Clamp(Mathf.CeilToInt(_size.y / Cell), 8, 512);
            _size = new Vector2(_w * Cell, _h * Cell);

            int n = _w * _h;
            _water = new float[n]; _dirt = new float[n]; _bump = new float[n];
            _dWater = new float[n]; _dDirt = new float[n];
            _pixels = new byte[n * 4];
            for (int j = 0; j < _h; j++)
            for (int i = 0; i < _w; i++)
            {
                float x = _origin.x + (i + 0.5f) * Cell, z = _origin.y + (j + 0.5f) * Cell;
                _bump[j * _w + i] = BumpAmount * (0.7f * Mathf.PerlinNoise(x * 1.3f + 17.3f, z * 1.3f + 5.1f)
                                                  + 0.3f * Mathf.PerlinNoise(x * 4.7f + 3.9f, z * 4.7f + 41.2f));
            }
            _x0 = _y0 = int.MaxValue; _x1 = _y1 = -1;

            _tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false, true)
            {
                name = "Dirty Water (Runtime)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            _tex.SetPixelData(_pixels, 0);
            _tex.Apply(false);

            _block = new MaterialPropertyBlock();
            _block.SetTexture(TexId, _tex);
            _block.SetVector(RectId, new Vector4(_origin.x, _origin.y, 1f / _size.x, 1f / _size.y));
            _block.SetFloat(HeightId, _y);
            Attach(floor.Renderer);
            // a floor made of several pieces (e.g. one slab per room): show the puddle on all of them
            var rect = new Bounds(new Vector3(_origin.x + _size.x * 0.5f, _y, _origin.y + _size.y * 0.5f), new Vector3(_size.x, 1f, _size.y));
            foreach (var slab in FloorSurface.Slabs)
                if (slab != null && Mathf.Abs(slab.bounds.max.y - _y) < SameFloor && slab.bounds.Intersects(rect)) Attach(slab);
            All.Add(this);
        }

        private void OnDestroy()
        {
            All.Remove(this);
            foreach (var f in _floors) RendererOverlays.Remove(f, this);
            if (_tex != null) Destroy(_tex);
        }

        // ------------------------------------------------------------------ water in / out

        /// <summary>Pours water carrying dirt onto the floor at a world point (spread over a small round area).</summary>
        public void AddWater(Vector3 point, float radius, float water, float dirt)
        {
            if (_tex == null || water <= 0f) return;
            float total = 0f;
            ForCells(point, radius, (i, f) => total += f);
            if (total <= 0f) return;
            float wPer = water / total, dPer = dirt / total;
            ForCells(point, radius, (i, f) => { _water[i] += wPer * f; _dirt[i] += dPer * f; });
            Grow(point, radius);
            _flowing = _changed = _anyWater = true;
        }

        /// <summary>
        /// The washer's jet hits the floor: water flushes the dirt away and leaves a thin clean film (foam barely cleans).
        /// Returns false if there's no dirty water here.
        /// </summary>
        public static bool CleanAt(in FloorSurface floor, float radius, bool water, float deltaTime)
        {
            var area = Find(floor);
            if (area == null) return false;
            area.Clean(floor.Point, radius, water, deltaTime);
            return true;
        }

        private void Clean(Vector3 point, float radius, bool water, float dt)
        {
            float flush = water ? 3f : 0.4f;
            ForCells(point, radius, (i, f) =>
            {
                float d = _dirt[i];
                if (d > 0f) _dirt[i] = Mathf.Max(0f, d - d * Mathf.Min(1f, flush * dt * f) - (water ? 0.4f : 0.05f) * dt * f);
                if (!water) return;
                float h = _water[i];
                // the jet drives the standing water away, but the spot stays wet
                if (h > WetFilm) _water[i] = Mathf.Max(WetFilm, h - 4f * dt * f);
                else _water[i] = Mathf.Max(h, WetFilm * f);
            });
            Grow(point, radius);
            _flowing = _changed = _anyWater = true;
        }

        /// <summary>Removes all water and dirt from this area.</summary>
        [ContextMenu("Clear")]
        public void Clear()
        {
            if (_tex == null) return;
            System.Array.Clear(_water, 0, _water.Length);
            System.Array.Clear(_dirt, 0, _dirt.Length);
            _x0 = _y0 = int.MaxValue; _x1 = _y1 = -1;
            _anyWater = false;
            _changed = true;
        }

        private void ForCells(Vector3 point, float radius, System.Action<int, float> visit)
        {
            float cx = (point.x - _origin.x) / Cell, cz = (point.z - _origin.y) / Cell, rc = radius / Cell;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - rc)), x1 = Mathf.Min(_w - 1, Mathf.CeilToInt(cx + rc));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cz - rc)), y1 = Mathf.Min(_h - 1, Mathf.CeilToInt(cz + rc));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cz;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / Mathf.Max(rc, 0.5f);
                if (d > 1f) continue;
                float f = 1f - Smooth(0.45f, 1f, d);
                if (f > 0f) visit(y * _w + x, f);
            }
        }

        private void Grow(Vector3 point, float radius)
        {
            float cx = (point.x - _origin.x) / Cell, cz = (point.z - _origin.y) / Cell, rc = radius / Cell + 1f;
            _x0 = Mathf.Max(0, Mathf.Min(_x0, Mathf.FloorToInt(cx - rc)));
            _y0 = Mathf.Max(0, Mathf.Min(_y0, Mathf.FloorToInt(cz - rc)));
            _x1 = Mathf.Min(_w - 1, Mathf.Max(_x1, Mathf.CeilToInt(cx + rc)));
            _y1 = Mathf.Min(_h - 1, Mathf.Max(_y1, Mathf.CeilToInt(cz + rc)));
        }

        private static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        // ------------------------------------------------------------------ simulation

        private void Update()
        {
            if (_tex == null) return;

            if (_flowing)
            {
                _stepTimer += Time.deltaTime;
                int steps = 0;
                while (_stepTimer >= StepTime && steps < 3)
                {
                    _stepTimer -= StepTime;
                    steps++;
                    if (!FlowStep()) { _flowing = false; _stepTimer = 0f; break; }
                }
                if (steps == 3) _stepTimer = 0f; // don't fall behind on slow frames
            }

            if (_anyWater)
            {
                _evapTimer += Time.deltaTime;
                if (_evapTimer >= 0.5f) { Evaporate(_evapTimer); _evapTimer = 0f; }
            }

            _uploadTimer += Time.deltaTime;
            if (_changed && _uploadTimer >= 1f / 15f)
            {
                _uploadTimer = 0f;
                _changed = false;
                Upload();
            }
        }

        /// <summary>Water above the clinging film runs downhill (floor bumps included). False once it has settled.</summary>
        private bool FlowStep()
        {
            if (_x0 > _x1) return false;
            float moved = 0f;
            bool touchesEdge = false;
            for (int y = _y0; y <= _y1; y++)
            for (int x = _x0; x <= _x1; x++)
            {
                int i = y * _w + x;
                float h = _water[i];
                if (h <= Stick) continue;
                float level = h + _bump[i];
                float oL = x > 0 ? Mathf.Max(0f, level - _water[i - 1] - _bump[i - 1]) : 0f;
                float oR = x < _w - 1 ? Mathf.Max(0f, level - _water[i + 1] - _bump[i + 1]) : 0f;
                float oD = y > 0 ? Mathf.Max(0f, level - _water[i - _w] - _bump[i - _w]) : 0f;
                float oU = y < _h - 1 ? Mathf.Max(0f, level - _water[i + _w] - _bump[i + _w]) : 0f;
                float total = (oL + oR + oD + oU) * FlowRate;
                if (total <= 1e-5f) continue;
                float scale = FlowRate * Mathf.Min(1f, (h - Stick) / total);
                float conc = _dirt[i] / h;
                if (oL > 0f) Move(i, i - 1, oL * scale, conc);
                if (oR > 0f) Move(i, i + 1, oR * scale, conc);
                if (oD > 0f) Move(i, i - _w, oD * scale, conc);
                if (oU > 0f) Move(i, i + _w, oU * scale, conc);
                moved += total * Mathf.Min(1f, (h - Stick) / total);
                if (x == _x0 || x == _x1 || y == _y0 || y == _y1) touchesEdge = true;
            }

            for (int y = _y0; y <= _y1; y++)
            for (int x = _x0; x <= _x1; x++)
            {
                int i = y * _w + x;
                if (_dWater[i] == 0f && _dDirt[i] == 0f) continue;
                _water[i] = Mathf.Max(0f, _water[i] + _dWater[i]);
                _dirt[i] = Mathf.Max(0f, _dirt[i] + _dDirt[i]);
                _dWater[i] = 0f; _dDirt[i] = 0f;
            }
            if (touchesEdge)
            {
                _x0 = Mathf.Max(0, _x0 - 1); _y0 = Mathf.Max(0, _y0 - 1);
                _x1 = Mathf.Min(_w - 1, _x1 + 1); _y1 = Mathf.Min(_h - 1, _y1 + 1);
            }
            _changed = true;
            return moved > 0.002f;
        }

        private void Move(int from, int to, float amount, float conc)
        {
            _dWater[from] -= amount; _dWater[to] += amount;
            float d = amount * conc;
            _dDirt[from] -= d; _dDirt[to] += d;
        }

        /// <summary>Clean water dries quickly, muddy water slowly; dried mud stays as a stain until it's washed away.</summary>
        private void Evaporate(float dt)
        {
            bool still = false;
            for (int y = _y0; y <= _y1; y++)
            for (int x = _x0; x <= _x1; x++)
            {
                int i = y * _w + x;
                float h = _water[i];
                if (h <= 0f) continue;
                float muddy = Mathf.Clamp01(_dirt[i] / h * 3f);
                h = Mathf.Max(0f, h - Mathf.Lerp(CleanEvaporate, DirtyEvaporate, muddy) * dt);
                _water[i] = h;
                still |= h > 0f;
            }
            _anyWater = still;
            _changed = true;
        }

        private void Upload()
        {
            if (_x0 <= _x1)
            {
                for (int y = _y0; y <= _y1; y++)
                for (int x = _x0; x <= _x1; x++)
                {
                    int i = y * _w + x, p = i * 4;
                    _pixels[p] = (byte)(Mathf.Clamp01(_water[i] / MaxWater) * 255f + 0.5f);
                    _pixels[p + 1] = (byte)(Mathf.Clamp01(_dirt[i] / MaxDirt) * 255f + 0.5f);
                }
            }
            else
            {
                System.Array.Clear(_pixels, 0, _pixels.Length);
            }
            _tex.SetPixelData(_pixels, 0);
            _tex.Apply(false);
        }
    }
}
