using CarExpert.Surface;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Base for tools that spray onto a car (paint gun, washer). Hold the left mouse button to spray
    /// where the crosshair points; the spray hits any car with a <see cref="CarSurface"/>.
    /// The mouse wheel resizes the spray, and a ring on the car previews the area it will cover.
    /// </summary>
    public abstract class SprayTool : PlayerTool
    {
        [Header("Spray")]
        [Tooltip("Camera whose crosshair aims the spray. Empty = the camera this tool is parented to.")]
        [SerializeField] private Camera aimCamera;
        [SerializeField] private float range = 3f;
        [Tooltip("Extra spray radius per metre of distance (the spray cone widens).")]
        [SerializeField] private float spreadPerMeter = 0.04f;
        [Tooltip("Optional particle effect played while spraying.")]
        [SerializeField] private ParticleSystem sprayParticles;

        [Header("Size (mouse wheel)")]
        [Tooltip("Spray size multiplier range, changed with the mouse wheel.")]
        [SerializeField] private float minSizeScale = 0.3f;
        [SerializeField] private float maxSizeScale = 2.5f;
        [Tooltip("Size change per wheel notch (1.12 = 12%).")]
        [SerializeField] private float sizeStep = 1.12f;

        [Header("Area preview")]
        [SerializeField] private bool showPreview = true;
        [Tooltip("Ring line width in metres.")]
        [SerializeField] private float previewWidth = 0.008f;
        [Range(0, 1)] [SerializeField] private float previewOpacity = 0.85f;

        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private const int RingSegments = 56;
        private LineRenderer _ring;
        private static Material _ringMaterial;
        private float _sizeScale = 1f;

        public bool IsSpraying { get; private set; }
        /// <summary>Spray size multiplier set with the mouse wheel.</summary>
        public float SizeScale => _sizeScale;
        /// <summary>Radius of the area the spray covers right now (where the crosshair points).</summary>
        public float CurrentRadius { get; private set; }

        protected float SpreadPerMeter { get => spreadPerMeter; set => spreadPerMeter = value; }

        /// <summary>The brush for the current mode, and the particle colour to show.</summary>
        protected abstract SurfaceBrush GetBrush(out Color particleColor);

        /// <summary>False when what it sprays is used up.</summary>
        protected virtual bool HasSupply => true;

        protected override void Awake()
        {
            base.Awake();
            if (aimCamera == null) aimCamera = GetComponentInParent<Camera>();
            SetParticles(false, Color.white);
        }

        protected override void OnEquipChanged(bool equipped)
        {
            if (!equipped)
            {
                IsSpraying = false;
                SetParticles(false, Color.white);
                if (_ring != null) _ring.enabled = false;
            }
        }

        protected virtual void Update()
        {
            if (!IsEquipped) return;

            var mouse = Mouse.current;
            bool locked = Cursor.lockState == CursorLockMode.Locked;
            IsSpraying = mouse != null && mouse.leftButton.isPressed && locked && HasSupply;

            // mouse wheel: bigger / smaller spray
            if (mouse != null && locked)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel > 0.01f) _sizeScale = Mathf.Min(maxSizeScale, _sizeScale * sizeStep);
                else if (wheel < -0.01f) _sizeScale = Mathf.Max(minSizeScale, _sizeScale / sizeStep);
            }

            var brush = GetBrush(out var particleColor);
            SetParticles(IsSpraying, particleColor);

            // Aim every frame (also when not spraying) so tools can show progress for what they point at.
            HasAim = PlayerAim.Raycast(aimCamera, transform.root, range, _hits, out var hit);
            AimHit = hit;

            brush.RadiusMeters = brush.RadiusMeters * _sizeScale + spreadPerMeter * (HasAim ? hit.distance : 0f);
            CurrentRadius = brush.RadiusMeters;
            UpdatePreview(HasAim && ShowsPreviewOn(hit) && locked, hit, brush.RadiusMeters, particleColor);

            if (!IsSpraying || !HasAim) return;
            OnSprayHit(hit, brush, Time.deltaTime);
        }

        /// <summary>Whether the crosshair is on something within range (see <see cref="AimHit"/>).</summary>
        protected bool HasAim { get; private set; }
        protected RaycastHit AimHit { get; private set; }
        /// <summary>Where the aim ray starts (the camera).</summary>
        protected Vector3 AimOrigin => aimCamera != null ? aimCamera.transform.position : transform.position;

        /// <summary>Called every frame while spraying something. Default: spray the car's surface.</summary>
        protected virtual void OnSprayHit(RaycastHit hit, SurfaceBrush brush, float deltaTime)
        {
            var surface = CarSurface.FromCollider(hit.collider);
            if (surface != null) surface.Spray(hit, brush, deltaTime);
        }

        /// <summary>Whether the area ring is drawn where the crosshair points (default: on cars).</summary>
        protected virtual bool ShowsPreviewOn(RaycastHit hit) =>
            CarSurface.FromCollider(hit.collider) != null
            || hit.collider.GetComponentInParent<Customization.CarFilms>() != null;

        /// <summary>
        /// True if the ring lies on a floor whose visible surface is above the collider that was hit; <paramref name="centre"/>
        /// is the aimed point on that surface.
        /// </summary>
        protected virtual bool PreviewFloor(RaycastHit hit, out Vector3 centre)
        {
            centre = hit.point;
            return false;
        }

        /// <summary>Colour of the preview ring (default: the spray colour).</summary>
        protected virtual Color PreviewColor(Color sprayColor) => sprayColor;

        /// <summary>
        /// Draws a ring of the spray's radius on the car around the aim point. Each ring point is dropped onto
        /// the surface, so the ring follows curved panels instead of floating in the air.
        /// </summary>
        private void UpdatePreview(bool visible, RaycastHit hit, float radius, Color sprayColor)
        {
            if (!showPreview || !visible)
            {
                if (_ring != null) _ring.enabled = false;
                return;
            }
            EnsureRing();

            Vector3 n = hit.normal;
            Vector3 t1 = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
            Vector3 t2 = Vector3.Cross(n, t1);
            bool onFloor = PreviewFloor(hit, out Vector3 centre);
            float lift = centre.y - hit.point.y; // visible floor above the collider
            for (int i = 0; i < RingSegments; i++)
            {
                float a = i / (float)RingSegments * Mathf.PI * 2f;
                Vector3 p = centre + (t1 * Mathf.Cos(a) + t2 * Mathf.Sin(a)) * radius;
                Vector3 normal = n;
                // drop onto the surface (same collider, or anything else of the car close by)
                if ((!onFloor || lift < 0.002f) && hit.collider.Raycast(new Ray(p + n * 0.25f, -n), out var h, 0.5f))
                {
                    p = h.point;
                    normal = h.normal;
                }
                _ring.SetPosition(i, p + normal * 0.006f);
            }

            Color c = PreviewColor(sprayColor);
            c.a = previewOpacity * (IsSpraying ? 0.5f : 1f);
            _ring.startColor = _ring.endColor = c;
            float w = previewWidth * Mathf.Clamp(hit.distance, 0.6f, 3f) / 1.2f; // same thickness on screen
            _ring.startWidth = _ring.endWidth = w;
            _ring.enabled = true;
        }

        private void EnsureRing()
        {
            if (_ring != null) return;
            if (_ringMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default");
                _ringMaterial = new Material(shader) { name = "Spray Area Preview" };
                _ringMaterial.renderQueue = 3100; // after the car's overlays
            }
            var go = new GameObject("Spray Area Preview");
            go.transform.SetParent(transform, false);
            _ring = go.AddComponent<LineRenderer>();
            _ring.useWorldSpace = true;
            _ring.loop = true;
            _ring.positionCount = RingSegments;
            _ring.sharedMaterial = _ringMaterial;
            _ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _ring.receiveShadows = false;
            _ring.numCornerVertices = 2;
            _ring.alignment = LineAlignment.View;
        }

        private void OnDisable()
        {
            if (_ring != null) _ring.enabled = false;
        }

        private void SetParticles(bool on, Color color)
        {
            if (sprayParticles == null) return;
            var main = sprayParticles.main;
            main.startColor = color;
            var emission = sprayParticles.emission;
            emission.enabled = on;
            if (on && !sprayParticles.isPlaying) sprayParticles.Play();
        }
    }
}
