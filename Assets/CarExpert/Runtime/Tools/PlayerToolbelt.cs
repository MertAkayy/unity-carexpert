using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Switches between hand-held tools with the number keys: 1 = hands (nothing), 2, 3... = tools
    /// in hierarchy order. Put it on the player; tools are found among its children.
    /// </summary>
    public class PlayerToolbelt : MonoBehaviour
    {
        [SerializeField] private bool showHud = true;

        private static readonly Key[] SlotKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };

        private readonly List<PlayerTool> _tools = new();
        private int _current = -1; // -1 = hands

        public PlayerTool Current => _current >= 0 ? _tools[_current] : null;

        /// <summary>While true the number keys don't switch tools (e.g. a tool's window has keyboard focus).</summary>
        public static bool InputBlocked { get; set; }

        private void Awake() => Refresh();

        /// <summary>Re-collects the tools (e.g. after tools were added at runtime). Back to hands.</summary>
        public void Refresh()
        {
            if (_current >= 0 && _current < _tools.Count) _tools[_current].SetEquipped(false);
            _current = -1;
            GetComponentsInChildren(true, _tools);
            foreach (var t in _tools) t.SetEquipped(false);
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || InputBlocked) return;

            for (int slot = 0; slot < SlotKeys.Length && slot <= _tools.Count; slot++)
            {
                if (!keyboard[SlotKeys[slot]].wasPressedThisFrame) continue;
                Equip(slot - 1);
                break;
            }
        }

        /// <summary>-1 = hands, 0.. = tool index.</summary>
        public void Equip(int index)
        {
            if (index >= _tools.Count) return;
            if (_current >= 0) _tools[_current].SetEquipped(false);
            _current = index;
            if (_current >= 0) _tools[_current].SetEquipped(true);
        }

        private void OnGUI()
        {
            if (!showHud || Cursor.lockState != CursorLockMode.Locked) return;

            const float slotW = 120f, slotH = 24f;
            int slots = _tools.Count + 1;
            float x = (Screen.width - slots * slotW) * 0.5f;
            float y = Screen.height - slotH - 10f;

            var prev = GUI.color;
            for (int i = 0; i < slots; i++)
            {
                string label = i == 0 ? "Hands" : _tools[i - 1].DisplayName;
                bool active = i - 1 == _current;
                GUI.color = active ? new Color(1f, 0.85f, 0.3f) : new Color(1f, 1f, 1f, 0.6f);
                GUI.Label(new Rect(x + i * slotW, y, slotW, slotH), $"[{i + 1}] {label}");
            }
            GUI.color = prev;

            if (Current != null)
            {
                Current.DrawHud(new Rect(x, y - slotH - 2f, slots * slotW, slotH));
                Current.DrawCenterHud(Screen.width * 0.5f, Screen.height * 0.5f);
            }
        }
    }
}
