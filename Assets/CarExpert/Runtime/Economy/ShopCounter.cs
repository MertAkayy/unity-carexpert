using System.Collections.Generic;
using CarExpert.Core;
using CarExpert.Hud;
using CarExpert.Player;
using CarExpert.Town;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Economy
{
    /// <summary>
    /// The cashier sells supplies to the player: look at them, press E, and a small list opens (click, or the number keys).
    /// A <see cref="Shop"/> puts it on its cashier when the scene has a <see cref="Wallet"/>.
    /// </summary>
    public class ShopCounter : Interactable
    {
        private static readonly List<ShopCounter> All = new();
        private static readonly Key[] Numbers = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6 };

        private readonly PanelFocus _focus = new();
        private Shop _shop;
        private Supply[] _goods = new Supply[0];
        private Transform _player;
        private GUIStyle _head, _name, _small, _price, _button;
        private float _refusedAt = -10f, _boughtAt = -10f;
        private int _last = -1;

        public IReadOnlyList<Supply> Goods => _goods;
        public bool IsOpen => _focus.IsOpen;

        /// <summary>Name of a shop that sells this, or null.</summary>
        public static string WhoSells(Supply s)
        {
            foreach (var c in All) if (System.Array.IndexOf(c._goods, s) >= 0) return c.DisplayName;
            return null;
        }

        public void Setup(Shop shop, Supply[] goods)
        {
            _shop = shop;
            _goods = goods;
            DisplayName = shop.name;
        }

        public override string GetPrompt() => $"Buy supplies at {DisplayName}";
        public override bool CanInteract => base.CanInteract && Wallet.Current != null && !IsOpen;

        public override void Interact(PlayerInteractor interactor)
        {
            _player = interactor.transform;
            _last = -1;
            _focus.Open();
        }

        private void OnEnable() => All.Add(this);

        protected override void OnDisable()
        {
            base.OnDisable();
            All.Remove(this);
            _focus.Drop();
        }

        private void Update()
        {
            if (!IsOpen) return;
            var k = Keyboard.current;
            if (Wallet.Current == null || _player == null || (_player.position - transform.position).sqrMagnitude > 36f) { _focus.Close(); return; }
            if (k == null || Time.frameCount == _focus.OpenedFrame) return;
            if (k.escapeKey.wasPressedThisFrame || k.eKey.wasPressedThisFrame) { _focus.Close(); return; }
            for (int i = 0; i < _goods.Length && i < Numbers.Length; i++)
                if (k[Numbers[i]].wasPressedThisFrame) Buy(i);
        }

        private void LateUpdate() => _focus.LateTick();

        /// <summary>One pack of the shop's goods number <paramref name="i"/>.</summary>
        public bool Buy(int i)
        {
            _last = i;
            if (Wallet.Current == null || !Wallet.Current.Buy(_goods[i])) { _refusedAt = Time.unscaledTime; return false; }
            _boughtAt = Time.unscaledTime;
            if (_shop != null) _shop.Beep(false);
            return true;
        }

        private void OnGUI()
        {
            var wallet = Wallet.Current;
            if (!IsOpen || wallet == null) return;
            GUI.depth = -10;
            _head ??= PanelLook.Style(22, FontStyle.Bold, TextAnchor.MiddleLeft);
            _name ??= PanelLook.Style(17, FontStyle.Bold, TextAnchor.MiddleLeft);
            _small ??= PanelLook.Style(13, FontStyle.Normal, TextAnchor.MiddleLeft);
            _price ??= PanelLook.Style(18, FontStyle.Bold, TextAnchor.MiddleRight);
            _button ??= PanelLook.Style(15, FontStyle.Bold, TextAnchor.MiddleCenter);

            float scale = PanelLook.Scale;
            var before = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            const float width = 540f, row = 58f;
            float height = 74f + _goods.Length * row + 58f;
            var r = new Rect((Screen.width / scale - width) * 0.5f, (Screen.height / scale - height) * 0.5f, width, height);
            PanelLook.Box(r, PanelLook.Panel, 14f);
            PanelLook.Text(new Rect(r.x + 24f, r.y + 14f, 330f, 40f), DisplayName, _head, Color.white);
            float refused = Mathf.Clamp01(1f - (Time.unscaledTime - _refusedAt) / 1f);
            PanelLook.Text(new Rect(r.xMax - 184f, r.y + 14f, 160f, 40f), $"${wallet.Money}", _price, Color.Lerp(PanelLook.Good, PanelLook.Bad, refused));

            float y = r.y + 64f;
            for (int i = 0; i < _goods.Length; i++, y += row)
            {
                var info = Supplies.Of(_goods[i]);
                float glow = _last == i ? Mathf.Clamp01(1f - (Time.unscaledTime - _boughtAt) / 0.7f) : 0f;
                PanelLook.Box(new Rect(r.x + 14f, y, width - 28f, row - 6f), Color.Lerp(new Color(1f, 1f, 1f, 0.05f), new Color(0.47f, 0.87f, 0.5f, 0.4f), glow), 8f);
                PanelLook.Text(new Rect(r.x + 28f, y + 4f, 260f, 24f), info.Name, _name, Color.white);
                PanelLook.Text(new Rect(r.x + 28f, y + 27f, 300f, 20f), $"1 {info.Pack} = {info.Lasts}.  You have {wallet.Packs(_goods[i]):0.0}", _small, PanelLook.Soft);
                bool enough = wallet.Money >= info.Price;
                PanelLook.Text(new Rect(r.xMax - 206f, y, 60f, row - 6f), $"${info.Price}", _price, enough ? Color.white : PanelLook.Bad);
                if (PanelLook.Button(new Rect(r.xMax - 130f, y + 9f, 104f, row - 24f), $"[{i + 1}]  Buy", _button, PanelLook.Accent, enough)) Buy(i);
            }
            if (PanelLook.Button(new Rect(r.xMax - 130f, r.yMax - 48f, 104f, 34f), "[E]  Close", _button, Color.white)) _focus.Close();
            GUI.matrix = before;
        }
    }
}
