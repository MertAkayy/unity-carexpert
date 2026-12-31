using System.Collections.Generic;
using CarExpert.Economy;
using CarExpert.Painting;
using CarExpert.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Paint roller for walls: hold LMB on a wall up close and move the mouse. The roller is pressed flat onto the
    /// wall and rolls along it; everything under it is painted at once with thick, wet paint, so rolling it leaves a
    /// continuous band as wide as the roller, with blobby edges and the roller's stipple texture.
    /// Putting the roller on the wall (and rolling fast) splashes: drops fly off and land as round splats around it.
    /// Lifting it off leaves a few drips running down from the bottom edge of the stroke.
    /// [C] opens the colour picker (Unity-style), mouse wheel changes the roller size.
    /// Only works on walls (see <see cref="PaintableWall"/>), and only while the roller is in hand.
    /// (The class keeps its old name so existing references keep working.)
    /// </summary>
    public class PaintBrushTool : PlayerTool
    {
        [SerializeField] private Camera aimCamera;
        [SerializeField] private float reach = 2f;
        [SerializeField] private Key colorKey = Key.C;
        [SerializeField] private Color color = new(0.2f, 0.45f, 0.8f);

        [Header("Roller")]
        [Tooltip("Length of the roller (and width of its strokes) in metres.")]
        [SerializeField] private float width = 0.23f;
        [SerializeField] private float minWidth = 0.1f;
        [SerializeField] private float maxWidth = 0.45f;
        [Tooltip("Renderer of the roller sleeve (a cylinder lying along the model's X axis), shown in the selected colour.")]
        [SerializeField] private Renderer sleeve;

        [Header("Splashes")]
        [Tooltip("Drops thrown off when the roller is put on the wall (min / max).")]
        [SerializeField] private Vector2Int dropsOnContact = new(3, 8);
        [Tooltip("Rolling faster than this (m/s) throws drops too.")]
        [SerializeField] private float splashSpeed = 0.9f;
        [Tooltip("Drop radius in metres (min / max); they land as splats this big.")]
        [SerializeField] private Vector2 dropRadius = new(0.008f, 0.022f);

        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private readonly ColorPickerPanel _picker = new();
        private FirstPersonController _player;
        private PaintableWall _lastWall;
        private Vector3 _lastPoint, _lastNormal;
        private int _stroke;
        private bool _hasLast;
        private bool _aimOnWall;
        private Transform _model, _frame;
        private Vector3 _restPos;
        private Quaternion _restRot;
        private float _contact;             // 0 = roller in hand, 1 = on the wall
        private Vector3 _contactPoint, _contactNormal;
        private MaterialPropertyBlock _block;
        private Vector3 _sleeveScale;
        private Quaternion _sleeveRot;
        private float _spin;                // degrees the sleeve has turned

        public Color CurrentColor => color;

        public void SetSleeve(Renderer r)
        {
            sleeve = r;
            FindModel();
        }

        private void FindModel()
        {
            if (sleeve == null || sleeve.transform.parent == null) return;
            _model = sleeve.transform.parent;
            _restPos = _model.localPosition;
            _restRot = _model.localRotation;
            _sleeveScale = sleeve.transform.localScale;
            _sleeveRot = sleeve.transform.localRotation;
            _frame = _model.Find("Frame");
        }

        private float SleeveRadius => sleeve != null ? sleeve.transform.localScale.x * 0.5f : 0.03f;

        /// <summary>The sleeve is as long as the strokes the roller leaves; the frame sits at its end.</summary>
        private void FitModelToWidth()
        {
            if (sleeve == null || _sleeveScale.x <= 0f) return;
            sleeve.transform.localScale = new Vector3(_sleeveScale.x, width * 0.5f, _sleeveScale.z); // cylinder: 2 units long
            sleeve.transform.localRotation = _sleeveRot * Quaternion.AngleAxis(_spin, Vector3.up);
            if (_frame != null)
            {
                var fp = _frame.localPosition;
                _frame.localPosition = new Vector3(sleeve.transform.localPosition.x + width * 0.5f, fp.y, fp.z);
            }
        }

        protected override void Awake()
        {
            base.Awake();
            if (aimCamera == null) aimCamera = GetComponentInParent<Camera>();
            _player = GetComponentInParent<FirstPersonController>();
            _picker.Changed += c => color = c;
            FindModel(); // tools built in code set the sleeve after Awake (see SetSleeve)
        }

        protected override void OnEquipChanged(bool equipped)
        {
            if (!equipped) ClosePicker();
            Lift();
        }

        private void Update()
        {
            ShadeSleeve();
            RunDrops(Time.deltaTime);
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
            if (_picker.IsOpen) { Lift(); return; }

            bool locked = Cursor.lockState == CursorLockMode.Locked;
            if (mouse != null && locked)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel > 0.01f) width = Mathf.Min(maxWidth, width * 1.12f);
                else if (wheel < -0.01f) width = Mathf.Max(minWidth, width / 1.12f);
            }

            bool hasAim = PlayerAim.Raycast(aimCamera, transform.root, reach, _hits, out var hit);
            var wall = hasAim ? PaintableWall.For(hit.collider, hit.point, hit.normal) : null;
            _wallDirty = wall != null && Cleanup.AbandonedGarage.IsDirty(hit); // paint doesn't stick to dirt
            if (_wallDirty) wall = null;
            _aimOnWall = wall != null;
            bool painting = locked && mouse != null && mouse.leftButton.isPressed && wall != null && Supplies.Has(Supply.WallPaint);

            if (!painting) { Lift(); return; }

            _contactPoint = hit.point;
            _contactNormal = hit.normal;
            Paint(wall, hit.collider, hit.point, hit.normal);
        }

        /// <summary>The roller comes off the wall: the stroke ends (and may leave drips).</summary>
        private void Lift()
        {
            if (_hasLast && _lastWall != null) _lastWall.EndStroke(_stroke);
            _hasLast = false;
        }

        /// <summary>
        /// The roller is pressed onto the wall and rolled: one continuous stroke from the last position to this one,
        /// pressed every couple of centimetres, so it's a solid band with no gaps however fast you move.
        /// </summary>
        private void Paint(PaintableWall wall, Collider wallCollider, Vector3 point, Vector3 normal)
        {
            // only joined up along one flat face: never through the air between two faces (corners, pillars)
            bool continues = _hasLast && _lastWall == wall && Vector3.Dot(_lastNormal, normal) > 0.98f
                             && Mathf.Abs(Vector3.Dot(point - _lastPoint, normal)) < 0.015f
                             && (point - _lastPoint).sqrMagnitude < 0.6f * 0.6f;
            if (!continues)
            {
                // roller put on the wall: a new stroke, and a splash
                Lift();
                _stroke = PaintableWall.BeginStroke();
                wall.Stroke(_stroke, point, normal, width, color);
                Supplies.Use(Supply.WallPaint, width * width * 0.28f);
                Splash(wall, wallCollider, point, normal, Random.Range(dropsOnContact.x, dropsOnContact.y + 1), 1f);
            }
            else
            {
                Vector3 delta = point - _lastPoint;
                float dist = delta.magnitude;
                Supplies.Use(Supply.WallPaint, dist * width);
                float spacing = Mathf.Max(0.004f, width * 0.08f);
                int steps = Mathf.Max(1, Mathf.CeilToInt(dist / spacing));
                for (int i = 1; i <= steps; i++)
                    wall.Stroke(_stroke, Vector3.Lerp(_lastPoint, point, i / (float)steps), normal, width, color);

                // the sleeve turns as it rolls (up/down the wall)
                Vector3 up = WallUp(normal);
                _spin += Vector3.Dot(delta, up) / Mathf.Max(0.005f, SleeveRadius) * Mathf.Rad2Deg;

                // rolling fast flings paint off the sleeve
                float speed = dist / Mathf.Max(1e-4f, Time.deltaTime);
                if (speed > splashSpeed && Random.value < (speed - splashSpeed) * Time.deltaTime * 3f)
                    Splash(wall, wallCollider, point, normal, Random.Range(1, 3), 0.7f);
            }
            _lastWall = wall;
            _lastPoint = point;
            _lastNormal = normal;
            _hasLast = true;
        }

        private static Vector3 WallUp(Vector3 normal)
        {
            var up = Vector3.ProjectOnPlane(Vector3.up, normal);
            if (up.sqrMagnitude < 1e-4f) up = Vector3.ProjectOnPlane(Vector3.forward, normal);
            return up.normalized;
        }

        // ------------------------------------------------------------------ splashes

        private sealed class Drop
        {
            public Transform T;
            public Vector3 Velocity;
            public float Life, Radius;
            public PaintableWall Wall;
            public Collider WallCollider;
            public Vector3 Normal, PlanePoint;
            public Color Color;
        }

        private readonly List<Drop> _drops = new();
        private readonly Stack<Transform> _dropPool = new();
        private static Material _dropMaterial;
        private MaterialPropertyBlock _dropBlock;

        /// <summary>Drops of paint fly off the roller and land on the wall around it as round splats.</summary>
        private void Splash(PaintableWall wall, Collider wallCollider, Vector3 point, Vector3 normal, int count, float strength)
        {
            Vector3 up = WallUp(normal), right = Vector3.Cross(normal, up).normalized;
            for (int k = 0; k < count; k++)
            {
                // flung out sideways and up / down along the wall, a little away from it
                float ang = Random.Range(0f, Mathf.PI * 2f);
                Vector3 dir = right * Mathf.Cos(ang) + up * Mathf.Sin(ang) * 1.2f;
                var d = new Drop
                {
                    Velocity = (dir.normalized * Random.Range(0.5f, 1.6f) + normal * Random.Range(0.2f, 0.6f)) * strength,
                    Life = Random.Range(0.08f, 0.22f),
                    Radius = Random.Range(dropRadius.x, dropRadius.y),
                    Wall = wall, WallCollider = wallCollider, Normal = normal, PlanePoint = point, Color = color,
                };
                d.T = TakeDrop();
                d.T.position = point + normal * (SleeveRadius * 2f) + right * Random.Range(-0.4f, 0.4f) * width;
                d.T.localScale = Vector3.one * d.Radius * 1.4f;
                _dropBlock ??= new MaterialPropertyBlock();
                _dropBlock.SetColor("_BaseColor", color);
                _dropBlock.SetColor("_Color", color);
                d.T.GetComponent<Renderer>().SetPropertyBlock(_dropBlock);
                _drops.Add(d);
            }
        }

        private void RunDrops(float dt)
        {
            for (int k = _drops.Count - 1; k >= 0; k--)
            {
                var d = _drops[k];
                d.Velocity += Physics.gravity * dt;
                d.T.position += d.Velocity * dt;
                // stretched along its flight, like a flying blob of paint
                if (d.Velocity.sqrMagnitude > 1e-4f)
                {
                    d.T.rotation = Quaternion.LookRotation(d.Velocity);
                    d.T.localScale = new Vector3(d.Radius * 1.3f, d.Radius * 1.3f, d.Radius * Mathf.Lerp(1.4f, 2.6f, Mathf.Clamp01(d.Velocity.magnitude / 3f)));
                }
                d.Life -= dt;
                if (d.Life > 0f) continue;

                // lands on the wall where it was flying over
                if (d.Wall != null && d.WallCollider != null)
                {
                    Vector3 p = d.T.position - d.Normal * Vector3.Dot(d.T.position - d.PlanePoint, d.Normal);
                    if (d.WallCollider.Raycast(new Ray(p + d.Normal * 0.05f, -d.Normal), out var hit, 0.1f))
                        d.Wall.Splat(hit.point, hit.normal, d.Radius, d.Color);
                }
                GiveBackDrop(d.T);
                _drops.RemoveAt(k);
            }
        }

        private Transform TakeDrop()
        {
            while (_dropPool.Count > 0)
            {
                var t = _dropPool.Pop();
                if (t == null) continue;
                t.gameObject.SetActive(true);
                return t;
            }
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Paint Drop";
            Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (_dropMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                _dropMaterial = new Material(shader) { name = "Paint Drop (Runtime)" };
                if (_dropMaterial.HasProperty("_Smoothness")) _dropMaterial.SetFloat("_Smoothness", 0.85f);
            }
            r.sharedMaterial = _dropMaterial;
            return go.transform;
        }

        private void GiveBackDrop(Transform t)
        {
            if (t == null) return;
            t.gameObject.SetActive(false);
            _dropPool.Push(t);
        }

        private void OnDestroy()
        {
            foreach (var d in _drops) if (d.T != null) Destroy(d.T.gameObject);
            foreach (var t in _dropPool) if (t != null) Destroy(t.gameObject);
            _drops.Clear();
            _dropPool.Clear();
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

        private void OnDisable()
        {
            ClosePicker();
            Lift();
        }

        private void OnGUI()
        {
            if (_pickerActive && !_picker.IsOpen) { ClosePicker(); return; }
            if (!IsEquipped || !_picker.IsOpen) return;
            _picker.Draw();
            if (!_picker.IsOpen) ClosePicker(); // closed with its × button
        }

        // ------------------------------------------------------------------ visuals / HUD

        private void ShadeSleeve()
        {
            if (sleeve == null) return;
            _block ??= new MaterialPropertyBlock();
            _block.SetColor("_BaseColor", color);
            _block.SetColor("_Color", color);
            sleeve.SetPropertyBlock(_block);
        }

        /// <summary>
        /// While painting, the roller is pressed flat onto the wall: the sleeve lies across the wall touching it where
        /// the paint goes, the handle hangs down and comes back towards you.
        /// </summary>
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

            // model axes: X along the sleeve, -Y down the handle, +Z into the wall
            Quaternion rot = Quaternion.LookRotation(-_contactNormal, WallUp(_contactNormal)) * Quaternion.Euler(35f, 0f, 0f);
            Vector3 sleeveCentre = sleeve.transform.localPosition;
            Vector3 pos = _contactPoint + _contactNormal * (SleeveRadius + 0.002f) - rot * sleeveCentre;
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
                $"{Supplies.Left(Supply.WallPaint)}Roller #{ColorUtility.ToHtmlStringRGB(color)}   Size: {width * 100f:F0} cm   [{colorKey}] colour   [wheel] size   [LMB hold] roll on wall");
        }

        private bool _wallDirty;
        private GUIStyle _hint;

        public override void DrawCenterHud(float cx, float cy)
        {
            if (!Supplies.Has(Supply.WallPaint)) Supplies.DrawEmpty(cx, cy, Supply.WallPaint);
            if (_wallDirty)
            {
                _hint ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };
                GUI.Label(new Rect(cx - 300f, cy + 30f, 600f, 30f), "Too dirty to paint: wash the wall first", _hint);
            }
            if (!_aimOnWall) return;
            var prev = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, 0.9f);
            GUI.DrawTexture(new Rect(cx - 3f, cy + 10f, 6f, 6f), Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
