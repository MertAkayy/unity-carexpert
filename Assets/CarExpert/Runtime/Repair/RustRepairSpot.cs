using System.Collections.Generic;
using System.IO;
using CarExpert.Core;
using CarExpert.Saving;
using CarExpert.Surface;
using UnityEngine;
using UnityEngine.Events;

namespace CarExpert.Repair
{
    /// <summary>
    /// A patch of surface rust on one body panel, and its repair:
    /// Rusty → (orbital sander) → Bare metal → (paint gun) → Repaired (the panel's original finish shows again).
    ///
    /// Put it on an empty child of the panel (the GameObject with the MeshRenderer). It works like a
    /// projected decal: the child's local X/Y is the patch plane, its scale is the patch size, and its
    /// +Z points INTO the panel. Select it to see the box in the Scene view.
    ///
    /// State is a small mask texture (r = rust left, g = paint, b = rust area) edited on the CPU and
    /// drawn by a shared overlay material on the panel, so the panel's own material is never changed.
    /// </summary>
    public class RustRepairSpot : MonoBehaviour
    {
        public enum Stage { Rusty, BareMetal, Repaired }

        [Tooltip("Shown in the progress HUD, e.g. \"Front Right Door\".")]
        [SerializeField] private string displayName = "Body Panel";
        [Tooltip("The panel's renderer. Empty = the Renderer on the parent.")]
        [SerializeField] private Renderer panelRenderer;

        [Header("Shape")]
        [Tooltip("Mask resolution in pixels per metre.")]
        [SerializeField] private int pixelsPerMeter = 300;
        [Tooltip("How ragged the rust edge is.")]
        [Range(0, 1)] [SerializeField] private float edgeNoise = 0.5f;
        [Tooltip("Fixed shape seed, used when 'New Shape Every Play' is off.")]
        [SerializeField] private float seed = 3.1f;
        [Tooltip("How much of the box the rust covers.")]
        [Range(0.15f, 0.8f)] [SerializeField] private float coverage = 0.45f;
        [Tooltip("Pick a new random shape (and slightly different size) every time Play starts / the rust is reset.")]
        [SerializeField] private bool newShapeEveryPlay = true;

        private float _seed, _coverage;

        [Header("Placement")]
        [Tooltip("Every time Play starts (and on 'Reset Rust (New Shape)'), move the patch to a random decayable panel of the car, at a random spot where it fits.")]
        [SerializeField] private bool randomPlacementEveryPlay = true;
        [Tooltip("Regex on GameObject names: which panels can rust (each needs a Renderer and a Collider).")]
        [SerializeField] private string decayablePartPattern = @"_Door_(LF|LR|RF|RR|L|R)$|_Bonnet_\d+$|_Boot(_\d+)?$|_Tailgate$";

        [Header("Completion")]
        [Tooltip("Rust removal counts as complete at this fraction (the last specks are cleared automatically).")]
        [Range(0.8f, 1f)] [SerializeField] private float sandDoneAt = 0.9f;
        [Tooltip("Painting counts as complete at this coverage (the rest is filled in automatically).")]
        [Range(0.8f, 1f)] [SerializeField] private float paintDoneAt = 0.9f;

        [Header("Events")]
        public UnityEvent onRustRemoved;
        public UnityEvent onRepaired;
        /// <summary>A patch is repaired for the first time (sanding it off and painting it again doesn't count).</summary>
        public static event System.Action<RustRepairSpot> FirstRepaired;
        private bool _counted;

        private static readonly List<RustRepairSpot> All = new();
        private static Material _overlay;

        private static readonly int TexId = Shader.PropertyToID("_RustTex");
        private static readonly int ColorTexId = Shader.PropertyToID("_RustPaintTex");
        private static readonly int ObjToDecalId = Shader.PropertyToID("_RustObjToDecal");
        private static readonly int ObjToDecalDirId = Shader.PropertyToID("_RustObjToDecalDir");

        private Texture2D _tex, _colorTex;
        private Color32[] _pixels, _colors;   // mask (rust, paint, area) / colour of the new paint
        private float[] _area, _rust, _paint;
        private int _w, _h;
        private float _areaSum, _rustStart, _rustSum, _paintSum;
        private MaterialPropertyBlock _block;
        private bool _dirty;

        public string DisplayName => displayName;
        public Stage CurrentStage { get; private set; } = Stage.Rusty;
        /// <summary>0..1, how much of the rust has been sanded away.</summary>
        public float SandProgress => _rustStart > 0 ? Mathf.Clamp01(1f - _rustSum / _rustStart) : 1f;
        /// <summary>0..1, how much of the affected area is painted.</summary>
        public float PaintProgress => _areaSum > 0 ? Mathf.Clamp01(_paintSum / _areaSum) : 1f;
        public bool CanPaint => CurrentStage == Stage.BareMetal;
        public Transform Panel => panelRenderer != null ? panelRenderer.transform : null;

        // ------------------------------------------------------------------ lifecycle

        private void Awake()
        {
            if (panelRenderer == null && transform.parent != null)
                panelRenderer = transform.parent.GetComponent<Renderer>();
            if (randomPlacementEveryPlay) PlaceRandomly();
            PickShape();
            BuildMask();
        }

        private void PickShape()
        {
            if (newShapeEveryPlay)
            {
                _seed = Random.Range(0f, 1000f);
                _coverage = Mathf.Clamp(coverage * Random.Range(0.8f, 1.2f), 0.15f, 0.8f);
            }
            else
            {
                _seed = seed;
                _coverage = coverage;
            }
        }

        private void OnEnable()
        {
            All.Add(this);
            Attach();
        }

        private void OnDisable()
        {
            All.Remove(this);
            if (panelRenderer != null) RendererOverlays.Remove(panelRenderer, this);
        }

        private void Start()
        {
            // Rust should be visible even on a dirty car: clean the grime off the patch once.
            var surface = GetComponentInParent<CarSurface>();
            if (surface != null && surface.IsReady && Panel != null)
            {
                float radius = Mathf.Max(transform.lossyScale.x, transform.lossyScale.y) * 0.6f;
                surface.ApplyAt(Panel, transform.position, new SurfaceBrush { RadiusMeters = radius, DirtRemove = 100f }, 1f);
            }
        }

        private void LateUpdate()
        {
            if (!_dirty) return;
            _dirty = false;
            _tex.SetPixels32(_pixels);
            _tex.Apply(false);
            _colorTex.SetPixels32(_colors);
            _colorTex.Apply(false);
        }

        private void OnDestroy()
        {
            if (_tex != null) Destroy(_tex);
            if (_colorTex != null) Destroy(_colorTex);
        }

        // ------------------------------------------------------------------ lookup

        /// <summary>The spot under a raycast hit, if any (hit must be on the spot's panel, inside its box).</summary>
        public static RustRepairSpot Find(RaycastHit hit)
        {
            foreach (var s in All)
                if (s.Panel == hit.collider.transform && s.Contains(hit.point, out _)) return s;
            return null;
        }

        public bool Contains(Vector3 worldPoint, out Vector2 uv)
        {
            Vector3 p = transform.InverseTransformPoint(worldPoint);
            uv = new Vector2(p.x + 0.5f, p.y + 0.5f);
            return Mathf.Abs(p.z) <= 0.5f && uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f;
        }

        /// <summary>True if any of the patch's affected area lies within <paramref name="radiusMeters"/> of a world point.</summary>
        public bool TouchesArea(Vector3 worldPoint, float radiusMeters)
        {
            if (_area == null || !Contains(worldPoint, out var uv)) return false;
            Vector3 size = transform.lossyScale;
            float rx = radiusMeters / Mathf.Max(1e-4f, Mathf.Abs(size.x)) * _w;
            float ry = radiusMeters / Mathf.Max(1e-4f, Mathf.Abs(size.y)) * _h;
            float cx = uv.x * _w - 0.5f, cy = uv.y * _h - 0.5f;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - rx)), x1 = Mathf.Min(_w - 1, Mathf.CeilToInt(cx + rx));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - ry)), y1 = Mathf.Min(_h - 1, Mathf.CeilToInt(cy + ry));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x - cx) / rx, dy = (y - cy) / ry;
                if (dx * dx + dy * dy <= 1f && _area[y * _w + x] > 0.05f) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ actions

        /// <summary>
        /// Sands around a world point: removes rust while the patch is rusty; afterwards it strips the new paint
        /// back to bare metal (a repaired patch goes back to the bare-metal stage). Returns true if anything was removed.
        /// </summary>
        public bool Sand(Vector3 worldPoint, float radiusMeters, float ratePerSecond, float dt)
        {
            if (!Contains(worldPoint, out var uv)) return false;

            if (CurrentStage != Stage.Rusty)
            {
                bool stripped = Brush(uv, radiusMeters, BrushMode.Strip, ratePerSecond * dt);
                if (stripped && CurrentStage == Stage.Repaired) CurrentStage = Stage.BareMetal;
                return stripped;
            }

            bool touched = Brush(uv, radiusMeters, BrushMode.Sand, ratePerSecond * dt);

            if (SandProgress >= sandDoneAt)
            {
                for (int i = 0; i < _rust.Length; i++) _rust[i] = 0f;
                _rustSum = 0f;
                RefreshAllPixels();
                CurrentStage = Stage.BareMetal;
                onRustRemoved?.Invoke();
            }
            return touched;
        }

        /// <summary>Paints the bare metal around a world point with the given colour. Only works once the rust is gone.</summary>
        public bool Paint(Vector3 worldPoint, float radiusMeters, float ratePerSecond, float dt, Color color)
        {
            if (!CanPaint || !Contains(worldPoint, out var uv)) return false;

            _brushColor = color;
            Brush(uv, radiusMeters, BrushMode.Paint, ratePerSecond * dt);

            if (PaintProgress >= paintDoneAt)
            {
                // Fill the last unpainted bits with the colour in use.
                Color32 c = color;
                c.a = 255;
                for (int i = 0; i < _paint.Length; i++)
                {
                    if (_paint[i] < 0.01f) _colors[i] = c;
                    _paint[i] = _area[i];
                }
                _paintSum = _areaSum;
                RefreshAllPixels();
                CurrentStage = Stage.Repaired;
                onRepaired?.Invoke();
                if (!_counted) { _counted = true; FirstRepaired?.Invoke(this); }
            }
            return true;
        }

        /// <summary>Back to fully rusted with a brand new random shape (play mode).</summary>
        [ContextMenu("Reset Rust (New Shape)")]
        public void ResetRustNewShape()
        {
            if (_tex == null) return;
            bool keep = newShapeEveryPlay;
            newShapeEveryPlay = true;
            PickShape();
            newShapeEveryPlay = keep;
            if (panelRenderer != null) RendererOverlays.Remove(panelRenderer, this);
            if (randomPlacementEveryPlay) PlaceRandomly();
            if (_tex != null) Destroy(_tex);
            BuildMask();
            Attach();
        }

        /// <summary>Back to fully rusted (same shape).</summary>
        [ContextMenu("Reset Rust")]
        public void ResetRust()
        {
            if (_area == null) return;
            _rustSum = 0f;
            for (int i = 0; i < _area.Length; i++)
            {
                _rust[i] = _area[i];
                _paint[i] = 0f;
                _colors[i] = default;
                _rustSum += _rust[i];
            }
            _rustStart = _rustSum;
            _paintSum = 0f;
            _counted = false;
            CurrentStage = Stage.Rusty;
            RefreshAllPixels();
        }

        // ------------------------------------------------------------------ random placement

        /// <summary>
        /// Moves the patch onto a random decayable panel (doors, hood, trunk) at a random spot on its outer face
        /// where the whole patch lies on the panel. Panels without a rust spot yet are preferred.
        /// Keeps the current placement if nothing suitable is found.
        /// </summary>
        private void PlaceRandomly()
        {
            var surface = GetComponentInParent<CarSurface>();
            Transform car = surface != null ? surface.transform : transform.root;
            var regex = new System.Text.RegularExpressions.Regex(decayablePartPattern);

            var free = new List<(Renderer r, Collider c)>();
            var taken = new List<(Renderer r, Collider c)>();
            foreach (var r in car.GetComponentsInChildren<Renderer>(true))
            {
                if (!regex.IsMatch(r.name)) continue;
                var c = r.GetComponent<Collider>();
                if (c == null) continue;
                bool used = false;
                foreach (var other in All)
                    if (other != this && other.panelRenderer == r) { used = true; break; }
                (used ? taken : free).Add((r, c));
            }
            Shuffle(free);
            Shuffle(taken);
            free.AddRange(taken);
            if (free.Count == 0) return;

            // World size of the patch stays the same wherever it goes.
            Vector3 size = transform.lossyScale;
            var carBounds = new Bounds(car.position, Vector3.zero);
            foreach (var r in car.GetComponentsInChildren<Renderer>()) carBounds.Encapsulate(r.bounds);
            Vector3 carCenter = carBounds.center;

            foreach (var (r, c) in free)
            {
                // Outer face direction: doors face sideways, hood and trunk face up.
                bool isDoor = r.name.Contains("_Door_");
                Vector3 outward = isDoor
                    ? car.right * Mathf.Sign(Vector3.Dot(c.bounds.center - carCenter, car.right))
                    : car.up;

                if (TryFindSpot(c, outward, car, size, out var point, out var normal))
                {
                    Vector3 upHint = Mathf.Abs(Vector3.Dot(normal, car.up)) > 0.7f ? car.forward : car.up;
                    var rot = Quaternion.LookRotation(-normal, upHint);            // +Z into the panel
                    rot = Quaternion.AngleAxis(Random.Range(-25f, 25f), normal) * rot; // a little random tilt

                    transform.SetParent(r.transform, true);
                    transform.SetPositionAndRotation(point, rot);
                    Vector3 ps = r.transform.lossyScale;
                    transform.localScale = new Vector3(size.x / ps.x, size.y / ps.y, size.z / ps.z);

                    panelRenderer = r;
                    displayName = PanelLabel(r.name);
                    return;
                }
            }
        }

        private static bool TryFindSpot(Collider c, Vector3 outward, Transform car, Vector3 size,
                                        out Vector3 point, out Vector3 normal)
        {
            point = default; normal = default;
            Bounds b = c.bounds;
            float reach = b.extents.magnitude * 2f + 1f;
            for (int attempt = 0; attempt < 40; attempt++)
            {
                var target = new Vector3(Random.Range(b.min.x, b.max.x), Random.Range(b.min.y, b.max.y), Random.Range(b.min.z, b.max.z));
                if (!c.Raycast(new Ray(target + outward * reach, -outward), out var hit, reach * 2f)) continue;
                if (Vector3.Dot(hit.normal, outward) < 0.6f) continue;       // flat-ish outer face only

                // The whole patch must lie on this panel: probe its corners and edge midpoints.
                Vector3 upHint = Mathf.Abs(Vector3.Dot(hit.normal, car.up)) > 0.7f ? car.forward : car.up;
                Vector3 tx = Vector3.Cross(upHint, hit.normal).normalized;
                Vector3 ty = Vector3.Cross(hit.normal, tx);
                float hx = Mathf.Abs(size.x) * 0.5f, hy = Mathf.Abs(size.y) * 0.5f;
                bool fits = true;
                for (int i = 0; i < 8 && fits; i++)
                {
                    float ax = i < 4 ? (i % 2 == 0 ? -1f : 1f) : (i == 4 ? -1f : i == 5 ? 1f : 0f);
                    float ay = i < 4 ? (i < 2 ? -1f : 1f) : (i < 6 ? 0f : i == 6 ? -1f : 1f);
                    Vector3 probe = hit.point + tx * (ax * hx) + ty * (ay * hy);
                    if (!c.Raycast(new Ray(probe + hit.normal * 0.3f, -hit.normal), out var h2, 0.6f)
                        || Vector3.Dot(h2.normal, hit.normal) < 0.75f)
                        fits = false;
                }
                if (!fits) continue;

                point = hit.point;
                normal = hit.normal;
                return true;
            }
            return false;
        }

        private static string PanelLabel(string partName)
        {
            if (partName.EndsWith("_Door_LF")) return "Front Left Door";
            if (partName.EndsWith("_Door_LR")) return "Rear Left Door";
            if (partName.EndsWith("_Door_RF")) return "Front Right Door";
            if (partName.EndsWith("_Door_RR")) return "Rear Right Door";
            if (partName.EndsWith("_Door_L")) return "Left Door";
            if (partName.EndsWith("_Door_R")) return "Right Door";
            if (partName.EndsWith("_Tailgate")) return "Tailgate";
            if (partName.Contains("_Bonnet")) return "Hood";
            if (partName.Contains("_Boot")) return "Trunk";
            return partName;
        }

        private static void Shuffle<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        // ------------------------------------------------------------------ internals

        private void BuildMask()
        {
            Vector3 size = transform.lossyScale;
            _w = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(size.x) * pixelsPerMeter), 16, 512);
            _h = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(size.y) * pixelsPerMeter), 16, 512);

            int n = _w * _h;
            _area = new float[n];
            _rust = new float[n];
            _paint = new float[n];
            _pixels = new Color32[n];
            _colors = new Color32[n];
            _areaSum = 0f;

            // 1) A "corrosion field" per pixel: noise dominates, a centre bias keeps it roughly in the middle,
            //    domain warping bends the blotches, fine specks break the edge. Values are normalised below,
            //    so it doesn't matter how strong Unity's Perlin noise happens to be.
            float sizeX = Mathf.Abs(size.x), sizeY = Mathf.Abs(size.y);
            var field = new float[n];
            float lo = float.MaxValue, hi = float.MinValue;
            for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                // -1..1 across the box, and metres (so the noise has the same scale on any patch size)
                float u = (x + 0.5f) / _w * 2f - 1f, v = (y + 0.5f) / _h * 2f - 1f;
                float mx = u * sizeX * 0.5f, my = v * sizeY * 0.5f;

                float d = Mathf.Sqrt(u * u + v * v);
                float centre = 1f - Smooth(0.2f, 1.05f, d);
                float wx = Fbm(mx * 4f + _seed, my * 4f) - 0.5f;
                float wy = Fbm(mx * 4f - _seed, my * 4f + 11.7f) - 0.5f;
                float blotch = Fbm((mx + wx * 0.25f) * 9f + _seed * 2f, (my + wy * 0.25f) * 9f - _seed) - 0.5f;
                float speck = Fbm(mx * 34f + _seed, my * 34f - _seed * 5f) - 0.5f;

                // Normalise the noise to roughly -1..1 (Unity's Perlin rarely leaves ~0.3..0.7).
                float noise = blotch * 4f + speck * 2.2f * edgeNoise;
                float value = centre * 1.3f + noise * (0.55f + 0.45f * edgeNoise);

                // Keep the patch well inside the box with an OVAL falloff whose radius is warped by noise:
                // its contours are irregular curves, never lines parallel to the box sides.
                float warp = (Fbm(mx * 3f + _seed * 3f, my * 3f - _seed) - 0.5f) * 0.8f; // ~ +-0.2
                float dw = d * (1f + warp);
                value -= Smooth(0.55f, 0.9f, dw) * 6f;
                // Hard guarantee: nothing beyond ~0.92 of the oval (a curved limit, ~8% inside every edge).
                value -= Smooth(0.8f, 0.92f, d) * 20f;

                field[y * _w + x] = value;
                if (value < lo) lo = value;
                if (value > hi) hi = value;
            }

            // 2) Cut-off chosen so rust covers ~coverage of the box: always a solid, crisp, ragged patch.
            var sorted = (float[])field.Clone();
            System.Array.Sort(sorted);
            // The oval leaves ~55% of the box usable, so cap coverage to keep the edge ragged, not oval.
            float cover = Mathf.Min(_coverage, 0.42f);
            float cut = sorted[Mathf.Clamp(Mathf.RoundToInt((1f - cover) * (n - 1)), 0, n - 1)];
            float soft = (hi - lo) * 0.015f + 1e-4f; // thin anti-aliased edge
            for (int i = 0; i < n; i++)
            {
                float a = Smooth(cut - soft, cut + soft, field[i]);
                _area[i] = a;
                _areaSum += a;
            }

            _tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false, true)
            {
                name = $"Rust Mask ({name})",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            if (_colorTex != null) Destroy(_colorTex);
            _colorTex = new Texture2D(_w, _h, TextureFormat.RGBA32, false, false) // sRGB: palette colours
            {
                name = $"Rust Paint Colour ({name})",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            ResetRust();
        }

        /// <summary>
        /// Shader-style smoothstep: 0 below edge0, 1 above edge1, smooth in between.
        /// (Unity's Mathf.SmoothStep(a, b, t) is different: it blends FROM a TO b by t.)
        /// </summary>
        private static float Smooth(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float Fbm(float x, float y) =>
            Mathf.PerlinNoise(x, y) * 0.55f
            + Mathf.PerlinNoise(x * 2.1f + 17.3f, y * 2.1f - 9.1f) * 0.3f
            + Mathf.PerlinNoise(x * 4.3f - 31.7f, y * 4.3f + 5.9f) * 0.15f;

        private enum BrushMode { Sand, Paint, Strip }
        private Color _brushColor = Color.white;

        /// <summary>Applies a soft round brush in mask space. Returns true if any pixel changed.</summary>
        private bool Brush(Vector2 uv, float radiusMeters, BrushMode mode, float amount)
        {
            bool changed = false;
            Vector3 size = transform.lossyScale;
            float rx = radiusMeters / Mathf.Max(1e-4f, Mathf.Abs(size.x)) * _w;
            float ry = radiusMeters / Mathf.Max(1e-4f, Mathf.Abs(size.y)) * _h;
            float cx = uv.x * _w - 0.5f, cy = uv.y * _h - 0.5f;

            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - rx)), x1 = Mathf.Min(_w - 1, Mathf.CeilToInt(cx + rx));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - ry)), y1 = Mathf.Min(_h - 1, Mathf.CeilToInt(cy + ry));

            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x - cx) / rx, dy = (y - cy) / ry;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d > 1f) continue;
                int i = y * _w + x;
                if (_area[i] <= 0.01f) continue;          // only the affected area responds
                float f = 1f - Smooth(0.5f, 1f, d);

                if (mode == BrushMode.Strip)
                {
                    float before = _paint[i];
                    if (before <= 0f) continue;
                    float after = Mathf.Max(0f, before - amount * f);
                    _paint[i] = after;
                    _paintSum -= before - after;
                }
                else if (mode == BrushMode.Sand)
                {
                    float before = _rust[i];
                    if (before <= 0f) continue;
                    float after = Mathf.Max(0f, before - amount * f);
                    _rust[i] = after;
                    _rustSum -= before - after;
                }
                else
                {
                    float target = _area[i], before = _paint[i];
                    float after = Mathf.Min(target, before + amount * f);
                    _paint[i] = after;
                    _paintSum += after - before;

                    // Colour: fresh metal takes the new colour outright; existing paint is coated over gradually
                    // (so switching colours mid-job recolours the parts you spray again).
                    Color32 target32 = _brushColor;
                    target32.a = 255;
                    Color32 cur = _colors[i];
                    Color32 next = before < 0.01f ? target32 : Color32.Lerp(cur, target32, Mathf.Clamp01(amount * f * 2f));
                    if (after == before && next.Equals(cur)) continue;
                    _colors[i] = next;
                }
                _pixels[i] = Pack(i);
                changed = true;
            }
            if (changed) _dirty = true;
            return changed;
        }

        private void RefreshAllPixels()
        {
            for (int i = 0; i < _pixels.Length; i++) _pixels[i] = Pack(i);
            _dirty = true;
        }

        private Color32 Pack(int i) => new(
            (byte)(Mathf.Clamp01(_rust[i]) * 255f),
            (byte)(Mathf.Clamp01(_paint[i]) * 255f),
            (byte)(Mathf.Clamp01(_area[i]) * 255f),
            255);

        private void Attach()
        {
            if (panelRenderer == null || _tex == null) return;
            if (_overlay == null)
            {
                var shader = Resources.Load<Shader>("CarExpertRustRepair");
                if (shader == null)
                {
                    Debug.LogWarning("[CarExpert] CarExpertRustRepair shader missing from Resources.", this);
                    return;
                }
                _overlay = new Material(shader) { name = "CarExpert Rust Repair (Runtime)" };
            }

            // Spot is a child of the panel, so these stay valid when the door swings.
            var rt = panelRenderer.transform;
            Matrix4x4 objToDecal = transform.worldToLocalMatrix * rt.localToWorldMatrix;
            Matrix4x4 objToDecalDir = Matrix4x4.Rotate(Quaternion.Inverse(transform.rotation) * rt.rotation);

            _block ??= new MaterialPropertyBlock();
            _block.SetTexture(TexId, _tex);
            _block.SetTexture(ColorTexId, _colorTex);
            _block.SetMatrix(ObjToDecalId, objToDecal);
            _block.SetMatrix(ObjToDecalDirId, objToDecalDir);
            RendererOverlays.Add(panelRenderer, this, _overlay, _block);
        }

        // ------------------------------------------------------------------ saved game

        internal void Save(BinaryWriter w, Transform car)
        {
            w.Write(panelRenderer != null ? SaveGame.PathIn(car, panelRenderer.transform) : "");
            w.Write(transform.localPosition);
            w.Write(transform.localRotation);
            w.Write(transform.localScale);
            w.Write(displayName);
            w.Write(_seed);
            w.Write(_coverage);
            w.Write((byte)CurrentStage);
            w.Write(_counted);
            w.Write(_w);
            w.Write(_h);
            int n = _w * _h;
            var bytes = new byte[n * 5];
            for (int i = 0; i < n; i++)
            {
                bytes[i] = (byte)(Mathf.Clamp01(_rust[i]) * 255f + 0.5f);
                bytes[n + i] = (byte)(Mathf.Clamp01(_paint[i]) * 255f + 0.5f);
                bytes[n * 2 + i] = _colors[i].r;
                bytes[n * 3 + i] = _colors[i].g;
                bytes[n * 4 + i] = _colors[i].b;
            }
            w.Write(bytes);
        }

        internal void Load(BinaryReader r, Transform car)
        {
            string path = r.ReadString();
            Vector3 position = r.ReadVector3();
            Quaternion rotation = r.ReadQuaternion();
            Vector3 scale = r.ReadVector3();
            string label = r.ReadString();
            float seedThen = r.ReadSingle(), coverageThen = r.ReadSingle();
            var stage = (Stage)r.ReadByte();
            bool counted = r.ReadBoolean();
            int width = r.ReadInt32(), height = r.ReadInt32(), n = width * height;
            var bytes = r.ReadBytes(n * 5);
            var panel = path == "" ? null : car.Find(path);
            if (_tex == null || panel == null || !panel.TryGetComponent<Renderer>(out var renderer)) return;

            if (panelRenderer != null) RendererOverlays.Remove(panelRenderer, this);
            transform.SetParent(panel, false);
            transform.localPosition = position;
            transform.localRotation = rotation;
            transform.localScale = scale;
            panelRenderer = renderer;
            displayName = label;
            _seed = seedThen;
            _coverage = coverageThen;
            Destroy(_tex);
            BuildMask(); // the same patch again, all rusty
            if (_w == width && _h == height)
            {
                _rustSum = _paintSum = 0f;
                for (int i = 0; i < n; i++)
                {
                    _rust[i] = Mathf.Min(_area[i], bytes[i] / 255f);
                    _paint[i] = Mathf.Min(_area[i], bytes[n + i] / 255f);
                    _colors[i] = new Color32(bytes[n * 2 + i], bytes[n * 3 + i], bytes[n * 4 + i], (byte)(bytes[n + i] > 0 ? 255 : 0));
                    _rustSum += _rust[i];
                    _paintSum += _paint[i];
                }
                CurrentStage = stage;
                _counted = counted;
                RefreshAllPixels();
            }
            Attach();
        }

        // ------------------------------------------------------------------ HUD

        /// <summary>Draws the progress bar for this spot under the crosshair.</summary>
        public void DrawProgressHud(float cx, float cy)
        {
            string label;
            float value;
            switch (CurrentStage)
            {
                case Stage.Rusty: label = $"{displayName}: removing rust"; value = SandProgress; break;
                case Stage.BareMetal: label = $"{displayName}: bare metal, paint it"; value = PaintProgress; break;
                default: label = $"{displayName}: repaired"; value = 1f; break;
            }
            DrawBar(cx, cy, label, value, CurrentStage == Stage.Rusty ? new Color(0.85f, 0.45f, 0.15f) : new Color(0.3f, 0.75f, 1f));
        }

        public static void DrawBar(float cx, float cy, string label, float value, Color fill)
        {
            const float w = 220f, h = 10f;
            var bar = new Rect(cx - w * 0.5f, cy + 64f, w, h);
            var prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = fill;
            GUI.DrawTexture(new Rect(bar.x, bar.y, w * Mathf.Clamp01(value), h), Texture2D.whiteTexture);
            GUI.color = prev;
            GUI.Label(new Rect(bar.x, bar.y - 22f, w + 80f, 20f), $"{label}  {Mathf.RoundToInt(value * 100f)}%");
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.85f, 0.4f, 0.1f, 0.6f);
            Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
            Gizmos.DrawLine(Vector3.zero, Vector3.forward * 0.5f); // +Z = into the panel
            Gizmos.matrix = Matrix4x4.identity;
        }
#endif
    }
}
