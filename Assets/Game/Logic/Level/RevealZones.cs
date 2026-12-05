using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ColorsAction.Level
{
    /// <summary>Столбец карты (x, z) — клетка зоны раскрытия на всю высоту.</summary>
    public readonly struct Column : IEquatable<Column>
    {
        public readonly int X;
        public readonly int Z;

        public Column(int x, int z)
        {
            X = x;
            Z = z;
        }

        public static Column Of(Int3 cell) => new Column(cell.X, cell.Z);

        public bool Equals(Column other) => X == other.X && Z == other.Z;
        public override bool Equals(object obj) => obj is Column c && Equals(c);
        public override int GetHashCode() => unchecked(X * 73856093 ^ Z * 83492791);
        public override string ToString() => $"{X},{Z}";
    }

    /// <summary>
    /// Зона раскрытия мира (формат 4, раздел <c>zones</c>): набор столбцов карты и триггер — id объекта карты, событие
    /// которого раскрывает зону (<see cref="RevealTriggers"/>), или <see cref="StartTrigger"/> — открыта с начала.
    /// Мир вне зон остаётся серым. Столбец принадлежит не больше чем одной зоне (иначе — предупреждение, побеждает первая).
    /// </summary>
    public sealed class RevealZone
    {
        /// <summary>Триггер зоны, открытой с начала игры.</summary>
        public const string StartTrigger = "start";

        public string Id { get; set; }

        /// <summary>Id объекта-триггера или <see cref="StartTrigger"/>; null — триггер не задан (зона не откроется).</summary>
        public string Trigger { get; set; }

        public HashSet<Column> Cells { get; } = new HashSet<Column>();

        public bool OpenAtStart => Trigger == StartTrigger;

        public RevealZone Clone()
        {
            var z = new RevealZone { Id = Id, Trigger = Trigger };
            z.Cells.UnionWith(Cells);
            return z;
        }

        /// <summary>Столбцы зоны отрезками по X: "x,z,длина", по возрастанию z, затем x (так пишет файл).</summary>
        public List<string> ToRuns() => ColumnRuns.ToRuns(Cells);

        /// <summary>Добавляет столбцы из отрезков "x,z,длина" (длина не задана — 1).</summary>
        public void AddRuns(IEnumerable<string> runs) => ColumnRuns.AddRuns(Cells, runs);
    }

    /// <summary>Набор столбцов в файле уровня — отрезками по X "x,z,длина" (зоны раскрытия, зоны среза).</summary>
    public static class ColumnRuns
    {
        /// <summary>Отрезки по возрастанию z, затем x.</summary>
        public static List<string> ToRuns(IEnumerable<Column> cells)
        {
            var runs = new List<string>();
            foreach (var row in cells.GroupBy(c => c.Z).OrderBy(g => g.Key))
            {
                var xs = row.Select(c => c.X).OrderBy(x => x).ToList();
                var start = xs[0];
                var prev = xs[0];
                for (int i = 1; i <= xs.Count; i++)
                {
                    if (i < xs.Count && xs[i] == prev + 1)
                    {
                        prev = xs[i];
                        continue;
                    }

                    runs.Add(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2}", start, row.Key, prev - start + 1));
                    if (i < xs.Count)
                        start = prev = xs[i];
                }
            }

            return runs;
        }

        /// <summary>Добавляет в <paramref name="cells"/> столбцы из отрезков "x,z,длина" (длина не задана — 1).</summary>
        public static void AddRuns(ISet<Column> cells, IEnumerable<string> runs)
        {
            if (runs == null)
                return;
            foreach (var run in runs)
            {
                var p = run.Split(',');
                if (p.Length < 2)
                    throw new FormatException($"zone run '{run}': expected \"x,z,length\"");
                var x = int.Parse(p[0].Trim(), CultureInfo.InvariantCulture);
                var z = int.Parse(p[1].Trim(), CultureInfo.InvariantCulture);
                var len = p.Length > 2 ? int.Parse(p[2].Trim(), CultureInfo.InvariantCulture) : 1;
                if (len < 1)
                    throw new FormatException($"zone run '{run}': length must be ≥ 1");
                for (int i = 0; i < len; i++)
                    cells.Add(new Column(x + i, z));
            }
        }
    }

    /// <summary>Какие объекты карты могут раскрывать зону и каким событием.</summary>
    public static class RevealTriggers
    {
        /// <summary>
        /// Вид объекта подходит как триггер: костёр (первый отдых), постамент оружия и предмет на земле (подбор),
        /// сундук (открытие), дверь-срезка и дверь на ключ (открытие любой двери её линии, <see cref="DoorLine"/>),
        /// разводной мост (опущенная створка легла на берег), враг (смерть; манекен — нет).
        /// </summary>
        public static bool CanTrigger(LevelObject o)
        {
            switch (o.Kind)
            {
                case LevelObjectKind.Bonfire:
                case LevelObjectKind.WeaponPedestal:
                case LevelObjectKind.Item:
                case LevelObjectKind.Chest:
                case LevelObjectKind.ShortcutDoor:
                case LevelObjectKind.KeyDoor:
                case LevelObjectKind.Boss:
                case LevelObjectKind.DrawBridge:
                    return true;
                case LevelObjectKind.EnemySpawn:
                    return VoxelLevelData.IsEnemy(o);
                default:
                    return false;
            }
        }

        /// <summary>
        /// Id объектов, открытие любого из которых выполняет триггер <paramref name="objectId"/>: у двери-срезки и двери
        /// на ключ — все двери её линии (вплотную, одна широкая дверь: <see cref="ShortcutDoorGroups"/>,
        /// <see cref="KeyDoorGroups"/>), у остальных объектов — только он сам.
        /// </summary>
        public static string[] DoorLine(VoxelLevel level, string objectId)
        {
            var o = level?.FindObject(objectId);
            if (o != null && (o.IsDoor || o.IsKeyDoor))
            {
                var groups = o.IsDoor ? ShortcutDoorGroups.Build(level) : KeyDoorGroups.Build(level);
                foreach (var g in groups)
                    if (Array.IndexOf(g, objectId) >= 0)
                        return g;
            }

            return new[] { objectId };
        }

        /// <summary>
        /// Предупреждения для редакторов: повтор id, зона без столбцов, без триггера, триггер — неизвестный объект,
        /// объект неподходящего вида, постамент/предмет без предмета (в игре не появится), дверь на ключ, ключа от линии
        /// которой нет ни у одного врага (её не открыть), столбец в двух зонах.
        /// </summary>
        public static List<string> Problems(VoxelLevel level)
        {
            var problems = new List<string>();
            var ids = new HashSet<string>();
            var owner = new Dictionary<Column, string>();
            var overlaps = new Dictionary<(string, string), int>();
            foreach (var z in level.Zones)
            {
                if (!ids.Add(z.Id ?? ""))
                    problems.Add($"зона {z.Id}: повторный id");
                if (z.Cells.Count == 0)
                    problems.Add($"зона {z.Id}: нет клеток");
                if (string.IsNullOrEmpty(z.Trigger))
                    problems.Add($"зона {z.Id}: нет триггера — не откроется");
                else if (!z.OpenAtStart)
                {
                    var o = level.FindObject(z.Trigger);
                    if (o == null)
                        problems.Add($"зона {z.Id}: триггер {z.Trigger} не найден на карте");
                    else if (!CanTrigger(o))
                        problems.Add($"зона {z.Id}: {z.Trigger} ({o.Kind}) не может раскрывать зону");
                    else if ((o.Kind == LevelObjectKind.WeaponPedestal || o.Kind == LevelObjectKind.Item) && string.IsNullOrEmpty(o.Item))
                        problems.Add($"зона {z.Id}: у {z.Trigger} не выбран предмет — его нет в игре, зона не откроется");
                    else if (o.IsKeyDoor && !HasKeyHolder(level, DoorLine(level, z.Trigger)))
                        problems.Add($"зона {z.Id}: ключа от двери {z.Trigger} нет ни у одного врага — её не открыть, зона не откроется");
                }

                foreach (var c in z.Cells)
                {
                    if (owner.TryGetValue(c, out var first))
                    {
                        var key = (first, z.Id);
                        overlaps[key] = overlaps.TryGetValue(key, out var n) ? n + 1 : 1;
                    }
                    else
                        owner[c] = z.Id;
                }
            }

            foreach (var kv in overlaps)
                problems.Add($"зоны {kv.Key.Item1} и {kv.Key.Item2} пересекаются: {kv.Value} клеток");
            return problems;
        }

        private static bool HasKeyHolder(VoxelLevel level, string[] doors)
        {
            foreach (var e in level.Objects)
                if (e.Kind == LevelObjectKind.EnemySpawn && !string.IsNullOrEmpty(e.Key) && Array.IndexOf(doors, e.Key) >= 0 &&
                    VoxelLevelData.IsEnemy(e))
                    return true;
            return false;
        }

        /// <summary>
        /// Номер зоны по столбцу для шейдера: 0 — вне зон (серый мир), i + 1 — зона <c>level.Zones[i]</c>.
        /// При пересечении побеждает первая зона.
        /// </summary>
        public static Dictionary<Column, int> IndexByColumn(VoxelLevel level)
        {
            var map = new Dictionary<Column, int>();
            for (int i = 0; i < level.Zones.Count; i++)
            {
                foreach (var c in level.Zones[i].Cells)
                {
                    if (!map.ContainsKey(c))
                        map[c] = i + 1;
                }
            }

            return map;
        }
    }
}
