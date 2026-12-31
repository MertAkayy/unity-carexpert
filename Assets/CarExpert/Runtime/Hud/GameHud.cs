using System.Collections.Generic;
using CarExpert.Driving;
using CarExpert.Economy;
using CarExpert.Town;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Hud
{
    /// <summary>
    /// What is on the screen all the time: the clock with the day (top right), the tasks (top left, a key hides them),
    /// and the name of the day in the morning. The clock needs a <see cref="DayCycle"/>, the tasks come from the
    /// <see cref="TaskBoard"/>.
    /// </summary>
    public class GameHud : MonoBehaviour
    {
        [SerializeField] private bool showClock = true;
        [SerializeField] private bool showMoney = true;
        [SerializeField] private bool showTasks = true;
        [Tooltip("Hides and shows the tasks.")]
        [SerializeField] private Key tasksKey = Key.Tab;
        [Range(0.6f, 2f)] [SerializeField] private float size = 1f;

        private const float Margin = 16f, TasksWidth = 290f;
        private static readonly Color Panel = new(0.06f, 0.075f, 0.1f, 0.74f), Soft = new(1f, 1f, 1f, 0.62f), Line = new(1f, 1f, 1f, 0.16f);
        private static readonly Color Accent = new(1f, 0.72f, 0.25f), Good = new(0.47f, 0.87f, 0.5f), MoonColor = new(0.78f, 0.86f, 1f);

        private readonly List<TaskLine> _lines = new();
        private readonly HashSet<string> _done = new();
        private readonly Dictionary<string, float> _flash = new();
        private ITaskList _shown;
        private string _title = "";
        private float _open = 1f, _finishedAt = -1f, _bannerAt = -1f, _nextRead;
        private int _bannerDay;
        private GUIStyle _time, _small, _head, _text, _value, _big;

        public static GameHud Current { get; private set; }
        public bool TasksOpen { get; set; } = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Current = null;

        private void OnEnable() => Current = this;
        private void OnDisable() { if (Current == this) Current = null; }

        private void Update()
        {
            var k = Keyboard.current;
            if (k != null && k[tasksKey].wasPressedThisFrame && Cursor.lockState == CursorLockMode.Locked) TasksOpen = !TasksOpen;
            _open = Mathf.MoveTowards(_open, TasksOpen ? 1f : 0f, Time.unscaledDeltaTime * 6f);

            var day = DayCycle.Current;
            if (day != null && day.Day != _bannerDay && day.Hour >= DayCycle.Sunrise)
            {
                _bannerDay = day.Day;
                _bannerAt = Time.unscaledTime;
            }
            if (Time.unscaledTime < _nextRead) return;
            _nextRead = Time.unscaledTime + 0.2f;
            ReadTasks();
        }

        private void ReadTasks()
        {
            // a finished list stays for a moment, then comes the next one
            if (_finishedAt >= 0f && Time.unscaledTime < _finishedAt + 5f) return;
            ITaskList found = null;
            foreach (var list in TaskBoard.All)
            {
                if (list is Object o && o == null) continue;
                _lines.Clear();
                list.GetTasks(_lines);
                if (_lines.Count == 0) continue;
                bool open = false;
                foreach (var l in _lines) open |= !l.Done;
                if (!open && list != _shown) continue; // was ready before it was ever on the screen
                if (!open && _finishedAt >= 0f) continue;
                found = list;
                _finishedAt = open ? -1f : Time.unscaledTime;
                break;
            }
            if (found == null) { _lines.Clear(); _shown = null; return; }
            if (found != _shown || found.TaskTitle != _title)
            {
                _shown = found;
                _title = found.TaskTitle;
                _done.Clear();
                _flash.Clear();
                foreach (var l in _lines) if (l.Done) _done.Add(l.Text);
            }
            foreach (var l in _lines)
                if (l.Done && _done.Add(l.Text)) _flash[l.Text] = Time.unscaledTime;
                else if (!l.Done) _done.Remove(l.Text);
        }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || TestDriveSession.IsDriving) return;
            Styles();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f) * size * 1.15f;
            var before = GUI.matrix;
            var color = GUI.color;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale, h = Screen.height / scale;
            var day = DayCycle.Current;
            if (day != null)
            {
                if (showClock) DrawClock(day, w);
                DrawBanner(day, w, h);
            }
            if (showMoney && Wallet.Current != null) DrawMoney(Wallet.Current, w, day != null && showClock ? Margin + 84f : Margin);
            if (showTasks && _lines.Count > 0 && _open > 0.01f && Cursor.lockState == CursorLockMode.Locked) DrawTasks();
            GUI.matrix = before;
            GUI.color = color;
        }

        private void DrawClock(DayCycle day, float w)
        {
            var r = new Rect(w - Margin - 208f, Margin, 208f, 76f);
            Box(r, Panel, 12f);
            var icon = new Rect(r.x + 14f, r.y + 16f, 36f, 36f);
            if (day.IsNight) DrawMoon(icon); else DrawSun(icon);
            int minutes = Mathf.FloorToInt(day.Hour * 60f);
            Text(new Rect(r.x + 62f, r.y + 6f, 140f, 36f), $"{minutes / 60 % 24:00}:{minutes % 60:00}", _time, Color.white);
            Text(new Rect(r.x + 63f, r.y + 39f, 140f, 20f), $"Day {day.Day}  ·  {day.DayName}", _small, Soft);
            // how much of the day or the night is over
            var bar = new Rect(r.x + 14f, r.yMax - 11f, r.width - 28f, 3f);
            Box(bar, Line, 1.5f);
            Box(new Rect(bar.x, bar.y, Mathf.Max(3f, bar.width * day.Part), bar.height), day.IsNight ? MoonColor : Accent, 1.5f);
        }

        /// <summary>The money, and below it what just came in or went out.</summary>
        private void DrawMoney(Wallet wallet, float w, float top)
        {
            var r = new Rect(w - Margin - 208f, top, 208f, 44f);
            Box(r, Panel, 12f);
            float glow = 0f;
            float y = r.yMax + 4f;
            for (int i = wallet.Recent.Count - 1; i >= 0; i--)
            {
                var e = wallet.Recent[i];
                float age = Time.unscaledTime - e.Time, a = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((4f - age) / 0.8f);
                if (a <= 0f) continue;
                var c = e.Amount > 0 ? Good : Accent;
                if (i == wallet.Recent.Count - 1) glow = Mathf.Clamp01(1f - age / 1.2f);
                var line = new Rect(r.x, y, r.width, 26f);
                Box(line, new Color(Panel.r, Panel.g, Panel.b, Panel.a * a), 8f);
                Text(new Rect(line.x + 14f, line.y, 120f, line.height), e.What, _small, new Color(1f, 1f, 1f, 0.75f * a));
                Text(new Rect(line.xMax - 84f, line.y, 70f, line.height), e.Amount > 0 ? $"+${e.Amount}" : $"-${-e.Amount}", _value, new Color(c.r, c.g, c.b, a));
                y += 29f;
            }
            Text(new Rect(r.x + 14f, r.y, 100f, r.height), "Money", _small, Soft);
            _value.fontSize = 22; _value.fontStyle = FontStyle.Bold;
            Text(new Rect(r.xMax - 134f, r.y, 120f, r.height), $"${wallet.Money}", _value, Color.Lerp(Color.white, Good, glow));
            _value.fontSize = 14; _value.fontStyle = FontStyle.Normal;
        }

        private static void DrawSun(Rect r)
        {
            Vector2 c = r.center;
            var before = GUI.matrix;
            for (int i = 0; i < 8; i++)
            {
                // turned by hand: GUIUtility.RotateAroundPivot doesn't go together with a scaled matrix
                float a = i * 45f;
                GUI.matrix = before * Matrix4x4.TRS(c, Quaternion.Euler(0f, 0f, a), Vector3.one);
                Box(new Rect(-1.5f, -17f, 3f, 5.5f), Accent, 1.5f);
            }
            GUI.matrix = before;
            Box(new Rect(c.x - 8.5f, c.y - 8.5f, 17f, 17f), Accent, 8.5f);
        }

        private void DrawMoon(Rect r)
        {
            if (_crescent == null) _crescent = MakeCrescent();
            GUI.color = MoonColor;
            GUI.DrawTexture(new Rect(r.x + 3f, r.y + 3f, 30f, 30f), _crescent);
            GUI.color = Color.white;
        }

        private Texture2D _crescent;
        private void OnDestroy() { if (_crescent != null) Destroy(_crescent); }

        private static Texture2D MakeCrescent()
        {
            const int n = 64;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "Crescent", hideFlags = HideFlags.DontSave };
            var p = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var q = new Vector2(x + 0.5f, y + 0.5f);
                    float a = Mathf.Clamp01(30f - (q - new Vector2(32f, 32f)).magnitude) * Mathf.Clamp01((q - new Vector2(43f, 40f)).magnitude - 24f);
                    p[y * n + x] = new Color(1f, 1f, 1f, a);
                }
            t.SetPixels(p);
            t.Apply(true, true);
            return t;
        }

        private void DrawTasks()
        {
            float height = 44f;
            foreach (var l in _lines) height += Height(l);
            var r = new Rect(Margin - (1f - _open) * (TasksWidth + Margin * 2f), Margin, TasksWidth, height + 6f);
            Box(r, Panel, 12f);

            int done = 0;
            foreach (var l in _lines) if (l.Done) done++;
            bool all = done == _lines.Count;
            Box(new Rect(r.x + 14f, r.y + 14f, 4f, 16f), all ? Good : Accent, 2f);
            Text(new Rect(r.x + 26f, r.y + 9f, 190f, 26f), all ? "All done!" : _title, _head, all ? Good : Color.white);
            Text(new Rect(r.xMax - 114f, r.y + 11f, 100f, 22f), $"{done} / {_lines.Count}", _value, Soft);

            float y = r.y + 40f;
            foreach (var l in _lines)
            {
                float glow = _flash.TryGetValue(l.Text, out float at) ? Mathf.Clamp01(1f - (Time.unscaledTime - at) / 1.6f) : 0f;
                if (glow > 0f) Box(new Rect(r.x + 6f, y, r.width - 12f, Height(l) - 2f), new Color(Good.r, Good.g, Good.b, glow * 0.4f), 7f);
                var tick = new Rect(r.x + 14f, y + 5f, 15f, 15f);
                if (l.Done)
                {
                    Box(tick, Good, 7.5f);
                    var before = GUI.matrix;
                    GUI.matrix = before * Matrix4x4.TRS(tick.center + new Vector2(-0.4f, 0.6f), Quaternion.Euler(0f, 0f, 45f), Vector3.one);
                    Box(new Rect(0.6f, -4.6f, 2f, 7.6f), Panel, 0f);
                    Box(new Rect(-2.4f, 1f, 5f, 2f), Panel, 0f);
                    GUI.matrix = before;
                }
                else GUI.DrawTexture(tick, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, Soft, 1.6f, 7.5f);
                Text(new Rect(r.x + 38f, y + 1f, r.width - 110f, 23f), l.Text, _text, l.Done ? Soft : Color.white);
                if (!l.Done && !string.IsNullOrEmpty(l.Value)) Text(new Rect(r.xMax - 84f, y + 2f, 70f, 21f), l.Value, _value, Soft);
                if (!l.Done && l.Progress >= 0f)
                {
                    var bar = new Rect(r.x + 38f, y + 25f, r.width - 52f, 3f);
                    Box(bar, Line, 1.5f);
                    if (l.Progress > 0.005f) Box(new Rect(bar.x, bar.y, Mathf.Max(3f, bar.width * l.Progress), 3f), Accent, 1.5f);
                }
                y += Height(l);
            }
        }

        private static float Height(TaskLine l) => !l.Done && l.Progress >= 0f ? 33f : 26f;

        private void DrawBanner(DayCycle day, float w, float h)
        {
            float t = Time.unscaledTime - _bannerAt;
            if (_bannerAt < 0f || t > 4.5f) return;
            float a = Mathf.Clamp01(t / 0.6f) * Mathf.Clamp01((4.5f - t) / 0.9f);
            var at = new Rect(0f, h * 0.2f, w, 54f);
            Text(new Rect(at.x + 2f, at.y + 2f, at.width, at.height), $"Day {_bannerDay}", _big, new Color(0f, 0f, 0f, 0.55f * a));
            Text(at, $"Day {_bannerDay}", _big, new Color(1f, 1f, 1f, a));
            var under = new Rect(0f, at.yMax, w, 28f);
            var middle = _head.alignment;
            _head.alignment = TextAnchor.MiddleCenter;
            Text(new Rect(under.x + 1f, under.y + 1f, under.width, under.height), day.DayName, _head, new Color(0f, 0f, 0f, 0.55f * a));
            Text(under, day.DayName, _head, new Color(Accent.r, Accent.g, Accent.b, a));
            _head.alignment = middle;
        }

        private static void Box(Rect r, Color c, float round) =>
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 0f, round);

        private static void Text(Rect r, string text, GUIStyle style, Color c)
        {
            GUI.color = c;
            GUI.Label(r, text, style);
            GUI.color = Color.white;
        }

        private void Styles()
        {
            if (_time != null) return;
            GUIStyle S(int size, FontStyle f, TextAnchor a) => new(GUI.skin.label) { fontSize = size, fontStyle = f, alignment = a, wordWrap = false, clipping = TextClipping.Overflow, padding = new RectOffset(0, 0, 0, 0), normal = { textColor = Color.white } };
            _time = S(29, FontStyle.Bold, TextAnchor.MiddleLeft);
            _small = S(13, FontStyle.Normal, TextAnchor.MiddleLeft);
            _head = S(17, FontStyle.Bold, TextAnchor.MiddleLeft);
            _text = S(15, FontStyle.Normal, TextAnchor.MiddleLeft);
            _value = S(14, FontStyle.Normal, TextAnchor.MiddleRight);
            _big = S(44, FontStyle.Bold, TextAnchor.MiddleCenter);
        }
    }
}
