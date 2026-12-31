using CarExpert.Town;
using UnityEngine;

namespace CarExpert.Economy
{
    /// <summary>What the tools use up. Bought at a shop's cashier (<see cref="ShopCounter"/>).</summary>
    public enum Supply { CarPaint, Sandpaper, Shampoo, WallPaint, Vinyl, Tint }

    /// <summary>
    /// What is left of the supplies, counted in packs (1.5 = one and a half cans). In a scene without a <see cref="Wallet"/>
    /// everything is free and never runs out.
    /// </summary>
    public static class Supplies
    {
        public sealed class Info
        {
            public readonly string Name, Pack, Lasts;
            public readonly int Price;
            /// <summary>How much one pack is good for: seconds, square metres, panels or windows.</summary>
            public readonly float PerPack;
            public Info(string name, string pack, string lasts, int price, float perPack) { Name = name; Pack = pack; Lasts = lasts; Price = price; PerPack = perPack; }
        }

        private static readonly Info[] Kinds =
        {
            new("Car paint", "can", "45 seconds of spraying", 20, 45f),
            new("Sandpaper", "pack", "60 seconds of sanding", 8, 60f),
            new("Car shampoo", "bottle", "60 seconds of foam", 6, 60f),
            new("Wall paint", "bucket", "12 square metres", 15, 12f),
            new("Vinyl film", "roll", "5 panels", 30, 5f),
            new("Tint film", "roll", "4 windows", 15, 4f),
        };

        public static int Count => Kinds.Length;
        public static Info Of(Supply s) => Kinds[(int)s];

        /// <summary>Is there anything (or <paramref name="amount"/>: seconds, panels...) left?</summary>
        public static bool Has(Supply s, float amount = 0f)
        {
            var w = Wallet.Current;
            if (w == null || w.FreeSupplies) return true;
            float packs = w.Packs(s);
            return amount > 0f ? packs * Of(s).PerPack >= amount - 0.01f : packs > 0f;
        }

        /// <summary>Uses some up: seconds, square metres, panels or windows (see <see cref="Info.PerPack"/>).</summary>
        public static void Use(Supply s, float amount)
        {
            var w = Wallet.Current;
            if (w != null && !w.FreeSupplies) w.AddPacks(s, -amount / Of(s).PerPack);
        }

        /// <summary>"   Car paint: 1.4 cans" for a tool's line on the screen, nothing where supplies are free.</summary>
        public static string Left(Supply s)
        {
            var w = Wallet.Current;
            if (w == null || w.FreeSupplies) return "";
            float packs = w.Packs(s);
            string n = packs <= 0f ? "empty" : packs < 0.1f ? "nearly empty" : $"{packs:0.0} {Of(s).Pack}{(packs > 1.05f ? "s" : "")}";
            return $"{Of(s).Name}: {n}   ";
        }

        private static GUIStyle _style;

        /// <summary>Under the crosshair: it is used up, and where to buy more.</summary>
        public static void DrawEmpty(float cx, float cy, Supply s)
        {
            _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };
            string where = ShopCounter.WhoSells(s) is { } shop ? $"  Buy more at {shop}." : "";
            var r = new Rect(cx - 300f, cy + 92f, 600f, 28f);
            string text = $"No {Of(s).Name.ToLowerInvariant()} left.{where}";
            _style.normal.textColor = new Color(0f, 0f, 0f, 0.75f);
            GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), text, _style);
            _style.normal.textColor = new Color(1f, 0.72f, 0.4f);
            GUI.Label(r, text, _style);
        }
    }
}
