using System;
using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>
    /// Карта мира сверху: для каждого столбца клеток — высота верха, регион и цвет верхнего блока. Строит
    /// <see cref="WorldLayout.Build"/>; по ней отладка показывает имя локации под игроком и карту на M
    /// (<c>Scripts/UI/WorldDebugView</c>). Столбец без блоков — пусто (<see cref="Empty"/>).
    /// </summary>
    public sealed class WorldMap
    {
        /// <summary>Высота пустого столбца.</summary>
        public const short Empty = short.MinValue;

        public int MinX { get; }
        public int MinZ { get; }
        public int Width { get; }
        public int Depth { get; }

        /// <summary>Самый низкий и самый высокий верх столбца на карте (клетки).</summary>
        public int MinTop { get; private set; }
        public int MaxTop { get; private set; }

        /// <summary>Id регионов: номер региона столбца <c>n</c> — это <c>RegionIds[n - 1]</c>, 0 — нет региона.</summary>
        public IReadOnlyList<string> RegionIds => regionIds;

        /// <summary>Id цветов верхних блоков: номер <c>n</c> — <c>ColorIds[n - 1]</c>, 0 — цвет мира по умолчанию.</summary>
        public IReadOnlyList<string> ColorIds => colorIds;

        private readonly short[] tops;
        private readonly byte[] regions;
        private readonly byte[] colors;
        private readonly List<string> regionIds = new List<string>();
        private readonly List<string> colorIds = new List<string>();

        private WorldMap(int minX, int minZ, int width, int depth)
        {
            MinX = minX;
            MinZ = minZ;
            Width = width;
            Depth = depth;
            tops = new short[width * depth];
            regions = new byte[width * depth];
            colors = new byte[width * depth];
            for (int i = 0; i < tops.Length; i++)
                tops[i] = Empty;
        }

        /// <param name="owner">Регион каждой клетки (id); клетка без записи — без региона.</param>
        public static WorldMap Build(IReadOnlyDictionary<Int3, Block> blocks, IReadOnlyDictionary<Int3, string> owner)
        {
            if (blocks == null)
                throw new ArgumentNullException(nameof(blocks));
            if (blocks.Count == 0)
                return new WorldMap(0, 0, 0, 0);
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (var c in blocks.Keys)
            {
                if (c.X < minX) minX = c.X;
                if (c.Z < minZ) minZ = c.Z;
                if (c.X > maxX) maxX = c.X;
                if (c.Z > maxZ) maxZ = c.Z;
            }

            var map = new WorldMap(minX, minZ, maxX - minX + 1, maxZ - minZ + 1);
            var regionIndex = new Dictionary<string, byte>();
            var colorIndex = new Dictionary<string, byte>();
            int lo = int.MaxValue, hi = int.MinValue;
            foreach (var kv in blocks)
            {
                if (kv.Value.Shape == BlockShape.Decor)
                    continue;
                var c = kv.Key;
                var i = (c.Z - minZ) * map.Width + (c.X - minX);
                var top = c.Y + 1;
                if (top <= map.tops[i])
                    continue;
                map.tops[i] = (short)Math.Max(short.MinValue + 1, Math.Min(short.MaxValue, top));
                map.regions[i] = owner != null && owner.TryGetValue(c, out var r) ? Index(r, regionIndex, map.regionIds) : (byte)0;
                map.colors[i] = Index(kv.Value.Color, colorIndex, map.colorIds);
                if (top < lo) lo = top;
                if (top > hi) hi = top;
            }

            map.MinTop = lo == int.MaxValue ? 0 : lo;
            map.MaxTop = hi == int.MinValue ? 0 : hi;
            return map;
        }

        private static byte Index(string id, Dictionary<string, byte> index, List<string> list)
        {
            if (string.IsNullOrEmpty(id))
                return 0;
            if (index.TryGetValue(id, out var n))
                return n;
            // 255 разных значений хватает с запасом (регионов ~10, цветов ~12); дальше — «без метки».
            if (list.Count >= byte.MaxValue)
                return 0;
            list.Add(id);
            n = (byte)list.Count;
            index[id] = n;
            return n;
        }

        public bool Contains(int x, int z) => x >= MinX && z >= MinZ && x < MinX + Width && z < MinZ + Depth;

        private int IndexOf(int x, int z) => (z - MinZ) * Width + (x - MinX);

        /// <summary>Верх столбца (клетки) или <see cref="Empty"/>.</summary>
        public int TopAt(int x, int z) => Contains(x, z) ? tops[IndexOf(x, z)] : Empty;

        /// <summary>Регион верхнего блока столбца или null.</summary>
        public string RegionAt(int x, int z)
        {
            if (!Contains(x, z))
                return null;
            var n = regions[IndexOf(x, z)];
            return n == 0 ? null : regionIds[n - 1];
        }

        /// <summary>Цвет верхнего блока столбца (id из Colors.json) или null — цвет мира.</summary>
        public string ColorAt(int x, int z)
        {
            if (!Contains(x, z))
                return null;
            var n = colors[IndexOf(x, z)];
            return n == 0 ? null : colorIds[n - 1];
        }

        /// <summary>
        /// Регион под точкой мира (м): столбец под точкой, а если он пуст (прыжок над пропастью, вода) — ближайший
        /// непустой столбец в радиусе <paramref name="searchRadius"/> клеток. Null — вокруг пусто.
        /// </summary>
        public string RegionNear(float x, float z, int searchRadius = 6)
        {
            var cx = (int)Math.Floor(x);
            var cz = (int)Math.Floor(z);
            var here = RegionAt(cx, cz);
            if (here != null)
                return here;
            string best = null;
            var bestDist = int.MaxValue;
            for (int dz = -searchRadius; dz <= searchRadius; dz++)
            for (int dx = -searchRadius; dx <= searchRadius; dx++)
            {
                var d = dx * dx + dz * dz;
                if (d >= bestDist || d > searchRadius * searchRadius)
                    continue;
                var r = RegionAt(cx + dx, cz + dz);
                if (r == null)
                    continue;
                best = r;
                bestDist = d;
            }

            return best;
        }
    }
}
