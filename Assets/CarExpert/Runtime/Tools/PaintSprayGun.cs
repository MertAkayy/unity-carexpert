using CarExpert.Economy;
using CarExpert.Repair;
using CarExpert.Surface;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CarExpert.Tools
{
    /// <summary>
    /// Paint spray gun. Hold left mouse to spray paint; R / Shift+R pick the next / previous colour,
    /// the mouse wheel sets the spray size (see <see cref="SprayTool"/>).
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

        /// <summary>
        /// Built-in palette (20). The first entry is the Polygon sedan's factory colour (its body texture is a flat
        /// rgb(53, 56, 60)), so a panel can be resprayed back to original.
        /// </summary>
        public static readonly PaintColor[] DefaultPalette =
        {
            new("Factory Charcoal", new Color(53f / 255f, 56f / 255f, 60f / 255f)),
            new("Jet Black", new Color(0.03f, 0.03f, 0.035f)),
            new("Pure White", new Color(0.93f, 0.93f, 0.92f)),
            new("Pearl White", new Color(0.88f, 0.86f, 0.80f)),
            new("Silver", new Color(0.62f, 0.64f, 0.66f)),
            new("Gunmetal", new Color(0.33f, 0.35f, 0.38f)),
            new("Racing Red", new Color(0.75f, 0.06f, 0.05f)),
            new("Burgundy", new Color(0.38f, 0.04f, 0.08f)),
            new("Orange", new Color(0.95f, 0.42f, 0.05f)),
            new("Sunflower Yellow", new Color(0.96f, 0.76f, 0.08f)),
            new("Lime Green", new Color(0.48f, 0.80f, 0.12f)),
            new("Racing Green", new Color(0.03f, 0.24f, 0.13f)),
            new("Teal", new Color(0.00f, 0.45f, 0.47f)),
            new("Sky Blue", new Color(0.35f, 0.62f, 0.90f)),
            new("Royal Blue", new Color(0.07f, 0.22f, 0.68f)),
            new("Navy", new Color(0.04f, 0.08f, 0.25f)),
            new("Purple", new Color(0.38f, 0.15f, 0.60f)),
            new("Pink", new Color(0.92f, 0.45f, 0.62f)),
            new("Beige", new Color(0.78f, 0.70f, 0.55f)),
            new("Brown", new Color(0.36f, 0.22f, 0.12f)),
        };

        [Header("Paint")]
        [Tooltip("Leave empty to use the built-in 20-colour palette (Factory Charcoal first). Fill it to use your own colours instead.")]
        [SerializeField] private PaintColor[] customPalette = System.Array.Empty<PaintColor>();
        [SerializeField] private Key nextColorKey = Key.R;
        [Tooltip("Spray radius in metres at the nozzle (grows with distance).")]
        [SerializeField] private float radius = 0.25f;
        [Tooltip("Coverage added per second at the centre of the spray (1 = fully covered).")]
        [SerializeField] private float paintRate = 3f;

        private int _index;

        private PaintColor[] Palette => customPalette != null && customPalette.Length > 0 ? customPalette : DefaultPalette;
        public PaintColor Current => Palette[Mathf.Clamp(_index, 0, Palette.Length - 1)];

        private void Reset() => SpreadPerMeter = 0.08f;

        // ring in the paint colour, lifted toward white when the colour is too dark to see on the car
        protected override Color PreviewColor(Color sprayColor)
        {
            float lum = sprayColor.r * 0.3f + sprayColor.g * 0.59f + sprayColor.b * 0.11f;
            return lum < 0.35f ? Color.Lerp(sprayColor, Color.white, 0.55f) : sprayColor;
        }

        protected override void Update()
        {
            if (IsEquipped)
            {
                // R = next, Shift+R = previous colour (the mouse wheel sizes the spray).
                int step = 0;
                var keyboard = Keyboard.current;
                if (keyboard != null && keyboard[nextColorKey].wasPressedThisFrame)
                    step = keyboard.shiftKey.isPressed ? -1 : 1;
                if (step != 0)
                {
                    int n = Palette.Length;
                    _index = ((_index + step) % n + n) % n;
                }
            }
            base.Update();
        }

        protected override bool HasSupply => Supplies.Has(Supply.CarPaint);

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
            // a vinyl film covers the paint: peel it first
            var films = hit.collider.GetComponentInParent<Customization.CarFilms>();
            if (films != null && films.HasWrap(hit.collider.GetComponent<Renderer>())) return;

            var spot = RustRepairSpot.Find(hit);
            if (spot != null && spot.CurrentStage != RustRepairSpot.Stage.Repaired)
            {
                if (!spot.CanPaint) return;
                spot.Paint(hit.point, brush.RadiusMeters, paintRate, deltaTime, Current.color);
                Supplies.Use(Supply.CarPaint, deltaTime);
                return;
            }
            if (CarSurface.FromCollider(hit.collider) != null) Supplies.Use(Supply.CarPaint, deltaTime);
            base.OnSprayHit(hit, brush, deltaTime);
        }

        public override void DrawCenterHud(float cx, float cy)
        {
            if (!HasSupply) Supplies.DrawEmpty(cx, cy, Supply.CarPaint);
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
                $"{Supplies.Left(Supply.CarPaint)}Color: {Current.name} ({_index + 1}/{Palette.Length})   Size: {CurrentRadius * 100f:F0} cm   [{nextColorKey} / Shift+{nextColorKey}] color   [wheel] size   [LMB] spray");
        }
    }
}
