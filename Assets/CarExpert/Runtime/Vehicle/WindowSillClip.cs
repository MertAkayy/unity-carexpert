using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Vehicle
{
    /// <summary>
    /// Hides the part of a window glass that has gone down into the door: the glass mesh is cut at the sill line
    /// (where its bottom edge is when closed) every time the glass moves, so a lowered window can't be seen through
    /// the door card. Put it on the glass next to <see cref="VehicleWindow"/>; the shape is stored by
    /// <see cref="Bake"/> (the car builder does it), because imported meshes can't be read in the game.
    /// </summary>
    [RequireComponent(typeof(MeshFilter))]
    public class WindowSillClip : MonoBehaviour
    {
        [SerializeField, HideInInspector] private Vector3[] vertices;
        [SerializeField, HideInInspector] private Vector3[] normals;
        [SerializeField, HideInInspector] private Vector2[] uvs;
        [SerializeField, HideInInspector] private int[] triangles;
        [Tooltip("Sill plane in the parent's (door's) space: glass on the side the normal points to is shown.")]
        [SerializeField] private Vector3 sillNormal = Vector3.up;
        [SerializeField] private float sillOffset;

        private MeshFilter _filter;
        private MeshRenderer _renderer;
        private Mesh _full, _clipped;
        private Vector3 _lastPos = new(float.NaN, 0f, 0f);
        private Quaternion _lastRot;

        private readonly List<Vector3> _v = new();
        private readonly List<Vector3> _n = new();
        private readonly List<Vector2> _uv = new();
        private readonly List<int> _t = new();
        private float[] _side = new float[0];

        public bool IsBaked => vertices != null && vertices.Length > 0 && triangles != null && triangles.Length > 0;

#if UNITY_EDITOR
        /// <summary>
        /// Editor: stores the glass shape and puts the sill at the glass's lowest point along
        /// <paramref name="upInParent"/> (the reverse of the window's lowering direction), in the current (closed) pose.
        /// </summary>
        public void Bake(Mesh mesh, Vector3 upInParent)
        {
            vertices = mesh.vertices;
            normals = mesh.normals;
            uvs = mesh.uv;
            var tris = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++) tris.AddRange(mesh.GetTriangles(s));
            triangles = tris.ToArray();

            sillNormal = upInParent.normalized;
            var toParent = LocalToParent();
            float min = float.MaxValue;
            foreach (var v in vertices) min = Mathf.Min(min, Vector3.Dot(sillNormal, toParent.MultiplyPoint3x4(v)));
            sillOffset = min - 0.004f; // the closed glass stays whole
        }
#endif

        private Matrix4x4 LocalToParent() => Matrix4x4.TRS(transform.localPosition, transform.localRotation, transform.localScale);

        private void Awake()
        {
            _filter = GetComponent<MeshFilter>();
            _renderer = GetComponent<MeshRenderer>();
            if (!IsBaked) { enabled = false; return; }
            _full = _filter.sharedMesh;
            _clipped = new Mesh { name = (_full != null ? _full.name : name) + " (sill clip)" };
            _clipped.MarkDynamic();
        }

        private void OnDestroy()
        {
            if (_clipped != null) Destroy(_clipped);
        }

        private void LateUpdate()
        {
            if (transform.localPosition == _lastPos && transform.localRotation == _lastRot) return;
            _lastPos = transform.localPosition;
            _lastRot = transform.localRotation;
            Clip();
        }

        private void Clip()
        {
            var m = LocalToParent();
            if (_side.Length != vertices.Length) _side = new float[vertices.Length];
            bool anyBelow = false, anyAbove = false;
            for (int i = 0; i < vertices.Length; i++)
            {
                float s = Vector3.Dot(sillNormal, m.MultiplyPoint3x4(vertices[i])) - sillOffset;
                _side[i] = s;
                if (s < 0f) anyBelow = true; else anyAbove = true;
            }

            if (!anyBelow) { Show(_full); return; }            // closed / above the sill: the original glass
            if (!anyAbove) { if (_renderer != null) _renderer.enabled = false; return; } // all inside the door

            _v.Clear(); _n.Clear(); _uv.Clear(); _t.Clear();
            bool hasN = normals != null && normals.Length == vertices.Length;
            bool hasUv = uvs != null && uvs.Length == vertices.Length;
            Span3 poly = default;
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                float sa = _side[a], sb = _side[b], sc = _side[c];
                if (sa < 0f && sb < 0f && sc < 0f) continue;

                // Sutherland-Hodgman against the sill plane: up to 4 corners
                poly.Count = 0;
                ClipEdge(ref poly, a, b, sa, sb, hasN, hasUv);
                ClipEdge(ref poly, b, c, sb, sc, hasN, hasUv);
                ClipEdge(ref poly, c, a, sc, sa, hasN, hasUv);
                if (poly.Count < 3) continue;

                int start = _v.Count;
                for (int k = 0; k < poly.Count; k++)
                {
                    _v.Add(poly.P(k));
                    if (hasN) _n.Add(poly.N(k));
                    if (hasUv) _uv.Add(poly.U(k));
                }
                for (int k = 1; k + 1 < poly.Count; k++) { _t.Add(start); _t.Add(start + k); _t.Add(start + k + 1); }
            }

            _clipped.Clear();
            _clipped.SetVertices(_v);
            if (hasN) _clipped.SetNormals(_n);
            if (hasUv) _clipped.SetUVs(0, _uv);
            _clipped.SetTriangles(_t, 0);
            _clipped.RecalculateBounds();
            Show(_clipped);
        }

        private void Show(Mesh mesh)
        {
            if (_filter.sharedMesh != mesh) _filter.sharedMesh = mesh;
            if (_renderer != null && !_renderer.enabled) _renderer.enabled = true;
        }

        // keeps the start of each edge that's above the sill, and adds the crossing point where the edge crosses it
        private void ClipEdge(ref Span3 poly, int from, int to, float sFrom, float sTo, bool hasN, bool hasUv)
        {
            if (sFrom >= 0f)
                poly.Add(vertices[from], hasN ? normals[from] : Vector3.zero, hasUv ? uvs[from] : Vector2.zero);
            if ((sFrom >= 0f) != (sTo >= 0f))
            {
                float t = sFrom / (sFrom - sTo);
                poly.Add(Vector3.Lerp(vertices[from], vertices[to], t),
                    hasN ? Vector3.Lerp(normals[from], normals[to], t).normalized : Vector3.zero,
                    hasUv ? Vector2.Lerp(uvs[from], uvs[to], t) : Vector2.zero);
            }
        }

        /// <summary>A clipped triangle: at most 4 corners, no allocations.</summary>
        private struct Span3
        {
            public int Count;
            private Vector3 _p0, _p1, _p2, _p3, _n0, _n1, _n2, _n3;
            private Vector2 _u0, _u1, _u2, _u3;

            public void Add(Vector3 p, Vector3 n, Vector2 u)
            {
                switch (Count)
                {
                    case 0: _p0 = p; _n0 = n; _u0 = u; break;
                    case 1: _p1 = p; _n1 = n; _u1 = u; break;
                    case 2: _p2 = p; _n2 = n; _u2 = u; break;
                    case 3: _p3 = p; _n3 = n; _u3 = u; break;
                    default: return;
                }
                Count++;
            }

            public Vector3 P(int i) => i switch { 0 => _p0, 1 => _p1, 2 => _p2, _ => _p3 };
            public Vector3 N(int i) => i switch { 0 => _n0, 1 => _n1, 2 => _n2, _ => _n3 };
            public Vector2 U(int i) => i switch { 0 => _u0, 1 => _u1, 2 => _u2, _ => _u3 };
        }
    }
}
