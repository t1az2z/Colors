using System;
using System.Collections.Generic;
using System.Linq;

namespace ColorsAction.Level
{
    /// <summary>
    /// Дорожка лазания на кинжалах (формат 7, раздел <c>climbs</c>): жёлтые поцарапанные выступы на отвесной стене.
    /// Работает как лестница: игрок подходит к концу дорожки, жмёт F / X, и куб сам быстро пролезает по ней — вверх, вниз
    /// или вбок — и выходит на другом конце (запрыгивает на уступ, встаёт на землю, перебирается на платформу).
    /// Без кинжалов (<see cref="ClimbRules.RequiredItem"/>) по стене не залезть.
    /// <para><see cref="Holds"/> — блоки стены с выступами, по порядку дорожки; выступы — на грани <see cref="Face"/>
    /// (0..3: +Z, +X, −Z, −X, как <see cref="BlockShapes.RiseDirection"/>), куб висит в клетке перед этой гранью.</para>
    /// </summary>
    public sealed class ClimbRoute
    {
        public string Id { get; set; }

        /// <summary>Сторона стены с выступами: 0 +Z, 1 +X, 2 −Z, 3 −X (куда смотрит грань, к лезущему).</summary>
        public int Face { get; set; }

        /// <summary>Блоки стены с выступами по порядку дорожки (соседние — вплотную по вертикали или вдоль стены).</summary>
        public List<Int3> Holds { get; } = new List<Int3>();

        public ClimbRoute Clone()
        {
            var c = new ClimbRoute { Id = Id, Face = Face };
            c.Holds.AddRange(Holds);
            return c;
        }
    }

    /// <summary>Как выйти с конца дорожки.</summary>
    public enum ClimbExitKind
    {
        /// <summary>Встать на землю перед стеной (низ дорожки; можно на клетку ниже последнего выступа).</summary>
        Ground,

        /// <summary>Перебраться вбок на платформу рядом с концом горизонтальной дорожки.</summary>
        Side,

        /// <summary>Запрыгнуть на уступ: встать на верх последнего блока стены.</summary>
        Ledge,

        /// <summary>Встать некуда: куб отпускает стену и падает. С этого конца на дорожку не залезть.</summary>
        Drop
    }

    /// <summary>Выход с конца дорожки: клетка, где стоит игрок, и высота опоры в ней.</summary>
    public readonly struct ClimbExit
    {
        public readonly ClimbExitKind Kind;

        /// <summary>Клетка, в которой стоит игрок (у <see cref="ClimbExitKind.Drop"/> — клетка, где висит куб).</summary>
        public readonly Int3 Stand;

        /// <summary>Высота опоры в метрах (низ куба).</summary>
        public readonly float StandY;

        public ClimbExit(ClimbExitKind kind, Int3 stand, float standY)
        {
            Kind = kind;
            Stand = stand;
            StandY = standY;
        }

        /// <summary>С этого конца можно начать лезть (есть, где стоять).</summary>
        public bool CanEnter => Kind != ClimbExitKind.Drop;

        public override string ToString() => $"{Kind} {Stand} y={StandY}";
    }

    /// <summary>Точка пути лезущего куба: низ куба посередине (метры, мир = клетки).</summary>
    public readonly struct ClimbPoint
    {
        public readonly float X, Y, Z;

        public ClimbPoint(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public float DistanceTo(ClimbPoint o)
        {
            float dx = o.X - X, dy = o.Y - Y, dz = o.Z - Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public override string ToString() => $"({X:0.##}, {Y:0.##}, {Z:0.##})";
    }

    /// <summary>Разобранная дорожка: выступы по порядку и выходы с обоих концов.</summary>
    public sealed class ClimbPath
    {
        public ClimbRoute Route { get; }

        /// <summary>Выступы по порядку от <see cref="Start"/> к <see cref="End"/>.</summary>
        public IReadOnlyList<Int3> Holds { get; }

        /// <summary>Выход у первого выступа.</summary>
        public ClimbExit Start { get; }

        /// <summary>Выход у последнего выступа.</summary>
        public ClimbExit End { get; }

        public ClimbPath(ClimbRoute route, IReadOnlyList<Int3> holds, ClimbExit start, ClimbExit end)
        {
            Route = route;
            Holds = holds;
            Start = start;
            End = end;
        }

        /// <summary>Выход конца: false — <see cref="Start"/>, true — <see cref="End"/>.</summary>
        public ClimbExit Exit(bool end) => end ? End : Start;
    }

    /// <summary>Правила дорожек лазания: порядок выступов, выходы, путь куба и предупреждения разметки.</summary>
    public static class ClimbRules
    {
        /// <summary>Id оружия из Items.json, без которого по стене не залезть.</summary>
        public const string RequiredItem = "daggers";

        /// <summary>Префикс id новой дорожки в редакторе.</summary>
        public const string IdPrefix = "climb_";

        /// <summary>Направление грани с выступами (куда смотрит грань).</summary>
        public static Int3 FaceDir(int face)
        {
            var (dx, dz) = BlockShapes.RiseDirection(face);
            return new Int3(dx, 0, dz);
        }

        /// <summary>Направление вдоль стены (вправо, если смотреть на грань).</summary>
        public static Int3 AlongDir(int face)
        {
            var n = FaceDir(face);
            return new Int3(-n.Z, 0, n.X);
        }

        /// <summary>Клетка, в которой висит куб у выступа <paramref name="hold"/>.</summary>
        public static Int3 Climber(Int3 hold, int face) => hold + FaceDir(face);

        /// <summary>Клетка свободна для куба: блока нет или он декоративный.</summary>
        public static bool Free(VoxelLevel level, Int3 cell) => !level.TryGet(cell, out var b) || !BlockShapes.IsSolid(b.Shape);

        /// <summary>Соседи на стене: вплотную по вертикали или вдоль стены (не по нормали, не по диагонали).</summary>
        public static bool Adjacent(Int3 a, Int3 b, int face)
        {
            var d = b - a;
            var n = FaceDir(face);
            if (d.X * n.X + d.Z * n.Z != 0 || (n.X != 0 && d.X != 0) || (n.Z != 0 && d.Z != 0))
                return false;
            return Math.Abs(d.X) + Math.Abs(d.Y) + Math.Abs(d.Z) == 1;
        }

        /// <summary>
        /// Выступы цепочкой: от нижнего конца (при равной высоте — меньшего x, потом z) к другому. null и
        /// <paramref name="problem"/> — если это не одна цепочка (развилка, разрыв, кольцо) или выступы не в одной плоскости.
        /// </summary>
        public static List<Int3> Order(IEnumerable<Int3> holds, int face, out string problem)
        {
            problem = null;
            var set = new HashSet<Int3>(holds);
            if (set.Count == 0)
            {
                problem = "нет выступов";
                return null;
            }

            var n = FaceDir(face);
            var plane = set.First();
            foreach (var h in set)
            {
                if ((n.X != 0 && h.X != plane.X) || (n.Z != 0 && h.Z != plane.Z))
                {
                    problem = "выступы не на одной стене";
                    return null;
                }
            }

            var degree = set.ToDictionary(h => h, h => set.Count(o => Adjacent(h, o, face)));
            if (degree.Values.Any(d => d > 2))
            {
                problem = "развилка: у выступа больше двух соседей";
                return null;
            }

            var ends = set.Where(h => degree[h] <= 1).OrderBy(h => h.Y).ThenBy(h => h.X).ThenBy(h => h.Z).ToList();
            if (ends.Count == 0)
            {
                problem = "дорожка замкнута в кольцо";
                return null;
            }

            var order = new List<Int3> { ends[0] };
            var seen = new HashSet<Int3> { ends[0] };
            while (true)
            {
                var last = order[order.Count - 1];
                var next = set.Where(o => !seen.Contains(o) && Adjacent(last, o, face)).ToList();
                if (next.Count == 0)
                    break;
                order.Add(next[0]);
                seen.Add(next[0]);
            }

            if (order.Count != set.Count)
            {
                problem = $"разрыв: связано {order.Count} из {set.Count} выступов";
                return null;
            }

            return order;
        }

        /// <summary>Дорожка с выходами; null и <paramref name="problem"/> — если выступы не складываются в цепочку.</summary>
        public static ClimbPath Build(VoxelLevel level, ClimbRoute route, out string problem)
        {
            var order = Order(route.Holds, route.Face, out problem);
            if (order == null)
                return null;
            var climbers = new HashSet<Int3>(order.Select(h => Climber(h, route.Face)));
            var start = ExitAt(level, route.Face, order[0], order.Count > 1 ? order[1] : (Int3?)null, climbers);
            var end = order.Count > 1
                ? ExitAt(level, route.Face, order[order.Count - 1], order[order.Count - 2], climbers)
                : start;
            return new ClimbPath(route, order, start, end);
        }

        public static ClimbPath Build(VoxelLevel level, ClimbRoute route) => Build(level, route, out _);

        /// <summary>
        /// Выход с конца <paramref name="end"/> (предыдущий выступ — <paramref name="prev"/>, null у дорожки из одного).
        /// По порядку: встать в клетке куба (под ней опора); вбок на платформу (конец горизонтальной дорожки); на клетку
        /// ниже (опора под ней); запрыгнуть на верх блока стены; иначе — падение.
        /// </summary>
        public static ClimbExit ExitAt(VoxelLevel level, int face, Int3 end, Int3? prev, ICollection<Int3> climbers)
        {
            var c = Climber(end, face);
            bool Stand(Int3 cell) => Free(level, cell) && level.IsSolid(cell.Below);
            bool Other(Int3 cell) => cell != c && climbers.Contains(cell);

            if (Stand(c))
                return new ClimbExit(ClimbExitKind.Ground, c, VoxelPlayLayout.StandHeight(level, c));

            if (prev.HasValue && prev.Value.Y == end.Y)
            {
                var d = end - prev.Value;
                var side = c + d;
                if (!Other(side) && Stand(side))
                    return new ClimbExit(ClimbExitKind.Side, side, VoxelPlayLayout.StandHeight(level, side));
            }

            var below = c.Below;
            if (!Other(below) && Stand(below))
                return new ClimbExit(ClimbExitKind.Ground, below, VoxelPlayLayout.StandHeight(level, below));

            var top = end.Above;
            if ((!prev.HasValue || prev.Value != top) && Free(level, top) && Free(level, c.Above) && level.IsSolid(end))
                return new ClimbExit(ClimbExitKind.Ledge, top, VoxelPlayLayout.StandHeight(level, top));

            return new ClimbExit(ClimbExitKind.Drop, c, c.Y);
        }

        /// <summary>
        /// Путь куба (низ куба) от выхода <paramref name="fromEnd"/> (false — с начала) к другому концу.
        /// <paramref name="hug"/> — расстояние от грани стены до центра куба, м. У падения путь кончается на последнем выступе.
        /// </summary>
        public static List<ClimbPoint> Waypoints(ClimbPath path, bool fromEnd, float hug)
        {
            var face = path.Route.Face;
            var n = FaceDir(face);
            var holds = fromEnd ? path.Holds.Reverse().ToList() : path.Holds.ToList();
            var first = path.Exit(fromEnd);
            var last = path.Exit(!fromEnd);
            var list = new List<ClimbPoint>();

            ClimbPoint Hang(Int3 hold, float y) => new ClimbPoint(
                hold.X + 0.5f + n.X * (0.5f + hug), y, hold.Z + 0.5f + n.Z * (0.5f + hug));
            ClimbPoint StandAt(ClimbExit e) => new ClimbPoint(e.Stand.X + 0.5f, e.StandY, e.Stand.Z + 0.5f);

            // Вход: со стоянки к первому выступу; с уступа — сперва к краю над стеной, потом вниз.
            if (first.CanEnter)
                list.Add(StandAt(first));
            if (first.Kind == ClimbExitKind.Ledge)
                list.Add(Hang(holds[0], holds[0].Y + 1f));

            foreach (var h in holds)
                list.Add(Hang(h, h.Y));

            // Выход: на уступ — подтянуться над краем и шагнуть на верх стены; на землю и вбок — к месту стоянки.
            if (last.Kind == ClimbExitKind.Ledge)
                list.Add(Hang(holds[holds.Count - 1], holds[holds.Count - 1].Y + 1f));
            if (last.CanEnter)
                list.Add(StandAt(last));
            return list;
        }

        /// <summary>
        /// Предупреждения (то же пишет веб-редактор): повтор id, неверная сторона, не цепочка, выступ не на полном блоке,
        /// перед выступом нет места для куба, обоими концами не встать, выступ на двух дорожках.
        /// </summary>
        public static List<string> Problems(VoxelLevel level)
        {
            var list = new List<string>();
            var ids = new HashSet<string>();
            var used = new Dictionary<(Int3, int), string>();
            foreach (var r in level.Climbs)
            {
                var name = $"дорожка {r.Id}";
                if (!ids.Add(r.Id ?? ""))
                    list.Add($"{name}: повторный id");
                if (r.Face < 0 || r.Face > 3)
                    list.Add($"{name}: сторона {r.Face} вне 0..3");
                var path = Build(level, r, out var problem);
                if (path == null)
                {
                    list.Add($"{name}: {problem}");
                    continue;
                }

                foreach (var h in path.Holds)
                {
                    if (!level.IsFull(h))
                        list.Add($"{name}: выступ {h} не на полном блоке");
                    if (!Free(level, Climber(h, r.Face)))
                        list.Add($"{name}: перед выступом {h} нет места для куба");
                    if (used.TryGetValue((h, r.Face), out var other))
                        list.Add($"{name}: выступ {h} уже на дорожке {other}");
                    else
                        used[(h, r.Face)] = r.Id;
                }

                if (!path.Start.CanEnter && !path.End.CanEnter)
                    list.Add($"{name}: ни с одного конца не встать — на дорожку не залезть");
            }

            return list;
        }
    }
}
