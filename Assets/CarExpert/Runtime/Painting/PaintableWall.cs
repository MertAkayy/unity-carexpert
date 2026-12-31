using System.Collections.Generic;
using System.IO;
using CarExpert.Core;
using CarExpert.Saving;
using CarExpert.Surface;
using UnityEngine;

namespace CarExpert.Painting
{
    /// <summary>
    /// A wall that can be painted with the paint roller (<see cref="CarExpert.Tools.PaintBrushTool"/>).
    ///
    /// Everything under the roller is painted at once, solid, so rolling it leaves a continuous band as wide as the
    /// roller. The paint is thick: blobby uneven edges, a stippled roller texture and a raised rim (drawn by the
    /// shader from the coverage), glossy while wet, drying over time. Splashes land as round splats
    /// (<see cref="Splat"/>) and when the roller is lifted, a few drips run down from the bottom edge of the stroke.
    /// Going back and forth over the same spot in one stroke doesn't stack up blotches: a stroke covers each spot
    /// once, at full strength.
    ///
    /// Works on any mesh shape with any collider, from a single slab to a whole room in one mesh: every flat face that
    /// the brush touches gets its own paint texture, laid over that face and shown by an overlay material, so the
    /// wall's own material is never changed and the mesh doesn't have to be readable.
    /// Put it on any wall (mesh + collider). Big vertical surfaces that aren't cars get one automatically
    /// the first time the brush touches them.
    /// </summary>
    [DisallowMultipleComponent]
    public class PaintableWall : MonoBehaviour
    {
        [Tooltip("Size of one paint texel in metres.")]
        [SerializeField] private float texelMeters = 0.008f;
        [Tooltip("Seconds for fresh paint to dry (lose its wet shine).")]
        [SerializeField] private float dryTime = 30f;

        [Header("Drips")]
        [Tooltip("Most drips that run down from the bottom edge of one stroke when the roller is lifted.")]
        [SerializeField] private int maxDripsPerStroke = 3;
        [Tooltip("How far a drip runs (metres, min / max).")]
        [SerializeField] private Vector2 dripLength = new(0.03f, 0.12f);
        [Tooltip("Drip width (metres, min / max).")]
        [SerializeField] private Vector2 dripWidth = new(0.014f, 0.024f);

        private static Material _material;
        private static readonly int TexId = Shader.PropertyToID("_WallPaintTex");
        private static readonly int WetId = Shader.PropertyToID("_WallWetTex");
        private static readonly int UId = Shader.PropertyToID("_WallPaintU");
        private static readonly int VId = Shader.PropertyToID("_WallPaintV");
        private static readonly int NId = Shader.PropertyToID("_WallPaintN");
        private static readonly int SizeId = Shader.PropertyToID("_WallPaintSize");

        private const float PlaneTolerance = 0.02f; // metres: points this close to a face's plane belong to it
        private const int MaxFaces = 32;            // each painted face is one more texture and draw

        /// <summary>One flat face of the wall: its plane, and the paint on it.</summary>
        private sealed class Face
        {
            // plane and axes in "metric local" space (the object's own axes, but in metres)
            public Vector3 N, U, V;
            public float D, MinU, MinV, SizeU, SizeV;
            public int W, H;
            public float TexPerMetreU, TexPerMetreV;

            public Texture2D Tex, WetTex;
            public byte[] Pixels;      // RGBA32 (linear): rgb = paint colour premultiplied by coverage, a = coverage
            public byte[] Rgb;         // straight (not premultiplied) linear paint colour per texel
            public byte[] WetPixels;   // R8: wetness
            public float[] Cover;      // coverage 0..1
            public float[] Wet;        // wetness 0..1

            // the stroke in progress: what each texel looked like before it, and how strongly the stroke covers it
            public int[] StrokeOf;
            public float[] StrokeA;
            public byte[] BaseRgb;
            public float[] BaseCover;

            public bool Changed, WetChanged, AnyWet;
            public int Version; // goes up with every change
            public MaterialPropertyBlock Block;
        }

        /// <summary>A drip of fresh paint running down the face (texel coordinates).</summary>
        private sealed class Drip
        {
            public Face F;
            public float X, Y, Length, Done, Speed, Radius; // Radius in texels
            public int Stroke;
            public Color Color;
        }

        /// <summary>One press of the roller in the stroke in progress (texel coordinates).</summary>
        private struct Press { public Face F; public float X, Y, HalfW, HalfH; }

        private static int _strokeCounter;
        private int _activeStroke;
        private Color _activeColor;
        private readonly List<Press> _presses = new();
        private readonly List<Drip> _drips = new();
        private readonly List<Face> _faces = new();
        private Renderer _renderer;
        private Mesh _mesh;
        private Matrix4x4 _placed;   // where the wall was when the faces were last sent to the shader
        private float _dryTick;
        private bool _autoAdded, _ready, _warned;

        public bool IsReady => _ready;

        /// <summary>A new brush stroke (pass it to <see cref="Stroke"/> until the brush is lifted).</summary>
        public static int BeginStroke() => ++_strokeCounter;

        // ------------------------------------------------------------------ find / create

        /// <summary>The paintable wall for a collider (added on first use), or null if it isn't a wall.</summary>
        public static PaintableWall For(Collider c, Vector3 hitPoint, Vector3 hitNormal)
        {
            if (c == null) return null;
            var wall = c.GetComponent<PaintableWall>();
            // put the component on a mesh yourself and all of it can be painted (ceiling, shelves too)
            if (wall != null && !wall._autoAdded) return wall.IsReady ? wall : null;
            // walls found by themselves: only their upright faces, and only where the face is wall-sized, so a
            // big mesh like a shelf unit (posts, board edges) isn't painted
            if (Mathf.Abs(hitNormal.y) > 0.35f || !FlatAround(c, hitPoint, hitNormal)) return null;
            if (wall != null) return wall.IsReady ? wall : null;
            if (!LooksLikeWall(c)) return null;
            wall = c.gameObject.AddComponent<PaintableWall>();
            wall._autoAdded = true;
            return wall.IsReady ? wall : null;
        }

        /// <summary>
        /// The same flat face goes on for <see cref="FlatReach"/> metres both up or down and to a side of the point
        /// (one way is enough, for corners and the floor line).
        /// </summary>
        private static bool FlatAround(Collider c, Vector3 point, Vector3 normal)
        {
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal).normalized;
            Vector3 side = Vector3.Cross(normal, up);
            bool OnFace(Vector3 dir)
            {
                Vector3 p = point + dir * FlatReach;
                return c.Raycast(new Ray(p + normal * 0.1f, -normal), out var h, 0.2f)
                       && Vector3.Dot(h.normal, normal) > 0.98f
                       && Mathf.Abs(Vector3.Dot(h.point - point, normal)) < 0.02f;
            }
            return (OnFace(up) || OnFace(-up)) && (OnFace(side) || OnFace(-side));
        }

        private const float FlatReach = 0.3f;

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
            if (_renderer == null || mf == null || mf.sharedMesh == null)
            {
                Debug.LogWarning("[CarExpert] PaintableWall has to be on the object with the wall's mesh (Mesh Filter + Mesh Renderer) and its collider.", this);
                enabled = false;
                return;
            }
            _mesh = mf.sharedMesh;
            _ready = LoadMaterial();
            enabled = _ready;
        }

        // Metric local space: the object's own axes in metres (scale applied, rotation and position not), so paint
        // stays put when the object moves and the brush keeps its size on scaled objects.
        private Vector3 ToMetric(Vector3 world) => Quaternion.Inverse(transform.rotation) * (world - transform.position);

        /// <summary>The flat face at a point of the wall; created the first time it is painted.</summary>
        private Face FaceAt(Vector3 point, Vector3 normal)
        {
            foreach (var f in _faces)
                if (Vector3.Dot(f.N, normal) > 0.98f && Mathf.Abs(Vector3.Dot(f.N, point) - f.D) < PlaneTolerance) return f;

            if (_faces.Count >= MaxFaces)
            {
                if (!_warned) Debug.LogWarning($"[CarExpert] '{name}' already has {MaxFaces} painted faces; no more can be painted.", this);
                _warned = true;
                return null;
            }
            var face = CreateFace(point, normal);
            _faces.Add(face);
            Place(face);
            RendererOverlays.Add(_renderer, this, _material, face.Block);
            return face;
        }

        private Face CreateFace(Vector3 point, Vector3 normal)
        {
            // "up" on the face is world up; on floors and ceilings there is none, so any direction does
            var f = new Face { N = normal.normalized };
            Quaternion toLocal = Quaternion.Inverse(transform.rotation);
            Vector3 up = toLocal * Vector3.up;
            if (Mathf.Abs(Vector3.Dot(up, f.N)) > 0.9f) up = toLocal * Vector3.forward;
            f.V = Vector3.ProjectOnPlane(up, f.N).normalized;
            f.U = Vector3.Cross(f.V, f.N).normalized;
            f.D = Vector3.Dot(f.N, point);

            // big enough for everything of the mesh that can lie in this plane
            var b = _mesh.bounds;
            Vector3 scale = transform.lossyScale;
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            for (int k = 0; k < 8; k++)
            {
                var c = new Vector3((k & 1) == 0 ? b.min.x : b.max.x, (k & 2) == 0 ? b.min.y : b.max.y, (k & 4) == 0 ? b.min.z : b.max.z);
                c = Vector3.Scale(c, scale);
                float u = Vector3.Dot(c, f.U), v = Vector3.Dot(c, f.V);
                minU = Mathf.Min(minU, u); maxU = Mathf.Max(maxU, u);
                minV = Mathf.Min(minV, v); maxV = Mathf.Max(maxV, v);
            }
            f.MinU = minU; f.SizeU = Mathf.Max(0.01f, maxU - minU);
            f.MinV = minV; f.SizeV = Mathf.Max(0.01f, maxV - minV);
            f.W = Mathf.Clamp(Mathf.CeilToInt(f.SizeU / texelMeters), 16, 1536);
            f.H = Mathf.Clamp(Mathf.CeilToInt(f.SizeV / texelMeters), 16, 1536);
            f.TexPerMetreU = f.W / f.SizeU;
            f.TexPerMetreV = f.H / f.SizeV;

            int n = f.W * f.H;
            f.Pixels = new byte[n * 4];
            f.Rgb = new byte[n * 3];
            f.WetPixels = new byte[n];
            f.Cover = new float[n];
            f.Wet = new float[n];
            f.StrokeOf = new int[n];
            f.StrokeA = new float[n];
            f.BaseRgb = new byte[n * 3];
            f.BaseCover = new float[n];

            f.Tex = new Texture2D(f.W, f.H, TextureFormat.RGBA32, false, true)
            {
                name = "Wall Paint (Runtime)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            f.WetTex = new Texture2D(f.W, f.H, TextureFormat.R8, false, true)
            {
                name = "Wall Paint Wet (Runtime)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            Upload(f, true, true);
            f.Block = new MaterialPropertyBlock();
            f.Block.SetTexture(TexId, f.Tex);
            f.Block.SetTexture(WetId, f.WetTex);
            f.Block.SetVector(SizeId, new Vector4(f.SizeU, f.SizeV, 0f, 0f));
            return f;
        }

        /// <summary>Tells the shader where the face is in the world.</summary>
        private void Place(Face f)
        {
            _placed = transform.localToWorldMatrix;
            Quaternion r = transform.rotation;
            Vector3 t = transform.position;
            f.Block.SetVector(UId, Plane(r * f.U / f.SizeU, t, -f.MinU / f.SizeU));
            f.Block.SetVector(VId, Plane(r * f.V / f.SizeV, t, -f.MinV / f.SizeV));
            f.Block.SetVector(NId, Plane(r * f.N, t, -f.D));
        }

        // world position -> value: dot(p, xyz) + w
        private static Vector4 Plane(Vector3 axis, Vector3 origin, float offset) =>
            new(axis.x, axis.y, axis.z, offset - Vector3.Dot(axis, origin));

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
            foreach (var f in _faces)
            {
                if (f.Tex != null) Destroy(f.Tex);
                if (f.WetTex != null) Destroy(f.WetTex);
            }
            _faces.Clear();
        }

        // ------------------------------------------------------------------ painting

        /// <summary>
        /// Presses the roller onto the wall at a world point: everything under it (a rectangle, <paramref name="width"/>
        /// metres across the wall and a little up and down) is painted at once. All presses with the same
        /// <paramref name="strokeId"/> make one stroke; call <see cref="EndStroke"/> when the roller is lifted.
        /// </summary>
        public void Stroke(int strokeId, Vector3 worldPoint, Vector3 worldNormal, float width, Color color)
        {
            if (!_ready) return;
            Vector3 p = ToMetric(worldPoint);
            var f = FaceAt(p, Quaternion.Inverse(transform.rotation) * worldNormal);
            if (f == null) return;
            float cx = (Vector3.Dot(p, f.U) - f.MinU) * f.TexPerMetreU, cy = (Vector3.Dot(p, f.V) - f.MinV) * f.TexPerMetreV;

            // the roller's footprint: as wide as the roller across the wall, a few cm up and down, rounded corners;
            // the edge is a wide soft ramp which the shader cuts with noise into blobby, uneven paint edges
            float halfW = width * 0.5f, halfH = Mathf.Max(0.02f, width * 0.14f);
            float soft = Mathf.Max(0.012f, width * 0.2f);
            Stamp(f, strokeId, cx, cy, halfW, halfH, Mathf.Min(halfH, 0.02f), soft, color);

            if (strokeId != _activeStroke) { _activeStroke = strokeId; _presses.Clear(); }
            _activeColor = color;
            if (_presses.Count < 512)
                _presses.Add(new Press { F = f, X = cx, Y = cy, HalfW = halfW * f.TexPerMetreU, HalfH = halfH * f.TexPerMetreV });
        }

        /// <summary>A round splat of paint (a splash landing on the wall). <paramref name="radius"/> in metres.</summary>
        public void Splat(Vector3 worldPoint, Vector3 worldNormal, float radius, Color color)
        {
            if (!_ready) return;
            Vector3 p = ToMetric(worldPoint);
            var f = FaceAt(p, Quaternion.Inverse(transform.rotation) * worldNormal);
            if (f == null) return;
            float cx = (Vector3.Dot(p, f.U) - f.MinU) * f.TexPerMetreU, cy = (Vector3.Dot(p, f.V) - f.MinV) * f.TexPerMetreV;
            Stamp(f, BeginStroke(), cx, cy, radius, radius, radius, Mathf.Max(0.006f, radius * 0.9f), color);
        }

        /// <summary>
        /// The roller is lifted: a few drips run down from the bottom edge of the stroke (upright faces only).
        /// </summary>
        public void EndStroke(int strokeId)
        {
            if (strokeId != _activeStroke || _presses.Count == 0) return;
            int count = Mathf.Min(maxDripsPerStroke, Random.Range(0, 2) + (_presses.Count > 6 ? Random.Range(0, 2) : 0) + (_presses.Count > 25 ? 1 : 0));
            for (int k = 0; k < count; k++)
            {
                var press = _presses[Random.Range(0, _presses.Count)];
                var f = press.F;
                if (Mathf.Abs((transform.rotation * f.N).y) > 0.3f) continue;   // floors / ceilings don't drip
                int x = Mathf.RoundToInt(press.X + Random.Range(-0.85f, 0.85f) * press.HalfW);
                if (x < 0 || x >= f.W) continue;
                // down from the press until the stroke's paint ends: that's its bottom edge here
                int y = Mathf.RoundToInt(press.Y), limit = Mathf.RoundToInt(press.Y - press.HalfH * 4f);
                while (y > 0 && y > limit && f.StrokeOf[y * f.W + x] == strokeId && f.Cover[y * f.W + x] > 0.5f) y--;
                if (y <= 0 || y <= limit) continue;
                _drips.Add(new Drip
                {
                    F = f, X = x + 0.5f, Y = y + 1.5f,
                    Length = Random.Range(dripLength.x, dripLength.y) * f.TexPerMetreV,
                    Speed = Random.Range(0.03f, 0.07f) * f.TexPerMetreV,
                    Radius = Random.Range(dripWidth.x, dripWidth.y) * 0.5f * f.TexPerMetreU,
                    Stroke = BeginStroke(),
                    Color = _activeColor,
                });
            }
            _presses.Clear();
            _activeStroke = 0;
        }

        private void RunDrips(float dt)
        {
            for (int k = _drips.Count - 1; k >= 0; k--)
            {
                var d = _drips[k];
                float before = d.Done;
                d.Done = Mathf.Min(d.Length, d.Done + d.Speed * dt);
                // runs slower as it goes (paint thickens), but always reaches its end
                d.Speed = Mathf.Max(d.Speed * Mathf.Pow(0.6f, dt), 0.012f * d.F.TexPerMetreV);
                float t = d.Done / d.Length;
                float step = Mathf.Max(0.5f, d.Radius * 0.5f);
                for (float y = before; y <= d.Done; y += step)
                {
                    float r = d.Radius * Mathf.Lerp(1f, 0.75f, y / d.Length);  // narrows as it runs
                    StampTexels(d.F, d.Stroke, d.X, d.Y - y, r, r, r, Mathf.Max(0.8f, r * 0.8f), d.Color);
                }
                if (t >= 1f)
                {
                    float r = d.Radius * 1.3f;                               // a bead of paint at the end
                    StampTexels(d.F, d.Stroke, d.X, d.Y - d.Length, r, r * 1.15f, r, Mathf.Max(0.8f, r * 0.8f), d.Color);
                    _drips.RemoveAt(k);
                }
            }
        }

        /// <summary>Paints a rounded rectangle (sizes in metres) centred on a texel position.</summary>
        private static void Stamp(Face f, int strokeId, float cx, float cy, float halfW, float halfH, float round, float soft, Color color) =>
            StampTexels(f, strokeId, cx, cy, halfW * f.TexPerMetreU, halfH * f.TexPerMetreV, round * f.TexPerMetreU, soft * f.TexPerMetreU, color);

        /// <summary>
        /// Paints a rounded rectangle (sizes in texels). Coverage is 1 inside, 0.5 on the outline and fades out over
        /// <paramref name="soft"/> texels: the shader cuts this ramp with noise to make the edge blobby.
        /// </summary>
        private static void StampTexels(Face f, int strokeId, float cx, float cy, float halfW, float halfH, float round, float soft, Color color)
        {
            round = Mathf.Min(round, Mathf.Min(halfW, halfH));
            float reach = soft * 0.5f + 1f;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - halfW - reach)), x1 = Mathf.Min(f.W - 1, Mathf.CeilToInt(cx + halfW + reach));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - halfH - reach)), y1 = Mathf.Min(f.H - 1, Mathf.CeilToInt(cy + halfH + reach));
            if (x0 > x1 || y0 > y1) return;

            float strength = Mathf.Clamp01(color.a);
            var lin = color.linear;
            float cr = Mathf.Clamp01(lin.r) * 255f, cg = Mathf.Clamp01(lin.g) * 255f, cb = Mathf.Clamp01(lin.b) * 255f;
            float ix = halfW - round, iy = halfH - round;
            bool any = false;

            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                // signed distance to the rounded rectangle (texels)
                float qx = Mathf.Abs(x + 0.5f - cx) - ix, qy = Mathf.Abs(y + 0.5f - cy) - iy;
                float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
                float sdf = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - round;
                float s = Mathf.Clamp01(0.5f - sdf / soft) * strength;
                if (s <= 0.002f) continue;
                any |= PaintTexel(f, y * f.W + x, s, strokeId, cr, cg, cb);
            }
            if (any) { f.Changed = true; f.Version++; }
        }

        private static bool PaintTexel(Face f, int i, float s, int strokeId, float cr, float cg, float cb)
        {
            if (f.StrokeOf[i] != strokeId)
            {
                // first touch in this stroke: remember what was under it
                f.StrokeOf[i] = strokeId;
                f.StrokeA[i] = 0f;
                f.BaseRgb[i * 3] = f.Rgb[i * 3]; f.BaseRgb[i * 3 + 1] = f.Rgb[i * 3 + 1]; f.BaseRgb[i * 3 + 2] = f.Rgb[i * 3 + 2];
                f.BaseCover[i] = f.Cover[i];
            }
            if (s <= f.StrokeA[i]) return false;
            f.StrokeA[i] = s;

            float baseC = f.BaseCover[i];
            // ONE coat only: paint never stacks up. Same colour over paint changes nothing; another colour
            // replaces it (still one coat), and coverage is the stronger of the two, never the sum.
            int br = f.BaseRgb[i * 3], bg = f.BaseRgb[i * 3 + 1], bb = f.BaseRgb[i * 3 + 2];
            bool sameColour = baseC >= 0.01f && Mathf.Abs(br - cr) < 3f && Mathf.Abs(bg - cg) < 3f && Mathf.Abs(bb - cb) < 3f;
            float c = Mathf.Max(baseC, s);
            if (sameColour && c <= baseC + 0.001f) return false;  // already painted in this colour

            float mix = baseC < 0.01f || sameColour ? 1f : s;
            byte r = (byte)Mathf.Clamp(Mathf.Lerp(br, cr, mix) + 0.5f, 0f, 255f);
            byte g = (byte)Mathf.Clamp(Mathf.Lerp(bg, cg, mix) + 0.5f, 0f, 255f);
            byte b = (byte)Mathf.Clamp(Mathf.Lerp(bb, cb, mix) + 0.5f, 0f, 255f);
            f.Rgb[i * 3] = r; f.Rgb[i * 3 + 1] = g; f.Rgb[i * 3 + 2] = b;
            f.Cover[i] = c;
            // premultiplied, so filtering between painted and bare texels gives no dark fringe
            int pi = i * 4;
            f.Pixels[pi] = (byte)(r * c + 0.5f);
            f.Pixels[pi + 1] = (byte)(g * c + 0.5f);
            f.Pixels[pi + 2] = (byte)(b * c + 0.5f);
            f.Pixels[pi + 3] = (byte)(c * 255f + 0.5f);

            // newly laid paint is wet (shiny) for a while
            if (s > f.Wet[i]) { f.Wet[i] = s; f.WetPixels[i] = (byte)(s * 255f); f.WetChanged = true; f.AnyWet = true; }
            return true;
        }

        /// <summary>Removes all paint from the wall.</summary>
        public void Clear()
        {
            _drips.Clear();
            _presses.Clear();
            foreach (var f in _faces)
            {
                System.Array.Clear(f.Pixels, 0, f.Pixels.Length);
                System.Array.Clear(f.Rgb, 0, f.Rgb.Length);
                System.Array.Clear(f.Cover, 0, f.Cover.Length);
                System.Array.Clear(f.Wet, 0, f.Wet.Length);
                System.Array.Clear(f.WetPixels, 0, f.WetPixels.Length);
                f.AnyWet = false;
                f.Changed = f.WetChanged = true;
                f.Version++;
            }
        }

        // ------------------------------------------------------------------ saved game

        internal int FaceCount => _faces.Count;
        internal int FaceVersion(int i) => _faces[i].Version;

        internal void SaveFace(int i, BinaryWriter w)
        {
            var f = _faces[i];
            w.Write(_autoAdded);
            w.Write(f.N);
            w.Write(f.D);
            w.Write(f.W);
            w.Write(f.H);
            w.Write(f.Rgb);
            int n = f.W * f.H;
            var cover = new byte[n];
            for (int k = 0; k < n; k++) cover[k] = f.Pixels[k * 4 + 3];
            w.Write(cover);
        }

        /// <summary>Paints a face of <paramref name="on"/> like it was saved (dry).</summary>
        internal static void LoadFace(GameObject on, BinaryReader r)
        {
            bool auto = r.ReadBoolean();
            Vector3 normal = r.ReadVector3();
            float distance = r.ReadSingle();
            int width = r.ReadInt32(), height = r.ReadInt32(), n = width * height;
            if (!on.TryGetComponent<PaintableWall>(out var wall))
            {
                wall = on.AddComponent<PaintableWall>();
                wall._autoAdded = auto;
            }
            if (!wall.IsReady) return;
            var f = wall.FaceAt(normal * distance, normal);
            if (f == null || f.W != width || f.H != height) return;
            r.Read(f.Rgb, 0, n * 3);
            var cover = r.ReadBytes(n);
            for (int i = 0; i < n; i++)
            {
                float c = cover[i] / 255f;
                f.Cover[i] = c;
                for (int k = 0; k < 3; k++) f.Pixels[i * 4 + k] = (byte)(f.Rgb[i * 3 + k] * c + 0.5f);
                f.Pixels[i * 4 + 3] = cover[i];
            }
            f.Changed = true;
            f.Version++;
        }

        private void LateUpdate()
        {
            if (_faces.Count == 0) return;

            // the wall was moved: the paint moves with it
            if (_placed != transform.localToWorldMatrix)
            {
                foreach (var f in _faces) Place(f);
                RendererOverlays.RefreshBlocks(_renderer, this);
            }

            if (_drips.Count > 0) RunDrips(Time.deltaTime);

            // fresh paint dries
            _dryTick += Time.deltaTime;
            if (_dryTick >= 0.5f)
            {
                float dry = _dryTick / Mathf.Max(0.1f, dryTime);
                _dryTick = 0f;
                foreach (var f in _faces) if (f.AnyWet) Dry(f, dry);
            }

            foreach (var f in _faces)
            {
                if (f.Changed || f.WetChanged) Upload(f, f.Changed, f.WetChanged);
                f.Changed = f.WetChanged = false;
            }
        }

        private static void Dry(Face f, float amount)
        {
            bool still = false;
            for (int i = 0; i < f.Wet.Length; i++)
            {
                if (f.Wet[i] <= 0f) continue;
                f.Wet[i] = Mathf.Max(0f, f.Wet[i] - amount);
                f.WetPixels[i] = (byte)(f.Wet[i] * 255f);
                still |= f.Wet[i] > 0f;
            }
            f.AnyWet = still;
            f.WetChanged = true;
        }

        private static void Upload(Face f, bool paint, bool wet)
        {
            if (paint) { f.Tex.SetPixelData(f.Pixels, 0); f.Tex.Apply(false); }
            if (wet) { f.WetTex.SetPixelData(f.WetPixels, 0); f.WetTex.Apply(false); }
        }
    }
}
