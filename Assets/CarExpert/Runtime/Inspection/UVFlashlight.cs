using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Inspection
{
    /// <summary>
    /// Handheld UV flashlight. Uses a Spot Light for the visible violet beam and feeds the same
    /// position / direction / range / cone angles to the fluorescence shader, so the glow matches
    /// the beam exactly. Press the toggle key (default F) to switch it on and off.
    /// </summary>
    public class UVFlashlight : MonoBehaviour
    {
        [Tooltip("Spot Light that defines the beam (position, direction, range, spot angles).")]
        [SerializeField] private Light beam;
        [SerializeField] private Key toggleKey = Key.F;
        [SerializeField] private bool startOn;

        [Tooltip("Overall strength of the fluorescence (multiplies every condition).")]
        [Min(0)] [SerializeField] private float fluorescenceIntensity = 1.5f;

        [SerializeField] private UVInspectionSettings settings = new();

        [Tooltip("Shine the beam from the centre of the camera straight ahead, so it is always centred on the " +
                 "crosshair. The flashlight model stays where it is held; only the light moves.")]
        [SerializeField] private bool centerBeamOnCamera = true;

        [Header("HUD")]
        [SerializeField] private bool showHud = true;

        private static readonly int LightPosId = Shader.PropertyToID("_CE_UVLightPos");
        private static readonly int LightDirId = Shader.PropertyToID("_CE_UVLightDir");
        private static readonly int LightParamsId = Shader.PropertyToID("_CE_UVLightParams");
        private static readonly int RepaintColorId = Shader.PropertyToID("_CE_UVRepaintColor");
        private static readonly int FillerColorId = Shader.PropertyToID("_CE_UVFillerColor");
        private static readonly int SprayedPaintId = Shader.PropertyToID("_CE_UVSprayedPaint");
        public bool IsOn { get; private set; }
        public UVInspectionSettings Settings => settings;
        public Light Beam => beam;

        private void Awake()
        {
            if (beam == null) beam = GetComponentInChildren<Light>(true);
            if (beam != null && beam.type != LightType.Spot)
                Debug.LogWarning("[CarExpert] UVFlashlight beam should be a Spot Light.", this);

            if (centerBeamOnCamera && beam != null)
            {
                var cam = GetComponentInParent<Camera>();
                if (cam != null)
                {
                    beam.transform.SetParent(cam.transform, false);
                    beam.transform.localPosition = Vector3.zero;
                    beam.transform.localRotation = Quaternion.identity;
                }
            }
        }

        private void OnEnable() => SetOn(startOn);

        private void OnDisable() => SetOn(false);

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard[toggleKey].wasPressedThisFrame)
                Toggle();
        }

        // After the player/camera has moved this frame.
        private void LateUpdate()
        {
            if (!IsOn) return;
            PushGlobals();
#if UNITY_EDITOR
            UVInspection.RefreshAll(); // live-tune regions/settings in the editor
#endif
        }

        public void Toggle() => SetOn(!IsOn);

        public void SetOn(bool on)
        {
            IsOn = on && isActiveAndEnabled;
            if (beam != null) beam.enabled = IsOn;

            if (IsOn)
            {
                PushGlobals();
                UVInspection.SetActiveLight(this);
            }
            else
            {
                Shader.SetGlobalVector(LightPosId, Vector4.zero); // w = 0 -> shader outputs nothing
                if (UVInspection.ActiveLight == this) UVInspection.SetActiveLight(null);
            }
        }

        private void PushGlobals()
        {
            Transform t = beam != null ? beam.transform : transform;
            float range = beam != null ? beam.range : 5f;
            float outer = beam != null ? beam.spotAngle : 40f;
            float inner = beam != null ? Mathf.Min(beam.innerSpotAngle, outer - 0.1f) : 25f;

            Vector3 p = t.position;
            Vector3 d = t.forward;
            Shader.SetGlobalVector(LightPosId, new Vector4(p.x, p.y, p.z, 1f));
            Shader.SetGlobalVector(LightDirId, new Vector4(d.x, d.y, d.z, 0f));
            Shader.SetGlobalVector(LightParamsId, new Vector4(
                range,
                Mathf.Cos(outer * 0.5f * Mathf.Deg2Rad),
                Mathf.Cos(inner * 0.5f * Mathf.Deg2Rad),
                fluorescenceIntensity));
            // SetGlobalColor already converts sRGB -> linear when the project uses linear color space.
            Shader.SetGlobalColor(RepaintColorId, settings.repaintColor);
            Shader.SetGlobalColor(FillerColorId, settings.fillerColor);
            Shader.SetGlobalFloat(SprayedPaintId, settings.sprayedPaint);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (Application.isPlaying && IsOn) UVInspection.RefreshAll();
        }
#endif

        private void OnGUI()
        {
            if (!showHud) return;
            var style = GUI.skin.label;
            var prev = GUI.color;
            GUI.color = IsOn ? new Color(0.75f, 0.55f, 1f) : new Color(1f, 1f, 1f, 0.7f);
            GUI.Label(new Rect(12f, Screen.height - 34f, 300f, 24f), $"[{toggleKey}] UV light: {(IsOn ? "ON" : "OFF")}", style);
            GUI.color = prev;
        }
    }
}
