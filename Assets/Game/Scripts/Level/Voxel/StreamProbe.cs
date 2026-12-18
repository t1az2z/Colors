using System.Collections.Generic;
using System.Linq;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Замер шагов стриминга по видам работы (плейтест рывков <c>Editor/StreamHitchPlaytest</c>): слой перед тяжёлой
    /// работой ставит <see cref="Label"/> (меш куска, коллайдер, запекание реквизита…), <see cref="WorldStreamView"/>
    /// после шага пишет его время под этой меткой. Выключен — ничего не копит (метка — просто строка).
    /// </summary>
    public static class StreamProbe
    {
        public static bool Enabled { get; set; }

        /// <summary>Что делает текущий шаг слоя.</summary>
        public static string Label { get; set; }

        private sealed class Stat
        {
            public int Count;
            public double Total;
            public double Max;
            public int Over4;
        }

        private static readonly Dictionary<string, Stat> stats = new Dictionary<string, Stat>();

        public static void Reset() => stats.Clear();

        public static void Note(string layer, double ms, string label = null)
        {
            if (!Enabled)
                return;
            var key = layer + ":" + (label ?? Label ?? "?");
            if (!stats.TryGetValue(key, out var s))
                stats[key] = s = new Stat();
            s.Count++;
            s.Total += ms;
            if (ms > s.Max)
                s.Max = ms;
            if (ms > 4.0)
                s.Over4++;
        }

        /// <summary>Строки отчёта: метка, число шагов, среднее, худший, сколько дольше 4 мс — по убыванию худшего.</summary>
        public static IEnumerable<string> Report() =>
            stats.OrderByDescending(kv => kv.Value.Max).Select(kv =>
                $"{kv.Key,-34} n {kv.Value.Count,5}  avg {kv.Value.Total / kv.Value.Count,6:F2} ms  max {kv.Value.Max,6:F2} ms  >4ms {kv.Value.Over4}");
    }
}
