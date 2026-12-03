using System;
using System.Collections.Generic;
using System.Globalization;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>Цвет поверхности в линейном пространстве (0..1 на канал) и перевод hex sRGB ↔ линейный.</summary>
    public readonly struct SurfaceColor
    {
        public readonly float R;
        public readonly float G;
        public readonly float B;

        public SurfaceColor(float r, float g, float b)
        {
            R = r;
            G = g;
            B = b;
        }

        public static readonly SurfaceColor White = new SurfaceColor(1f, 1f, 1f);

        public static SurfaceColor operator *(SurfaceColor a, SurfaceColor b) => new SurfaceColor(a.R * b.R, a.G * b.G, a.B * b.B);
        public static SurfaceColor operator *(SurfaceColor a, float k) => new SurfaceColor(a.R * k, a.G * k, a.B * k);

        /// <summary>Яркость (Rec. 709, линейная) — вокруг неё шейдер меняет насыщенность.</summary>
        public float Luminance => 0.2126f * R + 0.7152f * G + 0.0722f * B;

        /// <summary>Насыщенность как в шейдере ColorsAction/Terrain: lum + (c − lum) · k.</summary>
        public SurfaceColor Saturate(float k)
        {
            var l = Luminance;
            return new SurfaceColor(l + (R - l) * k, l + (G - l) * k, l + (B - l) * k);
        }

        /// <summary>«#RRGGBB» (sRGB) → линейный цвет.</summary>
        public static bool TryParse(string hex, out SurfaceColor color)
        {
            color = White;
            if (string.IsNullOrEmpty(hex))
                return false;
            var s = hex[0] == '#' ? hex.Substring(1) : hex;
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
                return false;
            color = new SurfaceColor(ToLinear(((v >> 16) & 255) / 255f), ToLinear(((v >> 8) & 255) / 255f), ToLinear((v & 255) / 255f));
            return true;
        }

        /// <summary>Hex или белый (без оттенка).</summary>
        public static SurfaceColor ParseOrWhite(string hex) => TryParse(hex, out var c) ? c : White;

        public static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : (float)Math.Pow((c + 0.055f) / 1.055f, 2.4f);

        public static float ToSrgb(float c)
        {
            c = Math.Max(0f, Math.Min(1f, c));
            return c <= 0.0031308f ? c * 12.92f : 1.055f * (float)Math.Pow(c, 1f / 2.4f) - 0.055f;
        }

        /// <summary>Яркость (V) и насыщенность (S) по HSV в sRGB — как видит глаз на экране.</summary>
        public (float value, float saturation) ValueSaturation()
        {
            var r = ToSrgb(R);
            var g = ToSrgb(G);
            var b = ToSrgb(B);
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            return (max, max > 1e-5f ? (max - min) / max : 0f);
        }

        public string ToHex() =>
            "#" + ((int)Math.Round(ToSrgb(R) * 255f)).ToString("X2") + ((int)Math.Round(ToSrgb(G) * 255f)).ToString("X2") +
            ((int)Math.Round(ToSrgb(B) * 255f)).ToString("X2");

        public override string ToString() => ToHex();
    }

    /// <summary>
    /// Правило контраста раскрытого мира: средний цвет каждой раскрашенной поверхности (верх, вариант, бока — с её
    /// видом из Surfaces.json: оттенок, насыщенность, яркость) не должен быть близок к грейбоксу одновременно по яркости
    /// и по насыщенности, иначе раскрытая зона не читается рядом с закрытой. Средние цвета кадров массива пишет
    /// Tools/Art/make_surface_textures.py в Resources/Surfaces/SurfaceArrayKeys.json (<c>colors</c>), пороги и цвета
    /// грейбокса — Reveal.json <c>contrast</c> (<see cref="RevealContrastConfig"/>).
    /// </summary>
    public static class SurfaceContrast
    {
        /// <summary>Поверхность (её часть), слишком похожая на грейбокс.</summary>
        public readonly struct Problem
        {
            public readonly string Surface;
            public readonly string Part;
            public readonly SurfaceColor Color;
            public readonly float ValueDelta;
            public readonly float SaturationDelta;

            /// <summary>Поверхность в списке исключений (Reveal.json <c>contrast.exempt</c>): не ошибка, а предупреждение.</summary>
            public readonly bool Exempt;

            public Problem(string surface, string part, SurfaceColor color, float valueDelta, float saturationDelta, bool exempt = false)
            {
                Exempt = exempt;
                Surface = surface;
                Part = part;
                Color = color;
                ValueDelta = valueDelta;
                SaturationDelta = saturationDelta;
            }

            public override string ToString() =>
                $"{Surface}.{Part}: {Color} — ΔV {ValueDelta:0.00}, ΔS {SaturationDelta:0.00}" + (Exempt ? " (исключение)" : "");
        }

        /// <summary>Средний цвет верха поверхности с видом: текстура × яркость, насыщенность, оттенок.</summary>
        public static SurfaceColor Top(SurfaceColor texture, SurfaceLook look, bool variant = false)
        {
            if (look == null)
                return texture;
            var tint = SurfaceColor.ParseOrWhite(variant && look.VariantTint != null ? look.VariantTint : look.Tint);
            return (texture * look.Brightness).Saturate(look.Saturation) * tint;
        }

        /// <summary>Средний цвет боков с видом (без <c>sideTint</c> — как есть).</summary>
        public static SurfaceColor Side(SurfaceColor texture, SurfaceLook look)
        {
            if (look?.SideTint == null)
                return texture;
            return (texture * look.SideBrightness).Saturate(look.SideSaturation) * SurfaceColor.ParseOrWhite(look.SideTint);
        }

        /// <summary>
        /// Вид боков по ключу текстуры <c>side</c>: слой боков общий у поверхностей с одним ключом, оттенок — у первой
        /// поверхности каталога, где задан <see cref="SurfaceLook.SideTint"/> (так же берёт <see cref="SurfaceLayers"/>).
        /// </summary>
        public static Dictionary<string, SurfaceLook> SideLooks(IReadOnlyDictionary<string, SurfaceConfig> catalog)
        {
            var result = new Dictionary<string, SurfaceLook>(StringComparer.Ordinal);
            if (catalog == null)
                return result;
            foreach (var s in catalog.Values)
            {
                if (s.Side != null && s.Look?.SideTint != null && !result.ContainsKey(s.Side))
                    result[s.Side] = s.Look;
            }

            return result;
        }

        /// <summary>Близок ли цвет к грейбоксу: и яркость, и насыщенность отличаются меньше порогов.</summary>
        public static bool TooClose(SurfaceColor color, SurfaceColor grey, RevealContrastConfig rule, out float dv, out float ds)
        {
            var (v, s) = color.ValueSaturation();
            var (gv, gs) = grey.ValueSaturation();
            dv = Math.Abs(v - gv);
            ds = Math.Abs(s - gs);
            return dv < rule.MinValueDelta && ds < rule.MinSaturationDelta;
        }

        /// <summary>
        /// Все части поверхностей каталога, близкие к грейбоксу: верх и вариант сравниваются с полом грейбокса,
        /// бока — со стеной. <paramref name="keys"/> и <paramref name="colors"/> — кадры массива и их средние цвета
        /// (hex sRGB); кадра без цвета нет — часть пропускается. Части поверхностей-исключений
        /// (<see cref="RevealContrastConfig.Exempt"/>) тоже в списке, с <see cref="Problem.Exempt"/>.
        /// </summary>
        public static List<Problem> Check(IReadOnlyDictionary<string, SurfaceConfig> catalog, IReadOnlyList<string> keys,
            IReadOnlyList<string> colors, RevealContrastConfig rule)
        {
            var result = new List<Problem>();
            if (catalog == null || keys == null || colors == null || rule == null)
                return result;
            var mean = new Dictionary<string, SurfaceColor>(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count && i < colors.Count; i++)
            {
                if (keys[i] != null && SurfaceColor.TryParse(colors[i], out var c))
                    mean[keys[i]] = c;
            }

            var sides = SideLooks(catalog);
            var floor = SurfaceColor.ParseOrWhite(rule.GreyFloor);
            var wall = SurfaceColor.ParseOrWhite(rule.GreyWall);
            var exempt = new HashSet<string>(rule.Exempt ?? new List<string>(), StringComparer.Ordinal);
            foreach (var kv in catalog)
            {
                var s = kv.Value;
                var isExempt = exempt.Contains(kv.Key);
                void Test(string part, string key, Func<SurfaceColor, SurfaceColor> look, SurfaceColor grey)
                {
                    if (key == null || !mean.TryGetValue(key, out var texture))
                        return;
                    var color = look(texture);
                    if (TooClose(color, grey, rule, out var dv, out var ds))
                        result.Add(new Problem(kv.Key, part, color, dv, ds, isExempt));
                }

                Test("top", s.Top, t => Top(t, s.Look), floor);
                Test("variant", s.Look?.Variant, t => Top(t, s.Look, true), floor);
                Test("side", s.Side, t => Side(t, s.Side != null && sides.TryGetValue(s.Side, out var sl) ? sl : null), wall);
            }

            return result;
        }
    }
}
