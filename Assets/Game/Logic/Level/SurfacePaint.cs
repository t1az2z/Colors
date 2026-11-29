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

        /// <summary>
        /// Вариативность слоя верха для шейдера (Surfaces.json "look"); у слоя без неё — пустая (<see cref="LayerLook.None"/>).
        /// Слой с несколькими поверхностями берёт вид первой.
        /// </summary>
        public LayerLook Look(int layer) => looks.TryGetValue(layer, out var look) ? look : default;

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
    /// B — 255, если в столбце есть блок, A — 0 (запас под зону раскрытия мира).
    /// Пиксель верхней грани смешивает свою клетку с тремя соседними; сосед на другой высоте (обрыв, уступ) в смешивание
    /// не идёт. Свою клетку шейдер берёт из вершины, поэтому блок под навесом тоже красится правильно.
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

        public static SurfaceMap Build(VoxelLevel level, int floor, SurfaceLayers layers)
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
            }

            return map;
        }

        public int IndexOf(int x, int z) => (z - MinZ) * Width + (x - MinX);
    }
}
