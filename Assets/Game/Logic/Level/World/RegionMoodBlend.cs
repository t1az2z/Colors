using System;
using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>
    /// Доли настроений локаций в точке мира (<see cref="Configs.RegionMoodsConfig"/>): в глубине региона — он один, у
    /// границы плавно подмешивается сосед (на самой границе поровну), сумма долей 1. Доля региона — от расстояния до
    /// его ближайшего столбца, поэтому она непрерывна и там, где сходятся три локации. Поиск идёт по окну вокруг точки
    /// (полоса 24 м — 25×25 столбцов), заранее ничего не строится.
    /// </summary>
    public sealed class RegionMoodBlend
    {
        private readonly WorldMap map;
        private readonly float half;
        private readonly Dictionary<string, float> nearest = new Dictionary<string, float>();

        /// <param name="band">Ширина перехода, м: по половине по обе стороны границы.</param>
        public RegionMoodBlend(WorldMap map, float band)
        {
            this.map = map ?? throw new ArgumentNullException(nameof(map));
            half = Math.Max(0.5f, band * 0.5f);
        }

        /// <summary>
        /// Доли регионов в точке (м). false — вокруг пусто (далеко над водой): <paramref name="weights"/> не меняется,
        /// остаётся прежнее настроение.
        /// </summary>
        public bool Evaluate(float x, float z, Dictionary<string, float> weights)
        {
            nearest.Clear();
            int x0 = (int)Math.Floor(x - half), x1 = (int)Math.Floor(x + half);
            int z0 = (int)Math.Floor(z - half), z1 = (int)Math.Floor(z + half);
            for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                var region = map.RegionAt(cx, cz);
                if (region == null)
                    continue;
                // до ближайшего края клетки: внутри клетки — 0
                var dx = Math.Max(0f, Math.Max(cx - x, x - (cx + 1)));
                var dz = Math.Max(0f, Math.Max(cz - z, z - (cz + 1)));
                var d = dx * dx + dz * dz;
                if (d < half * half && (!nearest.TryGetValue(region, out var best) || d < best))
                    nearest[region] = d;
            }

            var sum = 0f;
            foreach (var d in nearest.Values)
                sum += Raw(d);
            if (sum <= 1e-4f)
                return false;
            weights.Clear();
            foreach (var kv in nearest)
            {
                var w = Raw(kv.Value) / sum;
                if (w > 1e-4f)
                    weights[kv.Key] = w;
            }

            return true;
        }

        private float Raw(float squaredDistance)
        {
            var t = Math.Max(0f, 1f - (float)Math.Sqrt(squaredDistance) / half);
            return t * t * (3f - 2f * t);
        }

        /// <summary>Подвести текущие доли к целевым за время порядка <paramref name="seconds"/>; сумма остаётся 1.</summary>
        public static void Approach(Dictionary<string, float> current, Dictionary<string, float> target, float deltaTime, float seconds)
        {
            var k = seconds <= 0f || current.Count == 0 ? 1f : 1f - (float)Math.Exp(-deltaTime * 3f / seconds);
            var ids = new HashSet<string>(current.Keys);
            ids.UnionWith(target.Keys);
            var sum = 0f;
            foreach (var id in ids)
            {
                current.TryGetValue(id, out var from);
                target.TryGetValue(id, out var to);
                var w = from + (to - from) * k;
                if (to <= 0f && w < 0.002f)
                {
                    current.Remove(id);
                    continue;
                }

                current[id] = w;
                sum += w;
            }

            if (sum <= 0f)
                return;
            foreach (var id in ids)
                if (current.TryGetValue(id, out var w))
                    current[id] = w / sum;
        }
    }
}
