using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using CarExpert.Core;
using CarExpert.Customization;
using CarExpert.Repair;
using CarExpert.Saving;
using CarExpert.Surface;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CarExpert.Dents
{
    /// <summary>
    /// Dents in one car's doors, hood and trunk, in new places every Play. The player pulls them out with the
    /// <see cref="Tools.DentPullerTool"/>. Drawn by a shared overlay material (CarExpertDent.shader) that shades the panel
    /// as if it were pushed in, so the car's meshes and materials stay as they are.
    /// Added to every car with a <see cref="CarSurface"/> when Play starts; put it on a car yourself to change the numbers.
    /// </summary>
    [DisallowMultipleComponent]
    public class CarDents : MonoBehaviour
    {
        public const int MaxPerPanel = 8;

        [Tooltip("Dents per car (min, max). 0, 0 = none.")]
        [SerializeField] private Vector2Int count = new(3, 5);
        [Tooltip("Dent size in metres (min, max): radius of a round dent with the same area.")]
        [SerializeField] private Vector2 radius = new(0.06f, 0.14f);
        [Tooltip("Length compared to width (min, max).")]
        [SerializeField] private Vector2 stretch = new(1.15f, 2.3f);
        [Tooltip("How deep dents look (min, max). 1 = normal.")]
        [SerializeField] private Vector2 deepness = new(0.55f, 1.35f);
        [Tooltip("Regex on GameObject names: which panels can be dented.")]
        [SerializeField] private string panelPattern = @"_Door_(LF|LR|RF|RR|L|R)$|_Bonnet_\d+$|_Boot(_\d+)?$|_Tailgate$";

        public class Dent
        {
            public Renderer Panel;
            public Vector3 LocalPosition, LocalNormal;   // panel space
            public float Radius;                         // metres
            public float Seed, Stretch = 1f, Angle;       // shape, length / width, direction in the panel (radians)
            public float Deepness = 1f;
            /// <summary>1 = as deep as it started, 0 = gone.</summary>
            public float Depth = 1f;
            /// <summary>0..1: how far the cup pulls the metal out right now.</summary>
            public float Pull;
            internal float Swing, SwingAge = 10f, Flash;

            public bool Fixed => Depth <= 0f;
            public Vector3 Position => Panel.transform.TransformPoint(LocalPosition);
            public Vector3 Normal => Panel.transform.TransformDirection(LocalNormal).normalized;
        }

        private static readonly int PosId = Shader.PropertyToID("_DentPos");
        private static readonly int DirId = Shader.PropertyToID("_DentDir");
        private static readonly int FxId = Shader.PropertyToID("_DentFx");
        private static readonly int CountId = Shader.PropertyToID("_DentCount");
        private static Material _overlay;

        private readonly List<Dent> _dents = new();
        private readonly Dictionary<Renderer, MaterialPropertyBlock> _blocks = new();
        private readonly Vector4[] _pos = new Vector4[MaxPerPanel], _dir = new Vector4[MaxPerPanel], _fx = new Vector4[MaxPerPanel];
        private bool _placed;

        /// <summary>A dent of this car is all gone.</summary>
        public static event System.Action<CarDents> Pulled;

        public IReadOnlyList<Dent> Dents => _dents;
        public int Total => _dents.Count;
        public int Left
        {
            get
            {
                int n = 0;
                foreach (var d in _dents) if (!d.Fixed) n++;
                return n;
            }
        }

        // ------------------------------------------------------------------ placing

        // Start, not Awake: rust patches pick their place in Awake, and dents keep away from them
        private void Start()
        {
            if (!_placed) PlaceNew();
        }

        /// <summary>Takes all dents away and makes new ones.</summary>
        [ContextMenu("New Dents")]
        public void PlaceNew()
        {
            Clear();
            _placed = true;
            var films = CarFilms.For(this);
            if (films == null) return;
            var regex = new Regex(panelPattern);
            var panels = new List<Renderer>();
            foreach (var r in GetComponentsInChildren<Renderer>())
                if (regex.IsMatch(r.name)) panels.Add(r);
            var rust = GetComponentsInChildren<RustRepairSpot>();

            int target = Random.Range(count.x, count.y + 1);
            // panels take turns, so the dents are spread over the car
            for (int i = panels.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (panels[i], panels[j]) = (panels[j], panels[i]);
            }
            for (int turn = 0; turn < target * 3 && _dents.Count < target && panels.Count > 0; turn++)
            {
                var panel = panels[turn % panels.Count];
                float size = Mathf.Lerp(radius.x, radius.y, Random.value), longer = Random.Range(stretch.x, stretch.y);
                for (int attempt = 0; attempt < 25; attempt++)
                {
                    if (attempt == 12) { size = radius.x; longer = stretch.x; } // a small one fits more easily
                    if (!films.PickPaintedSpot(panel, out var point, out var normal)) continue;
                    float angle = Random.value * Mathf.PI * 2f;
                    if (IsTaken(point, size * Mathf.Sqrt(longer), rust) || !Fits(films, panel, point, normal, size, longer, angle)) continue;
                    _dents.Add(new Dent
                    {
                        Panel = panel, Radius = size, Seed = Random.value, Stretch = longer, Angle = angle,
                        Deepness = Random.Range(deepness.x, deepness.y),
                        LocalPosition = panel.transform.InverseTransformPoint(point),
                        LocalNormal = panel.transform.InverseTransformDirection(normal),
                    });
                    break;
                }
            }
            Attach();
        }

        private bool IsTaken(Vector3 point, float size, RustRepairSpot[] rust)
        {
            foreach (var d in _dents)
                if (Vector3.Distance(d.Position, point) < d.Radius * Mathf.Sqrt(d.Stretch) + size) return true;
            foreach (var r in rust)
            {
                Vector3 s = r.transform.lossyScale;
                if (Vector3.Distance(r.transform.position, point) < size + Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y)) * 0.5f) return true;
            }
            return false;
        }

        /// <summary>The whole dent has to lie on a fairly flat part of the panel.</summary>
        private static bool Fits(CarFilms films, Renderer panel, Vector3 point, Vector3 normal, float size, float longer, float direction)
        {
            var t = panel.transform;
            Axes(t.InverseTransformDirection(normal), direction, out var a, out var b);
            a = t.TransformDirection(a) * Mathf.Sqrt(longer);
            b = t.TransformDirection(b) / Mathf.Sqrt(longer);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4f;
                Vector3 probe = point + (a * Mathf.Cos(angle) + b * Mathf.Sin(angle)) * size;
                if (!films.RaycastPanel(panel, new Ray(probe + normal * 0.15f, -normal), 0.3f, out float distance, out var n)) return false;
                if (Mathf.Abs(distance - 0.15f) > 0.03f || Vector3.Dot(n, normal) < 0.88f) return false;
            }
            return true;
        }

        /// <summary>The dent's long and short direction in the panel, worked out like in the shader.</summary>
        private static void Axes(Vector3 normal, float angle, out Vector3 along, out Vector3 across)
        {
            Vector3 a = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.8f ? Vector3.up : Vector3.right).normalized;
            Vector3 b = Vector3.Cross(normal, a);
            along = a * Mathf.Cos(angle) + b * Mathf.Sin(angle);
            across = b * Mathf.Cos(angle) - a * Mathf.Sin(angle);
        }

        // ------------------------------------------------------------------ repairing

        /// <summary>The unrepaired dent the player aims at, or null.</summary>
        public Dent Find(Ray aim, Vector3 hitPoint)
        {
            Dent best = null;
            float bestOffset = float.MaxValue;
            foreach (var d in _dents)
            {
                if (d.Fixed || d.Panel == null) continue;
                Vector3 normal = d.Normal, position = d.Position;
                float facing = Vector3.Dot(aim.direction, -normal);
                if (facing < 0.15f || Vector3.Distance(hitPoint, position) > d.Radius * 1.6f + 0.08f) continue;
                float t = Vector3.Dot(position - aim.origin, -normal) / facing;
                float offset = Vector3.Distance(aim.GetPoint(t), position) / d.Radius;
                if (offset > 1.35f || offset >= bestOffset) continue;
                bestOffset = offset;
                best = d;
            }
            return best;
        }

        /// <summary>The metal jumps out by this much (1 = the whole starting depth) and swings a little.</summary>
        public void Pop(Dent dent, float amount)
        {
            bool open = !dent.Fixed;
            float before = dent.Depth * (1f - 0.55f * dent.Pull);
            dent.Depth -= amount;
            if (dent.Depth < 0.15f) dent.Depth = 0f;
            dent.Pull = 0f;
            dent.Swing = Mathf.Max(0.2f, before - dent.Depth);
            dent.SwingAge = 0f;
            dent.Flash = dent.Fixed ? 1f : 0.4f;
            if (open && dent.Fixed) Pulled?.Invoke(this);
        }

        private void LateUpdate()
        {
            if (_dents.Count == 0) return;
            float dt = Time.deltaTime;
            foreach (var d in _dents)
            {
                d.SwingAge += dt;
                d.Flash = Mathf.Max(0f, d.Flash - dt * 1.8f);
            }
            foreach (var pair in _blocks)
            {
                if (pair.Key == null) continue;
                Fill(pair.Key, pair.Value);
                RendererOverlays.RefreshBlocks(pair.Key, this);
            }
        }

        // ------------------------------------------------------------------ drawing

        private void Attach()
        {
            if (_overlay == null)
            {
                var shader = Resources.Load<Shader>("CarExpertDent");
                if (shader == null)
                {
                    Debug.LogWarning("[CarExpert] CarExpertDent shader missing from Resources.", this);
                    return;
                }
                _overlay = new Material(shader) { name = "CarExpert Dent (Runtime)" };
            }
            foreach (var d in _dents)
            {
                if (_blocks.ContainsKey(d.Panel)) continue;
                var block = new MaterialPropertyBlock();
                _blocks[d.Panel] = block;
                Fill(d.Panel, block);
                RendererOverlays.Add(d.Panel, this, _overlay, block);
            }
        }

        private void Fill(Renderer panel, MaterialPropertyBlock block)
        {
            int n = 0;
            float scale = Mathf.Max(1e-4f, Mathf.Abs(panel.transform.lossyScale.x));
            foreach (var d in _dents)
            {
                if (d.Panel != panel || n >= MaxPerPanel) continue;
                float swing = d.SwingAge < 1f ? d.Swing * Mathf.Exp(-7f * d.SwingAge) * Mathf.Cos(38f * d.SwingAge) : 0f;
                if (d.Fixed && swing == 0f && d.Flash <= 0f) continue;
                Vector4 p = d.LocalPosition, dir = d.LocalNormal;
                p.w = d.Radius / scale;
                dir.w = (d.Depth * (1f - 0.55f * d.Pull) + swing) * d.Deepness;
                _pos[n] = p;
                _dir[n] = dir;
                _fx[n] = new Vector4(d.Flash, d.Seed, d.Stretch, d.Angle);
                n++;
            }
            block.SetVectorArray(PosId, _pos);
            block.SetVectorArray(DirId, _dir);
            block.SetVectorArray(FxId, _fx);
            block.SetFloat(CountId, n);
        }

        private void Clear()
        {
            foreach (var r in _blocks.Keys) if (r != null) RendererOverlays.Remove(r, this);
            _blocks.Clear();
            _dents.Clear();
        }

        private void OnDestroy() => Clear();

        // ------------------------------------------------------------------ copy (test drive)

        /// <summary>Gives another car of the same model the same dents.</summary>
        public void CopyTo(CarDents target)
        {
            if (target == null || target == this) return;
            target.Clear();
            target._placed = true;
            foreach (var d in _dents)
            {
                if (d.Fixed || d.Panel == null) continue;
                var part = target.transform.Find(PathOf(d.Panel.transform));
                if (part == null || !part.TryGetComponent<Renderer>(out var r)) continue;
                target._dents.Add(new Dent
                {
                    Panel = r, Radius = d.Radius, Seed = d.Seed, Stretch = d.Stretch, Angle = d.Angle, Deepness = d.Deepness, Depth = d.Depth, LocalPosition = d.LocalPosition, LocalNormal = d.LocalNormal,
                });
            }
            target.Attach();
        }

        internal void Save(BinaryWriter w)
        {
            w.Write(_dents.Count);
            foreach (var d in _dents)
            {
                w.Write(d.Panel != null ? PathOf(d.Panel.transform) : "");
                w.Write(d.LocalPosition);
                w.Write(d.LocalNormal);
                w.Write(d.Radius); w.Write(d.Seed); w.Write(d.Stretch); w.Write(d.Angle); w.Write(d.Deepness); w.Write(d.Depth);
            }
        }

        internal void Load(BinaryReader r)
        {
            Clear();
            _placed = true;
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                string path = r.ReadString();
                var d = new Dent
                {
                    LocalPosition = r.ReadVector3(), LocalNormal = r.ReadVector3(), Radius = r.ReadSingle(), Seed = r.ReadSingle(),
                    Stretch = r.ReadSingle(), Angle = r.ReadSingle(), Deepness = r.ReadSingle(), Depth = r.ReadSingle(),
                };
                var part = path == "" ? null : transform.Find(path);
                if (part == null || !part.TryGetComponent(out d.Panel)) continue;
                _dents.Add(d);
            }
            Attach();
        }

        private string PathOf(Transform t)
        {
            string path = t.name;
            for (t = t.parent; t != null && t != transform; t = t.parent) path = t.name + "/" + path;
            return path;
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

        private static void AddToCars()
        {
            foreach (var s in FindObjectsByType<CarSurface>(FindObjectsSortMode.None))
                if (s.GetComponent<CarDents>() == null) s.gameObject.AddComponent<CarDents>();
        }
    }
}
