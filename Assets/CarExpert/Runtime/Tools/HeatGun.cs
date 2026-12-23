using CarExpert.Customization;
using CarExpert.Surface;
using UnityEngine;

namespace CarExpert.Tools
{
    /// <summary>
    /// Heat gun. Hold LMB over a freshly wrapped panel: the warmth shrinks the trapped air bubbles until the film
    /// lies flat. It also dries a wet car. Mouse wheel = size of the hot spot (ring preview, like the sprayers).
    /// </summary>
    public class HeatGun : SprayTool
    {
        [Header("Heat")]
        [SerializeField] private float radius = 0.13f;
        [Tooltip("Bubble shrink per second at the centre of the hot spot (1 = gone).")]
        [SerializeField] private float heatRate = 1.3f;
        [Tooltip("How fast it dries the surface (per second).")]
        [SerializeField] private float dryRate = 1.5f;

        private Camera _cam;

        protected override SurfaceBrush GetBrush(out Color particleColor)
        {
            particleColor = new Color(1f, 0.55f, 0.2f, 0.25f);
            return new SurfaceBrush { RadiusMeters = radius, WetAdd = -dryRate };
        }

        protected override Color PreviewColor(Color sprayColor) => new(1f, 0.5f, 0.15f);

        protected override void OnSprayHit(RaycastHit hit, SurfaceBrush brush, float deltaTime)
        {
            var films = CarFilms.For(hit.collider);
            if (films != null) films.Heat(hit.point, brush.RadiusMeters, heatRate * deltaTime);

            // body parts without a collider (pillars, roof rails) in front of what the spray hit
            if (_cam == null) _cam = GetComponentInParent<Camera>();
            if (_cam != null && CarFilms.RaycastShells(new Ray(_cam.transform.position, _cam.transform.forward), hit.distance + 0.01f,
                    out var shell, out var shellPoint, out _))
            {
                var shellFilms = CarFilms.For(shell);
                if (shellFilms != null) shellFilms.Heat(shellPoint, brush.RadiusMeters, heatRate * deltaTime);
            }
            base.OnSprayHit(hit, brush, deltaTime); // dries the car under the hot spot
        }

        public override void DrawHud(Rect area)
        {
            GUI.Label(area, $"Heat gun: smooths wrap bubbles, dries the car   Size: {CurrentRadius * 100f:F0} cm   [wheel] size   [LMB] heat");
        }

        private static readonly System.Collections.Generic.List<Vector3> Left = new();

        public override void DrawCenterHud(float cx, float cy)
        {
            if (!HasAim) return;
            DrawBubbleMarkers(AimHit.collider.GetComponentInParent<CarFilms>());
            var r = AimHit.collider.GetComponent<Renderer>();
            var films = r != null ? AimHit.collider.GetComponentInParent<CarFilms>() : null;
            if (films == null || !films.IsWrapped(r)) return;
            int left = films.BubblesLeft(r), total = Mathf.Max(1, films.BubblesTotal(r));
            Repair.RustRepairSpot.DrawBar(cx, cy,
                left > 0 ? $"{CarFilms.PartLabel(r.name)}: {left} air bubbles left" : $"{CarFilms.PartLabel(r.name)}: film is flat",
                1f - left / (float)total, new Color(1f, 0.6f, 0.25f));
        }

        /// <summary>A small orange mark on every bubble still left on the car you look at, so none can hide.</summary>
        private void DrawBubbleMarkers(CarFilms films)
        {
            if (films == null) return;
            if (_cam == null) _cam = GetComponentInParent<Camera>();
            if (_cam == null) return;
            films.RemainingBubbles(Left);
            if (Left.Count == 0) return;
            var old = GUI.color;
            foreach (var p in Left)
            {
                Vector3 sp = _cam.WorldToScreenPoint(p);
                if (sp.z <= 0f) continue;
                float x = sp.x, y = Screen.height - sp.y;
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(new Rect(x - 5f, y - 5f, 10f, 10f), Texture2D.whiteTexture);
                GUI.color = new Color(1f, 0.55f, 0.15f, 0.95f);
                GUI.DrawTexture(new Rect(x - 3.5f, y - 3.5f, 7f, 7f), Texture2D.whiteTexture);
            }
            GUI.color = old;
        }
    }
}
