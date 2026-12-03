using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>
    /// Слои раскраски: id поверхности (<see cref="Block.Surface"/>) → номера текстур верха и боков в массиве текстур
    /// шейдера ColorsAction/Terrain. Слой 0 — грейбокс (серый мир / игровой цвет блока), слой k ≥ 1 — кадр k−1 массива.
    /// Порядок кадров — список ключей вида (Resources/Surfaces/SurfaceArrayKeys.json, пишет Tools/Art/make_surface_textures.py).
    /// Ключ, которого нет в массиве, и неизвестная поверхность дают грейбокс.
    /// </summary>
    public sealed class SurfaceLayers
    {
        public const int Grey = 0;

        /// <summary>Слои одной поверхности.</summary>
        public readonly struct Pair
        {
            public readonly int Top;
            public readonly int Side;

            public Pair(int top, int side)
            {
                Top = top;
                Side = side;
            }
        }

        private readonly Dictionary<string, Pair> bySurface = new Dictionary<string, Pair>();

        /// <summary>Поверхности из карты или каталога, для которых вида нет (для предупреждений).</summary>
        public readonly List<string> Missing = new List<string>();

        public SurfaceLayers(IReadOnlyDictionary<string, SurfaceConfig> catalog, IReadOnlyList<string> arrayKeys)
        {
            var slices = new Dictionary<string, int>(StringComparer.Ordinal);
            if (arrayKeys != null)
            {
                for (int i = 0; i < arrayKeys.Count; i++)
                {
                    if (!string.IsNullOrEmpty(arrayKeys[i]) && !slices.ContainsKey(arrayKeys[i]))
                        slices[arrayKeys[i]] = i + 1;
                }
            }

            if (catalog == null)
                return;
            foreach (var kv in SurfaceContrast.SideLooks(catalog))
            {
                var side = Layer(slices, kv.Key);
                if (side != Grey && !sideLooks.ContainsKey(side))
                    sideLooks[side] = new SideLayerLook(kv.Value);
            }

            foreach (var kv in catalog)
            {
                var s = kv.Value;
                var top = Layer(slices, s.Top);
                var side = string.IsNullOrEmpty(s.Side) ? top : Layer(slices, s.Side);
                if (top == Grey && !string.IsNullOrEmpty(s.Top))
                    Missing.Add($"{kv.Key}: {s.Top}");
                if (side == Grey && !string.IsNullOrEmpty(s.Side))
                    Missing.Add($"{kv.Key}: {s.Side}");
                bySurface[kv.Key] = new Pair(top, side);

                var look = s.Look;
                if (look == null || top == Grey || looks.ContainsKey(top))
                    continue;
                var variant = Layer(slices, look.Variant);
                if (variant == Grey && !string.IsNullOrEmpty(look.Variant))
                    Missing.Add($"{kv.Key}: {look.Variant}");
                looks[top] = new LayerLook(look, variant);
            }
        }

        private readonly Dictionary<int, LayerLook> looks = new Dictionary<int, LayerLook>();
        private readonly Dictionary<int, SideLayerLook> sideLooks = new Dictionary<int, SideLayerLook>();

        /// <summary>
        /// Оттенок слоя, когда он идёт на бока (Surfaces.json <c>sideTint</c>, <see cref="SurfaceContrast.SideLooks"/>);
        /// без него — <see cref="SideLayerLook.None"/> (белый, насыщенность 1).
        /// </summary>
        public SideLayerLook SideLook(int layer) => sideLooks.TryGetValue(layer, out var look) ? look : SideLayerLook.None;

        /// <summary>Вид слоя на боках: оттенок × яркость (линейный цвет) и насыщенность.</summary>
        public readonly struct SideLayerLook
        {
            public readonly SurfaceColor Tint;
            public readonly float Saturation;

            public SideLayerLook(SurfaceColor tint, float saturation)
            {
                Tint = tint;
                Saturation = saturation;
            }

            public SideLayerLook(SurfaceLook look)
                : this(SurfaceColor.ParseOrWhite(look.SideTint) * look.SideBrightness, look.SideSaturation)
            {
            }

            public static SideLayerLook None => new SideLayerLook(SurfaceColor.White, 1f);
        }

        /// <summary>
        /// Вариативность слоя верха для шейдера (Surfaces.json "look"); у слоя без неё — пустая (<see cref="LayerLook.None"/>).
        /// Слой с несколькими поверхностями берёт вид первой.
        /// </summary>
        public LayerLook Look(int layer) => looks.TryGetValue(layer, out var look) ? look : default;

        /// <summary>Задан ли у слоя верха вид (иначе <see cref="Look"/> — пустой, оттенка нет).</summary>
        public bool HasLook(int layer) => looks.ContainsKey(layer);

        /// <summary>Вид одного слоя массива в числах шейдера.</summary>
        public readonly struct LayerLook
        {
            public const int FlagRotate = 1;
            public const int FlagStochastic = 2;

            public readonly float Size;
            public readonly int Variant;
            public readonly int Flags;
            public readonly float Macro;
            public readonly float Hue;
            public readonly float Value;
            public readonly float VariantScale;
            public readonly float Brightness;

            /// <summary>Оттенок (линейный цвет, белый — без оттенка) и насыщенность верха; оттенок клеток варианта.</summary>
            public readonly SurfaceColor Tint;
            public readonly float Saturation;
            public readonly SurfaceColor VariantTint;

            /// <summary>Мох в швах: цвет (линейный), доля, порог высоты, мягкость, размер пятен (м), сила; доля 0 — нет.</summary>
            public readonly SurfaceColor MossColor;
            public readonly float MossAmount;
            public readonly float MossHeight;
            public readonly float MossSoftness;
            public readonly float MossScale;
            public readonly float MossStrength;

            public LayerLook(SurfaceLook look, int variant)
            {
                Size = look.Size;
                Variant = variant;
                Flags = (look.Rotate ? FlagRotate : 0) | (look.Stochastic && !look.Rotate ? FlagStochastic : 0);
                Macro = look.Macro;
                Hue = look.Hue;
                Value = look.Value;
                VariantScale = look.VariantScale;
                Brightness = look.Brightness;
                Tint = SurfaceColor.ParseOrWhite(look.Tint);
                Saturation = look.Saturation;
                VariantTint = look.VariantTint != null ? SurfaceColor.ParseOrWhite(look.VariantTint) : Tint;
                var moss = look.Moss;
                MossColor = SurfaceColor.ParseOrWhite(moss?.Color);
                MossAmount = moss?.Amount ?? 0f;
                MossHeight = moss?.Height ?? 0f;
                MossSoftness = moss?.Softness ?? 1f;
                MossScale = moss?.NoiseScale ?? 1f;
                MossStrength = moss?.Strength ?? 0f;
            }

            public bool None => Size == 0f && Variant == Grey && Flags == 0 && Macro == 0f && Hue == 0f && Value == 0f;
        }

        private static int Layer(Dictionary<string, int> slices, string key) =>
            !string.IsNullOrEmpty(key) && slices.TryGetValue(key, out var layer) ? layer : Grey;

        /// <summary>Слои поверхности; null или неизвестная — грейбокс.</summary>
        public Pair Of(string surface) =>
            surface != null && bySurface.TryGetValue(surface, out var pair) ? pair : default;

        /// <summary>
        /// Слои блока: верх — поверхность верха (нет — верх тела), бока — тело (нет — бока поверхности верха).
        /// Трава на камне: верх травы, бока камня; травяная кромка сверху боков — по <see cref="Pair.Top"/>.
        /// </summary>
        public Pair Of(Block block)
        {
            var cover = Of(block.Surface);
            if (block.Body == null)
                return cover;
            var body = Of(block.Body);
            return new Pair(block.Surface != null ? cover.Top : body.Top, body.Side);
        }

        /// <summary>Есть ли на уровне хоть один блок с поверхностью, у которой есть вид.</summary>
        public bool AnyPainted(VoxelLevel level)
        {
            foreach (var b in level.Blocks.Values)
            {
                var p = Of(b);
                if (p.Top != Grey || p.Side != Grey)
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Карта поверхностей этажа для шейдера ColorsAction/Terrain: пиксель на столбец клеток (x, z), RGBA8:
    /// R — слой верха самого верхнего блока столбца в этаже, G — высота его верха (четверти метра, по модулю 256),
    /// B — 255, если в столбце есть блок, A — зона раскрытия столбца (<see cref="RevealTriggers.IndexByColumn"/>, 0 — вне
    /// зон) + <see cref="NearBorderFlag"/>, если у столбца есть сосед (из 8) этого этажа в другой зоне.
    /// Пиксель верхней грани смешивает свою клетку с тремя соседними; сосед на другой высоте (обрыв, уступ) в смешивание
    /// не идёт. Свою клетку шейдер берёт из вершины, поэтому блок под навесом тоже красится правильно.
    /// Граница раскрытой зоны (шейдер, Reveal.json <c>border</c>): только у столбцов с флагом шейдер смотрит зоны 8
    /// соседей той же высоты и смешивает их раскрытие с рваной кромкой; у остальных — зона из вершины, как раньше.
    /// По краю — пустая рамка в 1 пиксель.
    /// </summary>
    public sealed class SurfaceMap
    {
        public int MinX { get; private set; }
        public int MinZ { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }

        /// <summary>RGBA8, строки по Z снизу вверх: индекс (z − MinZ) · Width + (x − MinX).</summary>
        public byte[] Pixels { get; private set; } = Array.Empty<byte>();

        /// <summary>Код высоты для канала G (четверти метра, по модулю 256) — так же декодирует шейдер.</summary>
        public static byte HeightCode(float height) => (byte)((int)Math.Round(height * 4f) & 255);

        /// <summary>Высота верха блока в центре клетки (со сглаживанием ступенек, как у меша).</summary>
        public static float TopHeight(VoxelLevel level, Int3 cell, Block block)
        {
            if (SurfaceSmoothing.TryGetCorners(level, cell, out var corners))
                return corners.Center;
            return cell.Y + BlockShapes.CenterTop(block.Shape);
        }

        /// <summary>Бит канала A: рядом граница зон раскрытия.</summary>
        public const byte NearBorderFlag = 128;

        /// <summary>Номер зоны в канале A — до 127 (шейдер знает 63).</summary>
        public const int MaxZone = 127;

        /// <param name="zones">Зона раскрытия по столбцу; null — все 0 (карта без зон).</param>
        public static SurfaceMap Build(VoxelLevel level, int floor, SurfaceLayers layers, IReadOnlyDictionary<Column, int> zones = null)
        {
            var (from, to) = level.FloorRange(floor);
            var tops = new Dictionary<(int x, int z), Int3>();
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (var kv in level.Blocks)
            {
                var c = kv.Key;
                if (c.Y < from || c.Y >= to || !BlockShapes.IsSolid(kv.Value.Shape))
                    continue;
                if (!tops.TryGetValue((c.X, c.Z), out var top) || c.Y > top.Y)
                    tops[(c.X, c.Z)] = c;
                minX = Math.Min(minX, c.X);
                minZ = Math.Min(minZ, c.Z);
                maxX = Math.Max(maxX, c.X);
                maxZ = Math.Max(maxZ, c.Z);
            }

            var map = new SurfaceMap();
            if (tops.Count == 0)
            {
                map.Width = map.Height = 1;
                map.Pixels = new byte[4];
                return map;
            }

            map.MinX = minX - 1;
            map.MinZ = minZ - 1;
            map.Width = maxX - minX + 3;
            map.Height = maxZ - minZ + 3;
            map.Pixels = new byte[map.Width * map.Height * 4];
            foreach (var kv in tops)
            {
                var cell = kv.Value;
                level.TryGet(cell, out var block);
                var i = map.IndexOf(cell.X, cell.Z) * 4;
                map.Pixels[i] = (byte)Math.Min(255, layers.Of(block).Top);
                map.Pixels[i + 1] = HeightCode(TopHeight(level, cell, block));
                map.Pixels[i + 2] = 255;
                map.Pixels[i + 3] = ZoneCode(tops, zones, cell.X, cell.Z);
            }

            return map;
        }

        private static int ZoneAt(IReadOnlyDictionary<Column, int> zones, int x, int z) =>
            zones != null && zones.TryGetValue(new Column(x, z), out var i) ? Math.Min(i, MaxZone) : 0;

        private static byte ZoneCode(Dictionary<(int x, int z), Int3> tops, IReadOnlyDictionary<Column, int> zones, int x, int z)
        {
            if (zones == null || zones.Count == 0)
                return 0;
            var own = ZoneAt(zones, x, z);
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if ((dx != 0 || dz != 0) && tops.ContainsKey((x + dx, z + dz)) && ZoneAt(zones, x + dx, z + dz) != own)
                    return (byte)(own | NearBorderFlag);
            }

            return (byte)own;
        }

        public int IndexOf(int x, int z) => (z - MinZ) * Width + (x - MinX);
    }
}
