using System;

namespace ColorsAction.Level
{
    /// <summary>Открытые верхние рёбра блока (сторона, где сосед ниже или пусто).</summary>
    [Flags]
    public enum EdgeMask
    {
        None = 0,
        XNeg = 1,
        XPos = 2,
        ZNeg = 4,
        ZPos = 8
    }

    /// <summary>
    /// Скосы верхних рёбер раскрытых блоков (Reveal.json <c>edges</c>): где можно ставить скос и какой он у угла.
    /// Меш (VoxelMesher) хранит вершины куба и сдвиг скоса отдельно — шейдер Terrain прижимает их к кубу в закрытой зоне
    /// и выпускает с панчем при раскрытии. Коллизия — по кубу (меш не меняется), граница прыжка не смещается.
    /// Только полный куб с раскраской и открытым верхом; скос — наружу-вниз по открытым сторонам, не больше
    /// <see cref="MaxSize"/>. Размер у каждого угла свой (сколы), от мировой точки угла — у соседних блоков совпадает.
    /// </summary>
    public static class EdgeBevel
    {
        /// <summary>Самый большой скос по горизонтали и вертикали, м.</summary>
        public const float MaxSize = 0.12f;

        public static float Clamp(float size) => Math.Max(0f, Math.Min(MaxSize, size));

        /// <summary>Можно ли скашивать блок: полный куб с поверхностью или телом (грейбокс без раскраски — нет).</summary>
        public static bool CanBevel(Block block) =>
            block.Shape == BlockShape.Full && (block.Surface != null || block.Body != null);

        /// <summary>
        /// Открытые рёбра верха клетки <paramref name="c"/>: <paramref name="covers"/> — закрывает ли соседняя клетка
        /// грань (так же, как отсекает грани меш). Верх закрыт — рёбер нет.
        /// </summary>
        public static EdgeMask OpenEdges(Int3 c, Func<Int3, bool> covers)
        {
            if (covers == null || covers(c.Above))
                return EdgeMask.None;
            var mask = EdgeMask.None;
            if (!covers(new Int3(c.X - 1, c.Y, c.Z)))
                mask |= EdgeMask.XNeg;
            if (!covers(new Int3(c.X + 1, c.Y, c.Z)))
                mask |= EdgeMask.XPos;
            if (!covers(new Int3(c.X, c.Y, c.Z - 1)))
                mask |= EdgeMask.ZNeg;
            if (!covers(new Int3(c.X, c.Y, c.Z + 1)))
                mask |= EdgeMask.ZPos;
            return mask;
        }

        /// <summary>Скос у угла в мировой точке (x, z): от 0.6 до 1 размера — неровный край, «сколы».</summary>
        public static float SizeAt(float x, float z, float size)
        {
            var h = Hash((int)Math.Round(x * 4f), (int)Math.Round(z * 4f));
            return Clamp(size) * (0.6f + 0.4f * h);
        }

        /// <summary>
        /// Сдвиг вершины верха в углу (<paramref name="ux"/>, <paramref name="uz"/> — 0 или 1 внутри клетки) к центру
        /// по открытым сторонам, м.
        /// </summary>
        public static (float dx, float dz) TopInset(int ux, int uz, EdgeMask open, float s)
        {
            float dx = 0f, dz = 0f;
            if (ux == 0 && (open & EdgeMask.XNeg) != 0) dx = s;
            if (ux == 1 && (open & EdgeMask.XPos) != 0) dx = -s;
            if (uz == 0 && (open & EdgeMask.ZNeg) != 0) dz = s;
            if (uz == 1 && (open & EdgeMask.ZPos) != 0) dz = -s;
            return (dx, dz);
        }

        /// <summary>Сторона открыта: верхние вершины её грани опускаются на скос.</summary>
        public static bool Drops(EdgeMask open, int dx, int dz) =>
            dx < 0 ? (open & EdgeMask.XNeg) != 0 :
            dx > 0 ? (open & EdgeMask.XPos) != 0 :
            dz < 0 ? (open & EdgeMask.ZNeg) != 0 :
            dz > 0 && (open & EdgeMask.ZPos) != 0;

        private static float Hash(int x, int z)
        {
            unchecked
            {
                var h = (uint)(x * 73856093) ^ (uint)(z * 19349663);
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return (h & 0xFFFF) / 65535f;
            }
        }
    }
}
