using System;
using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>Ближайшая граница с чужой зоной раскрытия: номер той зоны (−1 — границы рядом нет) и расстояние до неё, м.</summary>
    public readonly struct RevealBorder
    {
        public readonly int Zone;
        public readonly float Distance;

        public RevealBorder(int zone, float distance)
        {
            Zone = zone;
            Distance = distance;
        }

        public static RevealBorder None => new RevealBorder(-1, float.PositiveInfinity);

        public bool IsNone => Zone < 0;

        /// <summary>
        /// Для шейдеров (Reveal.hlsl, <c>RevealBorderFade</c>): x — номер зоны + 1 (0 — границы нет), y — расстояние, м.
        /// </summary>
        public (float zonePlusOne, float distance) Packed => IsNone ? (0f, 0f) : (Zone + 1f, Distance);

        public override string ToString() => IsNone ? "none" : $"zone {Zone} at {Distance:0.00} m";
    }

    /// <summary>
    /// Граница зон раскрытия для растений (густая трава <see cref="GrassLayout"/>, россыпь <see cref="ScatterLayout"/>):
    /// у точки на верхе клетки — ближайший столбец другой зоны (вне зон — зона 0) на той же высоте в пределах
    /// <c>range</c> м. Пока та зона закрыта, растения у границы редеют и ниже (шейдеры, Reveal.json <c>border</c>);
    /// когда раскрыта — границы нет. Столбец другой зоны выше или ниже (стена, обрыв) — не граница: там она идёт по ребру.
    /// Детерминировано; на карте без зон границ нет.
    /// </summary>
    public sealed class RevealBorders
    {
        private readonly VoxelLevel level;
        private readonly IReadOnlyDictionary<Column, int> zones;
        private readonly int reach;
        private readonly float range;

        private Int3 cachedCell;
        private bool hasCache;
        private readonly List<(int zone, int x, int z)> candidates = new List<(int, int, int)>();

        public RevealBorders(VoxelLevel level, IReadOnlyDictionary<Column, int> zones, float range)
        {
            this.level = level;
            this.zones = zones;
            this.range = Math.Max(0f, range);
            reach = (int)Math.Ceiling(this.range);
        }

        /// <summary>Есть ли на карте зоны вообще (без них <see cref="At"/> всегда <see cref="RevealBorder.None"/>).</summary>
        public bool Active => level != null && zones != null && zones.Count > 0 && range > 0f;

        public int ZoneOf(int x, int z) => zones != null && zones.TryGetValue(new Column(x, z), out var i) ? i : 0;

        /// <summary>Граница для точки (<paramref name="x"/>, <paramref name="z"/>) на верхе блока <paramref name="cell"/>.</summary>
        public RevealBorder At(Int3 cell, float x, float z)
        {
            if (!Active)
                return RevealBorder.None;
            if (!hasCache || cachedCell != cell)
                Collect(cell);
            var best = RevealBorder.None;
            foreach (var (zone, cx, cz) in candidates)
            {
                var dx = Math.Max(Math.Max(cx - x, 0f), x - (cx + 1));
                var dz = Math.Max(Math.Max(cz - z, 0f), z - (cz + 1));
                var d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d <= range && d < best.Distance)
                    best = new RevealBorder(zone, d);
            }

            return best;
        }

        /// <summary>Столбцы чужих зон рядом с клеткой, у которых верх на той же высоте.</summary>
        private void Collect(Int3 cell)
        {
            cachedCell = cell;
            hasCache = true;
            candidates.Clear();
            var own = ZoneOf(cell.X, cell.Z);
            for (int dx = -reach; dx <= reach; dx++)
            for (int dz = -reach; dz <= reach; dz++)
            {
                if (dx == 0 && dz == 0)
                    continue;
                var x = cell.X + dx;
                var z = cell.Z + dz;
                var zone = ZoneOf(x, z);
                if (zone == own || !SameLevel(new Int3(x, cell.Y, z)))
                    continue;
                candidates.Add((zone, x, z));
            }
        }

        /// <summary>Верх на той же высоте: твёрдый блок на этом слое, над ним пусто.</summary>
        private bool SameLevel(Int3 c) =>
            level.TryGet(c, out var b) && BlockShapes.IsSolid(b.Shape) && !level.Has(c.Above);
    }
}
