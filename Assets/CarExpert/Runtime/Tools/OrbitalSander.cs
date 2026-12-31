using CarExpert.Economy;
using CarExpert.Repair;
using CarExpert.Surface;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Orbital sander. Hold left mouse on the car (close up). Under the pad it takes off, in order:
    /// dirt, sprayed paint, then the factory paint down to bare grey metal (which can be painted again).
    /// On a rust patch it grinds the rust off (and strips the patch's paint back to bare metal).
    /// The sander moves onto the contact point and vibrates while working.
    /// </summary>
    public class OrbitalSander : PlayerTool
    {
        [Header("Sanding")]
        [Tooltip("Camera whose crosshair aims the sander. Empty = the camera this tool is parented to.")]
        [SerializeField] private Camera aimCamera;
        [Tooltip("Max reach: the sander has to touch the panel.")]
        [SerializeField] private float reach = 2f;
        [Tooltip("Radius of the sanding pad in metres.")]
        [SerializeField] private float padRadius = 0.11f;
        [Tooltip("Rust removed per second at the centre of the pad (1 = fully removed).")]
        [SerializeField] private float sandRate = 1.4f;
        [Tooltip("Sprayed paint removed per second at the centre of the pad (1 = fully removed).")]
        [SerializeField] private float paintStripRate = 1.2f;
        [Tooltip("How fast the factory paint is sanded through to bare metal (1 = fully through in a second).")]
        [SerializeField] private float metalExposeRate = 0.9f;

        [Header("Feel")]
        [Tooltip("Optional dust particles (played while grinding rust).")]
        [SerializeField] private ParticleSystem dust;
        [SerializeField] private float vibration = 0.004f;
        [Tooltip("How fast the sander moves between hand and panel.")]
        [SerializeField] private float followSpeed = 18f;

        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private Vector3 _restLocalPos;
        private Quaternion _restLocalRot;
        private bool _hasAim;
        private RaycastHit _aim;

        public bool IsSanding { get; private set; }

        protected override void Awake()
        {
            base.Awake();
            if (aimCamera == null) aimCamera = GetComponentInParent<Camera>();
            _restLocalPos = transform.localPosition;
            _restLocalRot = transform.localRotation;
            SetDust(false);
        }

        protected override void OnEquipChanged(bool equipped)
        {
            if (equipped) return;
            IsSanding = false;
            SetDust(false);
            transform.localPosition = _restLocalPos;
            transform.localRotation = _restLocalRot;
        }

        private void Update()
        {
            if (!IsEquipped) return;

            _hasAim = PlayerAim.Raycast(aimCamera, transform.root, reach, _hits, out _aim);
            var mouse = Mouse.current;
            bool held = mouse != null && mouse.leftButton.isPressed && Cursor.lockState == CursorLockMode.Locked && Supplies.Has(Supply.Sandpaper);

            bool grinding = false;
            // a vinyl film covers the panel: nothing to sand until it's peeled
            var films = _hasAim ? _aim.collider.GetComponentInParent<Customization.CarFilms>() : null;
            bool wrapped = films != null && films.HasWrap(_aim.collider.GetComponent<Renderer>());

            if (held && _hasAim && !wrapped)
            {
                var spot = RustRepairSpot.Find(_aim);
                bool onRust = spot != null && spot.TouchesArea(_aim.point, padRadius);
                if (spot != null)
                {
                    // rust first; once it's gone, the patch's new paint is stripped back to bare metal
                    float rate = spot.CurrentStage == RustRepairSpot.Stage.Rusty ? sandRate : paintStripRate;
                    grinding = spot.Sand(_aim.point, padRadius, rate, Time.deltaTime);
                }

                // Anywhere on the car: strip sprayed paint and take the dirt off under the pad.
                var surface = CarSurface.FromCollider(_aim.collider);
                if (surface != null)
                {
                    surface.ApplyAt(_aim.collider.transform, _aim.point,
                        new SurfaceBrush
                        {
                            RadiusMeters = padRadius, DirtRemove = 3f, PaintRemove = paintStripRate,
                            // the rust patch shows its own rust / metal; elsewhere sand through to bare metal
                            MetalExpose = onRust ? 0f : metalExposeRate,
                        }, Time.deltaTime);
                    grinding = true;
                }
            }
            if (grinding) Supplies.Use(Supply.Sandpaper, Time.deltaTime);
            IsSanding = held && _hasAim;
            SetDust(grinding);
            MoveModel();
        }

        /// <summary>Pad on the panel at the contact point while sanding; back in the hand otherwise.</summary>
        private void MoveModel()
        {
            Vector3 targetPos;
            Quaternion targetRot;
            var parent = transform.parent;

            if (IsSanding && parent != null)
            {
                // Tool's local -Y is the pad face: press it onto the surface.
                Vector3 worldPos = _aim.point + _aim.normal * 0.035f; // pad face sits on the panel
                Vector3 forward = Vector3.ProjectOnPlane(aimCamera.transform.up, _aim.normal);
                if (forward.sqrMagnitude < 1e-4f) forward = Vector3.ProjectOnPlane(aimCamera.transform.forward, _aim.normal);
                if (forward.sqrMagnitude < 1e-4f) forward = Vector3.Cross(_aim.normal, Vector3.right);
                Quaternion worldRot = Quaternion.LookRotation(forward.normalized, _aim.normal);
                worldPos += Random.insideUnitSphere * vibration;
                targetPos = parent.InverseTransformPoint(worldPos);
                targetRot = Quaternion.Inverse(parent.rotation) * worldRot;
            }
            else
            {
                targetPos = _restLocalPos;
                targetRot = _restLocalRot;
            }

            float t = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
            transform.localPosition = Vector3.Lerp(transform.localPosition, targetPos, t);
            transform.localRotation = Quaternion.Slerp(transform.localRotation, targetRot, t);
        }

        private void SetDust(bool on)
        {
            if (dust == null) return;
            var emission = dust.emission;
            emission.enabled = on;
            if (on && !dust.isPlaying) dust.Play();
        }

        public override void DrawHud(Rect area)
        {
            GUI.Label(area, Supplies.Left(Supply.Sandpaper) + "Hold [LMB] on the car, up close: sands paint down to bare metal and grinds rust off. Then paint it (2).");
        }

        public override void DrawCenterHud(float cx, float cy)
        {
            if (!Supplies.Has(Supply.Sandpaper)) Supplies.DrawEmpty(cx, cy, Supply.Sandpaper);
            if (!_hasAim) return;
            var spot = RustRepairSpot.Find(_aim);
            if (spot != null) spot.DrawProgressHud(cx, cy);
        }
    }
}
