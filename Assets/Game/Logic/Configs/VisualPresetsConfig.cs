using GameCore;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/VisualPresets.json — варианты картинки на F1/F2/F3 (Rendering/VisualPresets): карты нормалей, пикселизация
    /// всего кадра, пиксель-арт текстуры в 3D. Меняют только вид; без пресета игра рисуется как обычно.
    /// </summary>
    [Preserve]
    public sealed class VisualPresetsConfig
    {
        public const string Key = "VisualPresets";

        public NormalsPresetConfig Normals { get; set; } = new NormalsPresetConfig();
        public PixelArtPresetConfig PixelArt { get; set; } = new PixelArtPresetConfig();
        public PixelTexturesPresetConfig PixelTextures { get; set; } = new PixelTexturesPresetConfig();
    }

    /// <summary>F1 — карты нормалей.</summary>
    [Preserve]
    public sealed class NormalsPresetConfig
    {
        /// <summary>Сила рельефа земли и стен (0 — плоско).</summary>
        public float Strength { get; set; } = 1f;

        /// <summary>Высота рельефа предметов, деревьев и персонажей, м.</summary>
        public float Props { get; set; } = 0.05f;

        /// <summary>Сила блика на камне.</summary>
        public float Gloss { get; set; } = 1f;

        /// <summary>Затемнение впадин и швов.</summary>
        public float Cavity { get; set; } = 0.6f;
    }

    /// <summary>F2 — пикселизация всего кадра.</summary>
    [Preserve]
    public sealed class PixelArtPresetConfig
    {
        /// <summary>Высота кадра в «пикселях»; размер пикселя на экране — целое число, ближайшее к этому.</summary>
        public int Height { get; set; } = 270;

        /// <summary>Ступеней яркости в палитре (0 — без ограничения).</summary>
        public int Levels { get; set; } = 14;

        /// <summary>Сила шахматного перехода между ступенями.</summary>
        public float Dither { get; set; } = 0.5f;

        /// <summary>Темнота контура предметов.</summary>
        public float Outline { get; set; } = 0.5f;

        /// <summary>Светлая линия на рёбрах.</summary>
        public float Edge { get; set; } = 0.25f;

        /// <summary>Pixel Perfect со старта (в игре — F4): камера двигается по сетке пикселей, картинка не мерцает.</summary>
        public bool PixelPerfect { get; set; } = true;
    }

    /// <summary>F3 — пиксель-арт текстуры в 3D.</summary>
    [Preserve]
    public sealed class PixelTexturesPresetConfig
    {
        /// <summary>Пикселей текстуры на метр (кадры земли нарисованы под 16 — Tools/Art/make_visual_presets.py).</summary>
        public float TexelsPerMeter { get; set; } = 16f;

        /// <summary>Ступеней света на удвоение яркости (0 — плавный свет).</summary>
        public float LightSteps { get; set; } = 3f;

        /// <summary>Пиксельная пестрота предметов без текстуры.</summary>
        public float Speckle { get; set; } = 0.12f;
    }
}
