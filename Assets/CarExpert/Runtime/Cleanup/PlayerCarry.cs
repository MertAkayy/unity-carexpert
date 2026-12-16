using CarExpert.Player;
using CarExpert.Tools;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Cleanup
{
    /// <summary>
    /// Carries one <see cref="TrashItem"/> in front of the player. While carrying, E throws it into the skip the player looks at,
    /// or puts it down. Left click throws it where the player looks (thrown into a skip's opening, it disappears). Picking something up puts the current tool away; taking a tool puts the item down.
    /// Added to the player automatically on the first pick-up.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerCarry : MonoBehaviour
    {
        private const float PickUpTime = 0.2f;

        [Tooltip("Speed (m/s) of a thrown item; heavier items fly a little slower.")]
        [SerializeField] private float throwSpeed = 7f;

        /// <summary>The player who is carrying something right now (null if nobody).</summary>
        public static PlayerCarry Active { get; private set; }

        private readonly RaycastHit[] _hits = new RaycastHit[16];
        private Camera _camera;
        private PlayerToolbelt _belt;
        private CharacterController _controller;
        private Vector3 _localCentre, _extents, _startPos;
        private Quaternion _startRot;
        private float _time;

        public TrashItem Item { get; private set; }

        public static PlayerCarry For(PlayerInteractor player) =>
            player.TryGetComponent<PlayerCarry>(out var c) ? c : player.gameObject.AddComponent<PlayerCarry>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Active = null;

        private void Awake()
        {
            _camera = GetComponentInChildren<Camera>();
            if (_camera == null) _camera = Camera.main;
            _belt = GetComponentInChildren<PlayerToolbelt>();
            _controller = GetComponent<CharacterController>();
        }

        private void OnDisable() => PutDown();

        public void PickUp(TrashItem item)
        {
            if (Item != null || item == null || item.IsBusy || _camera == null) return;
            if (_belt != null) _belt.Equip(-1);
            item.Take();
            Item = item;
            Active = this;

            var t = item.transform;
            _startPos = t.position;
            _startRot = t.rotation;
            _time = 0f;

            // size in the carried pose
            t.rotation = Yaw() * item.Upright;
            var b = item.WorldBounds();
            _localCentre = t.InverseTransformPoint(b.center);
            _extents = b.extents;
            t.rotation = _startRot;

            foreach (var skip in TrashSkip.All) skip.Focusable = true;
        }

        /// <summary>Lets go of the item and returns it (it stays frozen: the caller decides what happens to it).</summary>
        public TrashItem HandOver()
        {
            var item = Item;
            Item = null;
            if (Active == this)
            {
                Active = null;
                foreach (var skip in TrashSkip.All) skip.Focusable = false;
            }
            return item;
        }

        public void PutDown()
        {
            var item = HandOver();
            if (item == null) return;
            Vector3 v = _controller != null ? _controller.velocity : Vector3.zero;
            v.y = 0f;
            item.Release(v * 0.7f + transform.forward * 0.4f);
        }

        /// <summary>Throws the item where the camera looks.</summary>
        public void Throw()
        {
            var item = HandOver();
            if (item == null) return;
            Vector3 v = _controller != null ? _controller.velocity : Vector3.zero;
            Vector3 dir = (_camera.transform.forward + Vector3.up * 0.15f).normalized; // a slight lob
            float speed = throwSpeed / Mathf.Max(1f, Mathf.Sqrt(item.Mass / 3f));
            item.Release(v + dir * speed);
            item.Spin(_camera.transform.right * -4f);
        }

        private void Update()
        {
            var mouse = Mouse.current;
            if (Item != null && _time >= PickUpTime && mouse != null && mouse.leftButton.wasPressedThisFrame &&
                Cursor.lockState == CursorLockMode.Locked)
                Throw();
        }

        private Quaternion Yaw() => Quaternion.Euler(0f, _camera.transform.eulerAngles.y, 0f);

        private void LateUpdate()
        {
            if (Item == null)
            {
                if (Active == this) HandOver(); // the item was destroyed by something else
                return;
            }
            if (_belt != null && _belt.Current != null) { PutDown(); return; }

            // in front of the camera, its top just below the crosshair; don't follow the view all the way up or down
            var cam = _camera.transform;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, cam.eulerAngles.x), -30f, 35f);
            Vector3 dir = Yaw() * Quaternion.Euler(pitch, 0f, 0f) * Vector3.forward;
            float radius = Mathf.Min(0.6f, Mathf.Max(_extents.x, _extents.z));
            Vector3 target = cam.position + dir * (0.5f + radius) + Vector3.down * (_extents.y + 0.12f);
            target = KeepOutOfWalls(cam.position, target, Mathf.Min(radius, _extents.y) * 0.8f);

            _time += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, _time / PickUpTime);
            var t = Item.transform;
            t.rotation = Quaternion.Slerp(_startRot, Yaw() * Item.Upright, k);
            t.position = Vector3.Lerp(_startPos, target - t.TransformVector(_localCentre), k);
        }

        private Vector3 KeepOutOfWalls(Vector3 from, Vector3 to, float radius)
        {
            Vector3 d = to - from;
            float distance = d.magnitude;
            d /= distance;
            int n = Physics.SphereCastNonAlloc(from, radius, d, _hits, distance, ~0, QueryTriggerInteraction.Ignore);
            float best = distance;
            for (int i = 0; i < n; i++)
                if (_hits[i].distance > 0f && _hits[i].distance < best && !_hits[i].collider.transform.IsChildOf(transform))
                    best = _hits[i].distance;
            return from + d * best;
        }
    }
}
