using CarExpert.Customization;
using CarExpert.Dents;
using CarExpert.Player;
using CarExpert.Surface;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Suction cup for pulling dents out (<see cref="CarDents"/>). Press LMB on a dent to stick the cup on, keep it held and
    /// pull the mouse towards you: the tension rises, and the metal pulls back. Around the green zone the metal
    /// fights and the needle shakes in and out of it. Let go while it is inside and the whole dent pops out in one go; in the darker green around it only half
    /// of the dent comes out. Miss both and nothing happens. Pull too hard and the cup slips off.
    /// </summary>
    public class DentPullerTool : PlayerTool
    {
        [SerializeField] private Camera aimCamera;
        [SerializeField] private float reach = 2.6f;

        [Header("Pulling")]
        [Tooltip("Mouse movement (pixels) for full tension.")]
        [SerializeField] private float pixelsForFullTension = 420f;
        [Tooltip("Tension lost per second: the metal pulls back.")]
        [SerializeField] private float pullBack = 0.38f;
        [Tooltip("Height of the bright green zone, which takes the whole dent out (1 = the whole meter).")]
        [SerializeField] private float greenSize = 0.2f;
        [Tooltip("Height of the darker green above and below it, which takes only a part of the dent out. 0 = none.")]
        [SerializeField] private float darkGreenSize = 0.07f;
        [Tooltip("How much of a dent one pull in the darker green takes out. 0.5 = half, so two pulls fix it.")]
        [SerializeField, Range(0.1f, 1f)] private float darkGreenAmount = 0.5f;
        [Tooltip("How far the needle shakes up and down around the green zone (1 = the whole meter). 0 = no shaking.")]
        [SerializeField] private float vibration = 0.3f;
        [Tooltip("How fast it shakes. 1 = normal.")]
        [SerializeField] private float vibrationSpeed = 1f;
        [Tooltip("The green zone sits a little higher or lower on every pull, by up to this much.")]
        [SerializeField] private float greenShift = 0.08f;

        private const float Grace = 0.06f;
        private static readonly Color Good = new(0.35f, 0.9f, 0.4f), Bad = new(0.95f, 0.35f, 0.25f), Info = new(1f, 0.8f, 0.3f);

        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private Vector3 _restPosition;
        private Quaternion _restRotation;
        private CarDents _car, _pullingCar;
        private CarDents.Dent _aimed, _pulling;
        private FirstPersonController _player;
        private PlayerInteractor _interactor;
        private float _tension, _shake, _shift, _vibration, _vibrationTime, _greenAt, _darkGreenAt;
        private bool _wasGreen;
        private string _message;
        private Color _messageColor;
        private float _messageUntil;
        private AudioSource _audio;
        private AudioClip _stick, _pop, _slip, _tick;
        private GUIStyle _text;

        public bool IsPulling => _pulling != null;
        /// <summary>What the needle shows: the pull with the shaking on top. This is what counts when you let go.</summary>
        public float Tension => Mathf.Clamp01(_tension + _vibration);
        /// <summary>Middle of the green zone: big, deep dents need a stronger pull.</summary>
        public float GreenCenter => _pulling == null ? 0f
            : Mathf.Min(Mathf.Lerp(0.48f, 0.75f, Mathf.InverseLerp(0.03f, 0.16f, _pulling.Radius * _pulling.Deepness)) + _shift,
                0.95f - greenSize * 0.5f - darkGreenSize); // always leaves some red at the top

        protected override void Awake()
        {
            base.Awake();
            if (aimCamera == null) aimCamera = GetComponentInParent<Camera>();
            _player = GetComponentInParent<FirstPersonController>();
            _interactor = GetComponentInParent<PlayerInteractor>();
            _restPosition = transform.localPosition;
            _restRotation = transform.localRotation;
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _stick = Sound("Cup On", 0.12f, (t, noise) => (Mathf.Sin(t * 520f) * 0.6f + noise * 0.25f) * Mathf.Exp(-t * 45f));
            _pop = Sound("Dent Pop", 0.5f, (t, noise) =>
                noise * 0.5f * Mathf.Exp(-t * 160f) + Mathf.Sin(t * 1150f) * 0.5f * Mathf.Exp(-t * 16f)
                + Mathf.Sin(t * 2630f) * 0.25f * Mathf.Exp(-t * 13f) + Mathf.Sin(t * 4710f) * 0.12f * Mathf.Exp(-t * 20f));
            _slip = Sound("Cup Off", 0.18f, (t, noise) => (noise * 0.35f + Mathf.Sin(t * (1500f + t * 9000f)) * 0.3f) * Mathf.Exp(-t * 22f));
            _tick = Sound("Green Zone", 0.04f, (t, _) => Mathf.Sin(t * 7500f) * 0.3f * Mathf.Exp(-t * 110f));
        }

        private static AudioClip Sound(string clipName, float seconds, System.Func<float, float, float> wave)
        {
            const int rate = 44100;
            var data = new float[(int)(seconds * rate)];
            var random = new System.Random(7);
            for (int i = 0; i < data.Length; i++) data[i] = Mathf.Clamp(wave(i / (float)rate, (float)random.NextDouble() * 2f - 1f), -1f, 1f);
            var clip = AudioClip.Create(clipName, data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void OnDestroy()
        {
            foreach (var clip in new[] { _stick, _pop, _slip, _tick }) if (clip != null) Destroy(clip);
        }

        protected override void OnEquipChanged(bool equipped)
        {
            if (equipped) return;
            Detach();
            _aimed = null;
            _car = null;
            transform.localPosition = _restPosition;
            transform.localRotation = _restRotation;
        }

        private void OnDisable() => Detach();

        // ------------------------------------------------------------------ pulling

        private void Update()
        {
            if (!IsEquipped) return;
            var mouse = Mouse.current;
            bool ready = mouse != null && Cursor.lockState == CursorLockMode.Locked && !PlayerToolbelt.InputBlocked;

            if (_pulling != null)
            {
                if (!ready || _pulling.Panel == null) { Detach(); return; }
                Pull(mouse);
                return;
            }

            _aimed = null;
            _car = null;
            if (!ready || !PlayerAim.Raycast(aimCamera, transform.root, reach, _hits, out var hit)) return;
            _car = hit.collider.GetComponentInParent<CarDents>();
            if (_car == null) return;
            _aimed = _car.Find(new Ray(aimCamera.transform.position, aimCamera.transform.forward), hit.point);
            if (_aimed != null && mouse.leftButton.wasPressedThisFrame && (_player == null || _player.InputEnabled)) Stick();
        }

        private void Stick()
        {
            _pulling = _aimed;
            _pullingCar = _car;
            _tension = 0f;
            _shift = Random.Range(-greenShift, greenShift);
            _vibration = 0f;
            _greenAt = _darkGreenAt = -1f;
            _vibrationTime = Random.value * 100f; // shakes differently on every pull
            _wasGreen = false;
            _message = null;
            if (_player != null) _player.InputEnabled = false; // the mouse pulls now, it doesn't look around
            if (_interactor != null) _interactor.enabled = false;  // no "Open Door" over the cup
            // a cup only holds on a clean panel, so it wipes its spot first
            var surface = _pulling.Panel.GetComponentInParent<CarSurface>();
            if (surface != null && surface.IsReady)
                surface.ApplyAt(_pulling.Panel.transform, _pulling.Position,
                    new SurfaceBrush { RadiusMeters = _pulling.Radius * 1.6f, DirtRemove = 100f, FoamRemove = 100f }, 1f);
            _audio.PlayOneShot(_stick);
        }

        private void Pull(Mouse mouse)
        {
            _tension -= mouse.delta.ReadValue().y / pixelsForFullTension;
            _tension = Mathf.Max(0f, _tension - pullBack * Time.deltaTime);

            // the closer to the green, the more the metal fights: slow swings with a quick tremble on top
            float near = 1f - Mathf.SmoothStep(0f, 1f, (Mathf.Abs(_tension - GreenCenter) - greenSize * 0.5f) / 0.18f);
            _vibrationTime += Time.deltaTime * vibrationSpeed;
            _vibration = near * vibration * (0.45f * Mathf.Sin(_vibrationTime * 7.3f) + 0.25f * Mathf.Sin(_vibrationTime * 11.9f)
                                             + 0.15f * Mathf.Sin(_vibrationTime * 41f));
            _pulling.Pull = Tension;

            float off = Mathf.Abs(Tension - GreenCenter);
            bool green = off <= greenSize * 0.5f;
            if (green && !_wasGreen) _audio.PlayOneShot(_tick);
            _wasGreen = green;
            if (green) _greenAt = Time.unscaledTime;
            else if (off <= greenSize * 0.5f + darkGreenSize) _darkGreenAt = Time.unscaledTime;
            _shake = Mathf.Max(near, Mathf.InverseLerp(GreenCenter, 1f, _tension));

            if (_tension >= 1f)
            {
                Say("Too hard! The cup slipped off", Bad);
                _audio.PlayOneShot(_slip);
                Detach();
                return;
            }
            if (mouse.leftButton.isPressed) return;

            // let go: what was on the screen a moment ago counts
            bool full = Time.unscaledTime - _greenAt <= Grace;
            if (!full && Time.unscaledTime - _darkGreenAt > Grace)
            {
                Say(Tension > GreenCenter ? "Too strong! Try again" : off < 0.2f ? "So close! A little more" : "Too weak! Pull harder", Info);
                _audio.PlayOneShot(_slip, 0.5f);
                Detach();
                return;
            }
            var car = _pullingCar;
            car.Pop(_pulling, full ? 1f : darkGreenAmount);
            _audio.PlayOneShot(_pop, _pulling.Fixed ? 1f : 0.5f);
            if (!_pulling.Fixed) Say("Good pull! The dent is smaller now, pull once more", Info);
            else Say(car.Left == 0 ? "All dents are gone. Good as new!" : $"Pop! Dent gone, {car.Left} left", Good);
            Detach();
        }

        private void Detach()
        {
            if (_pulling == null) return;
            _pulling.Pull = 0f;
            _pulling = null;
            _pullingCar = null;
            _tension = 0f;
            _vibration = 0f;
            _shake = 0f;
            if (_player != null) _player.InputEnabled = true;
            if (_interactor != null) _interactor.enabled = true;
        }

        private void Say(string text, Color color)
        {
            _message = text;
            _messageColor = color;
            _messageUntil = Time.time + 2.5f;
        }

        // after the camera moved: the cup sits on the dent and comes out with the metal, or goes back to the hand
        private void LateUpdate()
        {
            if (!IsEquipped) return;
            Vector3 position = _restPosition;
            Quaternion rotation = _restRotation;
            var parent = transform.parent;
            if (_pulling != null && parent != null)
            {
                Vector3 normal = _pulling.Normal;
                Vector3 up = Vector3.ProjectOnPlane(aimCamera.transform.up, normal);
                if (up.sqrMagnitude < 1e-4f) up = Vector3.ProjectOnPlane(aimCamera.transform.forward, normal);
                Vector3 world = _pulling.Position + normal * (0.004f + 0.035f * Tension) + Random.insideUnitSphere * (0.004f * _shake);
                position = parent.InverseTransformPoint(world);
                rotation = Quaternion.Inverse(parent.rotation) * Quaternion.LookRotation(-normal, up);
            }
            float t = 1f - Mathf.Exp(-22f * Time.deltaTime);
            transform.localPosition = Vector3.Lerp(transform.localPosition, position, t);
            transform.localRotation = Quaternion.Slerp(transform.localRotation, rotation, t);
        }

        // ------------------------------------------------------------------ HUD

        public override void DrawHud(Rect area) =>
            GUI.Label(area, "Dent puller:   [LMB hold] on a dent, pull the mouse towards you, let go in the bright green (dark green = only half)");

        public override void DrawCenterHud(float cx, float cy)
        {
            _text ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 16, fontStyle = FontStyle.Bold };
            if (_pulling != null) { DrawMeter(cx + 170f, cy - 120f); Line(cx, cy - 170f, "Pull the mouse towards you, let go in the bright green", Color.white); return; }
            if (_car != null) DrawMarkers();
            if (_message != null && Time.time < _messageUntil) Line(cx, cy - 90f, _message, _messageColor);
            else if (_aimed != null) Line(cx, cy - 90f, "Hold [LMB] to stick the cup on", Info);
            else if (_car != null && _car.Total > 0)
                Line(cx, cy - 90f, _car.Left == 0 ? "No dents left on this car" : _car.Left == 1 ? "1 dent left on this car" : $"{_car.Left} dents left on this car", _car.Left == 0 ? Good : Color.white);
        }

        private void Line(float cx, float y, string text, Color color)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(new Rect(cx - 299f, y + 1f, 600f, 26f), text, _text);
            GUI.color = color;
            GUI.Label(new Rect(cx - 300f, y, 600f, 26f), text, _text);
            GUI.color = old;
        }

        private void DrawMeter(float x, float y)
        {
            const float w = 26f, h = 240f;
            void Box(float from, float to, Color color, float grow = 0f)
            {
                GUI.color = color;
                GUI.DrawTexture(new Rect(x - grow, y + h * (1f - to), w + grow * 2f, h * (to - from)), Texture2D.whiteTexture);
            }
            var old = GUI.color;
            float c = GreenCenter;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(new Rect(x - 3f, y - 3f, w + 6f, h + 6f), Texture2D.whiteTexture);
            Box(0f, 1f, new Color(0.35f, 0.35f, 0.37f));
            float dark = greenSize * 0.5f + darkGreenSize;
            Box(c + dark, 1f, new Color(0.8f, 0.25f, 0.2f));
            Box(c - dark, c + dark, new Color(0.12f, 0.45f, 0.2f));
            Box(c - greenSize * 0.5f, c + greenSize * 0.5f, new Color(0.3f, 0.95f, 0.4f));
            float at = Tension;
            Box(at - 0.012f, at + 0.012f, Color.black, 9f);
            Box(at - 0.007f, at + 0.007f, Color.white, 8f);
            GUI.color = old;
        }

        /// <summary>A small orange mark on every dent left on this car; faint when it's on the other side.</summary>
        private void DrawMarkers()
        {
            var old = GUI.color;
            foreach (var d in _car.Dents)
            {
                if (d.Fixed || d == _aimed || d.Panel == null) continue;
                Vector3 p = d.Position, s = aimCamera.WorldToScreenPoint(p);
                if (s.z <= 0f) continue;
                float alpha = Vector3.Dot(d.Normal, aimCamera.transform.position - p) > 0f ? 1f : 0.35f;
                float x = s.x, y = Screen.height - s.y;
                GUI.color = new Color(0f, 0f, 0f, 0.6f * alpha);
                GUI.DrawTexture(new Rect(x - 5f, y - 5f, 10f, 10f), Texture2D.whiteTexture);
                GUI.color = new Color(1f, 0.55f, 0.15f, 0.95f * alpha);
                GUI.DrawTexture(new Rect(x - 3.5f, y - 3.5f, 7f, 7f), Texture2D.whiteTexture);
            }
            GUI.color = old;
        }
    }
}
