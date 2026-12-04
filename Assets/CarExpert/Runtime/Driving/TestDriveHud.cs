using UnityEngine;

namespace CarExpert.Driving
{
    /// <summary>Minimal test-drive HUD: speed, gear (P R N D), RPM and a small controls panel.</summary>
    public class TestDriveHud : MonoBehaviour
    {
        [SerializeField] private VehicleDriveController car;
        [SerializeField] private bool showControls = true;

        private GUIStyle _big, _small, _label, _gear, _gearOn;
        private static Texture2D _white;

        public void Configure(VehicleDriveController controller) => car = controller;

        private void Awake()
        {
            if (car == null) car = FindFirstObjectByType<VehicleDriveController>();
        }

        private void Update()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.hKey.wasPressedThisFrame) showControls = !showControls;
        }

        private void Styles()
        {
            if (_big != null) return;
            _white = Texture2D.whiteTexture;
            _big = new GUIStyle(GUI.skin.label) { fontSize = 46, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            _big.normal.textColor = Color.white;
            _small = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft };
            _small.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
            _label = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = false };
            _label.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
            _gear = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _gear.normal.textColor = new Color(1f, 1f, 1f, 0.3f);
            _gearOn = new GUIStyle(_gear);
            _gearOn.normal.textColor = new Color(1f, 0.78f, 0.25f, 1f);
        }

        private static void Box(Rect r, float alpha = 0.45f)
        {
            var prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, alpha);
            GUI.DrawTexture(r, _white);
            GUI.color = prev;
        }

        private void OnGUI()
        {
            if (car == null) return;
            Styles();

            // --- speed / gear / rpm, bottom right
            float w = 250f, h = 128f;
            var panel = new Rect(Screen.width - w - 20f, Screen.height - h - 20f, w, h);
            Box(panel);

            GUI.Label(new Rect(panel.x + 10f, panel.y + 6f, 150f, 56f), Mathf.RoundToInt(car.SpeedKmh).ToString(), _big);
            GUI.Label(new Rect(panel.x + 166f, panel.y + 22f, 70f, 30f), "km/h", _small);

            // gear selector P R N D (+ automatic gear number in D)
            string[] gears = { "P", "R", "N", "D" };
            for (int i = 0; i < 4; i++)
            {
                bool on = (int)car.Gear == i;
                var r = new Rect(panel.x + 14f + i * 34f, panel.y + 64f, 30f, 26f);
                GUI.Label(r, gears[i], on ? _gearOn : _gear);
            }
            if (car.Gear == DriveGear.D)
                GUI.Label(new Rect(panel.x + 150f, panel.y + 64f, 90f, 26f), $"gear {car.AutoGear}", _small);

            // RPM bar
            float t = Mathf.Clamp01(car.EngineRpm / car.RedlineRpm);
            var bar = new Rect(panel.x + 14f, panel.y + 98f, w - 28f, 8f);
            Box(bar, 0.5f);
            var prev = GUI.color;
            GUI.color = t > 0.85f ? new Color(1f, 0.3f, 0.2f) : new Color(1f, 0.78f, 0.25f);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * t, bar.height), _white);
            GUI.color = prev;
            GUI.Label(new Rect(panel.x + 14f, panel.y + 106f, w - 28f, 20f), $"{Mathf.RoundToInt(car.EngineRpm / 10f) * 10} rpm", _small);

            if (car.Handbrake)
                GUI.Label(new Rect(panel.x + 150f, panel.y + 104f, 90f, 22f), "HANDBRAKE", _gearOn);

            // --- controls, top left
            if (showControls)
            {
                string[] lines =
                {
                    "W / ↑   accelerate",
                    "S / ↓   brake · reverse (hold when stopped)",
                    "A D / ← →   steer",
                    "Space   handbrake",
                    "N neutral · P park",
                    "Right mouse   look around",
                    "T / Esc   back to the garage",
                    "H   hide this panel",
                };
                var c = new Rect(20f, 20f, 300f, 14f + lines.Length * 19f);
                Box(c, 0.35f);
                for (int i = 0; i < lines.Length; i++)
                    GUI.Label(new Rect(c.x + 10f, c.y + 7f + i * 19f, c.width - 20f, 20f), lines[i], _label);
            }
        }
    }
}
