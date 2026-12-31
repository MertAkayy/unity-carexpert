using CarExpert.Customization;
using CarExpert.Economy;
using CarExpert.Repair;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Vinyl wrap roll. Aim at a body panel: hold LMB to lay the film (it spreads from where you aim),
    /// hold RMB to peel it off again. R / Shift+R choose the film. Fresh film has air bubbles: use the heat gun.
    /// </summary>
    public class VinylWrapTool : PlayerTool
    {
        [SerializeField] private Camera aimCamera;
        [SerializeField] private float reach = 2.5f;
        [SerializeField] private Key nextFilmKey = Key.R;
        [Tooltip("Renderer of the roll model, tinted with the selected film.")]
        [SerializeField] private Renderer rollRenderer;

        private readonly RaycastHit[] _hits = new RaycastHit[8];
        private int _film;
        private bool _hasAim;
        private RaycastHit _aim;
        private Vector3 _aimPoint;
        private bool _onShell;
        private Renderer _panel;
        private CarFilms _films;
        private Renderer _working;      // panel being wrapped / peeled this hold
        private bool _peeling;
        private float _progress;
        private string _message;
        private bool _empty;
        private MaterialPropertyBlock _rollBlock;

        public VinylFilm Current => CarFilms.Films[_film];

        public void SetRoll(Renderer r) => rollRenderer = r;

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

            if (kb != null && kb[nextFilmKey].wasPressedThisFrame)
            {
                int n = CarFilms.Films.Length;
                _film = ((_film + (kb.shiftKey.isPressed ? -1 : 1)) % n + n) % n;
            }
            TintRoll();

            _hasAim = PlayerAim.Raycast(aimCamera, transform.root, reach, _hits, out _aim);
            _panel = _hasAim ? _aim.collider.GetComponent<Renderer>() : null;
            _aimPoint = _hasAim ? _aim.point : default;
            _onShell = false;
            // body parts without an active collider (pillars, roof rails...) are hit against their mesh
            if (aimCamera != null && CarFilms.RaycastShells(new Ray(aimCamera.transform.position, aimCamera.transform.forward),
                    _hasAim ? _aim.distance : reach, out var shell, out var shellPoint, out _))
            {
                _panel = shell;
                _aimPoint = shellPoint;
                _onShell = true;
            }
            _films = _panel != null ? CarFilms.For(_panel) : null;
            if (_films != null && !_films.IsWrappable(_panel)) { _films = null; }

            bool lmb = locked && mouse != null && mouse.leftButton.isPressed;
            bool rmb = locked && mouse != null && mouse.rightButton.isPressed;
            _message = null;
            _empty = false;

            // switching panel or letting go ends the current job
            if (_working != null && (_working != _panel || (_peeling ? !rmb : !lmb))) StopWorking();

            if (_films == null) return;

            if (lmb && !rmb)
            {
                if (_films.HasWrap(_panel) && _working != _panel)
                {
                    _message = "Already wrapped. Hold [RMB] to peel it first.";
                    return;
                }
                if (!_onShell && RustRepairSpot.Find(_aim) is { CurrentStage: not RustRepairSpot.Stage.Repaired })
                {
                    _message = "Repair the rust before wrapping this panel.";
                    return;
                }
                if (!Supplies.Has(Supply.Vinyl, 1f)) { _empty = true; return; }
                _working = _panel;
                _peeling = false;
                _progress = _films.WrapStep(_panel, _film, _aimPoint, Time.deltaTime);
                if (_progress >= 1f) { _working = null; Supplies.Use(Supply.Vinyl, 1f); } // done: keep it
            }
            else if (rmb && !lmb)
            {
                if (!_films.IsWrapped(_panel) && _working != _panel) return;
                _working = _panel;
                _peeling = true;
                _progress = _films.PeelStep(_panel, _aimPoint, Time.deltaTime);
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
                    if (_peeling) films.CancelPeel(_working);
                    else films.CancelWrap(_working);
                }
            }
            _working = null;
            _progress = 0f;
        }

        private void TintRoll()
        {
            if (rollRenderer == null) return;
            _rollBlock ??= new MaterialPropertyBlock();
            _rollBlock.SetColor("_BaseColor", Current.color);
            _rollBlock.SetColor("_Color", Current.color);
            rollRenderer.SetPropertyBlock(_rollBlock);
        }

        public override void DrawHud(Rect area)
        {
            var prev = GUI.color;
            GUI.color = Current.color;
            GUI.DrawTexture(new Rect(area.x, area.y + 4f, 16f, 16f), Texture2D.whiteTexture);
            GUI.color = prev;
            GUI.Label(new Rect(area.x + 22f, area.y, area.width - 22f, area.height),
                $"{Supplies.Left(Supply.Vinyl)}Film: {Current.name} ({_film + 1}/{CarFilms.Films.Length})   [{nextFilmKey} / Shift+{nextFilmKey}] film   [LMB hold] wrap panel   [RMB hold] peel");
        }

        public override void DrawCenterHud(float cx, float cy)
        {
            if (_films == null || _panel == null) return;
            if (_empty) Supplies.DrawEmpty(cx, cy, Supply.Vinyl);
            string panel = CarFilms.PartLabel(_panel.name);
            if (_working == _panel && _progress > 0f && _progress < 1f)
            {
                RustRepairSpot.DrawBar(cx, cy, _peeling ? $"{panel}: peeling the film" : $"{panel}: laying {Current.name}", _progress,
                    _peeling ? new Color(0.9f, 0.5f, 0.3f) : new Color(0.4f, 0.8f, 1f));
                return;
            }
            if (_message != null) { RustRepairSpot.DrawBar(cx, cy, _message, 0f, Color.gray); return; }
            if (_films.IsWrapped(_panel))
            {
                int left = _films.BubblesLeft(_panel), total = Mathf.Max(1, _films.BubblesTotal(_panel));
                string film = CarFilms.Films[Mathf.Max(0, _films.WrapFilm(_panel))].name;
                RustRepairSpot.DrawBar(cx, cy, left > 0 ? $"{panel}: {film}, {left} air bubbles (heat gun)" : $"{panel}: {film}, finished",
                    1f - left / (float)total, new Color(0.5f, 0.9f, 0.5f));
            }
        }
    }
}
