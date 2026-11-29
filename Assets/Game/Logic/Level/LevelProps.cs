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

        /// <summary>
        /// Приводит реквизит к правилам типа: сдвиг, размер и поворот — к своим шагам, вариант — в пределах каталога.
        /// Тип не найден — шаги как у декоративного.
        /// </summary>
        public static void Normalize(LevelProp prop, PropConfig type)
        {
            prop.OffsetX = SnapOffset(prop.OffsetX);
            prop.OffsetZ = SnapOffset(prop.OffsetZ);
            if (prop.Size.HasValue)
                prop.Size = prop.Size.Value.Snapped();
            prop.Yaw = SnapYaw(prop.Yaw, type?.Blocking ?? false);
            var variants = Math.Max(1, type?.Variants ?? 1);
            prop.Variant = Math.Max(0, Math.Min(variants - 1, prop.Variant));
        }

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
            var quarter = (int)Math.Round(SnapYaw(prop.Yaw, true) / 90f) & 1;
            var ex = quarter == 0 ? size.W : size.D;
            var ez = quarter == 0 ? size.D : size.W;
            var cx = prop.Cell.X + 0.5f + prop.OffsetX;
            var cz = prop.Cell.Z + 0.5f + prop.OffsetZ;
            var x0 = (int)Math.Floor(cx - ex * 0.5f + Eps);
            var x1 = (int)Math.Floor(cx + ex * 0.5f - Eps);
            var z0 = (int)Math.Floor(cz - ez * 0.5f + Eps);
            var z1 = (int)Math.Floor(cz + ez * 0.5f - Eps);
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
            var taken = new Dictionary<Int3, string>();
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
                foreach (var cell in Cells(prop, type))
                {
                    if (level.IsSolid(cell))
                    {
                        problems.Add($"реквизит '{prop.Id}': клетка {cell} занята блоком");
                        break;
                    }

                    if (taken.TryGetValue(cell, out var other))
                    {
                        problems.Add($"реквизит '{prop.Id}': клетка {cell} занята реквизитом '{other}'");
                        break;
                    }

                    taken[cell] = prop.Id;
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
