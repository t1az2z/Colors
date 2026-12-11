using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>Пучок травы: точка корня, поворот вокруг вертикали (градусы), высота и ширина, случайное число 0..1.</summary>
    public readonly struct GrassClump
    {
        public readonly Int3 Cell;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float Yaw;
        public readonly float Height;
        public readonly float Width;
        public readonly float Seed;

        /// <summary>Расстояние до ближайшей стены по горизонтали, м (∞ — стен рядом нет).</summary>
        public readonly float WallDistance;

        public GrassClump(Int3 cell, float x, float y, float z, float yaw, float height, float width, float seed, float wallDistance)
        {
            Cell = cell;
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
            Height = height;
            Width = width;
            Seed = seed;
            WallDistance = wallDistance;
        }
    }

    /// <summary>
    /// Раскладка густой травы (<see cref="GrassConfig"/>): пучки на верхах блоков с травяной поверхностью. Плотность —
    /// по плотности россыпи блока (<see cref="Block.Scatter"/>: «нет» — без травы). Высота пучка растёт к стене:
    /// стена — полный блок карты на слое над травой в соседних столбцах или твёрдый (<see cref="PropBox.Blocking"/>)
    /// реквизит выше <see cref="GrassConfig.PropWallHeight"/>, стоящий на этом уровне. Травы нет там же, где нет россыпи
    /// (<see cref="ScatterLayout"/>): над блоком что-то стоит, под реквизитом, у костров и других объектов карты.
    /// Детерминирована от координат клетки.
    /// </summary>
    public static class GrassLayout
    {
        private readonly struct Rect
        {
            public readonly float MinX, MaxX, MinZ, MaxZ;

            public Rect(float minX, float maxX, float minZ, float maxZ)
            {
                MinX = minX;
                MaxX = maxX;
                MinZ = minZ;
                MaxZ = maxZ;
            }

            public float Distance(float x, float z)
            {
                var dx = Math.Max(Math.Max(MinX - x, 0f), x - MaxX);
                var dz = Math.Max(Math.Max(MinZ - z, 0f), z - MaxZ);
                return (float)Math.Sqrt(dx * dx + dz * dz);
            }
        }

        public static List<GrassClump> Build(VoxelLevel level, GrassConfig grass, IReadOnlyList<PropBox> props, ScatterConfig scatter)
        {
            if (level == null)
                return new List<GrassClump>();
            return Build(LayoutContext.Create(level, props, scatter), grass, level.Blocks);
        }

        /// <summary>
        /// Трава только на клетках <paramref name="cells"/> (например, блоки одного куска мира, <see cref="WorldChunk.Blocks"/>);
        /// стены, реквизит и расчистки — из всего мира, поэтому по кускам выходит то же, что целиком.
        /// </summary>
        public static List<GrassClump> Build(LayoutContext context, GrassConfig grass, IEnumerable<KeyValuePair<Int3, Block>> cells)
        {
            var result = new List<GrassClump>();
            if (context == null || cells == null || grass == null || grass.Surfaces == null || grass.Surfaces.Count == 0)
                return result;
            var level = context.Level;
            var scatter = context.Scatter;
            var props = context.PropIndex;
            var surfaces = new HashSet<string>(grass.Surfaces);
            var reach = (int)Math.Ceiling(grass.WallRadius);
            var walls = new List<Rect>();
            var near = new List<List<PropBox>>();
            var margin = grass.Margin;

            foreach (var kv in cells)
            {
                var cell = kv.Key;
                var block = kv.Value;
                if (block.Surface == null || !surfaces.Contains(block.Surface) || block.Shape == BlockShape.Decor)
                    continue;
                if (level.Has(cell.Above))
                    continue;
                var expected = grass.PerCell(block.Scatter);
                if (expected <= 0f)
                    continue;

                var smooth = SurfaceSmoothing.TryGetCorners(level, cell, out var corners);
                var cellTop = cell.Y + BlockShapes.TopAt(block.Shape, block.Rotation, 0.5f, 0.5f);
                CollectWalls(level, cell, reach, props, near, cellTop, grass.PropWallHeight, walls);

                var seed = ScatterLayout.Hash(cell.X * 7 + 3, cell.Y, cell.Z * 13 + 5);
                var count = (int)Math.Floor(expected);
                if (ScatterLayout.Next(ref seed) < expected - count)
                    count++;

                for (int i = 0; i < count; i++)
                {
                    // стратифицированно: сетка ~√count на клетку плюс сдвиг — ровнее чистого шума, без проплешин
                    var side = (int)Math.Ceiling(Math.Sqrt(count));
                    var gx = i % side;
                    var gz = i / side;
                    var u = (gx + ScatterLayout.Next(ref seed)) / side;
                    var v = (gz + ScatterLayout.Next(ref seed)) / Math.Max(1, (count + side - 1) / side);
                    u = margin + (1f - 2f * margin) * Math.Min(u, 0.999f);
                    v = margin + (1f - 2f * margin) * Math.Min(v, 0.999f);
                    var yaw = ScatterLayout.Next(ref seed) * 360f;
                    var hj = ScatterLayout.Next(ref seed) * 2f - 1f;
                    var wj = ScatterLayout.Next(ref seed) * 2f - 1f;
                    var rnd = ScatterLayout.Next(ref seed);
                    var x = cell.X + u;
                    var z = cell.Z + v;
                    var top = smooth ? SurfaceSmoothing.MeshHeightAt(corners, u, v) : cell.Y + BlockShapes.TopAt(block.Shape, block.Rotation, u, v);
                    if (context.UnderProp(x, top, z, scatter.PropPadding) ||
                        context.Cleared(x, top, z, scatter.ClearanceHeight))
                        continue;
                    var wall = float.PositiveInfinity;
                    foreach (var r in walls)
                        wall = Math.Min(wall, r.Distance(x, z));
                    var height = grass.HeightAt(wall) * (1f + hj * grass.HeightJitter);
                    var width = 1f + wj * grass.WidthJitter;
                    result.Add(new GrassClump(cell, x, top, z, yaw, height, width, rnd, wall));
                }
            }

            return result;
        }

        /// <summary>Стены вокруг клетки: полные блоки на слое над ней в радиусе и твёрдый реквизит этого уровня.</summary>
        private static void CollectWalls(VoxelLevel level, Int3 cell, int reach, PlanarIndex<PropBox> props,
            List<List<PropBox>> near, float top, float propHeight, List<Rect> walls)
        {
            walls.Clear();
            var y = cell.Y + 1;
            for (int dx = -reach; dx <= reach; dx++)
            for (int dz = -reach; dz <= reach; dz++)
            {
                if (dx == 0 && dz == 0)
                    continue;
                var c = new Int3(cell.X + dx, y, cell.Z + dz);
                if (level.IsFull(c))
                    walls.Add(new Rect(c.X, c.X + 1, c.Z, c.Z + 1));
            }

            if (props == null || props.Count == 0)
                return;
            var cx = cell.X + 0.5f;
            var cz = cell.Z + 0.5f;
            // Ячейки индекса могут повторить коробку — для расстояния до ближайшей стены это не важно.
            props.Collect(cx - reach - 1, cz - reach - 1, cx + reach + 1, cz + reach + 1, near);
            foreach (var list in near)
            foreach (var p in list)
            {
                if (!p.Blocking || p.Size.H < propHeight || Math.Abs(p.Base - top) > 0.5f)
                    continue;
                if (p.MaxX < cx - reach - 1 || p.MinX > cx + reach + 1 || p.MaxZ < cz - reach - 1 || p.MinZ > cz + reach + 1)
                    continue;
                walls.Add(new Rect(p.MinX, p.MaxX, p.MinZ, p.MaxZ));
            }
        }
    }
}
