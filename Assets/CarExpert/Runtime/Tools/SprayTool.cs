using CarExpert.Surface;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Base for tools that spray onto a car (paint gun, washer). Hold the left mouse button to spray
    /// where the crosshair points; the spray hits any car with a <see cref="CarSurface"/>.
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

        private readonly RaycastHit[] _hits = new RaycastHit[8];

        public bool IsSpraying { get; private set; }

        protected float SpreadPerMeter { get => spreadPerMeter; set => spreadPerMeter = value; }

        /// <summary>The brush for the current mode, and the particle colour to show.</summary>
        protected abstract SurfaceBrush GetBrush(out Color particleColor);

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
            }
        }

        protected virtual void Update()
        {
            if (!IsEquipped) return;

            var mouse = Mouse.current;
            IsSpraying = mouse != null && mouse.leftButton.isPressed && Cursor.lockState == CursorLockMode.Locked;

            var brush = GetBrush(out var particleColor);
            SetParticles(IsSpraying, particleColor);
            if (!IsSpraying || aimCamera == null) return;

            var t = aimCamera.transform;
            int count = Physics.RaycastNonAlloc(new Ray(t.position, t.forward), _hits, range, ~0, QueryTriggerInteraction.Ignore);
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (_hits[i].collider.transform.IsChildOf(transform.root)) continue; // ignore the player
                if (best < 0 || _hits[i].distance < _hits[best].distance) best = i;
            }
            if (best < 0) return;

            var hit = _hits[best];
            var surface = CarSurface.FromCollider(hit.collider);
            if (surface == null) return;

            brush.RadiusMeters += spreadPerMeter * hit.distance;
            surface.Spray(hit, brush, Time.deltaTime);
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
