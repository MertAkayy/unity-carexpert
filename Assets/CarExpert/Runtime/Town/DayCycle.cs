using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CarExpert.Town
{
    /// <summary>
    /// The clock of the game, and day and night: the sun goes up and down, the sky gets dark, the moon and the stars come out.
    /// Midday looks like the scene does without it. It works on copies, so nothing in the project changes.
    /// Tools > CarExpert > Town > Add Day, Night and HUD puts it in a scene.
    /// </summary>
    public class DayCycle : MonoBehaviour
    {
        public const float Sunrise = 6f, Sunset = 20f;

        [Header("Time")]
        [Tooltip("The time when the game starts, in hours.")]
        [Range(0f, 24f)] [SerializeField] private float startHour = 8f;
        [Tooltip("Real minutes from sunrise (6:00) to sunset (20:00).")]
        [Min(0.1f)] [SerializeField] private float dayMinutes = 14f;
        [Tooltip("Real minutes from sunset to sunrise.")]
        [Min(0.1f)] [SerializeField] private float nightMinutes = 5f;
        [SerializeField] private bool running = true;

        [Header("Light")]
        [Tooltip("Empty = the scene's Directional Light.")]
        [SerializeField] private Light sun;
        [Range(0f, 1f)] [SerializeField] private float moonLight = 0.3f;
        [Tooltip("How bright the shadows are at night.")]
        [Range(0f, 3f)] [SerializeField] private float nightBrightness = 1f;

        private static readonly string[] Names = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };
        private static readonly int Exposure = Shader.PropertyToID("_Exposure"), GlowColor = Shader.PropertyToID("_Color");
        private static readonly Color Dusk = new(1f, 0.5f, 0.24f), Moon = new(0.55f, 0.68f, 1f);
        private static readonly Color[] NightAmbient = { new(0.024f, 0.036f, 0.075f), new(0.022f, 0.031f, 0.058f), new(0.012f, 0.014f, 0.02f) };

        private readonly Color[] _ambient = new Color[3], _now = new Color[3];
        private Light _moon;
        private Material _sky, _stars, _disc, _air;
        private Mesh _starMesh, _discMesh, _airMesh;
        private Color _sunColor;
        private float _sunPower, _sunYaw, _skyPower, _reflections;
        private Camera _camera;

        /// <summary>The one in the scene, or null.</summary>
        public static DayCycle Current { get; private set; }
        public float Hour { get; private set; }
        /// <summary>1 on the first day. A new one starts at midnight.</summary>
        public int Day { get; private set; } = 1;
        public string DayName => Names[(Day - 1) % 7];
        /// <summary>0 = daylight, 1 = dark.</summary>
        public float Darkness { get; private set; }
        public bool IsNight => Hour < Sunrise || Hour >= Sunset;
        public bool Running { get => running; set => running = value; }
        /// <summary>How much of the day (or of the night) is over, 0 to 1.</summary>
        public float Part => IsNight ? Mathf.Repeat(Hour - Sunset, 24f) / (24f - Sunset + Sunrise) : (Hour - Sunrise) / (Sunset - Sunrise);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Current = null;

        private void Awake()
        {
            Hour = Mathf.Repeat(startHour, 24f);
            if (sun == null)
                foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.InstanceID))
                    if (l.type == LightType.Directional && l.enabled) { sun = l; break; }
            if (sun == null)
            {
                Debug.LogWarning("[CarExpert] Day Cycle: there is no Directional Light in the scene.", this);
                enabled = false;
                return;
            }
            Prepare();
        }

        private void OnEnable() => Current = this;
        private void OnDisable() { if (Current == this) Current = null; }

        private void OnDestroy()
        {
            foreach (var o in new Object[] { _sky, _stars, _disc, _air, _starMesh, _discMesh, _airMesh }) if (o != null) Destroy(o);
        }

        private void Prepare()
        {
            _sunColor = sun.color;
            _sunPower = sun.intensity;
            _sunYaw = sun.transform.eulerAngles.y;
            _reflections = RenderSettings.reflectionIntensity;
            RenderSettings.sun = sun;

            // the light from all around, as the scene has it now
            var probe = RenderSettings.ambientProbe;
            probe.Evaluate(new[] { Vector3.up, Vector3.right, Vector3.down }, _ambient);
            for (int i = 0; i < 3; i++) _ambient[i] *= RenderSettings.ambientIntensity;
            if (_ambient[0].maxColorComponent < 0.02f)
            {
                _ambient[0] = new Color(0.14f, 0.22f, 0.37f);
                _ambient[1] = new Color(0.2f, 0.26f, 0.35f);
                _ambient[2] = new Color(0.15f, 0.135f, 0.12f);
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;

            if (RenderSettings.skybox != null)
            {
                _sky = new Material(RenderSettings.skybox) { name = "Sky (day cycle)" };
                RenderSettings.skybox = _sky;
                _skyPower = _sky.HasProperty(Exposure) ? _sky.GetFloat(Exposure) : 1f;
            }

            _moon = new GameObject("Moon Light").AddComponent<Light>();
            _moon.transform.SetParent(transform, false);
            _moon.type = LightType.Directional;
            _moon.color = Moon;
            _moon.shadows = LightShadows.Soft;
            _moon.shadowStrength = 0.7f;

            var glow = Shader.Find("Hidden/CarExpert/Glow");
            if (glow == null) return;
            _stars = new Material(glow) { name = "Stars" };
            _disc = new Material(glow) { name = "Moon" };
            _disc.SetFloat("_Edge", 0.06f);
            _air = new Material(glow) { name = "Night Sky", renderQueue = 2990 }; // before the stars
            _airMesh = MakeAir();
            _starMesh = MakeStars();
            _discMesh = MakeQuad();
        }

        /// <summary>Jump to a time, for example to skip the night.</summary>
        public void SetTime(int day, float hour)
        {
            Day = Mathf.Max(1, day);
            Hour = Mathf.Repeat(hour, 24f);
        }

        private void Update()
        {
            if (running)
            {
                Hour += Time.deltaTime / 60f * (IsNight ? (24f - Sunset + Sunrise) / nightMinutes : (Sunset - Sunrise) / dayMinutes);
                if (Hour >= 24f) { Hour -= 24f; Day++; }
            }
            Show();
        }

        private void Show()
        {
            float height = IsNight ? -45f * Mathf.Sin(Part * Mathf.PI) : 62f * Mathf.Sin(Part * Mathf.PI);
            float day = Smooth(-7f, 14f, height);
            Darkness = 1f - Smooth(-5f, 9f, height);

            // north of the scene's own light in the morning, south of it in the evening
            float along = IsNight ? 90f + Part * 180f : -90f + Part * 180f;
            sun.transform.rotation = Quaternion.Euler(height, _sunYaw + along * 0.8f, 0f);
            sun.color = Color.Lerp(Dusk, _sunColor, Smooth(0f, 24f, height));
            sun.intensity = _sunPower * Smooth(-1f, 14f, height);
            sun.enabled = sun.intensity > 0.001f;

            float moon = 1f - Smooth(-9f, -2f, height);
            _moon.transform.rotation = Quaternion.Euler(48f, _sunYaw + 70f - Part * 60f, 0f);
            _moon.intensity = moonLight * moon;
            _moon.enabled = moon > 0.001f;

            var a = _now;
            for (int i = 0; i < 3; i++) a[i] = (Color.Lerp(NightAmbient[i] * nightBrightness, _ambient[i], day)).gamma;
            RenderSettings.ambientSkyColor = a[0];
            RenderSettings.ambientEquatorColor = a[1];
            RenderSettings.ambientGroundColor = a[2];
            RenderSettings.reflectionIntensity = _reflections * Mathf.Lerp(0.12f, 1f, day);
            if (_sky != null) _sky.SetFloat(Exposure, _skyPower * Mathf.Lerp(0.12f, 1f, day));
        }

        private void LateUpdate()
        {
            float moon = 1f - Smooth(-9f, -2f, IsNight ? -45f * Mathf.Sin(Part * Mathf.PI) : 1f);
            if (_stars == null || Darkness < 0.01f) return;
            if (_camera == null || !_camera.isActiveAndEnabled) _camera = Camera.main;
            if (_camera == null) return;
            Vector3 eye = _camera.transform.position;
            float far = _camera.farClipPlane * 0.93f;
            _air.SetColor(GlowColor, Color.white * Darkness);
            Graphics.RenderMesh(new RenderParams(_air) { worldBounds = new Bounds(eye, Vector3.one * far * 2.1f) }, _airMesh, 0,
                Matrix4x4.TRS(eye, Quaternion.identity, Vector3.one * (far * 1.03f)));
            if (moon < 0.01f) return;
            _stars.SetColor(GlowColor, Color.white * moon);
            _disc.SetColor(GlowColor, new Color(0.95f, 0.97f, 1f) * (moon * 0.9f));
            Graphics.RenderMesh(new RenderParams(_stars) { worldBounds = new Bounds(eye, Vector3.one * far * 2f) }, _starMesh, 0,
                Matrix4x4.TRS(eye, Quaternion.Euler(12f, Part * 25f, 0f), Vector3.one * far));
            Vector3 up = -_moon.transform.forward;
            Graphics.RenderMesh(new RenderParams(_disc) { worldBounds = new Bounds(eye, Vector3.one * far * 2f) }, _discMesh, 0,
                Matrix4x4.TRS(eye + up * (far * 0.99f), Quaternion.LookRotation(up), Vector3.one * (far * 0.05f)));
        }

        private static float Smooth(float from, float to, float x)
        {
            x = Mathf.Clamp01((x - from) / (to - from));
            return x * x * (3f - 2f * x);
        }

        internal static Mesh MakeQuad() => MakeQuads("Moon", new[] { Matrix4x4.identity }, new[] { Color.white });

        /// <summary>A dome of dark blue, brighter at the horizon: the sky itself gets pitch black.</summary>
        private static Mesh MakeAir()
        {
            const int around = 24, rings = 10;
            var v = new List<Vector3>();
            var c = new List<Color>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            for (int k = 0; k <= rings; k++)
            {
                float up = Mathf.Lerp(-20f, 90f, (float)k / rings) * Mathf.Deg2Rad;
                var color = Color.Lerp(new Color(0.024f, 0.042f, 0.088f), new Color(0.005f, 0.01f, 0.03f), Mathf.Pow(Mathf.Clamp01(Mathf.Sin(up)), 0.6f));
                for (int i = 0; i <= around; i++)
                {
                    float a = i * Mathf.PI * 2f / around;
                    v.Add(new Vector3(Mathf.Cos(a) * Mathf.Cos(up), Mathf.Sin(up), Mathf.Sin(a) * Mathf.Cos(up)));
                    c.Add(color);
                    uv.Add(Vector2.one * 0.5f);
                    if (k == rings || i == around) continue;
                    int n = k * (around + 1) + i;
                    t.AddRange(new[] { n, n + around + 1, n + 1, n + 1, n + around + 1, n + around + 2 });
                }
            }
            var m = new Mesh { name = "Night Sky" };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetUVs(0, uv);
            m.SetTriangles(t, 0);
            return m;
        }

        private static Mesh MakeStars()
        {
            var random = new System.Random(7);
            float R() => (float)random.NextDouble();
            var places = new List<Matrix4x4>();
            var colors = new List<Color>();
            for (int i = 0; i < 420; i++)
            {
                float turn = R() * Mathf.PI * 2f, y = Mathf.Lerp(0.02f, 1f, R()), r = Mathf.Sqrt(1f - y * y);
                var d = new Vector3(Mathf.Cos(turn) * r, y, Mathf.Sin(turn) * r);
                float big = R();
                big *= big * big;
                places.Add(Matrix4x4.TRS(d, Quaternion.LookRotation(d), Vector3.one * Mathf.Lerp(0.0022f, 0.0055f, big)));
                colors.Add(Color.Lerp(new Color(0.7f, 0.8f, 1f), new Color(1f, 0.9f, 0.75f), R()) * Mathf.Lerp(0.25f, 1f, Mathf.Max(big, R() * 0.6f)));
            }
            return MakeQuads("Stars", places, colors);
        }

        private static Mesh MakeQuads(string name, IReadOnlyList<Matrix4x4> places, IReadOnlyList<Color> colors)
        {
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var c = new List<Color>();
            var t = new List<int>();
            for (int i = 0; i < places.Count; i++)
            {
                int n = v.Count;
                for (int k = 0; k < 4; k++)
                {
                    var p = new Vector2(k == 1 || k == 2 ? 1f : 0f, k >= 2 ? 1f : 0f);
                    v.Add(places[i].MultiplyPoint3x4(new Vector3(p.x - 0.5f, p.y - 0.5f, 0f)));
                    uv.Add(p);
                    c.Add(colors[i]);
                }
                t.AddRange(new[] { n, n + 1, n + 2, n, n + 2, n + 3 });
            }
            var m = new Mesh { name = name };
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetColors(c);
            m.SetTriangles(t, 0);
            return m;
        }
    }
}
