using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>Всегда раскрытое пятно: центр (мир; Y — верх пола под объектом) и радиус, м.</summary>
    public readonly struct RevealSpot
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float Radius;

        public RevealSpot(float x, float y, float z, float radius)
        {
            X = x;
            Y = y;
            Z = z;
            Radius = radius;
        }

        public override string ToString() => $"({X:0.##}, {Y:0.##}, {Z:0.##}) r {Radius:0.##}";
    }

    /// <summary>
    /// Пятна вокруг костров (Reveal.json <c>bonfire</c>): мир вокруг каждого костра (и костра перед боссом) раскрыт
    /// всегда, даже в закрытой зоне и вне зон, — костёр видно издалека. Шейдеры (Reveal.hlsl <c>RevealSpotInside</c>)
    /// берут раскрытие как максимум с зоной столбца, поэтому когда зона раскрывается, пятно сливается с ней без шва.
    /// Красится только то, что раскрашено в карте (у грейбокса без поверхности пятна не видно). На карте без зон
    /// (весь мир раскрыт) пятен нет.
    /// </summary>
    public static class RevealSpots
    {
        /// <summary>Сколько пятен знает шейдер.</summary>
        public const int Max = 16;

        public static List<RevealSpot> Bonfires(VoxelLevel level, RevealSpotConfig config)
        {
            var result = new List<RevealSpot>();
            if (level == null || config == null || config.Radius <= 0f || level.Zones.Count == 0)
                return result;
            foreach (var o in level.Objects)
            {
                if (o.Kind != LevelObjectKind.Bonfire)
                    continue;
                // Cell костра — клетка, где он стоит; её низ — верх пола.
                result.Add(new RevealSpot(o.Cell.X + 0.5f, o.Cell.Y, o.Cell.Z + 0.5f, config.Radius));
                if (result.Count >= Max)
                    break;
            }

            return result;
        }

        /// <summary>
        /// Столбцы, верх которых на высоте пятна попадает в круг (без шума кромки), и у которых нет раскраски в карте —
        /// там пятна не будет видно (для отчёта и предупреждения в редакторе).
        /// </summary>
        public static List<Int3> Unpainted(VoxelLevel level, RevealSpot spot, float heightTolerance)
        {
            var result = new List<Int3>();
            var r = (int)Math.Ceiling(spot.Radius);
            var cx = (int)Math.Floor(spot.X);
            var cz = (int)Math.Floor(spot.Z);
            for (int x = cx - r; x <= cx + r; x++)
            for (int z = cz - r; z <= cz + r; z++)
            {
                var dx = x + 0.5f - spot.X;
                var dz = z + 0.5f - spot.Z;
                if (dx * dx + dz * dz > spot.Radius * spot.Radius)
                    continue;
                var top = TopAt(level, x, z, spot.Y, heightTolerance);
                if (top == null)
                    continue;
                level.TryGet(top.Value, out var block);
                if (block.Surface == null && block.Body == null)
                    result.Add(top.Value);
            }

            return result;
        }

        /// <summary>Твёрдый блок, верх которого (Y + 1) в пределах допуска от высоты <paramref name="y"/>, а над ним пусто.</summary>
        private static Int3? TopAt(VoxelLevel level, int x, int z, float y, float tolerance)
        {
            var lo = (int)Math.Floor(y - tolerance) - 1;
            var hi = (int)Math.Ceiling(y + tolerance);
            for (int by = hi; by >= lo; by--)
            {
                var c = new Int3(x, by, z);
                if (level.TryGet(c, out var b) && BlockShapes.IsSolid(b.Shape) && !level.Has(c.Above) &&
                    Math.Abs(by + 1 - y) <= tolerance + 0.5f)
                    return c;
            }

            return null;
        }
    }
}
