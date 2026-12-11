using System;
using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>
    /// Плоский сеточный индекс прямоугольников по горизонтали (ячейка <see cref="Cell"/> клеток): запрос возвращает только
    /// то, что лежит рядом. Нужен раскладкам травы и россыпи — без него каждая точка перебирала весь реквизит и все
    /// расчистки мира, и время росло быстрее мира (замер стриминга: трава ×91 на 10 копиях среза).
    /// </summary>
    public sealed class PlanarIndex<T>
    {
        public const int Cell = 8;

        private static readonly List<T> Empty = new List<T>();
        private readonly Dictionary<(int, int), List<T>> buckets = new Dictionary<(int, int), List<T>>();

        public int Count { get; private set; }

        public void Add(T item, float minX, float minZ, float maxX, float maxZ)
        {
            var x0 = Bucket(minX);
            var x1 = Bucket(maxX);
            var z0 = Bucket(minZ);
            var z1 = Bucket(maxZ);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                if (!buckets.TryGetValue((x, z), out var list))
                    buckets[(x, z)] = list = new List<T>();
                list.Add(item);
            }

            Count++;
        }

        /// <summary>Всё, что задевает ячейку точки (x, z). Элемент, вставленный с запасом, найдётся и у края.</summary>
        public List<T> At(float x, float z) => buckets.TryGetValue((Bucket(x), Bucket(z)), out var list) ? list : Empty;

        /// <summary>Ячейки, которые задевает прямоугольник (элемент может попасться несколько раз).</summary>
        public void Collect(float minX, float minZ, float maxX, float maxZ, List<List<T>> into)
        {
            into.Clear();
            var x0 = Bucket(minX);
            var x1 = Bucket(maxX);
            var z0 = Bucket(minZ);
            var z1 = Bucket(maxZ);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (buckets.TryGetValue((x, z), out var list))
                    into.Add(list);
        }

        private static int Bucket(float v) => (int)Math.Floor(v / Cell);
    }

    /// <summary>
    /// Общие данные раскладок травы, россыпи и осыпи одного мира: реквизит и расчистки в сеточных индексах. Строится один
    /// раз на мир и переиспользуется для каждого куска (<see cref="WorldChunks"/>).
    /// </summary>
    public sealed class LayoutContext
    {
        public VoxelLevel Level { get; }
        public IReadOnlyList<PropBox> Props { get; }
        public Configs.ScatterConfig Scatter { get; }

        /// <summary>Коробки реквизита, вставлены с запасом <see cref="Configs.ScatterConfig.PropPadding"/>.</summary>
        internal PlanarIndex<PropBox> PropIndex { get; } = new PlanarIndex<PropBox>();

        /// <summary>Расчистки у объектов, вставлены по своему кругу.</summary>
        internal PlanarIndex<ScatterLayout.Clearing> ClearIndex { get; } = new PlanarIndex<ScatterLayout.Clearing>();

        private LayoutContext(VoxelLevel level, IReadOnlyList<PropBox> props, Configs.ScatterConfig scatter)
        {
            Level = level;
            Props = props ?? Array.Empty<PropBox>();
            Scatter = scatter ?? new Configs.ScatterConfig();
        }

        public static LayoutContext Create(VoxelLevel level, IReadOnlyList<PropBox> props, Configs.ScatterConfig scatter)
        {
            var ctx = new LayoutContext(level, props, scatter);
            var pad = Math.Max(0f, ctx.Scatter.PropPadding);
            foreach (var p in ctx.Props)
                ctx.PropIndex.Add(p, p.MinX - pad, p.MinZ - pad, p.MaxX + pad, p.MaxZ + pad);
            foreach (var c in ScatterLayout.Clearings(level, ctx.Scatter))
                ctx.ClearIndex.Add(c, c.X - c.Radius, c.Z - c.Radius, c.X + c.Radius, c.Z + c.Radius);
            return ctx;
        }

        internal bool UnderProp(float x, float y, float z, float pad)
        {
            foreach (var p in PropIndex.At(x, z))
            {
                if (y < p.Base - 0.5f || y > p.Top + 0.01f)
                    continue;
                if (x > p.MinX - pad && x < p.MaxX + pad && z > p.MinZ - pad && z < p.MaxZ + pad)
                    return true;
            }

            return false;
        }

        internal bool Cleared(float x, float y, float z, float height)
        {
            foreach (var c in ClearIndex.At(x, z))
            {
                if (Math.Abs(c.Y - y) > height)
                    continue;
                var dx = c.X - x;
                var dz = c.Z - z;
                if (dx * dx + dz * dz < c.Radius * c.Radius)
                    return true;
            }

            return false;
        }
    }
}
