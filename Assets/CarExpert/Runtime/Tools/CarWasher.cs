using CarExpert.Surface;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Pressure washer with two modes (right mouse or Q switches):
    ///  - Foam: covers the car in foam that loosens dirt (removes only a little by itself).
    ///  - Water: rinses foam away and removes dirt; much faster where foam was applied first. Leaves the car wet.
    /// </summary>
    public class CarWasher : SprayTool
    {
        public enum Mode { Foam, Water }

        [Header("Washer")]
        [SerializeField] private Mode mode = Mode.Foam;
        [SerializeField] private Key switchModeKey = Key.Q;

        [Header("Foam")]
        [SerializeField] private float foamRadius = 0.55f;
        [SerializeField] private float foamRate = 3f;
        [SerializeField] private float foamDirtRemove = 0.03f;

        [Header("Water")]
        [SerializeField] private float waterRadius = 0.4f;
        [SerializeField] private float waterDirtRemove = 0.12f;
        [Tooltip("Extra dirt removal per second where foam is present (foam + rinse cleans fastest).")]
        [SerializeField] private float waterFoamBoost = 1.6f;
        [SerializeField] private float waterFoamRinse = 2.5f;
        [SerializeField] private float waterWet = 2.5f;

        public Mode CurrentMode
        {
            get => mode;
            set => mode = value;
        }

        private void Reset() => SpreadPerMeter = 0.08f;

        // foam ring white, water ring light blue (the particle colours are too transparent for a clear ring)
        protected override Color PreviewColor(Color sprayColor) =>
            mode == Mode.Foam ? new Color(1f, 1f, 1f) : new Color(0.45f, 0.75f, 1f);

        protected override void Update()
        {
            if (IsEquipped)
            {
                var keyboard = Keyboard.current;
                var mouse = Mouse.current;
                bool toggle = (keyboard != null && keyboard[switchModeKey].wasPressedThisFrame)
                              || (mouse != null && mouse.rightButton.wasPressedThisFrame && Cursor.lockState == CursorLockMode.Locked);
                if (toggle) mode = mode == Mode.Foam ? Mode.Water : Mode.Foam;
            }
            base.Update();
        }

        protected override SurfaceBrush GetBrush(out Color particleColor)
        {
            if (mode == Mode.Foam)
            {
                particleColor = new Color(1f, 1f, 1f, 0.9f);
                return new SurfaceBrush
                {
                    RadiusMeters = foamRadius,
                    FoamAdd = foamRate,
                    DirtRemove = foamDirtRemove,
                    WetAdd = 0.4f,
                };
            }

            particleColor = new Color(0.55f, 0.75f, 1f, 0.6f);
            return new SurfaceBrush
            {
                RadiusMeters = waterRadius,
                DirtRemove = waterDirtRemove,
                DirtRemoveFoamBoost = waterFoamBoost,
                FoamRemove = waterFoamRinse,
                WetAdd = waterWet,
            };
        }

        public override void DrawHud(Rect area)
        {
            GUI.Label(area, $"Mode: {(mode == Mode.Foam ? "FOAM" : "WATER")}   Size: {CurrentRadius * 100f:F0} cm   [{switchModeKey} / RMB] switch   [wheel] size   [LMB] spray");
        }
    }
}
