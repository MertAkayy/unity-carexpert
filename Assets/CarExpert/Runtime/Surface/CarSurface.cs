using System.Collections.Generic;
using System.Text.RegularExpressions;
using CarExpert.Core;
using UnityEngine;

namespace CarExpert.Surface
{
    /// <summary>What a spray does to the surface, per second (scaled by the frame time when applied).</summary>
    public struct SurfaceBrush
    {
        public float RadiusMeters;
        public float DirtRemove;          // per second
        public float DirtRemoveFoamBoost; // extra dirt removal per second, multiplied by the foam already there
        public float FoamAdd;
        public float FoamRemove;
        public float WetAdd;
        public float PaintAdd;
        public Color PaintColor;
        public float PaintRemove;         // per second: strips sprayed paint (sander)
        public float MetalExpose;         // per second: sands the factory paint down to bare metal (after sprayed paint is gone)
    }

    /// <summary>
    /// Dirt, foam, wetness and sprayed paint for ONE car instance. Put it on the car root.
    ///
    /// State lives in two small 3D textures that cover the car (car-local space), updated on the GPU
    /// by a compute shader. A shared overlay material shows it on the car's renderers, so the car's own
    /// materials and textures are never modified, and every car instance has independent state.
    /// Moving parts (doors, hood...) keep their paint/dirt because each renderer samples the volume
    /// using its pose at startup (closed).
    /// </summary>
    [DisallowMultipleComponent]
    public class CarSurface : MonoBehaviour
    {
        [Header("Volume")]
        [Tooltip("Size of one surface cell in metres. Smaller = sharper paint/dirt edges, more GPU memory.")]
        [Range(0.015f, 0.08f)] [SerializeField] private float cellSize = 0.03f;
        [SerializeField] private float boundsPadding = 0.08f;

        [Header("Start state")]
        [Range(0, 1)] [SerializeField] private float startDirt = 0.8f;
        [SerializeField] private float seed = 13.7f;

        [Header("Look")]
        [SerializeField] private Color dirtColor = new(0.33f, 0.27f, 0.2f);
        [Range(0, 1)] [SerializeField] private float dirtOpacity = 0.85f;
        [SerializeField] private Color foamColor = new(0.96f, 0.97f, 1f);

        [Header("Drying")]
        [Tooltip("Seconds for a fully wet surface to dry.")]
        [SerializeField] private float dryTime = 25f;
        [Tooltip("Seconds for untouched foam to settle away on its own (0 = never).")]
        [SerializeField] private float foamSettleTime = 90f;

        [Header("Interior")]
        [Tooltip("Never show paint / dirt / foam inside the cabin (dashboard, interior trim seen through the windows). " +
                 "The cabin box is worked out from the window glass.")]
        [SerializeField] private bool hideCabinInterior = true;
        [Tooltip("Window renderers (by name) that define the cabin box.")]
        [SerializeField] private string glassNamePattern = "Glass|Window";
        [Tooltip("Exterior parts (by name) that are never hidden by the cabin box: glass and outer panels. " +
                 "Everything else (body shell, interior mirror...) is hidden where it lies inside the cabin.")]
        [SerializeField] private string cabinExemptNamePattern = "Glass|Window|Bonnet|Boot|Hood|Door|Fender|Bumper|Tailgate|Spoiler|Skirt|Light|Wheel|Tyre|Plate|Exhaust";
        [Tooltip("Metres the cabin box is pulled in from the windows, so exterior surfaces next to the glass stay visible.")]
        [SerializeField] private float cabinInset = 0.04f;

        [Header("Renderers")]
        [Tooltip("Renderers (by GameObject name, regex) that get dirt/foam/water. The root renderer is always included.")]
        [SerializeField] private string surfaceNamePattern = "Body|Door|Bonnet|Boot|Hood|Fender|Bumper|Roof|Tailgate|Spoiler|Skirt|Louver|Glass|Light|Wheel|Tyre|Number_Plate|Mirror";
        [Tooltip("Renderers that are excluded even if they match above (interior etc.).")]
        [SerializeField] private string excludeNamePattern = "Seat|Speedometer|Pedal|Gear|Steering|Engine|Radiator|Battery|coolant|console|Undercarriage";
        [Tooltip("Of the surface renderers, only these (by name) can be painted.")]
        [SerializeField] private string paintableNamePattern = "Body|Door|Bonnet|Boot|Hood|Fender|Bumper|Roof|Tailgate|Spoiler|Skirt";
        [Tooltip("Never painted, even if the name matches above.")]
        [SerializeField] private string notPaintableNamePattern = "Glass|Window|Wheel|Tyre|Tire|Rim|Handle|Light|Mirror|Plate|Exhaust";
        [Tooltip("Never painted if the renderer uses a material whose name matches (glass, rubber, lights...).")]
        [SerializeField] private string notPaintableMaterialPattern = "Glass|Tyre|Tire|Rubber|Light|Chrome";
        [Tooltip("The car root's own mesh (exterior trim: pillars, window frames, lower bumper, wheel-arch trim) can be painted " +
                 "and is never hidden by the cabin box.")]
        [SerializeField] private bool paintRootTrim = true;
        [Tooltip("Parts with no inside worth hiding: they skip the 'outer skin only' test, so their lower lips and " +
                 "under-curves take paint and dirt too.")]
        [SerializeField] private string allSidesNamePattern = "Bumper|Fender|Skirt|Spoiler";
        [Tooltip("Texture-atlas cars: renderers whose base texture name matches take paint exactly where the texture " +
                 "shows the body colour (door edges, pillars, mirror caps, bonnet...), instead of by part name. " +
                 "Interior, glass, lights and trim use other parts of the texture, so they stay unpainted.")]
        [SerializeField] private string bodyAtlasPattern = @"^PolygonStreetRacer_Texture_\d+_[A-Z]$";
        [Tooltip("Where the body-colour area starts in those textures (V, from the bottom). The pack's atlases: 0.5.")]
        [Range(0f, 1f)] [SerializeField] private float bodyAreaStart = 0.5f;

        private const float DecayInterval = 0.25f;

        private static ComputeShader _compute;
        private static Material _overlay;
        private static int _kInit = -1, _kBrush, _kDecay;

        private static readonly int StateId = Shader.PropertyToID("_State");
        private static readonly int PaintId = Shader.PropertyToID("_Paint");
        private static readonly int SizeId = Shader.PropertyToID("_Size");
        private static readonly int VolMinId = Shader.PropertyToID("_VolMin");
        private static readonly int VolSizeId = Shader.PropertyToID("_VolSize");
        private static readonly int StartDirtId = Shader.PropertyToID("_StartDirt");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");
        private static readonly int BrushOffsetId = Shader.PropertyToID("_BrushOffset");
        private static readonly int BrushCountId = Shader.PropertyToID("_BrushCount");
        private static readonly int BrushCenterId = Shader.PropertyToID("_BrushCenter");
        private static readonly int BrushRadiusId = Shader.PropertyToID("_BrushRadius");
        private static readonly int DirtRemoveId = Shader.PropertyToID("_DirtRemove");
        private static readonly int DirtBoostId = Shader.PropertyToID("_DirtRemoveFoamBoost");
        private static readonly int FoamAddId = Shader.PropertyToID("_FoamAdd");
        private static readonly int FoamRemoveId = Shader.PropertyToID("_FoamRemove");
        private static readonly int WetAddId = Shader.PropertyToID("_WetAdd");
        private static readonly int PaintAddId = Shader.PropertyToID("_PaintAdd");
        private static readonly int PaintRemoveId = Shader.PropertyToID("_PaintRemove");
        private static readonly int MetalExposeId = Shader.PropertyToID("_MetalExpose");
        private static readonly int PaintColorId = Shader.PropertyToID("_PaintColor");
        private static readonly int DryId = Shader.PropertyToID("_Dry");
        private static readonly int FoamSettleId = Shader.PropertyToID("_FoamSettle");

        private static readonly int SurfStateId = Shader.PropertyToID("_SurfState");
        private static readonly int SurfPaintId = Shader.PropertyToID("_SurfPaint");
        private static readonly int ObjToVolId = Shader.PropertyToID("_SurfObjToVol");
        private static readonly int PaintableId = Shader.PropertyToID("_SurfPaintable");
        private static readonly int AllSidesId = Shader.PropertyToID("_SurfAllSides");
        private static readonly int BodyAreaId = Shader.PropertyToID("_SurfBodyArea");
        private static readonly int LightMapId = Shader.PropertyToID("_SurfLightMap");
        private static readonly int LightMapStId = Shader.PropertyToID("_SurfLightMap_ST");
        private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int DirtColorId = Shader.PropertyToID("_SurfDirtColor");
        private static readonly int FoamColorId = Shader.PropertyToID("_SurfFoamColor");
        private static readonly int CellsId = Shader.PropertyToID("_SurfCells");
        private static readonly int ObjToCarId = Shader.PropertyToID("_SurfObjToCar");
        private static readonly int VolSizeShaderId = Shader.PropertyToID("_SurfVolSize");
        private static readonly int CabinMinId = Shader.PropertyToID("_SurfCabinMin");
        private static readonly int CabinMaxId = Shader.PropertyToID("_SurfCabinMax");
        private static readonly int CabinTestId = Shader.PropertyToID("_SurfCabinTest");
        private static readonly int WrappedId = Shader.PropertyToID("_SurfWrapped");

        private RenderTexture _state, _paint;
        private Vector3Int _size;
        private Vector3 _volMin, _volSize;
        private Vector3 _cabinMinUvw, _cabinMaxUvw;
        private bool _hasCabin;
        private readonly List<Renderer> _renderers = new();
        private readonly List<MaterialPropertyBlock> _blocks = new();
        // Transform -> (its object space -> car-local space, captured in the closed pose)
        private readonly Dictionary<Transform, Matrix4x4> _closedPose = new();
        private float _decayTimer;
        private bool _ready;

        /// <summary>Goes up with every change by a tool; 0 = the start state.</summary>
        internal int Changes { get; private set; }
        internal RenderTexture StateTexture => _state;
        internal RenderTexture PaintTexture => _paint;
        internal Vector3Int Cells => _size;

        /// <summary>From a saved game: the dirt and bare metal, and the paint, as half floats (4 per cell).</summary>
        internal void Restore(ushort[] state, ushort[] paint)
        {
            if (_state == null) return;
            Fill(_state, state);
            Fill(_paint, paint);
            Changes++;
        }

        private void Fill(RenderTexture target, ushort[] cells)
        {
            var t = new Texture3D(_size.x, _size.y, _size.z, TextureFormat.RGBAHalf, false);
            t.SetPixelData(cells, 0);
            t.Apply(false);
            Graphics.CopyTexture(t, target);
            Destroy(t);
        }

        public bool IsReady => Live;
        /// <summary>How dirty the car starts (0..1).</summary>
        public float StartDirt => startDirt;
        /// <summary>Seconds for foam to settle (disappear) by itself.</summary>
        public float FoamSettleTime => foamSettleTime;
        /// <summary>Raised when the surface goes back to its start state (<see cref="ResetSurface"/>).</summary>
        public event System.Action SurfaceReset;

        // Static refs are cleared if scripts recompile during Play; reload them instead of throwing.
        private bool Live => _ready && _state != null && (_compute != null || LoadShared());

        private void Awake()
        {
            if (!SystemInfo.supportsComputeShaders)
            {
                Debug.LogWarning("[CarExpert] CarSurface needs compute shader support; disabled.", this);
                enabled = false;
                return;
            }
            if (!LoadShared()) { enabled = false; return; }

            CollectRenderers();
            if (_renderers.Count == 0) { enabled = false; return; }

            CreateVolume();
            ComputeCabin();
            ResetSurface();
            AttachOverlay();
            _ready = true;
        }

        private void OnDestroy()
        {
            foreach (var r in _renderers) RendererOverlays.Remove(r, this);
            if (_state != null) _state.Release();
            if (_paint != null) _paint.Release();
        }

        private void Update()
        {
            if (!Live) return;
            _decayTimer += Time.deltaTime;
            if (_decayTimer < DecayInterval) return;

            float dt = _decayTimer;
            _decayTimer = 0f;
            _compute.SetTexture(_kDecay, StateId, _state);
            _compute.SetInts(SizeId, Ints(_size.x, _size.y, _size.z));
            _compute.SetFloat(DryId, dryTime > 0 ? dt / dryTime : 1f);
            _compute.SetFloat(FoamSettleId, foamSettleTime > 0 ? dt / foamSettleTime : 0f);
            Dispatch(_kDecay, _size);
        }

        // ------------------------------------------------------------------ public API

        /// <summary>Is this collider part of this car?</summary>
        /// <summary>
        /// A vinyl film covers this part: its sprayed paint and sanded metal are hidden (dirt, foam and water still
        /// show on top of the film). Everything is still there when the film is peeled off.
        /// </summary>
        public void SetWrapped(Renderer r, bool wrapped)
        {
            int i = _renderers.IndexOf(r);
            if (i < 0 || i >= _blocks.Count) return;
            _blocks[i].SetFloat(WrappedId, wrapped ? 1f : 0f);
            RendererOverlays.RefreshBlocks(r, this);
        }

        public static CarSurface FromCollider(Collider c) => c != null ? c.GetComponentInParent<CarSurface>() : null;

        /// <summary>Applies a spray where a ray hit the car. Call every frame while spraying.</summary>
        public void Spray(RaycastHit hit, in SurfaceBrush brush, float deltaTime)
        {
            if (!Live) return;
            ApplyAt(hit.collider.transform, hit.point, brush, deltaTime);
        }

        /// <summary>Applies a brush at a world point on one of this car's parts (e.g. sanding cleans dirt).</summary>
        public void ApplyAt(Transform part, Vector3 worldPoint, in SurfaceBrush brush, float deltaTime)
        {
            if (!Live) return;
            ApplyBrush(ToClosedCarLocal(part, worldPoint), brush, deltaTime);
        }

        /// <summary>Back to the start state: dirty, no foam, dry, no sprayed paint.</summary>
        [ContextMenu("Reset Surface")]
        public void ResetSurface()
        {
            if (_state == null) return;
            _compute.SetTexture(_kInit, StateId, _state);
            _compute.SetTexture(_kInit, PaintId, _paint);
            _compute.SetInts(SizeId, Ints(_size.x, _size.y, _size.z));
            _compute.SetVector(VolMinId, _volMin);
            _compute.SetVector(VolSizeId, _volSize);
            _compute.SetFloat(StartDirtId, startDirt);
            _compute.SetFloat(SeedId, seed);
            Dispatch(_kInit, _size);
            Changes = 0;
            SurfaceReset?.Invoke();
        }

        // ------------------------------------------------------------------ setup

        private static bool LoadShared()
        {
            if (_compute == null) _compute = Resources.Load<ComputeShader>("CarSurfaceBrush");
            if (_overlay == null)
            {
                var shader = Resources.Load<Shader>("CarExpertCarSurface");
                if (shader != null) _overlay = new Material(shader) { name = "CarExpert Car Surface (Runtime)" };
            }
            if (_compute == null || _overlay == null)
            {
                Debug.LogWarning("[CarExpert] CarSurfaceBrush.compute / CarExpertCarSurface.shader missing from Resources.");
                return false;
            }
            if (_kInit < 0)
            {
                _kInit = _compute.FindKernel("Init");
                _kBrush = _compute.FindKernel("Brush");
                _kDecay = _compute.FindKernel("Decay");
            }
            return true;
        }

        private void CollectRenderers()
        {
            var include = new Regex(surfaceNamePattern, RegexOptions.IgnoreCase);
            var exclude = string.IsNullOrEmpty(excludeNamePattern) ? null : new Regex(excludeNamePattern, RegexOptions.IgnoreCase);

            var carWorldToLocal = transform.worldToLocalMatrix;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                bool isRoot = r.transform == transform;
                if (!isRoot && (!include.IsMatch(r.name) || (exclude != null && exclude.IsMatch(r.name)))) continue;

                _renderers.Add(r);
                _closedPose[r.transform] = carWorldToLocal * r.transform.localToWorldMatrix;
            }
            // Colliders without renderers (e.g. separate collision objects) also need a closed pose.
            foreach (var c in GetComponentsInChildren<Collider>(true))
                if (!_closedPose.ContainsKey(c.transform))
                    _closedPose[c.transform] = carWorldToLocal * c.transform.localToWorldMatrix;
        }

        private void CreateVolume()
        {
            // Car-local bounds of all surface renderers (closed pose).
            bool any = false;
            var b = new Bounds();
            foreach (var r in _renderers)
            {
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                else if (r.TryGetComponent<MeshFilter>(out var mf)) mesh = mf.sharedMesh;
                if (mesh == null) continue;
                var m = _closedPose[r.transform];
                var mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3(
                        (i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            b.Expand(boundsPadding * 2f);
            _volMin = b.min;
            _volSize = b.size;

            // Car-local cell size: the car root may be scaled, so convert metres -> local units.
            float localCell = cellSize / Mathf.Max(1e-4f, transform.lossyScale.x);
            _size = new Vector3Int(
                Mathf.Clamp(Mathf.CeilToInt(_volSize.x / localCell), 4, 256),
                Mathf.Clamp(Mathf.CeilToInt(_volSize.y / localCell), 4, 256),
                Mathf.Clamp(Mathf.CeilToInt(_volSize.z / localCell), 4, 256));

            _state = Create3D("CarSurface State");
            _paint = Create3D("CarSurface Paint");
        }

        private RenderTexture Create3D(string label)
        {
            var rt = new RenderTexture(_size.x, _size.y, 0, RenderTextureFormat.ARGBHalf)
            {
                name = $"{label} ({name})",
                dimension = UnityEngine.Rendering.TextureDimension.Tex3D,
                volumeDepth = _size.z,
                enableRandomWrite = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            rt.Create();
            return rt;
        }

        /// <summary>
        /// Cabin box (car-local, closed pose) from the window glass: x/z span of the windows, from below the
        /// floor up to the top of the glass, pulled in by cabinInset. Stored in volume uvw space for the shader.
        /// </summary>
        private void ComputeCabin()
        {
            _hasCabin = false;
            if (!hideCabinInterior || string.IsNullOrEmpty(glassNamePattern)) return;

            var glass = new Regex(glassNamePattern, RegexOptions.IgnoreCase);
            bool any = false;
            var box = new Bounds();
            foreach (var r in _renderers)
            {
                if (!glass.IsMatch(r.name) || !LocalBounds(r, out var b)) continue;
                if (!any) { box = b; any = true; }
                else box.Encapsulate(b);
            }
            if (!any) return;

            float inset = cabinInset / Mathf.Max(1e-4f, transform.lossyScale.x);
            var min = new Vector3(box.min.x + inset, _volMin.y - 1f, box.min.z + inset);
            var max = new Vector3(box.max.x - inset, box.max.y - inset, box.max.z - inset);
            if (min.x >= max.x || min.z >= max.z) return;

            _cabinMinUvw = new Vector3((min.x - _volMin.x) / _volSize.x, (min.y - _volMin.y) / _volSize.y, (min.z - _volMin.z) / _volSize.z);
            _cabinMaxUvw = new Vector3((max.x - _volMin.x) / _volSize.x, (max.y - _volMin.y) / _volSize.y, (max.z - _volMin.z) / _volSize.z);
            _hasCabin = true;
        }

        /// <summary>A renderer's mesh bounds in car-local space (closed pose).</summary>
        private bool LocalBounds(Renderer r, out Bounds bounds)
        {
            bounds = default;
            Mesh mesh = null;
            if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
            else if (r.TryGetComponent<MeshFilter>(out var mf)) mesh = mf.sharedMesh;
            if (mesh == null || !_closedPose.TryGetValue(r.transform, out var m)) return false;

            var mb = mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = mb.center + Vector3.Scale(mb.extents, new Vector3(
                    (i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = m.MultiplyPoint3x4(corner);
                if (i == 0) bounds = new Bounds(p, Vector3.zero);
                else bounds.Encapsulate(p);
            }
            return true;
        }

        private void AttachOverlay()
        {
            var allSides = string.IsNullOrEmpty(allSidesNamePattern) ? null : new Regex(allSidesNamePattern, RegexOptions.IgnoreCase);
            Regex bodyAtlas = null;
            if (!string.IsNullOrEmpty(bodyAtlasPattern))
            {
                try { bodyAtlas = new Regex(bodyAtlasPattern); }
                catch (System.ArgumentException) { Debug.LogWarning($"[CarExpert] {name}: bad Body Atlas Pattern.", this); }
            }
            var cabinExempt = new Regex(string.IsNullOrEmpty(cabinExemptNamePattern) ? "$^" : cabinExemptNamePattern, RegexOptions.IgnoreCase);
            var paintable = new Regex(paintableNamePattern, RegexOptions.IgnoreCase);
            var notPaintable = string.IsNullOrEmpty(notPaintableNamePattern) ? null : new Regex(notPaintableNamePattern, RegexOptions.IgnoreCase);
            var notPaintableMat = string.IsNullOrEmpty(notPaintableMaterialPattern) ? null : new Regex(notPaintableMaterialPattern, RegexOptions.IgnoreCase);

            // object space -> volume uvw
            var localToUvw = Matrix4x4.Scale(new Vector3(1f / _volSize.x, 1f / _volSize.y, 1f / _volSize.z))
                             * Matrix4x4.Translate(-_volMin);

            foreach (var r in _renderers)
            {
                bool isRootTrim = paintRootTrim && r.transform == transform;
                bool atlas = UsesBodyAtlas(r, bodyAtlas);
                bool masked = !atlas && HasPaintMask(r);
                bool canPaint = atlas || masked || isRootTrim
                                || (paintable.IsMatch(r.name)
                                    && (notPaintable == null || !notPaintable.IsMatch(r.name))
                                    && !UsesMaterial(r, notPaintableMat));

                var block = new MaterialPropertyBlock();
                block.SetTexture(SurfStateId, _state);
                block.SetTexture(SurfPaintId, _paint);
                block.SetMatrix(ObjToVolId, localToUvw * _closedPose[r.transform]);
                block.SetFloat(PaintableId, canPaint ? 1f : 0f);
                SetLightMask(block, r);
                block.SetVector(BodyAreaId, new Vector4(atlas ? 1f : masked ? 2f : 0f, bodyAreaStart, 0f, 0f));
                block.SetFloat(AllSidesId, allSides != null && allSides.IsMatch(r.name) ? 1f : 0f);
                block.SetColor(DirtColorId, dirtColor * new Color(1, 1, 1, 0) + new Color(0, 0, 0, dirtOpacity));
                block.SetColor(FoamColorId, foamColor);
                block.SetVector(CellsId, new Vector4(_size.x, _size.y, _size.z, 0));
                block.SetMatrix(ObjToCarId, _closedPose[r.transform]);
                block.SetVector(VolSizeShaderId, _volSize);
                bool cabinTest = _hasCabin && !isRootTrim && !cabinExempt.IsMatch(r.name);
                block.SetFloat(CabinTestId, cabinTest ? 1f : 0f);
                block.SetVector(CabinMinId, _cabinMinUvw);
                block.SetVector(CabinMaxId, _cabinMaxUvw);
                _blocks.Add(block);

                RendererOverlays.Add(r, this, _overlay, block);
            }
        }

        /// <summary>
        /// Lights drawn from the car's texture atlas (headlights, tail lights, indicators in the same mesh as the
        /// paintwork): the material's emission map is black except on the lights, so it masks them out of paint.
        /// </summary>
        private static void SetLightMask(MaterialPropertyBlock block, Renderer r)
        {
            Texture map = null;
            Vector4 st = new(1f, 1f, 0f, 0f);
            var mat = r.sharedMaterial;
            if (mat != null)
            {
                if (mat.HasProperty(EmissionMapId)) map = mat.GetTexture(EmissionMapId);
                // the base map's tiling (URP Lit: the emission map uses it too); also used for the body-colour area
                int stFrom = mat.HasProperty(BaseMapId) ? BaseMapId : mat.HasProperty(EmissionMapId) ? EmissionMapId : -1;
                if (stFrom != -1)
                {
                    var scale = mat.GetTextureScale(stFrom);
                    var offset = mat.GetTextureOffset(stFrom);
                    st = new Vector4(scale.x, scale.y, offset.x, offset.y);
                }
            }
            block.SetTexture(LightMapId, map != null ? map : Texture2D.blackTexture);
            block.SetVector(LightMapStId, st);
        }

        private static bool UsesBodyAtlas(Renderer r, Regex pattern)
        {
            var mat = r.sharedMaterial;
            if (pattern == null || mat == null || !mat.HasProperty(BaseMapId)) return false;
            var tex = mat.GetTexture(BaseMapId);
            return tex != null && pattern.IsMatch(tex.name);
        }

        /// <summary>
        /// Cars whose painted faces are marked in the mesh (UV3.x = 1; see UniversalCarBuilder): paint goes exactly
        /// there, like the body-colour area of an atlas car, instead of by part name and the outer-skin test.
        /// </summary>
        public static bool HasPaintMask(Renderer r)
        {
            Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh
                : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
            return mesh != null && mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord3);
        }

        private static bool UsesMaterial(Renderer r, Regex pattern)
        {
            if (pattern == null) return false;
            foreach (var m in r.sharedMaterials)
                if (m != null && pattern.IsMatch(m.name)) return true;
            return false;
        }

        // ------------------------------------------------------------------ brush

        private Vector3 ToClosedCarLocal(Transform hitTransform, Vector3 worldPoint)
        {
            if (hitTransform != null && _closedPose.TryGetValue(hitTransform, out var m))
                return m.MultiplyPoint3x4(hitTransform.InverseTransformPoint(worldPoint));
            return transform.InverseTransformPoint(worldPoint);
        }

        private void ApplyBrush(Vector3 centerLocal, in SurfaceBrush brush, float dt)
        {
            float radiusLocal = brush.RadiusMeters / Mathf.Max(1e-4f, transform.lossyScale.x);
            Vector3 cell = new(_volSize.x / _size.x, _volSize.y / _size.y, _volSize.z / _size.z);

            Vector3Int min = Vector3Int.Max(Vector3Int.zero, Vector3Int.FloorToInt(Div(centerLocal - Vector3.one * radiusLocal - _volMin, cell)));
            Vector3Int max = Vector3Int.Min(_size - Vector3Int.one, Vector3Int.CeilToInt(Div(centerLocal + Vector3.one * radiusLocal - _volMin, cell)));
            Vector3Int count = max - min + Vector3Int.one;
            if (count.x <= 0 || count.y <= 0 || count.z <= 0) return;

            _compute.SetTexture(_kBrush, StateId, _state);
            _compute.SetTexture(_kBrush, PaintId, _paint);
            _compute.SetInts(SizeId, Ints(_size.x, _size.y, _size.z));
            _compute.SetVector(VolMinId, _volMin);
            _compute.SetVector(VolSizeId, _volSize);
            _compute.SetInts(BrushOffsetId, Ints(min.x, min.y, min.z));
            _compute.SetInts(BrushCountId, Ints(count.x, count.y, count.z));
            _compute.SetVector(BrushCenterId, centerLocal);
            _compute.SetFloat(BrushRadiusId, radiusLocal);
            _compute.SetFloat(DirtRemoveId, brush.DirtRemove * dt);
            _compute.SetFloat(DirtBoostId, brush.DirtRemoveFoamBoost * dt);
            _compute.SetFloat(FoamAddId, brush.FoamAdd * dt);
            _compute.SetFloat(FoamRemoveId, brush.FoamRemove * dt);
            _compute.SetFloat(WetAddId, brush.WetAdd * dt);
            _compute.SetFloat(PaintAddId, brush.PaintAdd * dt);
            _compute.SetFloat(PaintRemoveId, brush.PaintRemove * dt);
            _compute.SetFloat(MetalExposeId, brush.MetalExpose * dt);
            _compute.SetVector(PaintColorId, brush.PaintColor.linear);
            Dispatch(_kBrush, count);
            Changes++;
        }

        private static readonly int[] Int3 = new int[3];

        // Reused array: ComputeShader.SetInts copies the values immediately, so no per-call allocation.
        private static int[] Ints(int x, int y, int z)
        {
            Int3[0] = x; Int3[1] = y; Int3[2] = z;
            return Int3;
        }

        private static Vector3 Div(Vector3 a, Vector3 b) => new(a.x / b.x, a.y / b.y, a.z / b.z);

        private static void Dispatch(int kernel, Vector3Int threads)
        {
            _compute.Dispatch(kernel,
                Mathf.CeilToInt(threads.x / 4f),
                Mathf.CeilToInt(threads.y / 4f),
                Mathf.CeilToInt(threads.z / 4f));
        }
    }
}
