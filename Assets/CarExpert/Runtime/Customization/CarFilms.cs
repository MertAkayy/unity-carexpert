using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using CarExpert.Core;
using CarExpert.Inspection;
using CarExpert.Saving;
using CarExpert.Surface;
using CarExpert.Vehicle;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CarExpert.Customization
{
    public enum WrapFinish { Gloss = 0, Matte = 1, Satin = 2, Carbon = 3, Camo = 4, Brushed = 5, Chrome = 6, ColorShift = 7 }

    [System.Serializable]
    public struct VinylFilm
    {
        public string name;
        public WrapFinish finish;
        public Color color;
        [Tooltip("Second colour: camo pattern / colour-shift angle colour.")]
        public Color color2;
        public VinylFilm(string name, WrapFinish finish, Color color, Color color2 = default)
        {
            this.name = name; this.finish = finish; this.color = color; this.color2 = color2;
        }
    }

    [System.Serializable]
    public struct TintLevel
    {
        public string name;
        [Tooltip("Visible light transmission: 0.05 = limo dark, 0.7 = light.")]
        public float vlt;
        public TintLevel(string name, float vlt) { this.name = name; this.vlt = vlt; }
    }

    /// <summary>
    /// Vinyl wrap and window tint films on ONE car. Added to every car automatically.
    ///
    /// - Wrap: a film covers a whole body panel (door, hood, fender...). It's laid from where you press, spreading
    ///   over the panel; fresh film traps air bubbles that a heat gun smooths out. Peeling it reveals the paint
    ///   underneath unchanged. Drawn by an overlay (CarExpertVinylWrap) that hides the car's paint on that panel.
    /// - Tint: darkens a window, windscreen included (CarExpertWindowTint, multiplies what's seen through the glass).
    /// </summary>
    [DisallowMultipleComponent]
    public class CarFilms : MonoBehaviour
    {
        public const int MaxBubbles = 32;

        public static readonly VinylFilm[] Films =
        {
            new("Gloss Black", WrapFinish.Gloss, new Color(0.02f, 0.02f, 0.025f)),
            new("Matte Black", WrapFinish.Matte, new Color(0.035f, 0.035f, 0.04f)),
            new("Satin Grey", WrapFinish.Satin, new Color(0.22f, 0.23f, 0.24f)),
            new("Gloss Racing Red", WrapFinish.Gloss, new Color(0.72f, 0.04f, 0.04f)),
            new("Satin Blue", WrapFinish.Satin, new Color(0.06f, 0.2f, 0.55f)),
            new("Matte Military Green", WrapFinish.Matte, new Color(0.2f, 0.25f, 0.14f)),
            new("Carbon Fiber", WrapFinish.Carbon, new Color(0.09f, 0.09f, 0.1f)),
            new("Woodland Camo", WrapFinish.Camo, new Color(0.24f, 0.3f, 0.16f), new Color(0.36f, 0.3f, 0.2f)),
            new("Brushed Aluminium", WrapFinish.Brushed, new Color(0.62f, 0.63f, 0.65f)),
            new("Mirror Chrome", WrapFinish.Chrome, new Color(0.85f, 0.86f, 0.88f)),
            new("Gold Chrome", WrapFinish.Chrome, new Color(0.9f, 0.68f, 0.3f)),
            new("Purple-Green Shift", WrapFinish.ColorShift, new Color(0.35f, 0.08f, 0.5f), new Color(0.05f, 0.45f, 0.25f)),
        };

        public static readonly TintLevel[] Tints =
        {
            new("Light 70%", 0.7f),
            new("Medium 50%", 0.5f),
            new("Dark 35%", 0.35f),
            new("Very Dark 20%", 0.2f),
            new("Limo 5%", 0.05f),
        };

        [Header("Which parts")]
        [SerializeField] private string wrappablePattern = "Body|Door|Bonnet|Boot|Hood|Fender|Bumper|Roof|Tailgate|Spoiler|Skirt";
        [SerializeField] private string notWrappablePattern = "Glass|Window|Wheel|Tyre|Tire|Rim|Handle|Light|Mirror|Plate|Exhaust|Seat|Steering|Engine|Undercarriage|Wiper";
        [SerializeField] private string notWrappableMaterialPattern = "Glass|Tyre|Tire|Rubber|Light|Chrome";
        [SerializeField] private string tintablePattern = "Glass";
        [Tooltip("Never tinted (light lenses).")]
        [SerializeField] private string notTintablePattern = "Light";

        [Header("Cabin (keeps the dashboard etc. from being wrapped with the body shell)")]
        [SerializeField] private string cabinGlassPattern = "Glass|Window";
        [SerializeField] private string cabinExemptPattern = "Door|Bonnet|Boot|Hood|Fender|Bumper|Tailgate|Spoiler|Skirt";
        [SerializeField] private float cabinInset = 0.04f;

        [Header("Atlas cars (same rules as paint, see CarSurface)")]
        [Tooltip("Parts with no inside to hide (bumpers, fenders...): the film covers both faces, no outer-skin test.")]
        [SerializeField] private string allSidesPattern = "Bumper|Fender|Skirt|Spoiler";
        [Tooltip("Base map names of texture-atlas cars: only the body-colour area (uv.y >= Body Area Start) takes a film; trim, " +
                 "lights, grille and plates in the same mesh stay uncovered.")]
        [SerializeField] private string bodyAtlasPattern = @"^PolygonStreetRacer_Texture_\d+_[A-Z]$";
        [SerializeField, Range(0f, 1f)] private float bodyAreaStart = 0.5f;

        [Header("Timing")]
        [Tooltip("Seconds of holding to lay a film over a panel.")]
        [SerializeField] private float wrapSeconds = 1.4f;
        [SerializeField] private float peelSeconds = 0.9f;
        [SerializeField] private float tintSeconds = 0.8f;

        [Header("Bubbles")]
        [SerializeField] private Vector2Int bubbleCount = new(14, 24);
        [Tooltip("Bubble radius range in metres (big enough to spot).")]
        [SerializeField] private Vector2 bubbleRadius = new(0.012f, 0.05f);

        private class Wrap
        {
            public Renderer renderer;
            public int film;
            public float progress;          // 0..1 laying the film
            public float peel;              // 0..1 peeling it off
            public bool complete;
            public Vector3 originObj;       // where it was started / peeled from (object space)
            public float maxDistance;       // metres: reveal radius at progress 1
            public readonly Vector4[] bubbles = new Vector4[MaxBubbles]; // xyz object pos, w radius (object units)
            public readonly float[] remaining = new float[MaxBubbles];
            public int bubbleCount;
            public MaterialPropertyBlock block;
        }

        private class Tint
        {
            public Renderer renderer;
            public int level;
            public float progress;
            public float peel;
            public bool complete;
            public MaterialPropertyBlock block;
        }

        private static Material _wrapMaterial, _tintMaterial;
        private static readonly Vector4[] Scratch = new Vector4[MaxBubbles];

        private static readonly int ColorId = Shader.PropertyToID("_WrapColor");
        private static readonly int Color2Id = Shader.PropertyToID("_WrapColor2");
        private static readonly int ParamsId = Shader.PropertyToID("_WrapParams");
        private static readonly int OriginId = Shader.PropertyToID("_WrapOrigin");
        private static readonly int ObjToCarId = Shader.PropertyToID("_WrapObjToCar");
        private static readonly int CarMinId = Shader.PropertyToID("_WrapCarMin");
        private static readonly int CarSizeId = Shader.PropertyToID("_WrapCarSize");
        private static readonly int CabinTestId = Shader.PropertyToID("_WrapCabinTest");
        private static readonly int CabinMinId = Shader.PropertyToID("_WrapCabinMin");
        private static readonly int CabinMaxId = Shader.PropertyToID("_WrapCabinMax");
        private static readonly int BubblesId = Shader.PropertyToID("_WrapBubbles");
        private static readonly int BubbleCountId = Shader.PropertyToID("_WrapBubbleCount");
        private static readonly int ObjScaleId = Shader.PropertyToID("_WrapObjScale");
        private static readonly int TintId = Shader.PropertyToID("_TintAmount");
        private static readonly int AllSidesId = Shader.PropertyToID("_WrapAllSides");
        private static readonly int BodyAreaId = Shader.PropertyToID("_WrapBodyArea");
        private static readonly int LightMapId = Shader.PropertyToID("_WrapLightMap");
        private static readonly int LightMapStId = Shader.PropertyToID("_WrapLightMap_ST");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");

        private readonly Dictionary<Renderer, Wrap> _wraps = new();
        private readonly Dictionary<Renderer, Tint> _tints = new();
        private readonly Dictionary<Transform, Matrix4x4> _closedPose = new();
        private Bounds _carBounds;
        private Vector3 _cabinMin, _cabinMax;
        private bool _hasCabin;
        private Regex _wrapRx, _notWrapRx, _notWrapMatRx, _tintRx, _notTintRx, _cabinExemptRx, _allSidesRx, _bodyAtlasRx;

        // ------------------------------------------------------------------ setup

        private void Awake()
        {
            _wrapRx = new Regex(wrappablePattern, RegexOptions.IgnoreCase);
            _notWrapRx = new Regex(string.IsNullOrEmpty(notWrappablePattern) ? "$^" : notWrappablePattern, RegexOptions.IgnoreCase);
            _notWrapMatRx = new Regex(string.IsNullOrEmpty(notWrappableMaterialPattern) ? "$^" : notWrappableMaterialPattern, RegexOptions.IgnoreCase);
            _tintRx = new Regex(tintablePattern, RegexOptions.IgnoreCase);
            _notTintRx = new Regex(string.IsNullOrEmpty(notTintablePattern) ? "$^" : notTintablePattern, RegexOptions.IgnoreCase);
            _cabinExemptRx = new Regex(string.IsNullOrEmpty(cabinExemptPattern) ? "$^" : cabinExemptPattern, RegexOptions.IgnoreCase);
            _allSidesRx = new Regex(string.IsNullOrEmpty(allSidesPattern) ? "$^" : allSidesPattern, RegexOptions.IgnoreCase);
            _bodyAtlasRx = new Regex(string.IsNullOrEmpty(bodyAtlasPattern) ? "$^" : bodyAtlasPattern);
            CaptureCarSpace();
        }

        /// <summary>Closed pose of every part, car bounds and the cabin box (car-local), like CarSurface does.</summary>
        private void CaptureCarSpace()
        {
            var w2l = transform.worldToLocalMatrix;
            var glassRx = new Regex(cabinGlassPattern, RegexOptions.IgnoreCase);
            bool anyCar = false, anyGlass = false;
            Bounds glass = default;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                _closedPose[r.transform] = w2l * r.transform.localToWorldMatrix;
                if (!LocalBounds(r, out var b)) continue;
                bool body = IsWrappable(r);
                bool isGlass = glassRx.IsMatch(r.name);
                if (body || isGlass)
                {
                    if (!anyCar) { _carBounds = b; anyCar = true; } else _carBounds.Encapsulate(b);
                }
                if (isGlass)
                {
                    if (!anyGlass) { glass = b; anyGlass = true; } else glass.Encapsulate(b);
                }
            }
            if (!anyCar) _carBounds = new Bounds(Vector3.up, new Vector3(2f, 1.6f, 4.6f));
            _carBounds.Expand(0.16f);

            _hasCabin = false;
            if (anyGlass)
            {
                float inset = cabinInset / Mathf.Max(1e-4f, transform.lossyScale.x);
                var min = new Vector3(glass.min.x + inset, _carBounds.min.y - 1f, glass.min.z + inset);
                var max = new Vector3(glass.max.x - inset, glass.max.y - inset, glass.max.z - inset);
                if (min.x < max.x && min.z < max.z)
                {
                    _cabinMin = ToUvw(min);
                    _cabinMax = ToUvw(max);
                    _hasCabin = true;
                }
            }
        }

        private Vector3 ToUvw(Vector3 p) => new(
            (p.x - _carBounds.min.x) / _carBounds.size.x,
            (p.y - _carBounds.min.y) / _carBounds.size.y,
            (p.z - _carBounds.min.z) / _carBounds.size.z);

        private bool LocalBounds(Renderer r, out Bounds bounds)
        {
            bounds = default;
            Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
            if (mesh == null || !_closedPose.TryGetValue(r.transform, out var m)) return false;
            var mb = mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = m.MultiplyPoint3x4(corner);
                if (i == 0) bounds = new Bounds(p, Vector3.zero); else bounds.Encapsulate(p);
            }
            return true;
        }

        private Matrix4x4 ClosedPose(Transform t) =>
            _closedPose.TryGetValue(t, out var m) ? m : transform.worldToLocalMatrix * t.localToWorldMatrix;

        // ------------------------------------------------------------------ queries

        /// <summary>The car films component for whatever a collider belongs to (created if missing).</summary>
        public static CarFilms For(Component c)
        {
            if (c == null) return null;
            var films = c.GetComponentInParent<CarFilms>();
            if (films != null) return films;
            var root = CarRoot(c.transform);
            return root != null ? root.gameObject.AddComponent<CarFilms>() : null;
        }

        private static Transform CarRoot(Transform t)
        {
            var surface = t.GetComponentInParent<CarSurface>();
            if (surface != null) return surface.transform;
            var rb = t.GetComponentInParent<Rigidbody>();
            if (rb != null) return rb.transform;
            if (t.GetComponentInParent<VehicleMovingPart>() == null && t.root.GetComponentInChildren<VehicleWindow>(true) == null) return null;
            return t.root;
        }

        public bool IsWrappable(Renderer r) =>
            r != null && _wrapRx != null && _wrapRx.IsMatch(r.name) && !_notWrapRx.IsMatch(r.name) && !UsesMaterial(r, _notWrapMatRx)
            && r.transform != transform;

        // ------------------------------------------------------------------ shell aim
        // Some body parts have their collider switched off (the sedan's Main_Body: pillars, roof rails, the sail
        // panel between the rear door and fender), so physics rays pass straight through them. These are hit
        // against their mesh instead.

        private static readonly List<CarFilms> All = new();
        private struct ShellMesh { public Renderer renderer; public Vector3[] verts; public int[] tris; }
        private List<ShellMesh> _shells;

        private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        private void OnDisable() => All.Remove(this);

        private void BuildShells()
        {
            _shells = new List<ShellMesh>();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (!IsWrappable(r)) continue;
                if (r.TryGetComponent<Collider>(out var c) && c.enabled) continue;
                if (!r.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                _shells.Add(new ShellMesh { renderer = r, verts = mf.sharedMesh.vertices, tris = mf.sharedMesh.triangles });
            }
        }

        /// <summary>Nearest hit on a collider-less wrappable body part of ANY car, closer than maxDistance.</summary>
        public static bool RaycastShells(Ray ray, float maxDistance, out Renderer renderer, out Vector3 point, out float distance)
        {
            renderer = null; point = default; distance = maxDistance;
            foreach (var films in All)
                if (films != null && films.RaycastShell(ray, distance, out var r, out var p, out var d))
                {
                    renderer = r; point = p; distance = d;
                }
            return renderer != null;
        }

        public bool RaycastShell(Ray ray, float maxDistance, out Renderer renderer, out Vector3 point, out float distance)
        {
            renderer = null; point = default; distance = maxDistance;
            if (_shells == null) BuildShells();
            foreach (var s in _shells)
            {
                if (s.renderer == null || !s.renderer.enabled || !s.renderer.gameObject.activeInHierarchy) continue;
                if (!s.renderer.bounds.IntersectRay(ray, out float enter) || enter > distance) continue;
                if (!RaycastMesh(s, ray, distance, out float t, out _)) continue;
                renderer = s.renderer; distance = t; point = ray.GetPoint(t);
            }
            return renderer != null;
        }

        /// <summary>Ray vs one shell mesh (both faces). Distance and normal in world space.</summary>
        private static bool RaycastMesh(ShellMesh s, Ray ray, float maxDistance, out float distance, out Vector3 normal)
        {
            var tr = s.renderer.transform;
            Vector3 o = tr.InverseTransformPoint(ray.origin);
            Vector3 d = tr.InverseTransformVector(ray.direction.normalized); // affine: t stays in world metres
            distance = maxDistance; normal = default;
            bool hit = false;
            var v = s.verts; var t = s.tris;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], e1 = v[t[i + 1]] - a, e2 = v[t[i + 2]] - a;
                Vector3 pv = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, pv);
                if (det > -1e-9f && det < 1e-9f) continue;
                float inv = 1f / det;
                Vector3 tv = o - a;
                float u = Vector3.Dot(tv, pv) * inv;
                if (u < 0f || u > 1f) continue;
                Vector3 qv = Vector3.Cross(tv, e1);
                float w = Vector3.Dot(d, qv) * inv;
                if (w < 0f || u + w > 1f) continue;
                float dist = Vector3.Dot(e2, qv) * inv;
                if (dist <= 1e-4f || dist >= distance) continue;
                distance = dist;
                normal = Vector3.Cross(e1, e2);
                hit = true;
            }
            if (hit)
            {
                normal = tr.TransformDirection(normal).normalized;
                if (Vector3.Dot(normal, ray.direction) > 0f) normal = -normal;
            }
            return hit;
        }

        public bool IsTintable(Renderer r) =>
            r != null && _tintRx != null && _tintRx.IsMatch(r.name) && !_notTintRx.IsMatch(r.name);

        private static bool UsesMaterial(Renderer r, Regex rx)
        {
            foreach (var m in r.sharedMaterials) if (m != null && rx.IsMatch(m.name)) return true;
            return false;
        }

        /// <summary>True while a panel carries a finished film (not being laid or peeled).</summary>
        public bool IsWrapped(Renderer r) => r != null && _wraps.TryGetValue(r, out var w) && w.complete && w.peel <= 0f;
        /// <summary>True if any film is on the panel (also while it's being laid / peeled).</summary>
        public bool HasWrap(Renderer r) => r != null && _wraps.ContainsKey(r);
        public int WrapFilm(Renderer r) => r != null && _wraps.TryGetValue(r, out var w) ? w.film : -1;
        public bool IsTinted(Renderer r) => r != null && _tints.TryGetValue(r, out var t) && t.complete && t.peel <= 0f;
        public bool HasTint(Renderer r) => r != null && _tints.ContainsKey(r);
        public int TintLevelOf(Renderer r) => r != null && _tints.TryGetValue(r, out var t) ? t.level : -1;

        /// <summary>Bubbles still visible on a wrapped panel.</summary>
        public int BubblesLeft(Renderer r)
        {
            if (r == null || !_wraps.TryGetValue(r, out var w)) return 0;
            int n = 0;
            for (int i = 0; i < w.bubbleCount; i++) if (w.remaining[i] > 0.04f) n++;
            return n;
        }

        /// <summary>World positions of the bubbles still left on every wrapped panel of this car.</summary>
        public void RemainingBubbles(List<Vector3> into)
        {
            into.Clear();
            foreach (var w in _wraps.Values)
            {
                if (!w.complete || w.renderer == null) continue;
                for (int i = 0; i < w.bubbleCount; i++)
                    if (w.remaining[i] > 0.04f) into.Add(w.renderer.transform.TransformPoint(w.bubbles[i]));
            }
        }

        public int BubblesTotal(Renderer r) => r != null && _wraps.TryGetValue(r, out var w) ? w.bubbleCount : 0;

        // ------------------------------------------------------------------ wrap

        /// <summary>
        /// Lays the film while the button is held. Returns progress 0..1 (1 = done).
        /// Starting on a bare panel creates the film; release early and call <see cref="CancelWrap"/>.
        /// </summary>
        public float WrapStep(Renderer r, int film, Vector3 worldPoint, float dt)
        {
            if (!IsWrappable(r)) return 0f;
            if (!_wraps.TryGetValue(r, out var w))
            {
                w = new Wrap { renderer = r, film = Mathf.Clamp(film, 0, Films.Length - 1), block = new MaterialPropertyBlock() };
                w.originObj = r.transform.InverseTransformPoint(worldPoint);
                w.maxDistance = r.bounds.extents.magnitude * 2.2f + 0.2f;
                GenerateBubbles(w);
                _wraps[r] = w;
                Attach(w);
                SetCovered(r, true);
            }
            if (w.complete) return 1f;
            w.progress = Mathf.Clamp01(w.progress + dt / Mathf.Max(0.05f, wrapSeconds));
            if (w.progress >= 1f) w.complete = true;
            UpdateBlock(w);
            return w.progress;
        }

        /// <summary>Released before the film was fully laid: it comes off again.</summary>
        public void CancelWrap(Renderer r)
        {
            if (r != null && _wraps.TryGetValue(r, out var w) && !w.complete) RemoveWrap(w);
        }

        /// <summary>Peels a finished film while the button is held. Returns progress 0..1 (1 = removed).</summary>
        public float PeelStep(Renderer r, Vector3 worldPoint, float dt)
        {
            if (r == null || !_wraps.TryGetValue(r, out var w) || !w.complete) return 0f;
            if (w.peel <= 0f) w.originObj = r.transform.InverseTransformPoint(worldPoint);
            w.peel = Mathf.Clamp01(w.peel + dt / Mathf.Max(0.05f, peelSeconds));
            if (w.peel >= 1f) { RemoveWrap(w); return 1f; }
            UpdateBlock(w);
            return w.peel;
        }

        /// <summary>Released before the film was fully peeled: it sticks back down.</summary>
        public void CancelPeel(Renderer r)
        {
            if (r == null || !_wraps.TryGetValue(r, out var w) || w.peel <= 0f) return;
            w.peel = 0f;
            UpdateBlock(w);
        }

        public float WrapProgress(Renderer r) => r != null && _wraps.TryGetValue(r, out var w) ? w.progress : 0f;

        /// <summary>Heat (heat gun) around a world point: bubbles under it shrink and disappear.</summary>
        public bool Heat(Vector3 worldPoint, float radiusMeters, float amount)
        {
            bool any = false;
            foreach (var w in _wraps.Values)
            {
                if (!w.complete || w.bubbleCount == 0) continue;
                if (w.renderer.bounds.SqrDistance(worldPoint) > radiusMeters * radiusMeters) continue;
                bool changed = false;
                for (int i = 0; i < w.bubbleCount; i++)
                {
                    if (w.remaining[i] <= 0f) continue;
                    Vector3 p = w.renderer.transform.TransformPoint(w.bubbles[i]);
                    float d = Vector3.Distance(p, worldPoint) / Mathf.Max(1e-4f, radiusMeters);
                    if (d > 1f) continue;
                    float f = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 1f, d));
                    w.remaining[i] = Mathf.Max(0f, w.remaining[i] - amount * f);
                    if (w.remaining[i] < 0.04f) w.remaining[i] = 0f;
                    changed = true;
                }
                if (changed) { UpdateBlock(w); any = true; }
            }
            return any;
        }

        private void GenerateBubbles(Wrap w)
        {
            w.bubbleCount = 0;
            int target = Mathf.Min(Random.Range(bubbleCount.x, bubbleCount.y + 1), MaxBubbles);
            if (SampleSurface(w.renderer, out var sample))
            {
                var rules = new MaterialPropertyBlock();
                SetAtlasMask(rules, w.renderer);
                // Pick spots on the panel's own triangles where the film shows (same rules as the shader) and that
                // the player can see: nothing of the car in front of them. Door shuts, faces tucked under another
                // panel and the inside of the skin get no bubbles, so the heat gun can always clear every one.
                for (int attempt = 0; attempt < target * 40 && w.bubbleCount < target; attempt++)
                {
                    if (!sample.Pick(out var p, out var n, out var uv, out float mask)) break;
                    if (!FilmShows(w.renderer, rules, sample, p, n, uv, mask)) continue;
                    Vector3 wp = w.renderer.transform.TransformPoint(p);
                    Vector3 wn = w.renderer.transform.TransformDirection(n).normalized;
                    if (!Visible(w.renderer, wp, wn)) continue;
                    AddBubble(w, wp);
                }
                return;
            }

            // mesh not readable: aim at the panel from outside, as before
            var col = w.renderer.GetComponent<Collider>();
            if (col != null && !col.enabled) col = null;
            if (_shells == null) BuildShells();
            int shell = _shells.FindIndex(s => s.renderer == w.renderer);
            if (col == null && shell < 0) return;
            Bounds b = w.renderer.bounds;
            Vector3 center = transform.TransformPoint(_carBounds.center);
            for (int attempt = 0; attempt < target * 6 && w.bubbleCount < target; attempt++)
            {
                var p = new Vector3(Random.Range(b.min.x, b.max.x), Random.Range(b.min.y, b.max.y), Random.Range(b.min.z, b.max.z));
                Vector3 outward = (p - center).normalized;
                var probe = new Ray(p + outward * 2f, -outward);
                Vector3 hitPoint, hitNormal;
                if (col != null)
                {
                    if (!col.Raycast(probe, out var hit, 4f)) continue;
                    hitPoint = hit.point; hitNormal = hit.normal;
                }
                else
                {
                    if (!RaycastMesh(_shells[shell], probe, 4f, out float dist, out hitNormal)) continue;
                    hitPoint = probe.GetPoint(dist);
                }
                if (Vector3.Dot(hitNormal, outward) < 0.25f) continue;
                if (!Visible(w.renderer, hitPoint, hitNormal.normalized)) continue;
                AddBubble(w, hitPoint);
            }
        }

        /// <summary>
        /// A random spot of this panel's outside paintwork that the player can see and reach (world space). False when the
        /// try missed: call it again.
        /// </summary>
        public bool PickPaintedSpot(Renderer r, out Vector3 point, out Vector3 normal)
        {
            point = normal = default;
            if (!SampleSurface(r, out var sample))
            {
                // mesh not readable: aim at the panel's collider from outside
                if (!r.TryGetComponent<Collider>(out var col) || !col.enabled) return false;
                Bounds b = col.bounds;
                var target = new Vector3(Random.Range(b.min.x, b.max.x), Random.Range(b.min.y, b.max.y), Random.Range(b.min.z, b.max.z));
                Vector3 outward = (target - transform.TransformPoint(_carBounds.center)).normalized;
                if (!col.Raycast(new Ray(target + outward * 2f, -outward), out var hit, 4f) || Vector3.Dot(hit.normal, outward) < 0.25f) return false;
                point = hit.point;
                normal = hit.normal;
                return Visible(r, point, normal);
            }
            if (!sample.Pick(out var p, out var n, out var uv, out float mask)) return false;
            if (!_rules.TryGetValue(r, out var rules))
            {
                _rules[r] = rules = new MaterialPropertyBlock();
                SetAtlasMask(rules, r);
            }
            if (!FilmShows(r, rules, sample, p, n, uv, mask)) return false;
            point = r.transform.TransformPoint(p);
            normal = r.transform.TransformDirection(n).normalized;
            return Visible(r, point, normal);
        }

        private readonly Dictionary<Renderer, MaterialPropertyBlock> _rules = new();

        /// <summary>Ray against a panel's own mesh (its collider can be a simpler shape).</summary>
        public bool RaycastPanel(Renderer r, Ray ray, float maxDistance, out float distance, out Vector3 normal)
        {
            distance = 0f; normal = default;
            if (!SampleSurface(r, out var s))
            {
                if (!r.TryGetComponent<Collider>(out var col) || !col.Raycast(ray, out var hit, maxDistance)) return false;
                distance = hit.distance;
                normal = hit.normal;
                return true;
            }
            return RaycastMesh(new ShellMesh { renderer = r, verts = s.verts, tris = s.tris }, ray, maxDistance, out distance, out normal);
        }

        private void AddBubble(Wrap w, Vector3 worldPoint)
        {
            float scale = Mathf.Max(1e-4f, w.renderer.transform.lossyScale.x);
            w.bubbles[w.bubbleCount] = (Vector4)w.renderer.transform.InverseTransformPoint(worldPoint);
            w.bubbles[w.bubbleCount].w = Mathf.Lerp(bubbleRadius.x, bubbleRadius.y, Random.value * Random.value) / scale; // mostly small, a few big
            w.remaining[w.bubbleCount] = 1f;
            w.bubbleCount++;
        }

        /// <summary>Triangles of a panel's mesh, picked in proportion to their area.</summary>
        private class SurfaceSample
        {
            public Vector3[] verts, normals;
            public Vector2[] uv, mask;
            public int[] tris;
            public float[] cumulative;

            public bool Pick(out Vector3 p, out Vector3 n, out Vector2 uvOut, out float maskOut)
            {
                p = n = default; uvOut = default; maskOut = 0f;
                int count = cumulative.Length;
                if (count == 0 || cumulative[count - 1] <= 0f) return false;
                float x = Random.value * cumulative[count - 1];
                int lo = 0, hi = count - 1;
                while (lo < hi) { int mid = (lo + hi) / 2; if (cumulative[mid] < x) lo = mid + 1; else hi = mid; }
                int a = tris[lo * 3], b = tris[lo * 3 + 1], c = tris[lo * 3 + 2];
                float r1 = Mathf.Sqrt(Random.value), r2 = Random.value;
                float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                p = verts[a] * wa + verts[b] * wb + verts[c] * wc;
                Vector3 face = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
                n = normals != null ? normals[a] * wa + normals[b] * wb + normals[c] * wc : face;
                if (Vector3.Dot(n, face) < 0f) n = face; // smoothed normal flipped against the face: trust the face
                n = n.normalized;
                if (uv != null) uvOut = uv[a] * wa + uv[b] * wb + uv[c] * wc;
                if (mask != null) maskOut = mask[a].x * wa + mask[b].x * wb + mask[c].x * wc;
                return true;
            }
        }

        private readonly Dictionary<Mesh, SurfaceSample> _samples = new();

        private bool SampleSurface(Renderer r, out SurfaceSample sample)
        {
            sample = null;
            if (!r.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null || !mf.sharedMesh.isReadable) return false;
            var mesh = mf.sharedMesh;
            if (_samples.TryGetValue(mesh, out sample)) return true;
            var verts = mesh.vertices;
            var tris = mesh.triangles;
            if (tris.Length < 3) return false;
            var normals = mesh.normals;
            var uv = mesh.uv;
            var mask = new List<Vector2>();
            if (mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord3)) mesh.GetUVs(3, mask);
            var cumulative = new float[tris.Length / 3];
            float sum = 0f;
            for (int t = 0; t < cumulative.Length; t++)
            {
                Vector3 a = verts[tris[t * 3]];
                sum += Vector3.Cross(verts[tris[t * 3 + 1]] - a, verts[tris[t * 3 + 2]] - a).magnitude;
                cumulative[t] = sum;
            }
            sample = new SurfaceSample
            {
                verts = verts, tris = tris, cumulative = cumulative,
                normals = normals != null && normals.Length == verts.Length ? normals : null,
                uv = uv != null && uv.Length == verts.Length ? uv : null,
                mask = mask.Count == verts.Length ? mask.ToArray() : null,
            };
            _samples[mesh] = sample;
            return true;
        }

        /// <summary>CPU copy of the wrap shader's "exterior skin" test (no light map): would the film show here?</summary>
        private bool FilmShows(Renderer r, MaterialPropertyBlock block, SurfaceSample sample, Vector3 pObj, Vector3 nObj, Vector2 uv, float mask)
        {
            Vector4 area = block.GetVector(BodyAreaId);
            if (area.x > 1.5f) return sample.mask != null && mask >= 0.5f;
            if (area.x > 0.5f)
            {
                Vector4 st = block.GetVector(LightMapStId);
                float v = uv.y * st.y + st.w;
                v -= Mathf.Floor(v - 1e-4f);
                return v >= area.y;
            }
            if (_allSidesRx.IsMatch(r.name)) return true;
            var m = ClosedPose(r.transform);
            Vector3 uvw = ToUvw(m.MultiplyPoint3x4(pObj));
            Vector3 nCar = m.MultiplyVector(nObj).normalized;
            var size = _carBounds.size;
            Vector3 fromCenter = new((uvw.x - 0.5f) * 4f / size.x, (uvw.y - 0.5f) * 4f / size.y, (uvw.z - 0.5f) * 4f / size.z);
            float exterior = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.05f, 0.2f, Vector3.Dot(nCar, fromCenter.normalized)));
            if (_hasCabin && !_cabinExemptRx.IsMatch(r.name)
                && uvw.x > _cabinMin.x && uvw.y > _cabinMin.y && uvw.z > _cabinMin.z
                && uvw.x < _cabinMax.x && uvw.y < _cabinMax.y && uvw.z < _cabinMax.z)
            {
                float side = uvw.x < 0.5f ? -1f : 1f;
                exterior *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.5f, nCar.x * side));
            }
            return exterior > 0.6f;
        }

        private static readonly RaycastHit[] ViewHits = new RaycastHit[32];
        private const float ViewDistance = 0.8f;

        /// <summary>
        /// Can the player reach this spot with the heat gun? Looking straight at it from 80 cm out, the eye must be
        /// outside the car and above the floor, and nothing of this car (another panel, glass, the panel's own skin)
        /// may be in the way. So door shuts, the cabin seen through a window and the underside get no bubbles.
        /// </summary>
        private bool Visible(Renderer panel, Vector3 point, Vector3 normal)
        {
            const float tolerance = 0.01f;
            Vector3 eye = point + normal * ViewDistance;
            Vector3 eyeCar = transform.InverseTransformPoint(eye);
            if (_carBounds.Contains(eyeCar)) return false;                       // inside the car (cabin, door gap...)
            if (eyeCar.y < _carBounds.min.y + 0.08f + 0.05f) return false;        // under the car: below the floor (bounds pad 8 cm)
            var ray = new Ray(eye, -normal);
            float limit = ViewDistance - tolerance;
            int n = Physics.RaycastNonAlloc(ray, ViewHits, limit, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = ViewHits[i].collider;
                if (!c.transform.IsChildOf(transform)) continue;                  // the player, the garage...
                if (c is MeshCollider mc && mc.convex && c.gameObject == panel.gameObject) continue; // its own hull
                return false;
            }
            if (RaycastShell(ray, limit, out _, out _, out _)) return false;
            return true;
        }

        private void RemoveWrap(Wrap w)
        {
            RendererOverlays.Remove(w.renderer, this);
            _wraps.Remove(w.renderer);
            SetCovered(w.renderer, false);
        }

        private void Attach(Wrap w)
        {
            if (!LoadMaterials()) return;
            var r = w.renderer;
            var f = Films[w.film];
            var block = w.block;
            block.SetColor(ColorId, f.color);
            block.SetColor(Color2Id, f.color2);
            block.SetMatrix(ObjToCarId, ClosedPose(r.transform));
            block.SetVector(CarMinId, _carBounds.min);
            block.SetVector(CarSizeId, _carBounds.size);
            bool cabinTest = _hasCabin && !_cabinExemptRx.IsMatch(r.name);
            block.SetFloat(CabinTestId, cabinTest ? 1f : 0f);
            block.SetVector(CabinMinId, _cabinMin);
            block.SetVector(CabinMaxId, _cabinMax);
            block.SetFloat(ObjScaleId, Mathf.Max(1e-4f, r.transform.lossyScale.x));
            SetAtlasMask(block, r);
            UpdateBlock(w, false);
            RendererOverlays.Add(r, this, _wrapMaterial, block);
        }

        /// <summary>
        /// Same rules as paint: bumpers etc. take the film on both faces; on texture-atlas cars only the body-colour
        /// area is covered, and the lights (non-black in the material's emission map) never are.
        /// </summary>
        private void SetAtlasMask(MaterialPropertyBlock block, Renderer r)
        {
            block.SetFloat(AllSidesId, _allSidesRx.IsMatch(r.name) ? 1f : 0f);
            Texture lights = null, baseMap = null;
            var st = new Vector4(1f, 1f, 0f, 0f);
            var mat = r.sharedMaterial;
            if (mat != null)
            {
                if (mat.HasProperty(EmissionMapId)) lights = mat.GetTexture(EmissionMapId);
                if (mat.HasProperty(BaseMapId))
                {
                    baseMap = mat.GetTexture(BaseMapId);
                    var scale = mat.GetTextureScale(BaseMapId);
                    var offset = mat.GetTextureOffset(BaseMapId);
                    st = new Vector4(scale.x, scale.y, offset.x, offset.y);
                }
            }
            bool atlas = baseMap != null && _bodyAtlasRx.IsMatch(baseMap.name);
            bool masked = !atlas && CarSurface.HasPaintMask(r);
            block.SetVector(BodyAreaId, new Vector4(atlas ? 1f : masked ? 2f : 0f, bodyAreaStart, 0f, 0f));
            block.SetTexture(LightMapId, lights != null ? lights : Texture2D.blackTexture);
            block.SetVector(LightMapStId, st);
        }

        private void UpdateBlock(Wrap w, bool refresh = true)
        {
            var block = w.block;
            float reveal, mode;
            if (w.peel > 0f) { reveal = w.peel * w.maxDistance; mode = -1f; }          // hole grows from the peel point
            else if (w.complete) { reveal = 1e4f; mode = 1f; }
            else { reveal = w.progress * w.maxDistance; mode = 1f; }                   // film spreads from the start point
            block.SetVector(ParamsId, new Vector4((int)Films[w.film].finish, 0f, reveal, mode));
            block.SetVector(OriginId, w.originObj);

            for (int i = 0; i < MaxBubbles; i++)
            {
                if (i < w.bubbleCount)
                {
                    Scratch[i] = w.bubbles[i];
                    Scratch[i].w = w.bubbles[i].w * Mathf.Sqrt(w.remaining[i]);
                }
                else Scratch[i] = Vector4.zero;
            }
            block.SetVectorArray(BubblesId, Scratch);
            block.SetFloat(BubbleCountId, w.bubbleCount);
            if (refresh) RendererOverlays.RefreshBlocks(w.renderer, this);
        }

        /// <summary>Paint, sanded metal and the UV repaint glow are hidden under a film (and come back when it's peeled).</summary>
        private void SetCovered(Renderer r, bool covered)
        {
            var surface = GetComponent<CarSurface>();
            if (surface != null) surface.SetWrapped(r, covered);
            PanelPaintInspection.SetCovered(r, covered);
        }

        // ------------------------------------------------------------------ tint

        /// <summary>Applies window tint while the button is held. Returns progress 0..1.</summary>
        public float TintStep(Renderer r, int level, float dt)
        {
            if (!IsTintable(r)) return 0f;
            if (!_tints.TryGetValue(r, out var t))
            {
                t = new Tint { renderer = r, level = Mathf.Clamp(level, 0, Tints.Length - 1), block = new MaterialPropertyBlock() };
                _tints[r] = t;
                AttachTint(t);
            }
            if (t.complete) return 1f;
            t.progress = Mathf.Clamp01(t.progress + dt / Mathf.Max(0.05f, tintSeconds));
            if (t.progress >= 1f) t.complete = true;
            UpdateTint(t);
            return t.progress;
        }

        public void CancelTint(Renderer r)
        {
            if (r != null && _tints.TryGetValue(r, out var t) && !t.complete) RemoveTint(t);
        }

        public float PeelTintStep(Renderer r, float dt)
        {
            if (r == null || !_tints.TryGetValue(r, out var t) || !t.complete) return 0f;
            t.peel = Mathf.Clamp01(t.peel + dt / Mathf.Max(0.05f, peelSeconds));
            if (t.peel >= 1f) { RemoveTint(t); return 1f; }
            UpdateTint(t);
            return t.peel;
        }

        public void CancelTintPeel(Renderer r)
        {
            if (r == null || !_tints.TryGetValue(r, out var t) || t.peel <= 0f) return;
            t.peel = 0f;
            UpdateTint(t);
        }

        private void AttachTint(Tint t)
        {
            if (!LoadMaterials()) return;
            UpdateTint(t, false);
            RendererOverlays.Add(t.renderer, (object)t, _tintMaterial, t.block);
        }

        private void UpdateTint(Tint t, bool refresh = true)
        {
            float amount = (t.peel > 0f ? 1f - t.peel : t.progress);
            // x = how much of the light gets through at full tint, y = applied amount (fades in / out)
            t.block.SetVector(TintId, new Vector4(Tints[t.level].vlt, amount, 0f, 0f));
            if (refresh) RendererOverlays.RefreshBlocks(t.renderer, t);
        }

        private void RemoveTint(Tint t)
        {
            RendererOverlays.Remove(t.renderer, t);
            _tints.Remove(t.renderer);
        }

        private static bool LoadMaterials()
        {
            if (_wrapMaterial == null)
            {
                var s = Resources.Load<Shader>("CarExpertVinylWrap");
                if (s != null) _wrapMaterial = new Material(s) { name = "CarExpert Vinyl Wrap (Runtime)" };
            }
            if (_tintMaterial == null)
            {
                var s = Resources.Load<Shader>("CarExpertWindowTint");
                if (s != null) _tintMaterial = new Material(s) { name = "CarExpert Window Tint (Runtime)" };
            }
            if (_wrapMaterial == null || _tintMaterial == null)
            {
                Debug.LogWarning("[CarExpert] CarExpertVinylWrap / CarExpertWindowTint shader missing from Resources.");
                return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ copy (test drive)

        /// <summary>Puts the same finished wraps (with their bubbles) and tints on another car of the same model.</summary>
        public void CopyTo(CarFilms target)
        {
            if (target == null || target == this) return;
            foreach (var w in _wraps.Values)
            {
                if (!w.complete || w.peel > 0f) continue;
                var r = target.FindByPath(PathOf(w.renderer.transform));
                if (r == null || target._wraps.ContainsKey(r)) continue;
                var copy = new Wrap
                {
                    renderer = r, film = w.film, progress = 1f, complete = true, originObj = w.originObj,
                    maxDistance = w.maxDistance, bubbleCount = w.bubbleCount, block = new MaterialPropertyBlock(),
                };
                System.Array.Copy(w.bubbles, copy.bubbles, MaxBubbles);
                System.Array.Copy(w.remaining, copy.remaining, MaxBubbles);
                target._wraps[r] = copy;
                target.Attach(copy);
                target.SetCovered(r, true);
            }
            foreach (var t in _tints.Values)
            {
                if (!t.complete || t.peel > 0f) continue;
                var r = target.FindByPath(PathOf(t.renderer.transform));
                if (r == null || target._tints.ContainsKey(r)) continue;
                var copy = new Tint { renderer = r, level = t.level, progress = 1f, complete = true, block = new MaterialPropertyBlock() };
                target._tints[r] = copy;
                target.AttachTint(copy);
            }
        }

        /// <summary>Finished films only: one that is being laid or peeled right now isn't there yet, or still there.</summary>
        internal void Save(BinaryWriter w)
        {
            int n = 0;
            foreach (var f in _wraps.Values) if (f.complete && f.renderer != null) n++;
            w.Write(n);
            foreach (var f in _wraps.Values)
            {
                if (!f.complete || f.renderer == null) continue;
                w.Write(PathOf(f.renderer.transform));
                w.Write(f.film);
                w.Write(f.originObj);
                w.Write(f.maxDistance);
                w.Write(f.bubbleCount);
                for (int i = 0; i < f.bubbleCount; i++)
                {
                    w.Write((Vector3)f.bubbles[i]);
                    w.Write(f.bubbles[i].w);
                    w.Write(f.remaining[i]);
                }
            }
            n = 0;
            foreach (var t in _tints.Values) if (t.complete && t.renderer != null) n++;
            w.Write(n);
            foreach (var t in _tints.Values)
            {
                if (!t.complete || t.renderer == null) continue;
                w.Write(PathOf(t.renderer.transform));
                w.Write(t.level);
            }
        }

        internal void Load(BinaryReader r)
        {
            foreach (var old in new List<Wrap>(_wraps.Values)) RemoveWrap(old);
            foreach (var old in new List<Tint>(_tints.Values)) RemoveTint(old);
            int n = r.ReadInt32();
            for (int k = 0; k < n; k++)
            {
                var f = new Wrap
                {
                    renderer = FindByPath(r.ReadString()), film = Mathf.Clamp(r.ReadInt32(), 0, Films.Length - 1), originObj = r.ReadVector3(),
                    maxDistance = r.ReadSingle(), bubbleCount = r.ReadInt32(), progress = 1f, complete = true, block = new MaterialPropertyBlock(),
                };
                for (int i = 0; i < f.bubbleCount; i++)
                {
                    f.bubbles[i] = r.ReadVector3();
                    f.bubbles[i].w = r.ReadSingle();
                    f.remaining[i] = r.ReadSingle();
                }
                if (f.renderer == null || _wraps.ContainsKey(f.renderer)) continue;
                _wraps[f.renderer] = f;
                Attach(f);
                SetCovered(f.renderer, true);
            }
            n = r.ReadInt32();
            for (int k = 0; k < n; k++)
            {
                var t = new Tint { renderer = FindByPath(r.ReadString()), level = Mathf.Clamp(r.ReadInt32(), 0, Tints.Length - 1), progress = 1f, complete = true, block = new MaterialPropertyBlock() };
                if (t.renderer == null || _tints.ContainsKey(t.renderer)) continue;
                _tints[t.renderer] = t;
                AttachTint(t);
            }
        }

        private string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null && t != transform; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private Renderer FindByPath(string path)
        {
            var t = transform.Find(path);
            return t != null ? t.GetComponent<Renderer>() : null;
        }

        // ------------------------------------------------------------------ labels

        public static string PartLabel(string partName)
        {
            string side(string code) => code switch { "LF" => "Front Left", "RF" => "Front Right", "LR" => "Rear Left", "RR" => "Rear Right", "L" => "Left", "R" => "Right", _ => code };
            var m = Regex.Match(partName, @"_Door_(LF|RF|LR|RR|L|R)(_Glass)?(?![A-Za-z])");
            if (m.Success) return side(m.Groups[1].Value) + (m.Groups[2].Success ? " Window" : " Door");
            m = Regex.Match(partName, @"_(FL|FR|RL|RR)_Fender");
            if (m.Success) return m.Groups[1].Value switch { "FL" => "Front Left", "FR" => "Front Right", "RL" => "Rear Left", _ => "Rear Right" } + " Fender";
            if (partName.Contains("Bonnet")) return "Hood";
            if (partName.Contains("Boot")) return "Trunk";
            if (partName.Contains("Tailgate")) return "Tailgate";
            if (partName.EndsWith("_Hood") || Regex.IsMatch(partName, @"_Roof_\d+$")) return "Roof";
            if (partName.Contains("Front_Bumper")) return "Front Bumper";
            if (partName.Contains("Rear_Bumper")) return "Rear Bumper";
            if (partName.Contains("Main_Body") || partName.EndsWith("_Body")) return "Body";
            if (partName.Contains("Glass_Rear")) return "Rear Window";
            if (partName.Contains("Glass_Front")) return "Windscreen";
            return partName;
        }

        private void OnDestroy()
        {
            foreach (var w in _wraps.Values) if (w.renderer != null) RendererOverlays.Remove(w.renderer, this);
            foreach (var t in _tints.Values) if (t.renderer != null) RendererOverlays.Remove(t.renderer, t);
        }

        // ------------------------------------------------------------------ auto-add to cars

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            AddToCars();
        }

        private static void OnSceneLoaded(Scene s, LoadSceneMode m) => AddToCars();

        /// <summary>Every car gets its films component at start, so the closed pose is captured with the doors shut.</summary>
        private static void AddToCars()
        {
            foreach (var w in FindObjectsByType<VehicleWindow>(FindObjectsSortMode.None))
            {
                var root = CarRoot(w.transform);
                if (root != null && root.GetComponent<CarFilms>() == null) root.gameObject.AddComponent<CarFilms>();
            }
            foreach (var s in FindObjectsByType<CarSurface>(FindObjectsSortMode.None)) // cars with no door glass (roadster)
                if (s.GetComponent<CarFilms>() == null) s.gameObject.AddComponent<CarFilms>();
        }
    }
}
