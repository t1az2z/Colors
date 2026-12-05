using System;
using System.Collections.Generic;
using System.Linq;

namespace ColorsAction.Level
{
    /// <summary>
    /// Зона среза перекрытий (формат 6, раздел <c>cutZones</c>, Docs/Floors.html): срез над игроком работает, только пока
    /// он стоит в зоне — в закрытом доме, пещере, башне. Вне зон перекрытия видны всегда (тропа под мостом тоже).
    /// <para>Зона — столбцы карты и диапазон пола <see cref="FloorFrom"/>..<see cref="FloorTo"/> (целый уровень пола под
    /// игроком, <see cref="FloorCut.FloorLevel"/>): пещера под холмом не включает срез, когда игрок стоит на холме над ней.
    /// Высота среза над полом — своя у зоны (<see cref="HeightAbove"/>) или из Configs/FloorCut.json.</para>
    /// </summary>
    public sealed class CutZone
    {
        public string Id { get; set; }

        /// <summary>Нижний уровень пола, на котором зона работает (включительно).</summary>
        public int FloorFrom { get; set; }

        /// <summary>Верхний уровень пола, на котором зона работает (включительно).</summary>
        public int FloorTo { get; set; }

        /// <summary>Высота среза над полом, блоков; null — из Configs/FloorCut.json (<c>heightAbove</c>).</summary>
        public int? HeightAbove { get; set; }

        public HashSet<Column> Cells { get; } = new HashSet<Column>();

        /// <summary>Игрок в столбце <paramref name="column"/> на полу <paramref name="floor"/> — в зоне.</summary>
        public bool Contains(Column column, int floor) => floor >= FloorFrom && floor <= FloorTo && Cells.Contains(column);

        public CutZone Clone()
        {
            var z = new CutZone { Id = Id, FloorFrom = FloorFrom, FloorTo = FloorTo, HeightAbove = HeightAbove };
            z.Cells.UnionWith(Cells);
            return z;
        }
    }

    /// <summary>Поиск зоны среза под игроком и предупреждения разметки.</summary>
    public static class CutZones
    {
        /// <summary>Первая по списку зона со столбцом точки (<paramref name="x"/>, <paramref name="z"/>) и полом <paramref name="floor"/>; null — вне зон.</summary>
        public static CutZone At(IReadOnlyList<CutZone> zones, float x, float z, int floor)
        {
            if (zones == null)
                return null;
            var c = new Column((int)Math.Floor(x), (int)Math.Floor(z));
            foreach (var zone in zones)
            {
                if (zone.Contains(c, floor))
                    return zone;
            }

            return null;
        }

        /// <summary>
        /// Предупреждения (то же пишет веб-редактор): повтор id, зона без клеток, «пол от» выше «пол до», высота среза
        /// меньше 1, пересечение зон (общий столбец при пересекающихся диапазонах пола — работает первая по списку).
        /// </summary>
        public static List<string> Problems(VoxelLevel level)
        {
            var list = new List<string>();
            var ids = new HashSet<string>();
            var zones = level.CutZones;
            for (int i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                if (!ids.Add(z.Id ?? ""))
                    list.Add($"зона среза {z.Id}: повторный id");
                if (z.Cells.Count == 0)
                    list.Add($"зона среза {z.Id}: нет клеток");
                if (z.FloorFrom > z.FloorTo)
                    list.Add($"зона среза {z.Id}: пол от {z.FloorFrom} выше пола до {z.FloorTo} — не сработает");
                if (z.HeightAbove.HasValue && z.HeightAbove.Value < 1)
                    list.Add($"зона среза {z.Id}: высота среза {z.HeightAbove} меньше 1");
                for (int j = 0; j < i; j++)
                {
                    var o = zones[j];
                    if (o.FloorFrom > z.FloorTo || z.FloorFrom > o.FloorTo)
                        continue;
                    var n = z.Cells.Count(o.Cells.Contains);
                    if (n > 0)
                        list.Add($"зоны среза {o.Id} и {z.Id} пересекаются: {n} клеток (работает {o.Id})");
                }
            }

            return list;
        }
    }
}
