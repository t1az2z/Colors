using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>
    /// Осыпь у краёв раскрытых блоков (Reveal.json <c>edges.rubble</c>): мелкие камни у подножия стен, больше —
    /// во внутренних углах и у подножия углов уступов. Правила — как у россыпи (<see cref="ScatterLayout"/>):
    /// детерминированно от координат клетки, только на раскрашенных полных блоках с открытым верхом, не под реквизитом
    /// и не в расчистке объектов карты. Штуки — <see cref="ScatterInstance"/>: их рисует та же россыпь (панч при
    /// раскрытии зоны, без коллизии).
    /// </summary>
    public static class EdgeRubble
    {
        private static readonly Int3[] Sides = { new Int3(1, 0, 0), new Int3(-1, 0, 0), new Int3(0, 0, 1), new Int3(0, 0, -1) };

        /// <summary>Что считается стеной рядом: любой блок кроме декора.</summary>
        public static bool Solid(VoxelLevel level, Int3 c) => level.TryGet(c, out var b) && b.Shape != BlockShape.Decor;

        /// <summary>Можно ли класть осыпь на верх этого блока: полный раскрашенный блок, над ним пусто.</summary>
        public static bool CanHold(VoxelLevel level, Int3 c) =>
            level.TryGet(c, out var b) && b.Shape == BlockShape.Full && b.Surface != null && !level.Has(c.Above) &&
            !SurfaceSmoothing.TryGetCorners(level, c, out _);

        public static List<ScatterInstance> Build(VoxelLevel level, IReadOnlyList<PropBox> props, ScatterConfig scatter,
            RevealRubbleConfig config)
        {
            if (level == null || config == null || config.Assets == null || config.Assets.Count == 0)
                return new List<ScatterInstance>();
            return Build(LayoutContext.Create(level, props, scatter), config, level.Blocks);
        }

        /// <summary>Осыпь только на клетках <paramref name="cells"/> (кусок мира); реквизит и расчистки — из всего мира.</summary>
        public static List<ScatterInstance> Build(LayoutContext context, RevealRubbleConfig config, IEnumerable<KeyValuePair<Int3, Block>> cells)
        {
            var result = new List<ScatterInstance>();
            if (context == null || cells == null || config == null || config.Assets == null || config.Assets.Count == 0)
                return result;
            var level = context.Level;
            foreach (var kv in cells)
            {
                var c = kv.Key;
                if (!CanHold(level, c))
                    continue;
                var floor = c.Y + 1f;
                var up = c.Above;
                var seed = ScatterLayout.Hash(c.X * 7 + 3, c.Y * 5 + 11, c.Z * 3 + 17);
                foreach (var d in Sides)
                {
                    if (!Solid(level, up + d))
                        continue;
                    // вдоль стены: случайно по длине, у самой стены
                    var n = Count(config.WallFoot, ref seed);
                    for (int i = 0; i < n; i++)
                    {
                        var along = 0.1f + 0.8f * ScatterLayout.Next(ref seed);
                        var off = config.Inset * (0.35f + 0.65f * ScatterLayout.Next(ref seed));
                        Place(result, level, c, d, along, off, floor, ref seed, config, context);
                    }
                }

                // углы: внутренний (две соседние стены) и подножие угла уступа (выше только диагональ)
                for (int i = 0; i < 4; i++)
                {
                    var da = new Int3(i % 2 == 0 ? 1 : -1, 0, 0);
                    var db = new Int3(0, 0, i < 2 ? 1 : -1);
                    var wallA = Solid(level, up + da);
                    var wallB = Solid(level, up + db);
                    var diag = Solid(level, up + da + db);
                    float expected;
                    if (wallA && wallB)
                        expected = config.InnerCorner;
                    else if (!wallA && !wallB && diag)
                        expected = config.OuterCorner;
                    else
                        continue;
                    var n = Count(expected, ref seed);
                    for (int k = 0; k < n; k++)
                    {
                        var ox = config.Inset * (0.3f + 0.9f * ScatterLayout.Next(ref seed));
                        var oz = config.Inset * (0.3f + 0.9f * ScatterLayout.Next(ref seed));
                        var x = c.X + (da.X > 0 ? 1f - ox : ox);
                        var z = c.Z + (db.Z > 0 ? 1f - oz : oz);
                        Add(result, c, x, floor, z, ref seed, config, context);
                    }
                }
            }

            return result;
        }

        /// <summary>Сколько штук при ожидаемом числе <paramref name="expected"/>: целая часть + дробная с вероятностью.</summary>
        private static int Count(float expected, ref uint seed)
        {
            if (expected <= 0f)
                return 0;
            var n = (int)Math.Floor(expected);
            return ScatterLayout.Next(ref seed) < expected - n ? n + 1 : n;
        }

        private static void Place(List<ScatterInstance> result, VoxelLevel level, Int3 c, Int3 d, float along, float off, float floor,
            ref uint seed, RevealRubbleConfig config, LayoutContext context)
        {
            // d — к стене: у стены по d координата клетки 1 − off (или off), вдоль — along
            float x, z;
            if (d.X != 0)
            {
                x = c.X + (d.X > 0 ? 1f - off : off);
                z = c.Z + along;
            }
            else
            {
                z = c.Z + (d.Z > 0 ? 1f - off : off);
                x = c.X + along;
            }

            Add(result, c, x, floor, z, ref seed, config, context);
        }

        private static void Add(List<ScatterInstance> result, Int3 c, float x, float y, float z, ref uint seed,
            RevealRubbleConfig config, LayoutContext context)
        {
            var scatter = context.Scatter;
            var pick = (int)(ScatterLayout.Next(ref seed) * config.Assets.Count);
            var yaw = ScatterLayout.Next(ref seed) * 360f;
            var scale = config.MinScale + (config.MaxScale - config.MinScale) * ScatterLayout.Next(ref seed);
            if (context.UnderProp(x, y, z, scatter.PropPadding) || context.Cleared(x, y, z, scatter.ClearanceHeight))
                return;
            result.Add(new ScatterInstance(config.Assets[Math.Min(pick, config.Assets.Count - 1)], c, x, y, z, yaw, scale));
        }
    }
}
