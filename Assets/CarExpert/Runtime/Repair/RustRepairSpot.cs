using System.Collections.Generic;
using CarExpert.Core;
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
        [SerializeField] private float seed = 3.1f;

        [Header("Completion")]
        [Tooltip("Rust removal counts as complete at this fraction (the last specks are cleared automatically).")]
        [Range(0.8f, 1f)] [SerializeField] private float sandDoneAt = 0.9f;
        [Tooltip("Painting counts as complete at this coverage (the rest is filled in automatically).")]
        [Range(0.8f, 1f)] [SerializeField] private float paintDoneAt = 0.9f;

        [Header("Events")]
        public UnityEvent onRustRemoved;
        public UnityEvent onRepaired;

        private static readonly List<RustRepairSpot> All = new();
        private static Material _overlay;

        private static readonly int TexId = Shader.PropertyToID("_RustTex");
        private static readonly int ObjToDecalId = Shader.PropertyToID("_RustObjToDecal");
        private static readonly int ObjToDecalDirId = Shader.PropertyToID("_RustObjToDecalDir");

        private Texture2D _tex;
        private Color32[] _pixels;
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
            BuildMask();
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
        }

        private void OnDestroy()
        {
            if (_tex != null) Destroy(_tex);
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

        // ------------------------------------------------------------------ actions

        /// <summary>Removes rust around a world point. Returns true if any rust was there.</summary>
        public bool Sand(Vector3 worldPoint, float radiusMeters, float ratePerSecond, float dt)
        {
            if (CurrentStage != Stage.Rusty || !Contains(worldPoint, out var uv)) return false;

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

        /// <summary>Paints the bare metal around a world point. Only works once the rust is gone.</summary>
        public bool Paint(Vector3 worldPoint, float radiusMeters, float ratePerSecond, float dt)
        {
            if (!CanPaint || !Contains(worldPoint, out var uv)) return false;

            Brush(uv, radiusMeters, BrushMode.Paint, ratePerSecond * dt);

            if (PaintProgress >= paintDoneAt)
            {
                for (int i = 0; i < _paint.Length; i++) _paint[i] = _area[i];
                _paintSum = _areaSum;
                RefreshAllPixels();
                CurrentStage = Stage.Repaired;
                onRepaired?.Invoke();
            }
            return true;
        }

        /// <summary>Back to fully rusted.</summary>
        [ContextMenu("Reset Rust")]
        public void ResetRust()
        {
            if (_area == null) return;
            _rustSum = 0f;
            for (int i = 0; i < _area.Length; i++)
            {
                _rust[i] = _area[i];
                _paint[i] = 0f;
                _rustSum += _rust[i];
            }
            _rustStart = _rustSum;
            _paintSum = 0f;
            CurrentStage = Stage.Rusty;
            RefreshAllPixels();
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
            _areaSum = 0f;

            float sizeX = Mathf.Abs(size.x), sizeY = Mathf.Abs(size.y);
            for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                // -1..1 across the box, and metres (so the noise has the same scale on any patch size)
                float u = (x + 0.5f) / _w * 2f - 1f, v = (y + 0.5f) / _h * 2f - 1f;
                float mx = u * sizeX * 0.5f, my = v * sizeY * 0.5f;

                // Organic shape: a soft core plus layered noise, thresholded. Noise breaks the outline
                // and leaves small rust islands and specks around the main patch.
                float d = Mathf.Sqrt(u * u + v * v);
                float core = 1f - d * d;
                float noise = Fbm(mx * 7f + seed, my * 7f - seed) - 0.5f;
                float detail = Fbm(mx * 28f - seed * 3f, my * 28f + seed) - 0.5f;
                float value = core * 0.85f + noise * (0.6f + edgeNoise) + detail * 0.35f * edgeNoise;
                float a = Mathf.SmoothStep(0.32f, 0.42f, value);

                // Always fade out before the box edges, so the patch never shows a straight cut.
                float border = Mathf.Min(1f - Mathf.Abs(u), 1f - Mathf.Abs(v));
                a *= Mathf.SmoothStep(0f, 0.18f, border);

                _area[y * _w + x] = a;
                _areaSum += a;
            }

            _tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false, true)
            {
                name = $"Rust Mask ({name})",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            ResetRust();
        }

        private static float Fbm(float x, float y) =>
            Mathf.PerlinNoise(x, y) * 0.55f
            + Mathf.PerlinNoise(x * 2.1f + 17.3f, y * 2.1f - 9.1f) * 0.3f
            + Mathf.PerlinNoise(x * 4.3f - 31.7f, y * 4.3f + 5.9f) * 0.15f;

        private enum BrushMode { Sand, Paint }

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
                float f = 1f - Mathf.SmoothStep(0.5f, 1f, d);

                if (mode == BrushMode.Sand)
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
                    if (before >= target) continue;
                    float after = Mathf.Min(target, before + amount * f);
                    _paint[i] = after;
                    _paintSum += after - before;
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
            _block.SetMatrix(ObjToDecalId, objToDecal);
            _block.SetMatrix(ObjToDecalDirId, objToDecalDir);
            RendererOverlays.Add(panelRenderer, this, _overlay, _block);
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
