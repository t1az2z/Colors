using System;
using System.Collections.Generic;
using System.Globalization;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>Размер реквизита в метрах: ширина по X, глубина по Z (при yaw 0), высота. Шаг 0.25.</summary>
    public readonly struct PropSize : IEquatable<PropSize>
    {
        public readonly float W;
        public readonly float D;
        public readonly float H;

        public PropSize(float w, float d, float h)
        {
            W = w;
            D = d;
            H = h;
        }

        /// <summary>Каждая сторона — к шагу <see cref="PropRules.Step"/>, не меньше одного шага.</summary>
        public PropSize Snapped() => new PropSize(PropRules.SnapSize(W), PropRules.SnapSize(D), PropRules.SnapSize(H));

        /// <summary>Строка "w,d,h" (инвариантная культура, без лишних нулей).</summary>
        public override string ToString() => PropRules.Join(W, D, H);

        public static PropSize Parse(string text)
        {
            var p = PropRules.SplitFloats(text, 3, "size", "w,d,h");
            return new PropSize(p[0], p[1], p[2]);
        }

        public bool Equals(PropSize other) => W.Equals(other.W) && D.Equals(other.D) && H.Equals(other.H);
        public override bool Equals(object obj) => obj is PropSize other && Equals(other);
        public override int GetHashCode() => (W.GetHashCode() * 397) ^ (D.GetHashCode() * 31) ^ H.GetHashCode();
    }

    /// <summary>
    /// Реквизит арт-слоя: ассет из каталога Configs/Props.json, поставленный на карту (дерево, большой камень, ограда).
    /// К сетке 1 не привязан: стоит в клетке <see cref="Cell"/> со сдвигом от её центра, размер и сдвиг — шагом 0.25.
    /// Проходимость задаёт каталог (<see cref="PropConfig.Blocking"/>), а не карта. Формат в файле — Docs/LevelFormat.md.
    /// </summary>
    public sealed class LevelProp
    {
        public string Id { get; set; }

        /// <summary>Id типа из Props.json.</summary>
        public string Type { get; set; }

        /// <summary>Клетка, в которой реквизит стоит (над блоком-опорой), как у <see cref="LevelObject.Cell"/>.</summary>
        public Int3 Cell { get; set; }

        /// <summary>Сдвиг центра от центра клетки по X, м: −0.5..0.5, шаг 0.25.</summary>
        public float OffsetX { get; set; }

        /// <summary>Сдвиг центра от центра клетки по Z, м: −0.5..0.5, шаг 0.25.</summary>
        public float OffsetZ { get; set; }

        /// <summary>Свой размер; null — размер типа из каталога (<see cref="PropConfig.Size"/>).</summary>
        public PropSize? Size { get; set; }

        /// <summary>Поворот вокруг вертикали, градусы 0..360 (как у объектов). Блокирующий — по 90°, декоративный — по 15°.</summary>
        public float Yaw { get; set; }

        /// <summary>Номер варианта ассета, с 0, меньше <see cref="PropConfig.Variants"/>.</summary>
        public int Variant { get; set; }

        public LevelProp Clone() => (LevelProp)MemberwiseClone();
    }

    /// <summary>Правила реквизита: шаги сетки, размер по каталогу, занятые клетки блокирующего, проверки карты.</summary>
    public static class PropRules
    {
        /// <summary>Шаг сдвига и размера, м.</summary>
        public const float Step = 0.25f;

        /// <summary>Шаг поворота блокирующего реквизита (он занимает целые клетки).</summary>
        public const float BlockingYawStep = 90f;

        /// <summary>Шаг поворота декоративного реквизита.</summary>
        public const float DecorYawStep = 15f;

        /// <summary>Наибольший сдвиг от центра клетки.</summary>
        public const float MaxOffset = 0.5f;

        private const float Eps = 1e-3f;

        public static float Snap(float value, float step) => (float)(Math.Round(value / step, MidpointRounding.AwayFromZero) * step);

        public static float SnapSize(float value) => Math.Max(Step, Snap(value, Step));

        /// <summary>Сдвиг к шагу 0.25 в пределах ±0.5.</summary>
        public static float SnapOffset(float value) => Math.Max(-MaxOffset, Math.Min(MaxOffset, Snap(value, Step)));

        /// <summary>Угол в 0..360 с шагом типа: 90° для блокирующего, 15° для декоративного.</summary>
        public static float SnapYaw(float yaw, bool blocking)
        {
            var snapped = Snap(yaw, blocking ? BlockingYawStep : DecorYawStep) % 360f;
            return snapped < 0f ? snapped + 360f : snapped;
        }

        /// <summary>Размер реквизита: свой или типа из каталога; нет ни того, ни другого — 1×1×1.</summary>
        public static PropSize SizeOf(LevelProp prop, PropConfig type) =>
            prop.Size ?? (type != null ? type.SizeValue : new PropSize(1f, 1f, 1f));

        /// <summary>Насколько пол под пятном блокирующего реквизита может подниматься над его опорой (реквизит в него врастает).</summary>
        public const float MaxSink = 0.5f;

        /// <summary>
        /// Приводит реквизит к правилам типа: сдвиг, размер и поворот — к своим шагам, вариант — в пределах каталога.
        /// Блокирующий ещё и выравнивается по сетке (<see cref="AlignOffset"/>): пятно накрывает целые клетки.
        /// Тип не найден — шаги как у декоративного.
        /// </summary>
        public static void Normalize(LevelProp prop, PropConfig type)
        {
            prop.OffsetX = SnapOffset(prop.OffsetX);
            prop.OffsetZ = SnapOffset(prop.OffsetZ);
            if (prop.Size.HasValue)
                prop.Size = prop.Size.Value.Snapped();
            var blocking = type?.Blocking ?? false;
            prop.Yaw = SnapYaw(prop.Yaw, blocking);
            var variants = Math.Max(1, type?.Variants ?? 1);
            prop.Variant = Math.Max(0, Math.Min(variants - 1, prop.Variant));
            if (!blocking)
                return;
            Extents(prop, type, out var ex, out var ez);
            prop.OffsetX = AlignOffset(prop.OffsetX, ex);
            prop.OffsetZ = AlignOffset(prop.OffsetZ, ez);
        }

        /// <summary>
        /// Сдвиг по оси, при котором сторона длиной <paramref name="extent"/> ложится на целые клетки: нечётная — 0 (центр
        /// в центре клетки), чётная — ±0.5 (центр на границе клеток; знак сохраняется, 0 → +0.5). Тоньше клетки (ограда
        /// 0.25): сдвинутая — прижата к краю своей клетки изнутри (±(0.5 − сторона/2), ограда 0.25 → ±0.375), а не
        /// висит на границе над соседней; сдвиг меньше 0.2 — по центру. Прочие дробные — как есть.
        /// </summary>
        public static float AlignOffset(float offset, float extent)
        {
            if (extent < 1f - Eps)
                return Math.Abs(offset) < 0.2f ? 0f : Math.Sign(offset) * (MaxOffset - extent * 0.5f);
            var whole = (float)Math.Round(extent);
            if (Math.Abs(extent - whole) > Eps)
                return offset;
            return ((int)whole & 1) == 1 ? 0f : offset < 0f ? -MaxOffset : MaxOffset;
        }

        /// <summary>Стороны пятна по X и Z с учётом поворота (при 90/270 ширина и глубина меняются местами).</summary>
        public static void Extents(LevelProp prop, PropConfig type, out float ex, out float ez)
        {
            var size = SizeOf(prop, type);
            var quarter = (int)Math.Round(SnapYaw(prop.Yaw, true) / 90f) & 1;
            ex = quarter == 0 ? size.W : size.D;
            ez = quarter == 0 ? size.D : size.W;
        }

        /// <summary>Тонкий реквизит: пятно у́же клетки (ограда 1 × 0.25). Такие делят клетку между собой (угол оград).</summary>
        public static bool Thin(LevelProp prop, PropConfig type)
        {
            Extents(prop, type, out var ex, out var ez);
            return Math.Min(ex, ez) < 1f - Eps;
        }

        /// <summary>
        /// Два блокирующих реквизита в одной клетке мешают друг другу. Тонкие (<see cref="Thin"/>) — только если пятна
        /// перекрываются больше чем на клетку шага × шаг (Step²): угол или крест оград — можно, ограда поверх ограды — нет.
        /// </summary>
        public static bool Conflict(LevelProp a, PropConfig ta, LevelProp b, PropConfig tb)
        {
            if (!Thin(a, ta) || !Thin(b, tb))
                return true;
            Footprint(a, ta, out var ax0, out var ax1, out var az0, out var az1);
            Footprint(b, tb, out var bx0, out var bx1, out var bz0, out var bz1);
            var ox = Math.Min(ax1, bx1) - Math.Max(ax0, bx0);
            var oz = Math.Min(az1, bz1) - Math.Max(az0, bz0);
            return ox > Eps && oz > Eps && ox * oz > Step * Step + Eps;
        }

        /// <summary>Пятно на полу, м (сдвиг и размер — как есть, без приведения к шагам).</summary>
        public static void Footprint(LevelProp prop, PropConfig type, out float x0, out float x1, out float z0, out float z1)
        {
            Extents(prop, type, out var ex, out var ez);
            var cx = prop.Cell.X + 0.5f + prop.OffsetX;
            var cz = prop.Cell.Z + 0.5f + prop.OffsetZ;
            x0 = cx - ex * 0.5f;
            x1 = cx + ex * 0.5f;
            z0 = cz - ez * 0.5f;
            z1 = cz + ez * 0.5f;
        }

        /// <summary>Столбцы x0..x1, z0..z1, которые задевает пятно (больше чем на 1 мм).</summary>
        public static void Columns(LevelProp prop, PropConfig type, out int x0, out int x1, out int z0, out int z1)
        {
            Extents(prop, type, out var ex, out var ez);
            var cx = prop.Cell.X + 0.5f + prop.OffsetX;
            var cz = prop.Cell.Z + 0.5f + prop.OffsetZ;
            x0 = (int)Math.Floor(cx - ex * 0.5f + Eps);
            x1 = (int)Math.Floor(cx + ex * 0.5f - Eps);
            z0 = (int)Math.Floor(cz - ez * 0.5f + Eps);
            z1 = (int)Math.Floor(cz + ez * 0.5f - Eps);
        }

        /// <summary>
        /// Опора реквизита (низ коробки): у декоративного — верх опоры его клетки; у блокирующего — самая низкая опора
        /// под пятном не ниже опоры его клетки больше чем на <see cref="MaxSink"/>: на неровном полу (полублоки, ступени,
        /// слопы) реквизит не висит над низкой стороной, а врастает в приподнятую; обрыв глубже (ограда на краю уступа)
        /// не опускает — реквизит нависает. Пол выше опоры больше <see cref="MaxSink"/> — в <see cref="Problems"/>.
        /// </summary>
        public static float Base(VoxelLevel level, LevelProp prop, PropConfig type)
        {
            var own = VoxelPlayLayout.StandHeight(level, prop.Cell);
            if (type == null || !type.Blocking)
                return own;
            Columns(prop, type, out var x0, out var x1, out var z0, out var z1);
            var low = own;
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                var h = VoxelPlayLayout.StandHeight(level, new Int3(x, prop.Cell.Y, z));
                if (h >= own - MaxSink - Eps)
                    low = Math.Min(low, h);
            }

            return low;
        }

        /// <summary>Верх твёрдого блока в клетке (по центру), нет блока — null.</summary>
        private static float? SolidTop(VoxelLevel level, Int3 cell) =>
            level.TryGet(cell, out var b) && BlockShapes.IsSolid(b.Shape) ? cell.Y + BlockShapes.TopAt(b.Shape, b.Rotation, 0.5f, 0.5f) : (float?)null;

        /// <summary>
        /// Клетки, которые занимает блокирующий реквизит: прямоугольник основания (W по X, D по Z при yaw 0, при 90/270
        /// стороны меняются местами) с центром в центре клетки плюс сдвиг, в высоту — от <see cref="LevelProp.Cell"/> вверх на
        /// ⌈H⌉ клеток. Клетка считается занятой, если основание заходит в неё больше чем на 1 мм.
        /// Под этими клетками игра ставит невидимые стены; у декоративного реквизита занятых клеток нет.
        /// </summary>
        public static List<Int3> Cells(LevelProp prop, PropConfig type)
        {
            var cells = new List<Int3>();
            if (type == null || !type.Blocking)
                return cells;
            var size = SizeOf(prop, type);
            Columns(prop, type, out var x0, out var x1, out var z0, out var z1);
            var height = Math.Max(1, (int)Math.Ceiling(size.H - Eps));
            for (int y = 0; y < height; y++)
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                cells.Add(new Int3(x, prop.Cell.Y + y, z));
            return cells;
        }

        /// <summary>
        /// Предупреждения раскраски и реквизита (для редакторов и тестов файлов уровней): неизвестная поверхность блока,
        /// неизвестный тип реквизита, вариант вне каталога, повторный id, блокирующий реквизит в твёрдом блоке или поверх
        /// другого блокирующего. Пустой список — всё в порядке. Каталоги null — соответствующие проверки пропускаются.
        /// </summary>
        public static List<string> Problems(VoxelLevel level, IReadOnlyDictionary<string, SurfaceConfig> surfaces,
            IReadOnlyDictionary<string, PropConfig> props)
        {
            var problems = new List<string>();
            if (surfaces != null)
            {
                var unknown = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var kv in level.Blocks)
                {
                    if (kv.Value.Surface != null && !surfaces.ContainsKey(kv.Value.Surface))
                        unknown.Add(kv.Value.Surface);
                    if (kv.Value.Body != null && !surfaces.ContainsKey(kv.Value.Body))
                        unknown.Add(kv.Value.Body);
                }

                foreach (var id in unknown)
                    problems.Add($"поверхность '{id}' нет в Surfaces.json");
            }

            var ids = new HashSet<string>();
            var taken = new Dictionary<Int3, LevelProp>();
            var takenTypes = new Dictionary<string, PropConfig>();
            foreach (var prop in level.Props)
            {
                if (!ids.Add(prop.Id))
                    problems.Add($"реквизит '{prop.Id}': повторный id");
                PropConfig type = null;
                if (props != null && (prop.Type == null || !props.TryGetValue(prop.Type, out type)))
                {
                    problems.Add($"реквизит '{prop.Id}': типа '{prop.Type}' нет в Props.json");
                    continue;
                }

                if (type == null)
                    continue;
                if (prop.Variant < 0 || prop.Variant >= Math.Max(1, type.Variants))
                    problems.Add($"реквизит '{prop.Id}': варианта {prop.Variant} нет (у '{type.Id}' их {Math.Max(1, type.Variants)})");
                var aligned = prop.Clone();
                Normalize(aligned, type);
                var baseY = Base(level, aligned, type);
                foreach (var cell in Cells(aligned, type))
                {
                    // пол, в который реквизит врастает не больше чем на MaxSink, не мешает
                    var top = SolidTop(level, cell);
                    if (top.HasValue && top.Value > baseY + MaxSink + Eps)
                    {
                        problems.Add($"реквизит '{prop.Id}': клетка {cell} занята блоком");
                        break;
                    }

                    if (taken.TryGetValue(cell, out var other) && Conflict(aligned, type, other, takenTypes[other.Id]))
                    {
                        problems.Add($"реквизит '{prop.Id}': клетка {cell} занята реквизитом '{other.Id}'");
                        break;
                    }

                    taken[cell] = aligned;
                    takenTypes[aligned.Id] = type;
                }
            }

            return problems;
        }

        // ------------------------------------------------------------------ строки чисел

        internal static string Join(params float[] values)
        {
            var parts = new string[values.Length];
            for (int i = 0; i < values.Length; i++)
                parts[i] = (values[i] == 0f ? 0f : values[i]).ToString("0.###", CultureInfo.InvariantCulture); // без "-0"
            return string.Join(",", parts);
        }

        internal static float[] SplitFloats(string text, int count, string what, string pattern)
        {
            var p = (text ?? string.Empty).Split(',');
            if (p.Length != count)
                throw new FormatException($"{what} '{text}' must be '{pattern}'");
            var result = new float[count];
            for (int i = 0; i < count; i++)
                result[i] = float.Parse(p[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
            return result;
        }
    }
}
