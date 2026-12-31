using CarExpert.Player;
using CarExpert.Tools;
using UnityEngine;

namespace CarExpert.Hud
{
    /// <summary>
    /// A window with buttons needs the mouse: frees the cursor and stops the player, and gives both back when it closes.
    /// </summary>
    public sealed class PanelFocus
    {
        private FirstPersonController _player;
        private int _giveBack;

        public bool IsOpen { get; private set; }
        public int OpenedFrame { get; private set; }

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            OpenedFrame = Time.frameCount;
            _giveBack = 0;
            _player = Object.FindFirstObjectByType<FirstPersonController>();
            if (_player != null) _player.InputEnabled = false;
            PlayerToolbelt.InputBlocked = true;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            _giveBack = 2;
        }

        /// <summary>Call in LateUpdate: Escape also frees the cursor (in the player's Update), so the last word is here.</summary>
        public void LateTick()
        {
            if (IsOpen) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; return; }
            if (_giveBack == 0) return;
            _giveBack--;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (_giveBack == 0) Release();
        }

        /// <summary>The window's object goes away: don't leave the player frozen.</summary>
        public void Drop()
        {
            if (!IsOpen && _giveBack == 0) return;
            IsOpen = false;
            _giveBack = 0;
            Release();
        }

        private void Release()
        {
            if (_player != null) _player.InputEnabled = true;
            PlayerToolbelt.InputBlocked = false;
        }
    }

    /// <summary>The look of the windows and widgets, drawn with OnGUI.</summary>
    public static class PanelLook
    {
        public static readonly Color Panel = new(0.06f, 0.075f, 0.1f, 0.94f), Soft = new(1f, 1f, 1f, 0.62f), Line = new(1f, 1f, 1f, 0.12f);
        public static readonly Color Accent = new(1f, 0.72f, 0.25f), Good = new(0.47f, 0.87f, 0.5f), Bad = new(1f, 0.5f, 0.42f);

        public static float Scale => Mathf.Max(0.5f, Screen.height / 1080f) * 1.15f;

        public static void Box(Rect r, Color c, float round) =>
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 0f, round);

        public static GUIStyle Style(int size, FontStyle face, TextAnchor anchor) => new()
        {
            font = GUI.skin.font, fontSize = size, fontStyle = face, alignment = anchor, clipping = TextClipping.Overflow, normal = { textColor = Color.white },
        };

        public static void Text(Rect r, string text, GUIStyle style, Color c)
        {
            var before = GUI.color;
            GUI.color = c;
            GUI.Label(r, text, style);
            GUI.color = before;
        }

        /// <summary>A flat button. False while <paramref name="on"/> is off.</summary>
        public static bool Button(Rect r, string text, GUIStyle style, Color c, bool on = true)
        {
            bool over = on && r.Contains(Event.current.mousePosition);
            if (Event.current.type == EventType.Repaint)
            {
                Box(r, on ? new Color(c.r, c.g, c.b, over ? 1f : 0.82f) : Line, 7f);
                Text(r, text, style, on ? new Color(0.06f, 0.07f, 0.09f) : new Color(1f, 1f, 1f, 0.35f));
            }
            return on && GUI.Button(r, GUIContent.none, GUIStyle.none);
        }
    }
}
