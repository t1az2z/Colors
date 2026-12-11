using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>Одна штука россыпи: что, где (верх опоры), поворот вокруг вертикали и масштаб.</summary>
    public readonly struct ScatterInstance
    {
        public readonly string Asset;
        public readonly Int3 Cell;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float Yaw;
        public readonly float Scale;

        public ScatterInstance(string asset, Int3 cell, float x, float y, float z, float yaw, float scale)
        {
            Asset = asset;
            Cell = cell;
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
            Scale = scale;
        }
    }

    /// <summary>
    /// Раскладка россыпи по раскрашенной карте. Карта хранит на блоке только плотность (<see cref="Block.Scatter"/>),
    /// что и сколько штук на клетку — правило поверхности (<see cref="SurfaceConfig.Scatter"/>). Раскладка внутри клетки
    /// детерминирована от координат клетки: одна и та же карта всегда даёт ту же россыпь.
    /// Россыпи нет: у поверхности без правила, при плотности «нет», на декоре, если над блоком что-то стоит,
    /// под реквизитом (пятно + <see cref="ScatterConfig.PropPadding"/>) и в радиусе расчистки объектов карты
    /// (<see cref="ScatterConfig.ClearanceOf"/>: костры, подсказки, двери, сундуки…) и под разводным мостом.
    /// </summary>
    public static class ScatterLayout
    {
        public static List<ScatterInstance> Build(VoxelLevel level, IReadOnlyDictionary<string, SurfaceConfig> surfaces,
            IReadOnlyList<PropBox> props, ScatterConfig config)
        {
            if (level == null || surfaces == null)
                return new List<ScatterInstance>();
            return Build(LayoutContext.Create(level, props, config), surfaces, level.Blocks);
        }

        /// <summary>
        /// Россыпь только на клетках <paramref name="cells"/> (например, блоки одного куска мира, <see cref="WorldChunk.Blocks"/>);
        /// соседей, реквизит и расчистки берёт из всего мира — по кускам выходит то же, что целиком.
        /// </summary>
        public static List<ScatterInstance> Build(LayoutContext context, IReadOnlyDictionary<string, SurfaceConfig> surfaces,
            IEnumerable<KeyValuePair<Int3, Block>> cells)
        {
            var result = new List<ScatterInstance>();
            if (context == null || surfaces == null || cells == null)
                return result;
            var level = context.Level;
            var config = context.Scatter;
            var margin = config.Margin;

            foreach (var kv in cells)
            {
                var cell = kv.Key;
                var block = kv.Value;
                if (block.Surface == null || block.Scatter == ScatterDensity.None || block.Shape == BlockShape.Decor)
                    continue;
                if (!surfaces.TryGetValue(block.Surface, out var surface) || surface.Scatter == null)
                    continue;
                if (level.Has(cell.Above))
                    continue;
                var rule = surface.Scatter;
                var expected = rule.PerCell(block.Scatter);
                if (expected <= 0f)
                    continue;

                var seed = Hash(cell.X, cell.Y, cell.Z);
                var count = (int)Math.Floor(expected);
                if (Next(ref seed) < expected - count)
                    count++;
                var smooth = SurfaceSmoothing.TryGetCorners(level, cell, out var corners);
                var totalWeight = 0f;
                foreach (var item in rule.Items)
                    totalWeight += Math.Max(0f, item.Weight);
                if (totalWeight <= 0f)
                    continue;

                for (int i = 0; i < count; i++)
                {
                    var u = margin + (1f - 2f * margin) * Next(ref seed);
                    var v = margin + (1f - 2f * margin) * Next(ref seed);
                    var pick = Next(ref seed) * totalWeight;
                    var yaw = Next(ref seed) * 360f;
                    var scale = rule.MinScale + (rule.MaxScale - rule.MinScale) * Next(ref seed);
                    var x = cell.X + u;
                    var z = cell.Z + v;
                    var top = smooth ? SurfaceSmoothing.MeshHeightAt(corners, u, v) : cell.Y + BlockShapes.TopAt(block.Shape, block.Rotation, u, v);
                    if (context.UnderProp(x, top, z, config.PropPadding) || context.Cleared(x, top, z, config.ClearanceHeight))
                        continue;
                    var item = Pick(rule, pick);
                    result.Add(new ScatterInstance(item.Asset, cell, x, top, z, yaw, scale * (item.Scale > 0f ? item.Scale : 1f)));
                }
            }

            return result;
        }

        private static ScatterItem Pick(ScatterRule rule, float pick)
        {
            foreach (var item in rule.Items)
            {
                var w = Math.Max(0f, item.Weight);
                if (pick < w)
                    return item;
                pick -= w;
            }

            return rule.Items[rule.Items.Count - 1];
        }

        internal readonly struct Clearing
        {
            public readonly float X, Y, Z, Radius;

            public Clearing(float x, float y, float z, float radius)
            {
                X = x;
                Y = y;
                Z = z;
                Radius = radius;
            }
        }

        /// <summary>Радиус расчистки вокруг центра каждой клетки моста: круги соседних клеток покрывают клетку целиком.</summary>
        internal const float BridgeCellClearance = 0.75f;

        internal static List<Clearing> Clearings(VoxelLevel level, ScatterConfig config)
        {
            var list = new List<Clearing>();
            foreach (var o in level.Objects)
            {
                var r = config.ClearanceOf(o.Kind);
                if (r > 0f)
                    list.Add(new Clearing(o.Cell.X + 0.5f, o.Cell.Y, o.Cell.Z + 0.5f, r));
                // Под настилом разводного моста (8×3 клеток от якоря) — ни травы, ни россыпи: иначе прорастают сквозь доски.
                if (o.Kind == LevelObjectKind.DrawBridge)
                    for (int i = 0; i < DrawBridgeShape.Length; i++)
                    for (int j = 0; j < DrawBridgeShape.Width; j++)
                    {
                        var c = DrawBridgeShape.Cell(o.Cell, o.Yaw, i, j);
                        list.Add(new Clearing(c.X + 0.5f, c.Y, c.Z + 0.5f, BridgeCellClearance));
                    }
            }

            return list;
        }

        internal static bool Cleared(List<Clearing> clear, float x, float y, float z, float height)
        {
            foreach (var c in clear)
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

        internal static bool UnderProp(IReadOnlyList<PropBox> props, float x, float y, float z, float pad)
        {
            if (props == null)
                return false;
            foreach (var p in props)
            {
                if (y < p.Base - 0.5f || y > p.Top + 0.01f)
                    continue;
                if (x > p.MinX - pad && x < p.MaxX + pad && z > p.MinZ - pad && z < p.MaxZ + pad)
                    return true;
            }

            return false;
        }

        // ------------------------------------------------------------------ случайность от клетки

        internal static uint Hash(int x, int y, int z)
        {
            unchecked
            {
                var h = (uint)x * 73856093u ^ (uint)y * 19349663u ^ (uint)z * 83492791u;
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                h *= 0x846ca68bu;
                h ^= h >> 16;
                return h == 0 ? 1u : h;
            }
        }

        /// <summary>Следующее число 0..1 (xorshift32).</summary>
        internal static float Next(ref uint s)
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            return (s >> 8) / 16777216f;
        }
    }
}
