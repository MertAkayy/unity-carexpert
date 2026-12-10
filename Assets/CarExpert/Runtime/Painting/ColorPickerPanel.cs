using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace CarExpert.Painting
{
    /// <summary>
    /// In-game colour picker laid out like Unity's editor Color Picker:
    /// eyedropper + new/original colour bar, saturation/value box with a hue strip, a mode dropdown
    /// (RGB 0-255 / RGB 0-1.0 / HSV) with gradient sliders and number fields, an alpha slider,
    /// a hexadecimal field and swatches (presets + your own, kept between sessions).
    /// Draw it from OnGUI with <see cref="Draw"/>; it's a draggable window.
    /// </summary>
    public class ColorPickerPanel
    {
        public enum Mode { Rgb255, Rgb1, Hsv }

        public bool IsOpen { get; private set; }
        public Color Color => _color;
        /// <summary>Called whenever the colour changes (live, while dragging too).</summary>
        public event Action<Color> Changed;

        private const float W = 233f, H = 452f;
        private const string SwatchKey = "CarExpert.ColorPicker.Swatches";
        private static readonly Color[] Presets =
        {
            Color.white, new(0.75f, 0.75f, 0.75f), new(0.5f, 0.5f, 0.5f), new(0.25f, 0.25f, 0.25f), Color.black,
            new(0.93f, 0.89f, 0.8f), new(0.96f, 0.87f, 0.6f), new(0.85f, 0.65f, 0.45f), new(0.55f, 0.35f, 0.2f),
            new(0.9f, 0.2f, 0.15f), new(1f, 0.55f, 0.1f), new(1f, 0.85f, 0.15f), new(0.45f, 0.75f, 0.25f),
            new(0.15f, 0.5f, 0.3f), new(0.35f, 0.75f, 0.85f), new(0.2f, 0.4f, 0.8f), new(0.15f, 0.2f, 0.45f),
            new(0.55f, 0.35f, 0.75f), new(0.9f, 0.5f, 0.7f),
        };

        private Color _color = Color.white, _original = Color.white;
        private float _h, _s, _v;
        private Mode _mode = Mode.Rgb255;
        private bool _modeMenu, _swatchesOpen = true;
        private string _hex = "FFFFFF";
        private Rect _window;
        private readonly int _windowId = "CarExpertColorPicker".GetHashCode();
        private readonly List<Color> _swatches = new();

        private Texture2D _svTex, _hueTex, _checker;
        private readonly Texture2D[] _track = new Texture2D[4];
        private float _svHue = -1f;
        private GUIStyle _bg, _label, _field, _button, _title;
        private int _dragging = -1; // 0 = sv box, 1 = hue strip, 10+ = sliders
        private bool _picking;
        private MonoBehaviour _host;

        // ------------------------------------------------------------------ open / close

        public void Open(Color current, MonoBehaviour host)
        {
            _host = host;
            _original = current;
            SetColor(current, true, notify: false);
            if (!IsOpen) _window = new Rect(Screen.width * 0.5f + 120f, Screen.height * 0.5f - H * 0.5f, W, H);
            IsOpen = true;
            LoadSwatches();
        }

        public void Close()
        {
            IsOpen = false;
            _modeMenu = false;
            _picking = false;
            _dragging = -1;
        }

        /// <summary>True while the eyedropper waits for a click anywhere on screen.</summary>
        public bool IsPicking => _picking;

        private void SetColor(Color c, bool updateHsv, bool notify = true)
        {
            _color = c;
            if (updateHsv)
            {
                Color.RGBToHSV(new Color(c.r, c.g, c.b), out var h, out var s, out var v);
                // keep the hue / saturation while they are undefined (grey, black)
                if (s > 1e-4f && v > 1e-4f) _h = h;
                if (v > 1e-4f) _s = s;
                _v = v;
            }
            _hex = ColorUtility.ToHtmlStringRGB(_color);
            if (notify) Changed?.Invoke(_color);
        }

        private void SetHsv(float h, float s, float v)
        {
            _h = Mathf.Clamp01(h); _s = Mathf.Clamp01(s); _v = Mathf.Clamp01(v);
            var c = Color.HSVToRGB(_h, _s, _v);
            c.a = _color.a;
            SetColor(c, false);
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Draws the window (call from OnGUI). Returns true if the mouse is over it.</summary>
        public bool Draw()
        {
            if (!IsOpen) return false;
            EnsureResources();

            if (_picking) HandleEyedropper();

            _window = GUI.Window(_windowId, _window, DrawWindow, GUIContent.none, _bg);
            _window.x = Mathf.Clamp(_window.x, 0f, Screen.width - _window.width);
            _window.y = Mathf.Clamp(_window.y, 0f, Screen.height - _window.height);
            return _window.Contains(Event.current.mousePosition);
        }

        private void DrawWindow(int id)
        {
            var e = Event.current;
            if (e.type == EventType.MouseUp) _dragging = -1;

            // title bar
            GUI.Label(new Rect(8, 3, 120, 18), "Color", _title);
            if (GUI.Button(new Rect(W - 22, 3, 18, 16), "×", _button)) { Close(); return; }
            float y = 26f;

            // eyedropper + new | original preview
            if (GUI.Button(new Rect(8, y, 26, 20), "⌖", _button)) _picking = true;
            var preview = new Rect(40, y, W - 48, 20);
            DrawChecker(preview);
            var half = new Rect(preview.x, preview.y, preview.width * 0.5f, preview.height);
            DrawColor(half, _color);
            var orig = new Rect(preview.x + half.width, preview.y, half.width, preview.height);
            DrawColor(orig, _original);
            if (e.type == EventType.MouseDown && orig.Contains(e.mousePosition)) { SetColor(_original, true); e.Use(); }
            y += 28f;

            // saturation / value box + hue strip
            var sv = new Rect(8, y, W - 44, W - 44);
            var hue = new Rect(sv.xMax + 8, y, 20, sv.height);
            UpdateSvTexture();
            GUI.DrawTexture(sv, _svTex);
            GUI.DrawTexture(hue, _hueTex);
            DrawCircle(new Vector2(sv.x + _s * sv.width, sv.y + (1f - _v) * sv.height), _v > 0.5f && _s < 0.5f ? Color.black : Color.white);
            float hy = hue.y + (1f - _h) * hue.height;
            DrawRect(new Rect(hue.x - 2, hy - 1, hue.width + 4, 3), Color.white);
            DrawRect(new Rect(hue.x - 1, hy, hue.width + 2, 1), Color.black);
            if (Drag(0, sv, e, out var p)) SetHsv(_h, (p.x - sv.x) / sv.width, 1f - (p.y - sv.y) / sv.height);
            if (Drag(1, hue, e, out p)) SetHsv(1f - (p.y - hue.y) / hue.height, _s, _v);
            y = sv.yMax + 8f;

            // mode dropdown
            string modeName = _mode == Mode.Rgb255 ? "RGB 0-255" : _mode == Mode.Rgb1 ? "RGB 0-1.0" : "HSV";
            if (GUI.Button(new Rect(8, y, 110, 18), modeName + "  ▾", _field)) _modeMenu = !_modeMenu;
            y += 24f;

            // channel sliders
            if (_mode == Mode.Hsv)
            {
                float nh = Slider(10, "H", y, _h, 360f, i => Color.HSVToRGB(i, 1f, 1f)); y += 22f;
                float ns = Slider(11, "S", y, _s, 100f, i => Color.HSVToRGB(_h, i, _v)); y += 22f;
                float nv = Slider(12, "V", y, _v, 100f, i => Color.HSVToRGB(_h, _s, i)); y += 22f;
                if (nh != _h || ns != _s || nv != _v) SetHsv(nh, ns, nv);
            }
            else
            {
                float scale = _mode == Mode.Rgb255 ? 255f : 1f;
                var c = _color;
                float r = Slider(10, "R", y, c.r, scale, i => new Color(i, c.g, c.b)); y += 22f;
                float g = Slider(11, "G", y, c.g, scale, i => new Color(c.r, i, c.b)); y += 22f;
                float b = Slider(12, "B", y, c.b, scale, i => new Color(c.r, c.g, i)); y += 22f;
                if (r != c.r || g != c.g || b != c.b) SetColor(new Color(r, g, b, c.a), true);
            }
            float alphaScale = _mode == Mode.Rgb1 ? 1f : _mode == Mode.Hsv ? 100f : 255f;
            float a = Slider(13, "A", y, _color.a, alphaScale, i => new Color(_color.r, _color.g, _color.b, i), true);
            if (a != _color.a) { var c = _color; c.a = a; SetColor(c, false); }
            y += 26f;

            // hexadecimal
            GUI.Label(new Rect(8, y, 90, 18), "Hexadecimal", _label);
            GUI.SetNextControlName("cp_hex");
            string hex = GUI.TextField(new Rect(W - 98, y, 90, 18), _hex, 6, _field);
            if (hex != _hex)
            {
                _hex = hex.ToUpperInvariant();
                if (_hex.Length == 6 && ColorUtility.TryParseHtmlString("#" + _hex, out var parsed)) { parsed.a = _color.a; SetColor(parsed, true); }
            }
            y += 26f;

            // swatches
            if (GUI.Button(new Rect(8, y, 120, 18), (_swatchesOpen ? "▾ " : "▸ ") + "Swatches", _label)) _swatchesOpen = !_swatchesOpen;
            y += 20f;
            if (_swatchesOpen) DrawSwatches(y);

            // the dropdown list is drawn last so it sits on top
            if (_modeMenu)
            {
                var menu = new Rect(8, sv.yMax + 26f, 110, 60);
                DrawRect(menu, new Color(0.16f, 0.16f, 0.16f));
                string[] names = { "RGB 0-255", "RGB 0-1.0", "HSV" };
                for (int i = 0; i < 3; i++)
                    if (GUI.Button(new Rect(menu.x, menu.y + i * 20, menu.width, 20), ((int)_mode == i ? "✓ " : "   ") + names[i], _label))
                    {
                        _mode = (Mode)i;
                        _modeMenu = false;
                    }
            }

            GUI.DragWindow(new Rect(0, 0, W - 26, 22));
        }

        private void DrawSwatches(float y)
        {
            const float size = 16f, gap = 3f;
            int perRow = Mathf.FloorToInt((W - 16 + gap) / (size + gap));
            int count = Presets.Length + _swatches.Count;
            var e = Event.current;
            for (int i = 0; i <= count; i++)
            {
                var r = new Rect(8 + (i % perRow) * (size + gap), y + (i / perRow) * (size + gap), size, size);
                if (i == count)
                {
                    if (GUI.Button(r, "+", _button)) { _swatches.Add(_color); SaveSwatches(); }
                    break;
                }
                var c = i < Presets.Length ? Presets[i] : _swatches[i - Presets.Length];
                DrawChecker(r);
                DrawColor(r, c);
                if (e.type == EventType.MouseDown && r.Contains(e.mousePosition))
                {
                    if (e.button == 1 && i >= Presets.Length) { _swatches.RemoveAt(i - Presets.Length); SaveSwatches(); }
                    else SetColor(c, true);
                    e.Use();
                }
            }
        }

        /// <summary>Gradient slider with a number field, Unity style. Value 0..1, shown as value * scale.</summary>
        private float Slider(int id, string label, float y, float value, float scale, Func<float, Color> sample, bool alpha = false)
        {
            GUI.Label(new Rect(8, y, 14, 18), label, _label);
            var track = new Rect(24, y + 3, W - 24 - 60, 12);
            var tex = _track[id - 10];
            for (int i = 0; i < tex.width; i++)
            {
                var c = sample(i / (tex.width - 1f));
                if (!alpha) c.a = 1f;
                tex.SetPixel(i, 0, c);
            }
            tex.Apply(false);
            if (alpha) DrawChecker(track);
            GUI.DrawTexture(track, tex);
            float tx = track.x + value * track.width;
            DrawRect(new Rect(tx - 3, track.y - 2, 6, track.height + 4), new Color(0.1f, 0.1f, 0.1f));
            DrawRect(new Rect(tx - 2, track.y - 1, 4, track.height + 2), new Color(0.85f, 0.85f, 0.85f));

            var e = Event.current;
            if (Drag(id, new Rect(track.x - 4, track.y - 3, track.width + 8, track.height + 6), e, out var p))
                value = Mathf.Clamp01((p.x - track.x) / track.width);

            string shown = scale >= 100f ? Mathf.RoundToInt(value * scale).ToString() : (value * scale).ToString("0.###");
            GUI.SetNextControlName("cp_f" + id);
            string typed = GUI.TextField(new Rect(W - 52, y, 44, 18), shown, 6, _field);
            if (typed != shown && float.TryParse(typed, out float f)) value = Mathf.Clamp01(f / scale);
            return value;
        }

        private bool Drag(int id, Rect r, Event e, out Vector2 p)
        {
            p = e.mousePosition;
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(p))
            {
                _dragging = id;
                GUI.FocusControl(null);
                e.Use();
                return true;
            }
            if (e.type == EventType.MouseDrag && _dragging == id) { e.Use(); return true; }
            return false;
        }

        // ------------------------------------------------------------------ eyedropper

        private void HandleEyedropper()
        {
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { _picking = false; e.Use(); return; }
            if (e.type != EventType.MouseDown || e.button != 0) return;
            if (_window.Contains(e.mousePosition) && new Rect(_window.x + 8, _window.y + 26, 26, 20).Contains(e.mousePosition)) return;
            Vector2 screen = new(e.mousePosition.x, Screen.height - e.mousePosition.y);
            _picking = false;
            e.Use();
            if (_host != null) _host.StartCoroutine(ReadPixel(screen));
        }

        private IEnumerator ReadPixel(Vector2 screen)
        {
            yield return new WaitForEndOfFrame();
            var tex = new Texture2D(1, 1, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(Mathf.Clamp(screen.x, 0, Screen.width - 1), Mathf.Clamp(screen.y, 0, Screen.height - 1), 1, 1), 0, 0);
            tex.Apply(false);
            var c = tex.GetPixel(0, 0);
            UnityEngine.Object.Destroy(tex);
            c.a = _color.a;
            SetColor(c, true);
        }

        // ------------------------------------------------------------------ swatch storage

        private void LoadSwatches()
        {
            _swatches.Clear();
            try
            {
                foreach (var s in PlayerPrefs.GetString(SwatchKey, "").Split(';'))
                    if (s.Length > 0 && ColorUtility.TryParseHtmlString("#" + s, out var c)) _swatches.Add(c);
            }
            catch { /* prefs unavailable */ }
        }

        private void SaveSwatches()
        {
            var parts = new string[_swatches.Count];
            for (int i = 0; i < parts.Length; i++) parts[i] = ColorUtility.ToHtmlStringRGBA(_swatches[i]);
            try { PlayerPrefs.SetString(SwatchKey, string.Join(";", parts)); PlayerPrefs.Save(); } catch { }
        }

        // ------------------------------------------------------------------ resources / helpers

        private void UpdateSvTexture()
        {
            if (Mathf.Approximately(_svHue, _h)) return;
            _svHue = _h;
            int n = _svTex.width;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                px[y * n + x] = Color.HSVToRGB(_h, x / (n - 1f), y / (n - 1f));
            _svTex.SetPixels32(px);
            _svTex.Apply(false);
        }

        private void EnsureResources()
        {
            if (_svTex != null) return;
            _svTex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            _hueTex = new Texture2D(1, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < 128; i++) _hueTex.SetPixel(0, i, Color.HSVToRGB(i / 127f, 1f, 1f));
            _hueTex.Apply(false);
            for (int i = 0; i < _track.Length; i++)
                _track[i] = new Texture2D(32, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            _checker = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            _checker.SetPixels(new[] { Color.white, new Color(0.8f, 0.8f, 0.8f), new Color(0.8f, 0.8f, 0.8f), Color.white });
            _checker.Apply(false);
            _svHue = -1f;

            // Unity editor dark skin colours
            _bg = new GUIStyle { normal = { background = Solid(new Color(0.22f, 0.22f, 0.22f)) }, border = new RectOffset(1, 1, 1, 1) };
            _label = new GUIStyle { fontSize = 12, normal = { textColor = new Color(0.77f, 0.77f, 0.77f) }, alignment = TextAnchor.MiddleLeft };
            _title = new GUIStyle(_label) { fontStyle = FontStyle.Bold };
            _field = new GUIStyle
            {
                fontSize = 12, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(4, 4, 1, 1),
                normal = { background = Solid(new Color(0.16f, 0.16f, 0.16f)), textColor = new Color(0.82f, 0.82f, 0.82f) },
                focused = { background = Solid(new Color(0.13f, 0.13f, 0.13f)), textColor = Color.white },
                hover = { background = Solid(new Color(0.19f, 0.19f, 0.19f)), textColor = new Color(0.9f, 0.9f, 0.9f) },
            };
            _button = new GUIStyle(_field)
            {
                alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0),
                normal = { background = Solid(new Color(0.35f, 0.35f, 0.35f)), textColor = new Color(0.9f, 0.9f, 0.9f) },
                hover = { background = Solid(new Color(0.4f, 0.4f, 0.4f)), textColor = Color.white },
                active = { background = Solid(new Color(0.27f, 0.42f, 0.6f)), textColor = Color.white },
            };
        }

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply(false);
            return t;
        }

        private void DrawChecker(Rect r) =>
            GUI.DrawTextureWithTexCoords(r, _checker, new Rect(0, 0, r.width / 8f, r.height / 8f));

        private static void DrawColor(Rect r, Color c)
        {
            var prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = prev;
        }

        private static void DrawRect(Rect r, Color c) => DrawColor(r, c);

        private static void DrawCircle(Vector2 p, Color c)
        {
            // small hollow marker, like the editor's
            DrawRect(new Rect(p.x - 5, p.y - 5, 10, 2), c);
            DrawRect(new Rect(p.x - 5, p.y + 3, 10, 2), c);
            DrawRect(new Rect(p.x - 5, p.y - 3, 2, 6), c);
            DrawRect(new Rect(p.x + 3, p.y - 3, 2, 6), c);
        }
    }
}
