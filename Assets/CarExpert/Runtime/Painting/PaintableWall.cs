using CarExpert.Core;
using CarExpert.Surface;
using UnityEngine;

namespace CarExpert.Painting
{
    /// <summary>
    /// A wall that can be painted with the <see cref="CarExpert.Tools.PaintBrushTool"/>.
    ///
    /// Painting works like the sander does on a car, but adding paint: everything under the flat (rectangular)
    /// brush is painted at once, solid, with a soft edge, so dragging it leaves a continuous band as wide as the brush.
    /// Fresh paint looks wet (glossy) and dries over time. Going back and forth over the same spot in one stroke
    /// doesn't stack up blotches: a stroke covers each spot once, at full strength.
    ///
    /// The paint lives in a texture laid flat over the wall's two big faces (front and back kept apart) and is
    /// shown by an overlay material, so the wall's own material is never changed.
    /// Put it on any wall (mesh + collider). Big vertical surfaces that aren't cars get one automatically
    /// the first time the brush touches them.
    /// </summary>
    [DisallowMultipleComponent]
    public class PaintableWall : MonoBehaviour
    {
        [Tooltip("Size of one paint texel in metres.")]
        [SerializeField] private float texelMeters = 0.012f;
        [Tooltip("Seconds for fresh paint to dry (lose its wet shine).")]
        [SerializeField] private float dryTime = 30f;

        private static Material _material;
        private static readonly int TexId = Shader.PropertyToID("_WallPaintTex");
        private static readonly int WetId = Shader.PropertyToID("_WallWetTex");
        private static readonly int UId = Shader.PropertyToID("_WallPaintU");
        private static readonly int VId = Shader.PropertyToID("_WallPaintV");
        private static readonly int NId = Shader.PropertyToID("_WallPaintN");

        private Renderer _renderer;
        private Texture2D _tex, _wetTex;
        private byte[] _pixels;      // RGBA32 (linear): rgb = paint colour premultiplied by coverage, a = coverage
        private byte[] _rgb;         // straight (not premultiplied) linear paint colour per texel
        private byte[] _wetPixels;   // R8: wetness
        private float[] _cover;      // coverage 0..1
        private float[] _wet;        // wetness 0..1

        // the stroke in progress: what each texel looked like before it, and how strongly the stroke covers it
        private int[] _strokeOf;
        private float[] _strokeA;
        private byte[] _baseRgb;
        private float[] _baseCover;
        private static int _strokeCounter;

        private int _w, _h, _faceW;
        private Vector3 _uAxis, _vAxis, _nAxis; // object-space axes: across, up, out of the front face
        private Vector3 _min, _size;            // object-space bounds
        private float _texPerMetreU, _texPerMetreV;
        private bool _changed, _wetChanged, _anyWet;
        private float _dryTick;
        private MaterialPropertyBlock _block;

        public bool IsReady => _tex != null;

        /// <summary>A new brush stroke (pass it to <see cref="Stroke"/> until the brush is lifted).</summary>
        public static int BeginStroke() => ++_strokeCounter;

        // ------------------------------------------------------------------ find / create

        /// <summary>The paintable wall for a collider (added on first use), or null if it isn't a wall.</summary>
        public static PaintableWall For(Collider c, Vector3 hitNormal)
        {
            if (c == null) return null;
            var wall = c.GetComponent<PaintableWall>();
            if (wall != null) return wall.IsReady ? wall : null;
            if (Mathf.Abs(hitNormal.y) > 0.35f || !LooksLikeWall(c)) return null;
            wall = c.gameObject.AddComponent<PaintableWall>();
            return wall.IsReady ? wall : null;
        }

        private static bool LooksLikeWall(Collider c)
        {
            if (c.isTrigger || c.attachedRigidbody != null) return false;
            if (c.GetComponentInParent<CarSurface>() != null || c.GetComponentInParent<Customization.CarFilms>() != null) return false;
            if (c.transform.root.GetComponentInChildren<Vehicle.VehicleWindow>(true) != null) return false;
            if (!c.TryGetComponent<Renderer>(out var r) || !c.TryGetComponent<MeshFilter>(out _)) return false;
            var b = r.bounds;
            return b.size.y > 1.6f && Mathf.Max(b.size.x, b.size.z) > 1.5f;
        }

        // ------------------------------------------------------------------ setup

        private void Awake()
        {
            _renderer = GetComponent<Renderer>();
            var mf = GetComponent<MeshFilter>();
            if (_renderer == null || mf == null || mf.sharedMesh == null) { enabled = false; return; }

            // the thin axis is "out of the wall"; of the other two, the one closest to world up is "up"
            var mb = mf.sharedMesh.bounds;
            _min = mb.min; _size = mb.size;
            Vector3 scale = transform.lossyScale;
            Vector3 world = new(_size.x * Mathf.Abs(scale.x), _size.y * Mathf.Abs(scale.y), _size.z * Mathf.Abs(scale.z));
            int thin = world.x <= world.y && world.x <= world.z ? 0 : world.y <= world.z ? 1 : 2;
            int a = (thin + 1) % 3, b = (thin + 2) % 3;
            float upA = Mathf.Abs(Vector3.Dot(transform.TransformDirection(Axis(a)), Vector3.up));
            float upB = Mathf.Abs(Vector3.Dot(transform.TransformDirection(Axis(b)), Vector3.up));
            int up = upA >= upB ? a : b, across = up == a ? b : a;
            _uAxis = Axis(across); _vAxis = Axis(up); _nAxis = Axis(thin);

            _faceW = Mathf.Clamp(Mathf.CeilToInt(world[across] / texelMeters), 16, 1536);
            _h = Mathf.Clamp(Mathf.CeilToInt(world[up] / texelMeters), 16, 1536);
            _w = _faceW * 2;
            _texPerMetreU = _faceW / world[across];
            _texPerMetreV = _h / world[up];

            int n = _w * _h;
            _pixels = new byte[n * 4];
            _rgb = new byte[n * 3];
            _wetPixels = new byte[n];
            _cover = new float[n];
            _wet = new float[n];
            _strokeOf = new int[n];
            _strokeA = new float[n];
            _baseRgb = new byte[n * 3];
            _baseCover = new float[n];

            _tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false, true)
            {
                name = "Wall Paint (Runtime)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            _wetTex = new Texture2D(_w, _h, TextureFormat.R8, false, true)
            {
                name = "Wall Paint Wet (Runtime)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            Upload(true, true);

            if (!LoadMaterial()) { Destroy(_tex); Destroy(_wetTex); _tex = null; enabled = false; return; }
            _block = new MaterialPropertyBlock();
            _block.SetTexture(TexId, _tex);
            _block.SetTexture(WetId, _wetTex);
            _block.SetVector(UId, Plane(_uAxis, across));
            _block.SetVector(VId, Plane(_vAxis, up));
            _block.SetVector(NId, _nAxis);
            RendererOverlays.Add(_renderer, this, _material, _block);
        }

        private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

        // object position -> 0..1 along an axis: dot(p, xyz) + w
        private Vector4 Plane(Vector3 axis, int i) => new(axis.x / _size[i], axis.y / _size[i], axis.z / _size[i], -_min[i] / _size[i]);

        private static bool LoadMaterial()
        {
            if (_material != null) return true;
            var s = Resources.Load<Shader>("CarExpertWallPaint");
            if (s == null) { Debug.LogWarning("[CarExpert] Wall paint shader missing (Resources/CarExpertWallPaint)."); return false; }
            _material = new Material(s) { name = "CarExpert Wall Paint (Runtime)" };
            return true;
        }

        private void OnDestroy()
        {
            if (_renderer != null) RendererOverlays.Remove(_renderer, this);
            if (_tex != null) Destroy(_tex);
            if (_wetTex != null) Destroy(_wetTex);
        }

        // ------------------------------------------------------------------ painting

        /// <summary>
        /// Presses the brush onto the wall at a world point, the way the sander's pad works on a car: everything
        /// under the flat brush (a rectangle, <paramref name="width"/> metres across the wall and a quarter of that
        /// up and down) is painted at once, solid, with a soft edge. All presses with the same <paramref name="strokeId"/> make one stroke.
        /// </summary>
        public void Stroke(int strokeId, Vector3 worldPoint, Vector3 worldNormal, float width, Color color)
        {
            if (_tex == null) return;
            Vector3 p = transform.InverseTransformPoint(worldPoint);
            bool back = Vector3.Dot(transform.InverseTransformDirection(worldNormal), _nAxis) < 0f;

            float u = (Vector3.Dot(p, _uAxis) - Vector3.Dot(_min, _uAxis)) / Vector3.Dot(_size, Abs(_uAxis));
            float v = (Vector3.Dot(p, _vAxis) - Vector3.Dot(_min, _vAxis)) / Vector3.Dot(_size, Abs(_vAxis));
            if (u < -0.05f || u > 1.05f || v < -0.05f || v > 1.05f) return;
            float cx = u * _faceW, cy = v * _h;

            // flat brush: a rectangle, as wide as the brush across the wall and a quarter of that up/down
            float halfW = width * 0.5f, halfH = width * 0.125f;   // metres
            int rx = Mathf.CeilToInt(halfW * _texPerMetreU) + 1, ry = Mathf.CeilToInt(halfH * _texPerMetreV) + 1;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx) - rx), x1 = Mathf.Min(_faceW - 1, Mathf.CeilToInt(cx) + rx);
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy) - ry), y1 = Mathf.Min(_h - 1, Mathf.CeilToInt(cy) + ry);
            float soft = Mathf.Max(0.004f, width * 0.04f);         // soft edge, metres
            int xOffset = back ? _faceW : 0;

            float strength = Mathf.Clamp01(color.a);
            var lin = color.linear;
            float cr = Mathf.Clamp01(lin.r) * 255f, cg = Mathf.Clamp01(lin.g) * 255f, cb = Mathf.Clamp01(lin.b) * 255f;

            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float mx = (x + 0.5f - cx) / _texPerMetreU, my = (y + 0.5f - cy) / _texPerMetreV;
                // distance outside the rectangle's inner (fully painted) area, in metres
                float ex = Mathf.Abs(mx) - (halfW - soft), ey = Mathf.Abs(my) - (halfH - soft);
                float outside = Mathf.Max(ex, ey);
                if (outside >= soft) continue;
                // solid inside, soft only along the edge
                float s = (1f - Smooth(0f, soft, outside)) * strength;
                if (s <= 0.002f) continue;

                int i = y * _w + x + xOffset;
                int pi = i * 4;
                if (_strokeOf[i] != strokeId)
                {
                    // first touch in this stroke: remember what was under it
                    _strokeOf[i] = strokeId;
                    _strokeA[i] = 0f;
                    _baseRgb[i * 3] = _rgb[i * 3]; _baseRgb[i * 3 + 1] = _rgb[i * 3 + 1]; _baseRgb[i * 3 + 2] = _rgb[i * 3 + 2];
                    _baseCover[i] = _cover[i];
                }
                if (s <= _strokeA[i]) continue;
                _strokeA[i] = s;

                float baseC = _baseCover[i];
                // ONE coat only: paint never stacks up. Same colour over paint changes nothing; another colour
                // replaces it (still one coat), and coverage is the stronger of the two, never the sum.
                int br = _baseRgb[i * 3], bg = _baseRgb[i * 3 + 1], bb = _baseRgb[i * 3 + 2];
                bool sameColour = baseC >= 0.01f && Mathf.Abs(br - cr) < 3f && Mathf.Abs(bg - cg) < 3f && Mathf.Abs(bb - cb) < 3f;
                float c = Mathf.Max(baseC, s);
                if (sameColour && c <= baseC + 0.001f) continue;  // already painted in this colour

                float mix = baseC < 0.01f || sameColour ? 1f : s;
                byte r = (byte)Mathf.Clamp(Mathf.Lerp(br, cr, mix) + 0.5f, 0f, 255f);
                byte g = (byte)Mathf.Clamp(Mathf.Lerp(bg, cg, mix) + 0.5f, 0f, 255f);
                byte b = (byte)Mathf.Clamp(Mathf.Lerp(bb, cb, mix) + 0.5f, 0f, 255f);
                _rgb[i * 3] = r; _rgb[i * 3 + 1] = g; _rgb[i * 3 + 2] = b;
                _cover[i] = c;
                // premultiplied, so filtering between painted and bare texels gives no dark fringe
                _pixels[pi] = (byte)(r * c + 0.5f);
                _pixels[pi + 1] = (byte)(g * c + 0.5f);
                _pixels[pi + 2] = (byte)(b * c + 0.5f);
                _pixels[pi + 3] = (byte)(c * 255f + 0.5f);

                // newly laid paint is wet (shiny) for a while
                if (s > _wet[i]) { _wet[i] = s; _wetPixels[i] = (byte)(s * 255f); _wetChanged = true; _anyWet = true; }
            }
            _changed = true;
        }

        /// <summary>Shader-style smoothstep (Unity's Mathf.SmoothStep interpolates between its first two values instead).</summary>
        private static float Smooth(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static int Index(Vector3 axis) => axis.x != 0f ? 0 : axis.y != 0f ? 1 : 2;
        private static Vector3 Abs(Vector3 v) => new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        /// <summary>Removes all paint from the wall.</summary>
        public void Clear()
        {
            if (_tex == null) return;
            System.Array.Clear(_pixels, 0, _pixels.Length);
            System.Array.Clear(_rgb, 0, _rgb.Length);
            System.Array.Clear(_cover, 0, _cover.Length);
            System.Array.Clear(_wet, 0, _wet.Length);
            System.Array.Clear(_wetPixels, 0, _wetPixels.Length);
            _changed = _wetChanged = true;
        }

        private void LateUpdate()
        {
            // fresh paint dries
            if (_anyWet)
            {
                _dryTick += Time.deltaTime;
                if (_dryTick >= 0.5f)
                {
                    float dry = _dryTick / Mathf.Max(0.1f, dryTime);
                    _dryTick = 0f;
                    bool still = false;
                    for (int i = 0; i < _wet.Length; i++)
                    {
                        if (_wet[i] <= 0f) continue;
                        _wet[i] = Mathf.Max(0f, _wet[i] - dry);
                        _wetPixels[i] = (byte)(_wet[i] * 255f);
                        still |= _wet[i] > 0f;
                    }
                    _anyWet = still;
                    _wetChanged = true;
                }
            }
            if (_changed || _wetChanged) Upload(_changed, _wetChanged);
            _changed = _wetChanged = false;
        }

        private void Upload(bool paint, bool wet)
        {
            if (paint) { _tex.SetPixelData(_pixels, 0); _tex.Apply(false); }
            if (wet) { _wetTex.SetPixelData(_wetPixels, 0); _wetTex.Apply(false); }
        }
    }
}
