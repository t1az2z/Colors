using System;
using System.Collections.Generic;
using ColorsAction.Level;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Запись Configs/Surfaces.json — именованная поверхность для раскраски арт-слоя (трава, камень, песок).
    /// На карте блок хранит только id (<see cref="Block.Surface"/>), всё остальное — здесь. На игру не влияет.
    /// </summary>
    [Preserve]
    public sealed class SurfaceConfig : IIdentified, IConfigPostLoad
    {
        public string Id { get; set; }
        public string Name { get; set; }

        /// <summary>Цвет значка в редакторе (hex). Только значок: в игре вид задают <see cref="Top"/> и <see cref="Side"/>.</summary>
        public string Icon { get; set; } = "#9EA0A6";

        /// <summary>Ключ вида верха (текстура или материал темы); пусто — грейбокс.</summary>
        public string Top { get; set; }

        /// <summary>Ключ вида боков блока под покрашенным верхом (у травы — земля); пусто — как <see cref="Top"/>.</summary>
        public string Side { get; set; }

        /// <summary>Правило россыпи; null — у поверхности россыпи нет.</summary>
        public ScatterRule Scatter { get; set; }

        /// <summary>Вариативность текстуры верха в шейдере (размер, поворот плит, вариант, разброс); null — без неё.</summary>
        public SurfaceLook Look { get; set; }

        public void OnConfigLoaded()
        {
            if (string.IsNullOrEmpty(Name))
                Name = Id;
            Scatter?.Validate(Id);
            Look?.Validate(Id);
        }
    }

    /// <summary>
    /// Как шейдер ColorsAction/Terrain разнообразит текстуру верха поверхности, чтобы не было видно повтора.
    /// Всё считается в шейдере от мировых координат — карта ничего не хранит.
    /// </summary>
    [Preserve]
    public sealed class SurfaceLook
    {
        /// <summary>Сколько метров мира покрывает текстура; 0 — общий тайлинг материала.</summary>
        public float Size { get; set; }

        /// <summary>
        /// Плитка: текстура — сетка плит по 1 м (Size плит на сторону). Каждая клетка берёт случайную плиту,
        /// повёрнутую на 0/90/180/270°, и случайный оттенок; вариант выбирается целой клеткой. Швы — по стыкам плит.
        /// </summary>
        public bool Rotate { get; set; }

        /// <summary>Стохастический тайлинг (3 выборки, случайные сдвиги по шестиугольной сетке). Только не на телефоне.</summary>
        public bool Stochastic { get; set; }

        /// <summary>Ключ второй текстуры верха: пятнами по крупному шуму (у плитки — целыми клетками).</summary>
        public string Variant { get; set; }

        /// <summary>Размер пятен варианта, м.</summary>
        public float VariantScale { get; set; } = 12f;

        /// <summary>Разброс оттенка, доля оборота (0.02 — ±7°).</summary>
        public float Hue { get; set; }

        /// <summary>Разброс яркости (0.08 — ±8%).</summary>
        public float Value { get; set; }

        /// <summary>Крупный мировой шум яркости (пятна 10–20 м), доля.</summary>
        public float Macro { get; set; }

        /// <summary>Множитель яркости текстуры (1 — как есть).</summary>
        public float Brightness { get; set; } = 1f;

        /// <summary>
        /// Оттенок верха (hex sRGB, множитель цвета текстуры; null — без оттенка). Раскрытая поверхность должна
        /// заметно отличаться от грейбокса по яркости или насыщенности — правило <see cref="Level.SurfaceContrast"/>.
        /// </summary>
        public string Tint { get; set; }

        /// <summary>Насыщенность верха (1 — как есть, 0 — серый, больше 1 — сочнее); до оттенка.</summary>
        public float Saturation { get; set; } = 1f;

        /// <summary>Оттенок клеток/пятен варианта (hex; null — как <see cref="Tint"/>): например, мох на камне.</summary>
        public string VariantTint { get; set; }

        /// <summary>
        /// Оттенок боков (текстуры <c>side</c>, hex; null — бока без оттенка). Слой боков общий у поверхностей с тем же
        /// ключом <c>side</c> — оттенок берётся у первой, где он задан.
        /// </summary>
        public string SideTint { get; set; }

        /// <summary>Насыщенность боков (1 — как есть).</summary>
        public float SideSaturation { get; set; } = 1f;

        /// <summary>Множитель яркости боков (1 — как есть).</summary>
        public float SideBrightness { get; set; } = 1f;

        /// <summary>Мох в швах верха (низкие места по высоте текстуры), пятнами; null — без мха.</summary>
        public SurfaceMoss Moss { get; set; }

        internal void Validate(string surface)
        {
            Moss?.Validate(surface);
            foreach (var (name, hex) in new[] { ("tint", Tint), ("variantTint", VariantTint), ("sideTint", SideTint) })
            {
                if (hex != null && !Level.SurfaceColor.TryParse(hex, out _))
                    throw new InvalidOperationException($"surface '{surface}': look.{name} '{hex}' is not #RRGGBB");
            }

            if (Saturation < 0f || SideSaturation < 0f)
                throw new InvalidOperationException($"surface '{surface}': look.saturation < 0");
            if (SideBrightness <= 0f)
                throw new InvalidOperationException($"surface '{surface}': look.sideBrightness <= 0");
            if (Size < 0f)
                throw new InvalidOperationException($"surface '{surface}': look.size < 0");
            if (Rotate && Size < 1f)
                throw new InvalidOperationException($"surface '{surface}': look.rotate needs size >= 1 (plates of 1 m)");
            if (Brightness <= 0f)
                throw new InvalidOperationException($"surface '{surface}': look.brightness <= 0");
            if (VariantScale <= 0f)
                throw new InvalidOperationException($"surface '{surface}': look.variantScale <= 0");
        }
    }

    /// <summary>
    /// Процедурный мох в швах верха (Surfaces.json look.moss): шейдер ColorsAction/Terrain красит в <see cref="Color"/>
    /// места, где высота текстуры (альфа массива) ниже <see cref="Height"/>, пятнами крупного мирового шума.
    /// Только в раскрытой зоне — как вся раскраска.
    /// </summary>
    [Preserve]
    public sealed class SurfaceMoss
    {
        /// <summary>Цвет мха (hex sRGB).</summary>
        public string Color { get; set; } = "#5E7A3A";

        /// <summary>Сколько швов заросло (0..1): доля площади пятен шума, где мох есть.</summary>
        public float Amount { get; set; } = 0.4f;

        /// <summary>Порог высоты (0..1, альфа текстуры): ниже — шов, где может быть мох.</summary>
        public float Height { get; set; } = 0.58f;

        /// <summary>Мягкость края мха по высоте.</summary>
        public float Softness { get; set; } = 0.05f;

        /// <summary>Размер пятен мха в метрах мира.</summary>
        public float NoiseScale { get; set; } = 2.5f;

        /// <summary>Непрозрачность мха в самом шве (0..1).</summary>
        public float Strength { get; set; } = 0.85f;

        internal void Validate(string surface)
        {
            if (!Level.SurfaceColor.TryParse(Color, out _))
                throw new InvalidOperationException($"surface '{surface}': look.moss.color '{Color}' is not #RRGGBB");
            if (Amount < 0f || Amount > 1f || Strength < 0f || Strength > 1f || Height < 0f || Height > 1f)
                throw new InvalidOperationException($"surface '{surface}': look.moss amount/strength/height must be 0..1");
            if (Softness <= 0f || NoiseScale <= 0f)
                throw new InvalidOperationException($"surface '{surface}': look.moss softness/noiseScale must be > 0");
        }
    }

    /// <summary>
    /// Что рассыпается по поверхности и сколько. Карта задаёт на клетку только плотность (<see cref="ScatterDensity"/>),
    /// раскладка внутри клетки считается в игре детерминированно от координат клетки.
    /// </summary>
    [Preserve]
    public sealed class ScatterRule
    {
        /// <summary>Что рассыпать, с весами.</summary>
        public List<ScatterItem> Items { get; set; } = new List<ScatterItem>();

        /// <summary>Среднее число штук на клетку при плотности «обычно».</summary>
        public float Normal { get; set; } = 1f;

        /// <summary>Среднее число штук на клетку при плотности «густо».</summary>
        public float Dense { get; set; } = 3f;

        /// <summary>Разброс масштаба каждой штуки.</summary>
        public float MinScale { get; set; } = 0.8f;

        public float MaxScale { get; set; } = 1.2f;

        /// <summary>Среднее число штук на клетку для плотности.</summary>
        public float PerCell(ScatterDensity density)
        {
            switch (density)
            {
                case ScatterDensity.None: return 0f;
                case ScatterDensity.Dense: return Math.Max(0f, Dense);
                default: return Math.Max(0f, Normal);
            }
        }

        internal void Validate(string surface)
        {
            Items ??= new List<ScatterItem>();
            if (Items.Count == 0)
                throw new InvalidOperationException($"surface '{surface}': scatter.items is empty");
            foreach (var item in Items)
            {
                if (item == null || string.IsNullOrEmpty(item.Asset))
                    throw new InvalidOperationException($"surface '{surface}': scatter item without asset");
            }

            if (MaxScale < MinScale)
                throw new InvalidOperationException($"surface '{surface}': scatter maxScale < minScale");
        }
    }

    [Preserve]
    public sealed class ScatterItem
    {
        /// <summary>Ключ ассета (как пути префабов в остальных конфигах).</summary>
        public string Asset { get; set; }

        /// <summary>Относительная частота среди <see cref="ScatterRule.Items"/>.</summary>
        public float Weight { get; set; } = 1f;

        /// <summary>Множитель масштаба этой штуки поверх разброса правила (модели кита разного размера).</summary>
        public float Scale { get; set; } = 1f;
    }

    /// <summary>
    /// Запись Configs/Props.json — тип реквизита. На карте реквизит хранит id типа и номер варианта
    /// (<see cref="LevelProp"/>), проходимость и размер по умолчанию — здесь.
    /// </summary>
    [Preserve]
    public sealed class PropConfig : IIdentified, IConfigPostLoad
    {
        public string Id { get; set; }
        public string Name { get; set; }

        /// <summary>Группа в палитре редактора (растения, камни, постройки).</summary>
        public string Category { get; set; }

        /// <summary>Цвет коробки-заглушки в веб-редакторе (hex).</summary>
        public string Icon { get; set; } = "#9EA0A6";

        /// <summary>
        /// Мешает проходу: в игре серый блок с коллайдером, в карте пути врагов — препятствие (<see cref="PropBoxes"/>),
        /// для редакторов занимает целые клетки (<see cref="PropRules.Cells"/>), поворот по 90°.
        /// false — декоративный: проходим, поворот по 15°.
        /// </summary>
        public bool Blocking { get; set; }

        /// <summary>Размер по умолчанию "w,d,h", м, шаг 0.25 (W по X и D по Z при yaw 0).</summary>
        public string Size { get; set; } = "1,1,1";

        /// <summary>Сколько вариантов ассета (номера 0..Variants−1).</summary>
        public int Variants { get; set; } = 1;

        /// <summary>Ключ ассета; вариант i — <c>{Asset}_{i}</c>.</summary>
        public string Asset { get; set; }

        /// <summary>
        /// Как модель вписывается в коробку реквизита: <see cref="PropFit.Height"/> — равномерно по высоте коробки
        /// (деревья: крона шире коробки), <see cref="PropFit.Box"/> — по всем трём осям (камни), <see cref="PropFit.Contain"/> —
        /// равномерно, целиком в коробке (кусты, растения, цветы).
        /// </summary>
        public PropFit Fit { get; set; } = PropFit.Height;

        /// <summary>Отбрасывает ли модель тень (деревья, камни — да; кусты, растения — нет, дешевле для телефона).</summary>
        public bool Shadows { get; set; } = true;

        /// <summary>
        /// Твёрдые части блокирующего реквизита вместо сплошной коробки: "x0,z0,y0,x1,z1,y1", м от угла коробки
        /// (min X, min Z, низ) при размере типа и yaw 0. Арка — две опоры и перемычка (проём проходим), лестница — ступени
        /// по 0.25 (шагаются без прыжка). Свой размер на карте растягивает части пропорционально. Пусто — вся коробка.
        /// </summary>
        public List<string> Solids { get; set; }

        /// <summary>
        /// Разрушаемый (бочки, малые ящики): ломается любым оружием и кувырком игрока, правила — Configs/PropBreak.json
        /// (<see cref="PropBreakConfig"/>). Пока цел — препятствие (и для карты пути врагов клетка закрыта, как барьером),
        /// разбитый пропадает навсегда (<c>GameSession.BrokenCrates</c>). Цвет щепок — <see cref="Icon"/>.
        /// </summary>
        public bool Breakable { get; set; }

        /// <summary>
        /// Тип столба для линейного реквизита (ограда): <see cref="PropBoxes.Build"/> ставит столб этого типа на каждый
        /// конец отрезка, а концы соседних отрезков (продолжение, угол) — на один общий столб. На углу столб — на
        /// пересечении осей отрезков: закрывает щель между ними. Пусто — без столбов.
        /// </summary>
        public string Post { get; set; }

        /// <summary>Не показывать в палитре редактора (столб ограды: ставится сам, см. <see cref="Post"/>).</summary>
        public bool Hidden { get; set; }

        /// <summary>Разобранный <see cref="Size"/>.</summary>
        public PropSize SizeValue { get; private set; } = new PropSize(1f, 1f, 1f);

        /// <summary>Разобранные <see cref="Solids"/> (пусто — сплошная коробка).</summary>
        public IReadOnlyList<PropSolid> SolidParts { get; private set; } = Array.Empty<PropSolid>();

        public void OnConfigLoaded()
        {
            if (string.IsNullOrEmpty(Name))
                Name = Id;
            Variants = Math.Max(1, Variants);
            SizeValue = PropSize.Parse(string.IsNullOrEmpty(Size) ? "1,1,1" : Size).Snapped();
            var parts = new List<PropSolid>();
            if (Solids != null)
            {
                foreach (var text in Solids)
                {
                    var v = PropRules.SplitFloats(text, 6, $"prop type '{Id}' solid", "x0,z0,y0,x1,z1,y1");
                    parts.Add(new PropSolid(Math.Min(v[0], v[3]), Math.Min(v[1], v[4]), Math.Min(v[2], v[5]),
                        Math.Max(v[0], v[3]), Math.Max(v[1], v[4]), Math.Max(v[2], v[5])));
                }
            }

            SolidParts = parts;
        }

        /// <summary>Ключ ассета варианта.</summary>
        public string AssetFor(int variant) => $"{Asset}_{Math.Max(0, Math.Min(Variants - 1, variant))}";
    }

    /// <summary>Вписывание модели реквизита в его коробку (<see cref="PropConfig.Fit"/>).</summary>
    public enum PropFit
    {
        Height = 0,
        Box = 1,

        /// <summary>Равномерно, целиком внутри коробки (плоские и широкие растения не вылезают за клетку).</summary>
        Contain = 2,

        /// <summary>
        /// Модель сделана по коробке типа (кит руин замка): ноль модели — центр низа коробки, масштаб 1 при размере типа
        /// (свой размер на карте растягивает по осям). Плющ и мох, вылезающие за коробку, не сжимают модель.
        /// </summary>
        Origin = 3
    }

    /// <summary>Твёрдая часть реквизита (<see cref="PropConfig.Solids"/>): коробка в осях реквизита, м от угла его коробки.</summary>
    public readonly struct PropSolid
    {
        public readonly float X0, Z0, Y0, X1, Z1, Y1;

        public PropSolid(float x0, float z0, float y0, float x1, float z1, float y1)
        {
            X0 = x0;
            Z0 = z0;
            Y0 = y0;
            X1 = x1;
            Z1 = z1;
            Y1 = y1;
        }
    }

    /// <summary>
    /// Configs/Scatter.json — общие правила раскладки россыпи (<see cref="ScatterLayout"/>). Что и сколько рассыпать,
    /// задаёт поверхность (<see cref="SurfaceConfig.Scatter"/>), здесь — где россыпи быть не должно.
    /// </summary>
    [Preserve]
    public sealed class ScatterConfig : IConfigPostLoad
    {
        /// <summary>Отступ от края клетки, м: штука не ложится вплотную к обрыву.</summary>
        public float Margin { get; set; } = 0.1f;

        /// <summary>Насколько дальше пятна реквизита убирается россыпь, м.</summary>
        public float PropPadding { get; set; } = 0.15f;

        /// <summary>
        /// Радиус расчистки вокруг объекта карты по его виду (имя <see cref="LevelObjectKind"/>), м, по горизонтали
        /// от центра клетки объекта. Вида нет в списке — вокруг него россыпь не убирается.
        /// </summary>
        public Dictionary<string, float> Clearance { get; set; } = new Dictionary<string, float>();

        /// <summary>Расчистка действует, если объект не дальше по высоте, м.</summary>
        public float ClearanceHeight { get; set; } = 2.5f;

        private readonly Dictionary<LevelObjectKind, float> byKind = new Dictionary<LevelObjectKind, float>();

        public void OnConfigLoaded()
        {
            byKind.Clear();
            Clearance ??= new Dictionary<string, float>();
            foreach (var kv in Clearance)
            {
                if (Enum.TryParse<LevelObjectKind>(kv.Key, true, out var kind))
                    byKind[kind] = Math.Max(0f, kv.Value);
                else
                    throw new InvalidOperationException($"Scatter.json: unknown object kind '{kv.Key}' in clearance");
            }

            Margin = Math.Max(0f, Math.Min(0.45f, Margin));
        }

        /// <summary>Радиус расчистки вида объекта, 0 — не расчищать.</summary>
        public float ClearanceOf(LevelObjectKind kind)
        {
            if (byKind.Count == 0 && Clearance != null && Clearance.Count > 0)
                OnConfigLoaded();
            return byKind.TryGetValue(kind, out var r) ? r : 0f;
        }
    }
}
