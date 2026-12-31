using CarExpert.Cleanup;
using CarExpert.Economy;
using CarExpert.Surface;
using CarExpert.Washing;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Pressure washer with two modes (right mouse or Q switches):
    ///  - Foam: covers the car in foam that loosens dirt (removes only a little by itself).
    ///  - Water: rinses foam away and removes dirt; much faster where foam was applied first. Leaves the car wet.
    /// The water rinsed off a dirty car runs onto the floor as a brown puddle (<see cref="WashRunoff"/>);
    /// spraying the floor with water washes that dirty water away (<see cref="DirtyWaterFloor"/>).
    /// Water also washes the dirt off the walls and floor of an abandoned garage (<see cref="AbandonedGarage"/>).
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

        /// <summary>Water is free, foam needs shampoo.</summary>
        protected override bool HasSupply => mode == Mode.Water || Supplies.Has(Supply.Shampoo);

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

        protected override void OnSprayHit(RaycastHit hit, SurfaceBrush brush, float deltaTime)
        {
            var surface = CarSurface.FromCollider(hit.collider);
            if (surface != null)
            {
                surface.Spray(hit, brush, deltaTime);
                if (mode == Mode.Foam) Supplies.Use(Supply.Shampoo, deltaTime);
                var runoff = WashRunoff.For(surface);
                if (runoff != null) runoff.Wash(hit.point, brush, mode == Mode.Water, deltaTime);
            }
            else
            {
                if (mode == Mode.Water) AbandonedGarage.Wash(hit, brush.RadiusMeters, deltaTime);
                if (hit.normal.y <= 0.6f || !FloorSurface.Resolve(hit, AimOrigin, out var floor)) return;
                DirtyWaterFloor.CleanAt(floor, brush.RadiusMeters, mode == Mode.Water, deltaTime);
            }
        }

        // ring on the car, on dirty water on the floor and everywhere inside the abandoned garage
        protected override bool ShowsPreviewOn(RaycastHit hit) =>
            base.ShowsPreviewOn(hit) || PreviewFloor(hit, out _) || AbandonedGarage.IsWashable(hit);

        protected override bool PreviewFloor(RaycastHit hit, out Vector3 centre)
        {
            centre = hit.point;
            if (hit.normal.y <= 0.6f || CarSurface.FromCollider(hit.collider) != null) return false;
            if (!FloorSurface.Resolve(hit, AimOrigin, out var floor) || DirtyWaterFloor.Find(floor) == null) return false;
            centre = floor.Point;
            return true;
        }

        // foam does nothing on the garage's dirt
        public override void DrawCenterHud(float cx, float cy)
        {
            if (!HasSupply) Supplies.DrawEmpty(cx, cy, Supply.Shampoo);
            if (mode != Mode.Foam || !HasAim || !AbandonedGarage.IsDirty(AimHit)) return;
            _hint ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };
            GUI.Label(new Rect(cx - 300f, cy + 30f, 600f, 30f), $"[{switchModeKey}]  Switch to WATER to wash this", _hint);
        }

        private GUIStyle _hint;

        public override void DrawHud(Rect area)
        {
            GUI.Label(area, $"{(mode == Mode.Foam ? Supplies.Left(Supply.Shampoo) : "")}Mode: {(mode == Mode.Foam ? "FOAM" : "WATER")}   Size: {CurrentRadius * 100f:F0} cm   [{switchModeKey} / RMB] switch   [wheel] size   [LMB] spray");
        }
    }
}
