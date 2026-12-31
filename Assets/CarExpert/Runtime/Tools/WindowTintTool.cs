using CarExpert.Customization;
using CarExpert.Economy;
using CarExpert.Repair;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Window tint film. Aim at any window (windscreen included): hold LMB to apply the tint, hold RMB to peel it.
    /// R / Shift+R choose the darkness.
    /// </summary>
    public class WindowTintTool : PlayerTool
    {
        [SerializeField] private Camera aimCamera;
        [SerializeField] private float reach = 2.5f;
        [SerializeField] private Key nextLevelKey = Key.R;
        [Tooltip("Renderer of the film sheet model, shaded with the selected darkness.")]
        [SerializeField] private Renderer sheetRenderer;

        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private int _level = 2;
        private Renderer _glass;
        private CarFilms _films;
        private Renderer _working;
        private bool _peeling;
        private float _progress;
        private string _message;
        private bool _empty;
        private MaterialPropertyBlock _sheetBlock;

        public TintLevel Current => CarFilms.Tints[_level];

        public void SetSheet(Renderer r) => sheetRenderer = r;

        protected override void Awake()
        {
            base.Awake();
            if (aimCamera == null) aimCamera = GetComponentInParent<Camera>();
        }

        protected override void OnEquipChanged(bool equipped)
        {
            if (!equipped) StopWorking();
        }

        private void Update()
        {
            if (!IsEquipped) return;
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            bool locked = Cursor.lockState == CursorLockMode.Locked;

            if (kb != null && kb[nextLevelKey].wasPressedThisFrame)
            {
                int n = CarFilms.Tints.Length;
                _level = ((_level + (kb.shiftKey.isPressed ? -1 : 1)) % n + n) % n;
            }
            ShadeSheet();

            bool hasAim = PlayerAim.Raycast(aimCamera, transform.root, reach, _hits, out var aim);
            _glass = hasAim ? aim.collider.GetComponent<Renderer>() : null;
            _films = _glass != null ? CarFilms.For(_glass) : null;
            _message = null;
            _empty = false;
            if (_films != null && !_films.IsTintable(_glass)) _films = null;

            bool lmb = locked && mouse != null && mouse.leftButton.isPressed;
            bool rmb = locked && mouse != null && mouse.rightButton.isPressed;
            if (_working != null && (_working != _glass || (_peeling ? !rmb : !lmb))) StopWorking();
            if (_films == null) return;

            if (lmb && !rmb)
            {
                if (_films.HasTint(_glass) && _working != _glass)
                {
                    _message = "Already tinted. Hold [RMB] to peel it first.";
                    return;
                }
                if (!Supplies.Has(Supply.Tint, 1f)) { _empty = true; return; }
                _working = _glass;
                _peeling = false;
                _progress = _films.TintStep(_glass, _level, Time.deltaTime);
                if (_progress >= 1f) { _working = null; Supplies.Use(Supply.Tint, 1f); }
            }
            else if (rmb && !lmb)
            {
                if (!_films.IsTinted(_glass) && _working != _glass) return;
                _working = _glass;
                _peeling = true;
                _progress = _films.PeelTintStep(_glass, Time.deltaTime);
                if (_progress >= 1f) _working = null;
            }
        }

        private void StopWorking()
        {
            if (_working != null)
            {
                var films = CarFilms.For(_working);
                if (films != null)
                {
                    if (_peeling) films.CancelTintPeel(_working);
                    else films.CancelTint(_working);
                }
            }
            _working = null;
            _progress = 0f;
        }

        private void ShadeSheet()
        {
            if (sheetRenderer == null) return;
            _sheetBlock ??= new MaterialPropertyBlock();
            var c = Color.Lerp(new Color(0.05f, 0.05f, 0.06f), new Color(0.6f, 0.65f, 0.7f), Current.vlt);
            _sheetBlock.SetColor("_BaseColor", c);
            _sheetBlock.SetColor("_Color", c);
            sheetRenderer.SetPropertyBlock(_sheetBlock);
        }

        public override void DrawHud(Rect area)
        {
            GUI.Label(area, $"{Supplies.Left(Supply.Tint)}Tint: {Current.name}   [{nextLevelKey} / Shift+{nextLevelKey}] darkness   [LMB hold] tint window   [RMB hold] peel");
        }

        public override void DrawCenterHud(float cx, float cy)
        {
            if (_empty) Supplies.DrawEmpty(cx, cy, Supply.Tint);
            if (_message != null) { RustRepairSpot.DrawBar(cx, cy, _message, 0f, Color.gray); return; }
            if (_films == null || _glass == null) return;
            string label = CarFilms.PartLabel(_glass.name);
            if (_working == _glass && _progress > 0f && _progress < 1f)
                RustRepairSpot.DrawBar(cx, cy, _peeling ? $"{label}: peeling the tint" : $"{label}: applying {Current.name}", _progress,
                    _peeling ? new Color(0.9f, 0.5f, 0.3f) : new Color(0.4f, 0.8f, 1f));
            else if (_films.IsTinted(_glass))
                RustRepairSpot.DrawBar(cx, cy, $"{label}: tinted {CarFilms.Tints[_films.TintLevelOf(_glass)].name}", 1f, new Color(0.5f, 0.9f, 0.5f));
        }
    }
}
