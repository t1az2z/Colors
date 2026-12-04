using System.Collections.Generic;
using System;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/Reveal.json — эффект раскрытия зоны мира (<see cref="Level.WorldReveal"/>): кольцо от объекта-триггера
    /// до краёв зоны, белая кромка на границе, панч скейла у россыпи. Шейдеры — ColorsAction/Terrain и /Scatter.
    /// </summary>
    [Preserve]
    public sealed class RevealConfig : IConfigPostLoad
    {
        public const string Key = "Reveal";

        /// <summary>Скорость кольца, м/с.</summary>
        public float Speed { get; set; } = 8f;

        /// <summary>Самое короткое и самое долгое раскрытие, с: маленькая зона не мелькает, большая не тянется.</summary>
        public float MinDuration { get; set; } = 1.2f;

        public float MaxDuration { get; set; } = 4f;

        /// <summary>Пауза перед стартом кольца, с (успеть увидеть, что сработало).</summary>
        public float Delay { get; set; } = 0.25f;

        /// <summary>Ширина белой кромки, м.</summary>
        public float EdgeWidth { get; set; } = 0.7f;

        /// <summary>Яркость кромки (больше 1 — светится в bloom).</summary>
        public float EdgeIntensity { get; set; } = 2.2f;

        /// <summary>Цвет кромки (hex).</summary>
        public string EdgeColor { get; set; } = "#FFFFFF";

        /// <summary>Неровность кольца, м: кромка не идеальный круг.</summary>
        public float EdgeNoise { get; set; } = 0.35f;

        /// <summary>Сколько длится панч скейла у появляющейся россыпи, с.</summary>
        public float PunchDuration { get; set; } = 0.45f;

        /// <summary>Сила перелёта панча (0 — без перелёта, 1.7 — около 10%, 3 — около 25%).</summary>
        public float PunchOvershoot { get; set; } = 2.4f;

        /// <summary>
        /// Постоянная граница раскрытой зоны с закрытой (на верхах одной высоты): краска сходит на нет рваной кромкой,
        /// трава и россыпь редеют и ниже. Шейдеры — Reveal.hlsl (_RevealBorder), раскладка — <see cref="Level.RevealBorders"/>.
        /// </summary>
        public RevealBorderConfig Border { get; set; } = new RevealBorderConfig();

        /// <summary>Правило контраста раскрытых поверхностей с грейбоксом (<see cref="Level.SurfaceContrast"/>, тест).</summary>
        public RevealContrastConfig Contrast { get; set; } = new RevealContrastConfig();

        /// <summary>
        /// Пятно вокруг костра: мир там раскрыт всегда, даже в закрытой зоне (костёр привлекает внимание).
        /// Логика — <see cref="Level.RevealSpots"/>, шейдеры — Reveal.hlsl (_RevealSpots).
        /// </summary>
        public RevealSpotConfig Bonfire { get; set; } = new RevealSpotConfig();

        /// <summary>
        /// Свет закрытых зон: тот же источник, но закрытое — холоднее и ровнее (тени бледнее), раскрытое — теплее.
        /// Шейдеры — Reveal.hlsl <c>RevealLightGrade</c> (Terrain, Grass, Foliage, Lit с <c>_REVEAL_LIGHT</c>).
        /// </summary>
        public RevealLightConfig Light { get; set; } = new RevealLightConfig();

        /// <summary>Края раскрытых блоков: скосы верхних рёбер (<see cref="Level.EdgeBevel"/>).</summary>
        public RevealEdgesConfig Edges { get; set; } = new RevealEdgesConfig();

        public void OnConfigLoaded()
        {
            Speed = Math.Max(0.1f, Speed);
            MinDuration = Math.Max(0f, MinDuration);
            MaxDuration = Math.Max(MinDuration, MaxDuration);
            Delay = Math.Max(0f, Delay);
            EdgeWidth = Math.Max(0.01f, EdgeWidth);
            PunchDuration = Math.Max(0.01f, PunchDuration);
            Border ??= new RevealBorderConfig();
            Border.Normalize();
            Contrast ??= new RevealContrastConfig();
            Bonfire ??= new RevealSpotConfig();
            Bonfire.Normalize();
            Light ??= new RevealLightConfig();
            Light.Normalize();
            Edges ??= new RevealEdgesConfig();
            Edges.Normalize();
        }

        /// <summary>Длительность раскрытия зоны радиусом <paramref name="radius"/>, с.</summary>
        public float DurationFor(float radius) => Math.Min(MaxDuration, Math.Max(MinDuration, radius / Speed));
    }

    /// <summary>Reveal.json <c>edges</c> — процедурные края раскрытых блоков.</summary>
    [Preserve]
    public sealed class RevealEdgesConfig
    {
        /// <summary>Скос верхних открытых рёбер, м (по горизонтали и вертикали; не больше 0.12; 0 — нет).</summary>
        public float Bevel { get; set; } = 0.09f;

        /// <summary>Осыпь у подножия стен и углов уступов (<see cref="Level.EdgeRubble"/>).</summary>
        public RevealRubbleConfig Rubble { get; set; } = new RevealRubbleConfig();

        /// <summary>Неровный верх раскрытых блоков (<see cref="Level.TopRelief"/>).</summary>
        public RevealReliefConfig Relief { get; set; } = new RevealReliefConfig();

        internal void Normalize()
        {
            Bevel = Level.EdgeBevel.Clamp(Bevel);
            Rubble ??= new RevealRubbleConfig();
            Rubble.Normalize();
            Relief ??= new RevealReliefConfig();
            Relief.Normalize();
        }
    }

    /// <summary>Reveal.json <c>edges.relief</c> — неровный верх раскрытых блоков (только вид, коллизия кубическая).</summary>
    [Preserve]
    public sealed class RevealReliefConfig
    {
        /// <summary>Высота волн над верхом куба, м (0 — ровно; не больше <see cref="Level.TopRelief.MaxHeight"/>).</summary>
        public float Height { get; set; } = 0.08f;

        /// <summary>На каком расстоянии от границы (обрыв, стена, другая зона, объект) рельеф сходит к нулю, м (0.3..0.5).</summary>
        public float EdgeWidth { get; set; } = 0.4f;

        public void Normalize()
        {
            Height = Math.Max(0f, Math.Min(Level.TopRelief.MaxHeight, Height));
            EdgeWidth = Math.Max(0.3f, Math.Min(0.5f, EdgeWidth));
        }
    }

    /// <summary>Reveal.json <c>edges.rubble</c> — мелкие камни у краёв раскрытых блоков (рисует россыпь, без коллизии).</summary>
    [Preserve]
    public sealed class RevealRubbleConfig
    {
        /// <summary>Сколько камней в среднем у стены на одну клетку подножия (0 — нет).</summary>
        public float WallFoot { get; set; } = 0.35f;

        /// <summary>Сколько во внутреннем углу (две стены рядом).</summary>
        public float InnerCorner { get; set; } = 0.9f;

        /// <summary>Сколько у подножия угла уступа (выше только клетка по диагонали).</summary>
        public float OuterCorner { get; set; } = 0.7f;

        /// <summary>Как далеко от стены, м (камни ложатся на 0.35..1 этого расстояния).</summary>
        public float Inset { get; set; } = 0.18f;

        public float MinScale { get; set; } = 0.7f;

        public float MaxScale { get; set; } = 1.3f;

        /// <summary>Модели (Resources; Tools/Blender/make_rubble.py → RubbleKitBuilder). Пусто — <see cref="DefaultAssets"/>.</summary>
        public List<string> Assets { get; set; } = new List<string>();

        // Не значение по умолчанию списка: десериализатор дописал бы строки JSON к нему.
        public static readonly string[] DefaultAssets =
            { "Rubble/Rubble_0", "Rubble/Rubble_1", "Rubble/Rubble_2", "Rubble/Rubble_3", "Rubble/Rubble_4" };

        public void Normalize()
        {
            WallFoot = Math.Max(0f, Math.Min(3f, WallFoot));
            InnerCorner = Math.Max(0f, Math.Min(3f, InnerCorner));
            OuterCorner = Math.Max(0f, Math.Min(3f, OuterCorner));
            Inset = Math.Max(0.02f, Math.Min(0.45f, Inset));
            MinScale = Math.Max(0.05f, MinScale);
            MaxScale = Math.Max(MinScale, MaxScale);
            Assets ??= new List<string>();
            Assets.RemoveAll(string.IsNullOrEmpty);
            if (Assets.Count == 0)
                Assets.AddRange(DefaultAssets);
        }
    }

    /// <summary>Reveal.json <c>light</c> — свет закрытых и раскрытых зон (один источник, меняется обработка цвета).</summary>
    [Preserve]
    public sealed class RevealLightConfig
    {
        /// <summary>Включено ли (false — свет везде как есть).</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Тон закрытых зон (hex sRGB, множитель; белый — без сдвига).</summary>
        public string Cold { get; set; } = "#F1F4FF";

        /// <summary>Тон раскрытых зон (hex sRGB, множитель).</summary>
        public string Warm { get; set; } = "#FFF8EE";

        /// <summary>Выравнивание в закрытых зонах: насколько свет и тень тянутся к среднему уровню (0..1).</summary>
        public float Flatten { get; set; } = 0.45f;

        /// <summary>Бледность теней в закрытых зонах: доп. подтяжка тёмного к среднему (0..1).</summary>
        public float ShadowLift { get; set; } = 0.35f;

        /// <summary>Средний уровень освещения (освещённый цвет / цвет поверхности), к нему тянет выравнивание.</summary>
        public float Mid { get; set; } = 0.85f;

        /// <summary>Контраст раскрытых: свет выше среднего сильнее на эту долю (0 — как есть).</summary>
        public float Contrast { get; set; } = 0.08f;

        /// <summary>Насыщенность в закрытых зонах: множитель (1 — как есть, меньше — бледнее). Только мир, не персонажи.</summary>
        public float ClosedSaturation { get; set; } = 0.6f;

        /// <summary>Насыщенность в раскрытых зонах: множитель (лёгкий подъём больше 1).</summary>
        public float OpenSaturation { get; set; } = 1.1f;

        /// <summary>
        /// Нейтральный свет в закрытых зонах (0..1): какая доля оттенка света (утро, закат, ночь) снимается — свет даёт
        /// только яркость, цвет остаётся цветом поверхности. 1 — серый мир и объекты в нём (мост, ящики) не
        /// перекрашиваются временем суток; 0 — как свет. Атмосферный туман не затрагивает.
        /// </summary>
        public float ClosedNeutral { get; set; } = 1f;

        /// <summary>
        /// Серость объектов окружения в закрытых зонах (hex sRGB, множитель цвета; белый — как есть): реквизит, двери,
        /// сундуки, мост — белый материал по умолчанию темнеет до тона закрытого мира, при раскрытии — обычный цвет.
        /// Земля и персонажи не затрагиваются.
        /// </summary>
        public string ClosedObjectTint { get; set; } = "#D8D6E0";

        internal void Normalize()
        {
            Flatten = Math.Max(0f, Math.Min(1f, Flatten));
            ShadowLift = Math.Max(0f, Math.Min(1f, ShadowLift));
            Mid = Math.Max(0.05f, Mid);
            Contrast = Math.Max(0f, Contrast);
            ClosedSaturation = Math.Max(0f, Math.Min(1f, ClosedSaturation));
            OpenSaturation = Math.Max(1f, Math.Min(1.5f, OpenSaturation));
            ClosedNeutral = Math.Max(0f, Math.Min(1f, ClosedNeutral));
            if (!Level.SurfaceColor.TryParse(Cold, out _))
                Cold = "#FFFFFF";
            if (!Level.SurfaceColor.TryParse(Warm, out _))
                Warm = "#FFFFFF";
            if (!Level.SurfaceColor.TryParse(ClosedObjectTint, out _))
                ClosedObjectTint = "#FFFFFF";
        }
    }

    /// <summary>Reveal.json <c>bonfire</c> — всегда раскрытое пятно вокруг объекта (костра) с рваной кромкой.</summary>
    [Preserve]
    public sealed class RevealSpotConfig
    {
        /// <summary>Радиус пятна от центра клетки костра, м (0 — пятна нет).</summary>
        public float Radius { get; set; } = 2f;

        /// <summary>Рваность кромки: насколько шум сдвигает край, м.</summary>
        public float Noise { get; set; } = 0.5f;

        /// <summary>Частота шума кромки, 1/м.</summary>
        public float NoiseScale { get; set; } = 1.3f;

        /// <summary>Пятно — только на верхах этой высоты ± допуск, м (стены и обрывы рядом остаются серыми).</summary>
        public float HeightTolerance { get; set; } = 0.6f;

        /// <summary>Трава и россыпь в пятне полные дальше этого расстояния от его кромки, ближе — реже и ниже, м.</summary>
        public float PlantWidth { get; set; } = 0.6f;

        internal void Normalize()
        {
            PlantWidth = Math.Max(0.01f, PlantWidth);
            Radius = Math.Max(0f, Radius);
            Noise = Math.Max(0f, Noise);
            NoiseScale = Math.Max(0.01f, NoiseScale);
            HeightTolerance = Math.Max(0f, HeightTolerance);
        }
    }

    /// <summary>Reveal.json <c>border</c> — граница раскрытой и закрытой зоны (верхи одной высоты; у стены — по ребру).</summary>
    [Preserve]
    public sealed class RevealBorderConfig
    {
        /// <summary>
        /// Радиус смешивания краски соседних столбцов, м (0.5..1.5): чем больше, тем шире переход. Больше 1.5 нельзя —
        /// шейдер смотрит только 8 соседних столбцов.
        /// </summary>
        public float Width { get; set; } = 1.5f;

        /// <summary>
        /// Порог краски 0..1: 0.5 — кромка по границе клеток, больше — кромка уходит внутрь раскрытой зоны
        /// (закрытая остаётся серой).
        /// </summary>
        public float Inset { get; set; } = 0.78f;

        /// <summary>Рваность кромки: размах шума (доля порога) — языки и пятна у границы.</summary>
        public float Grain { get; set; } = 0.3f;

        /// <summary>Частота шума кромки, 1/м (крупные языки; пятна — в 2.3 раза мельче).</summary>
        public float GrainScale { get; set; } = 1.3f;

        /// <summary>Трава и россыпь: на каком расстоянии от границы с закрытой зоной они уже полные, м.</summary>
        public float PlantWidth { get; set; } = 2f;

        /// <summary>Неровность этого расстояния, м (шум по миру).</summary>
        public float PlantNoise { get; set; } = 0.5f;

        /// <summary>Высота растений у самой границы, доля (дальше — к 1).</summary>
        public float PlantMinHeight { get; set; } = 0.3f;

        internal void Normalize()
        {
            Width = Math.Max(0.5f, Math.Min(1.5f, Width));
            Inset = Math.Max(0.5f, Math.Min(0.95f, Inset));
            Grain = Math.Max(0f, Grain);
            GrainScale = Math.Max(0.05f, GrainScale);
            PlantWidth = Math.Max(0.1f, PlantWidth);
            PlantNoise = Math.Max(0f, PlantNoise);
            PlantMinHeight = Math.Max(0f, Math.Min(1f, PlantMinHeight));
        }
    }

    /// <summary>
    /// Reveal.json <c>contrast</c> — раскрытая поверхность не должна быть близка к грейбоксу одновременно по яркости
    /// и по насыщенности (V и S по HSV в sRGB). Цвета грейбокса — альбедо пола (World.mat × _GreyFloorTint материала
    /// Terrain) и стены (World.mat).
    /// </summary>
    [Preserve]
    public sealed class RevealContrastConfig
    {
        public string GreyFloor { get; set; } = "#C2BFD2";
        public string GreyWall { get; set; } = "#F3F3F0";

        /// <summary>Минимальная разница яркости V (0..1), если насыщенность почти та же.</summary>
        public float MinValueDelta { get; set; } = 0.2f;

        /// <summary>Минимальная разница насыщенности S (0..1), если яркость почти та же.</summary>
        public float MinSaturationDelta { get; set; } = 0.18f;

        /// <summary>
        /// Поверхности-исключения (id из Surfaces.json): их вид выбран вручную, хотя средний цвет близок к грейбоксу
        /// (светлый камень — читается рисунком, рельефом и камешками, а не цветом). Проверка их не роняет, но сообщает.
        /// </summary>
        public List<string> Exempt { get; set; } = new List<string>();
    }
}
