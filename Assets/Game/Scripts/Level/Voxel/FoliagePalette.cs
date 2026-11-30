using ColorsAction.Configs;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Палитра листвы (<see cref="FoliageConfig"/>, Configs/Foliage.json) — в глобалы шейдера ColorsAction/Foliage:
    /// _LeafPalette0..2 (линейные цвета) и _LeafPaletteParams (x — задана, y — красить листву кита, z — разброс).
    /// Без конфига — <see cref="Clear"/>: кит замка красится осенью по умолчанию, листва кита остаётся своей.
    /// </summary>
    public static class FoliagePalette
    {
        private static readonly int Palette0 = Shader.PropertyToID("_LeafPalette0");
        private static readonly int Palette1 = Shader.PropertyToID("_LeafPalette1");
        private static readonly int Palette2 = Shader.PropertyToID("_LeafPalette2");
        private static readonly int Params = Shader.PropertyToID("_LeafPaletteParams");

        public static void Apply(FoliageConfig config)
        {
            if (config == null)
            {
                Clear();
                return;
            }

            Shader.SetGlobalVector(Palette0, Linear(config.Palette[0]));
            Shader.SetGlobalVector(Palette1, Linear(config.Palette[1]));
            Shader.SetGlobalVector(Palette2, Linear(config.Palette[2]));
            Shader.SetGlobalVector(Params, new Vector4(1f, config.KitLeaves ? 1f : 0f, config.Spread, 0f));
        }

        public static void Clear() => Shader.SetGlobalVector(Params, Vector4.zero);

        private static Vector4 Linear(string hex)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out var c))
                c = Color.magenta;
            return QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;
        }
    }
}
