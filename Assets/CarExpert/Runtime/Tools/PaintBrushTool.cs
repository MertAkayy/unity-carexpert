using CarExpert.Painting;
using CarExpert.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Paint brush for walls, used like the sander: hold LMB on a wall up close and move the mouse. The brush is
    /// pressed onto the wall and everything under it is painted at once, solid, so dragging it leaves a continuous
    /// band of wet paint as wide as the brush. Strokes side by side cover the wall.
    /// [C] opens the colour picker (Unity-style), mouse wheel changes the brush size.
    /// Only works on walls (see <see cref="PaintableWall"/>), and only while the brush is in hand.
    /// </summary>
    public class PaintBrushTool : PlayerTool
    {
        [SerializeField] private Camera aimCamera;
        [SerializeField] private float reach = 2f;
        [SerializeField] private Key colorKey = Key.C;
        [SerializeField] private Color color = new(0.2f, 0.45f, 0.8f);

        [Header("Brush")]
        [Tooltip("Width of the flat brush (and of its strokes) in metres.")]
        [SerializeField] private float width = 0.22f;
        [SerializeField] private float minWidth = 0.06f;
        [SerializeField] private float maxWidth = 0.5f;
        [Tooltip("Renderer of the bristles, shown in the selected colour. Its tip is what touches the wall.")]
        [SerializeField] private Renderer bristles;

        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private readonly ColorPickerPanel _picker = new();
        private FirstPersonController _player;
        private PaintableWall _lastWall;
        private Vector3 _lastPoint, _lastNormal;
        private int _stroke;
        private bool _hasLast;
        private bool _aimOnWall;
        private Transform _model;
        private Vector3 _restPos;
        private Quaternion _restRot;
        private float _contact;             // 0 = brush in hand, 1 = tip on the wall
        private Vector3 _contactPoint, _contactNormal;
        private MaterialPropertyBlock _block;
        private Vector3 _bristleScale, _ferruleScale;
        private Transform _ferrule;

        public Color CurrentColor => color;

        public void SetBristles(Renderer r)
        {
            bristles = r;
            FindModel();
        }

        private void FindModel()
        {
            if (bristles == null || bristles.transform.parent == null) return;
            _model = bristles.transform.parent;
            _restPos = _model.localPosition;
            _restRot = _model.localRotation;
            _bristleScale = bristles.transform.localScale;
            _ferrule = _model.Find("Ferrule");
            if (_ferrule != null) _ferruleScale = _ferrule.localScale;
        }

        /// <summary>The bristles (and their metal band) are as wide as the strokes the brush leaves.</summary>
        private void FitModelToWidth()
        {
            if (bristles == null || _bristleScale.x <= 0f) return;
            float k = width / _bristleScale.x;
            bristles.transform.localScale = new Vector3(width, _bristleScale.y, _bristleScale.z);
            if (_ferrule != null) _ferrule.localScale = new Vector3(_ferruleScale.x * k, _ferruleScale.y, _ferruleScale.z);
        }

        protected override void Awake()
        {
            base.Awake();
            if (aimCamera == null) aimCamera = GetComponentInParent<Camera>();
            _player = GetComponentInParent<FirstPersonController>();
            _picker.Changed += c => color = c;
            FindModel(); // tools built in code set the bristles after Awake (see SetBristles)
        }

        protected override void OnEquipChanged(bool equipped)
        {
            if (!equipped) ClosePicker();
            _hasLast = false;
        }

        private void Update()
        {
            ShadeBristles();
            if (!IsEquipped) return;
            var kb = Keyboard.current;
            var mouse = Mouse.current;

            // colour picker: [C] (not while typing in one of its fields) / Esc closes
            if (kb != null)
            {
                bool typing = _picker.IsOpen && GUIUtility.keyboardControl != 0;
                if (kb[colorKey].wasPressedThisFrame && !typing)
                {
                    if (_picker.IsOpen) ClosePicker(); else OpenPicker();
                }
                else if (_picker.IsOpen && kb.escapeKey.wasPressedThisFrame && !_picker.IsPicking) ClosePicker();
            }
            if (_picker.IsOpen) { _hasLast = false; return; }

            bool locked = Cursor.lockState == CursorLockMode.Locked;
            if (mouse != null && locked)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel > 0.01f) width = Mathf.Min(maxWidth, width * 1.12f);
                else if (wheel < -0.01f) width = Mathf.Max(minWidth, width / 1.12f);
            }

            bool hasAim = PlayerAim.Raycast(aimCamera, transform.root, reach, _hits, out var hit);
            var wall = hasAim ? PaintableWall.For(hit.collider, hit.normal) : null;
            _aimOnWall = wall != null;
            bool painting = locked && mouse != null && mouse.leftButton.isPressed && wall != null;

            if (!painting) { _hasLast = false; return; }

            _contactPoint = hit.point;
            _contactNormal = hit.normal;
            Paint(wall, hit.point, hit.normal);
        }

        /// <summary>
        /// The brush tip is pressed onto the wall and dragged: one continuous stroke from the last tip position to
        /// this one, pressed every few millimetres, so it's a solid band with no gaps however fast you move.
        /// </summary>
        private void Paint(PaintableWall wall, Vector3 point, Vector3 normal)
        {
            // only joined up along one flat face: never through the air between two faces (corners, pillars)
            bool continues = _hasLast && _lastWall == wall && Vector3.Dot(_lastNormal, normal) > 0.98f
                             && Mathf.Abs(Vector3.Dot(point - _lastPoint, normal)) < 0.015f
                             && (point - _lastPoint).sqrMagnitude < 0.6f * 0.6f;
            if (!continues)
            {
                // brush put on the wall: a new stroke
                _stroke = PaintableWall.BeginStroke();
                wall.Stroke(_stroke, point, normal, width, color);
            }
            else
            {
                Vector3 delta = point - _lastPoint;
                float dist = delta.magnitude;
                float spacing = Mathf.Max(0.004f, width * 0.1f);
                int steps = Mathf.Max(1, Mathf.CeilToInt(dist / spacing));
                for (int i = 1; i <= steps; i++)
                    wall.Stroke(_stroke, Vector3.Lerp(_lastPoint, point, i / (float)steps), normal, width, color);
            }
            _lastWall = wall;
            _lastPoint = point;
            _lastNormal = normal;
            _hasLast = true;
        }

        // ------------------------------------------------------------------ picker

        private bool _pickerActive; // input is handed to the picker (survives the panel closing itself)

        private void OpenPicker()
        {
            _pickerActive = true;
            _picker.Open(color, this);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (_player != null) _player.InputEnabled = false;
            PlayerToolbelt.InputBlocked = true;
        }

        private void ClosePicker()
        {
            if (!_pickerActive) return;
            _pickerActive = false;
            if (_picker.IsOpen) _picker.Close();
            GUIUtility.keyboardControl = 0;
            if (_player != null) _player.InputEnabled = true;
            PlayerToolbelt.InputBlocked = false;
            if (IsEquipped)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void OnDisable() => ClosePicker();

        private void OnGUI()
        {
            if (_pickerActive && !_picker.IsOpen) { ClosePicker(); return; }
            if (!IsEquipped || !_picker.IsOpen) return;
            _picker.Draw();
            if (!_picker.IsOpen) ClosePicker(); // closed with its × button
        }

        // ------------------------------------------------------------------ visuals / HUD

        private void ShadeBristles()
        {
            if (bristles == null) return;
            _block ??= new MaterialPropertyBlock();
            _block.SetColor("_BaseColor", color);
            _block.SetColor("_Color", color);
            bristles.SetPropertyBlock(_block);
        }

        /// <summary>While painting, the brush is pressed onto the wall: its bristle tip sits exactly where the paint goes.</summary>
        private void LateUpdate()
        {
            if (_model == null) return;
            FitModelToWidth();
            bool touching = IsEquipped && _hasLast && !_picker.IsOpen;
            _contact = Mathf.MoveTowards(_contact, touching ? 1f : 0f, Time.deltaTime * 10f);
            var parent = _model.parent;
            Vector3 restPos = parent.TransformPoint(_restPos);
            Quaternion restRot = parent.rotation * _restRot;
            if (_contact <= 0f) { _model.SetPositionAndRotation(restPos, restRot); return; }

            // bristle tip (model space): the far end of the bristles along their length
            var bt = bristles.transform;
            Vector3 tipLocal = bt.localPosition + bt.localRotation * new Vector3(0f, 0.5f * bt.localScale.y, 0f);
            Vector3 tipDirLocal = bt.localRotation * Vector3.up;
            // held like a real brush: bristles pressed into the wall, handle tilted down towards you
            Vector3 into = (-_contactNormal + Vector3.up * 0.3f).normalized;
            Quaternion rot = Quaternion.FromToRotation(restRot * tipDirLocal, into) * restRot;
            Vector3 pos = _contactPoint + _contactNormal * 0.004f - rot * tipLocal;
            float k = Mathf.SmoothStep(0f, 1f, _contact);
            _model.SetPositionAndRotation(Vector3.Lerp(restPos, pos, k), Quaternion.Slerp(restRot, rot, k));
        }

        public override void DrawHud(Rect area)
        {
            var prev = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, 1f);
            GUI.DrawTexture(new Rect(area.x, area.y + 4f, 16f, 16f), Texture2D.whiteTexture);
            GUI.color = prev;
            GUI.Label(new Rect(area.x + 22f, area.y, area.width - 22f, area.height),
                $"Brush #{ColorUtility.ToHtmlStringRGB(color)}   Size: {width * 100f:F0} cm   [{colorKey}] colour   [wheel] size   [LMB hold] brush on wall");
        }

        public override void DrawCenterHud(float cx, float cy)
        {
            if (!_aimOnWall) return;
            var prev = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, 0.9f);
            GUI.DrawTexture(new Rect(cx - 3f, cy + 10f, 6f, 6f), Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
