using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>
    /// Своя земля у каждой локации (<see cref="RegionMood.Paint"/>): при сборке мира поверхности карты («трава»,
    /// «камень») заменяются на поверхности региона из Surfaces.json — и верх, и тело блока. Файлы карт не меняются.
    /// Дальше всё (слои текстур, трава, россыпь, контраст) работает по новому id как обычно.
    /// </summary>
    public static class RegionPaint
    {
        /// <summary>Перекрасить уровень; возвращает число изменённых блоков.</summary>
        public static int Apply(VoxelLevel level, WorldMap map, RegionMoodsConfig moods)
        {
            if (level == null || map == null || moods == null)
                return 0;
            var changes = new List<KeyValuePair<Int3, Block?>>();
            foreach (var kv in level.Blocks)
            {
                var b = kv.Value;
                if (b.Surface == null && b.Body == null)
                    continue;
                var paint = moods.Of(map.RegionAt(kv.Key.X, kv.Key.Z))?.Paint;
                if (paint == null || paint.Count == 0)
                    continue;
                var painted = b.WithSurface(Map(paint, b.Surface)).WithBody(Map(paint, b.Body));
                if (!painted.Equals(b))
                    changes.Add(new KeyValuePair<Int3, Block?>(kv.Key, painted));
            }

            level.SetMany(changes);
            return changes.Count;
        }

        private static string Map(Dictionary<string, string> paint, string surface) =>
            surface != null && paint.TryGetValue(surface, out var to) ? to : surface;

        /// <summary>Id поверхностей из замен, которых нет в каталоге.</summary>
        public static List<string> Problems(RegionMoodsConfig moods, IReadOnlyDictionary<string, SurfaceConfig> surfaces)
        {
            var result = new List<string>();
            if (moods == null || surfaces == null)
                return result;
            foreach (var region in moods.Regions)
            foreach (var kv in region.Value.Paint)
            {
                if (!surfaces.ContainsKey(kv.Key))
                    result.Add($"{region.Key}: поверхности «{kv.Key}» нет в Surfaces.json");
                if (kv.Value == null || !surfaces.ContainsKey(kv.Value))
                    result.Add($"{region.Key}: поверхности «{kv.Value}» нет в Surfaces.json");
            }

            return result;
        }
    }
}
