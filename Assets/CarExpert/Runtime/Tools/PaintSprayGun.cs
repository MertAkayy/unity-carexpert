using CarExpert.Repair;
using CarExpert.Surface;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Paint spray gun. Hold left mouse to spray paint; R picks the next colour.
    /// Paint builds up the longer you spray a spot. Only body panels take paint (not glass, lights, tyres).
    /// </summary>
    public class PaintSprayGun : SprayTool
    {
        [System.Serializable]
        public struct PaintColor
        {
            public string name;
            public Color color;
            public PaintColor(string name, Color color) { this.name = name; this.color = color; }
        }

        [Header("Paint")]
        [SerializeField] private PaintColor[] palette =
        {
            new("Red", new Color(0.7f, 0.06f, 0.05f)),
            new("Blue", new Color(0.05f, 0.18f, 0.6f)),
            new("White", new Color(0.92f, 0.92f, 0.9f)),
            new("Black", new Color(0.04f, 0.04f, 0.045f)),
            new("Yellow", new Color(0.95f, 0.7f, 0.05f)),
            new("Green", new Color(0.08f, 0.45f, 0.15f)),
            new("Silver", new Color(0.62f, 0.64f, 0.66f)),
        };
        [SerializeField] private Key nextColorKey = Key.R;
        [Tooltip("Spray radius in metres at the nozzle (grows with distance).")]
        [SerializeField] private float radius = 0.25f;
        [Tooltip("Coverage added per second at the centre of the spray (1 = fully covered).")]
        [SerializeField] private float paintRate = 3f;

        private int _index;

        public PaintColor Current => palette.Length > 0 ? palette[_index] : new PaintColor("Red", Color.red);

        private void Reset() => SpreadPerMeter = 0.08f;

        protected override void Update()
        {
            var keyboard = Keyboard.current;
            if (IsEquipped && keyboard != null && keyboard[nextColorKey].wasPressedThisFrame && palette.Length > 0)
                _index = (_index + 1) % palette.Length;
            base.Update();
        }

        protected override SurfaceBrush GetBrush(out Color particleColor)
        {
            particleColor = Current.color;
            return new SurfaceBrush
            {
                RadiusMeters = radius,
                PaintAdd = paintRate,
                PaintColor = Current.color,
            };
        }

        /// <summary>
        /// Rust repair spots take priority: a sanded spot gets the original body colour; a spot that is
        /// still rusty can't be painted yet. Everywhere else the gun paints the car normally.
        /// </summary>
        protected override void OnSprayHit(RaycastHit hit, SurfaceBrush brush, float deltaTime)
        {
            var spot = RustRepairSpot.Find(hit);
            if (spot != null && spot.CurrentStage != RustRepairSpot.Stage.Repaired)
            {
                if (spot.CanPaint) spot.Paint(hit.point, brush.RadiusMeters, paintRate, deltaTime);
                return;
            }
            base.OnSprayHit(hit, brush, deltaTime);
        }

        public override void DrawCenterHud(float cx, float cy)
        {
            if (!HasAim) return;
            var spot = RustRepairSpot.Find(AimHit);
            if (spot == null) return;
            if (spot.CurrentStage == RustRepairSpot.Stage.Rusty)
                RustRepairSpot.DrawBar(cx, cy, $"{spot.DisplayName}: sand the rust off first", spot.SandProgress, new Color(0.85f, 0.45f, 0.15f));
            else
                spot.DrawProgressHud(cx, cy);
        }

        public override void DrawHud(Rect area)
        {
            var prev = GUI.color;
            GUI.color = Current.color;
            GUI.DrawTexture(new Rect(area.x, area.y + 4f, 16f, 16f), Texture2D.whiteTexture);
            GUI.color = prev;
            GUI.Label(new Rect(area.x + 22f, area.y, area.width - 22f, area.height),
                $"Color: {Current.name}   [{nextColorKey}] next color   [LMB] spray");
        }
    }
}
