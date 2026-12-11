using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level.Navigation
{
    public enum NavLinkKind
    {
        /// <summary>Геометрическая связь между соседними клетками: шаг, прыжок или спрыгивание — решает профиль по перепаду.</summary>
        Move,

        /// <summary>Особая связь из точки взаимодействия.</summary>
        Special
    }

    /// <summary>Как профиль проходит связь.</summary>
    public enum NavMove
    {
        None,
        Walk,
        Jump,
        Drop,
        Special
    }

    /// <summary>Узел — верх блока, над которым есть место. <see cref="Surface"/> — высота пола в центре клетки.</summary>
    public sealed class NavNode
    {
        public int Index;

        /// <summary>Клетка блока-опоры.</summary>
        public Int3 Block;

        /// <summary>Клетка, в которой стоит персонаж (по ней ставятся объекты и точки).</summary>
        public Int3 Stand;

        public float Surface;

        /// <summary>Свободная высота над полом (ограничена <see cref="NavGraph.MaxClearance"/>).</summary>
        public float Clearance;

        /// <summary>Крутой слоп: пешком не проходится.</summary>
        public bool Steep;

        /// <summary>Барьер, стоящий в клетке, — узел закрыт, пока барьер не открыт.</summary>
        public string Barrier;

        /// <summary>Верх сглажен (наклонён к соседу, который выше не больше чем на шаг).</summary>
        public bool Smoothed;

        /// <summary>Высоты углов верха, если <see cref="Smoothed"/>.</summary>
        public SurfaceSmoothing.Corners Corners;

        /// <summary>
        /// Блокирующий реквизит, накрывший центр клетки (<see cref="PropBox"/>), или null. Узел тогда — верх реквизита:
        /// <see cref="Surface"/> поднят до него, края плоские. Выше прыжка — клетка закрыта, ниже — на неё запрыгивают.
        /// </summary>
        public string Prop;

        /// <summary>Высота верха опоры в центре клетки без реквизита (под реквизитом — пол, на котором он стоит).</summary>
        public float Ground;

        /// <summary>
        /// Нижняя из ступеней, на шве которых стоит центр клетки (<see cref="Surface"/> — верхняя); иначе равна
        /// <see cref="Surface"/>. От неё широкое тело меряет препятствия: бортик лестницы выше нижней ступени — стена.
        /// </summary>
        public float Low;

        public readonly List<NavLink> Links = new List<NavLink>();

        public float Ceiling => Surface + Clearance;
    }

    public sealed class NavLink
    {
        /// <summary>Номер связи в карте (по порядку добавления).</summary>
        public int Index;

        public int From;
        public int To;
        public NavLinkKind Kind;

        /// <summary>Перепад высоты (по краям клеток): плюс — вверх.</summary>
        public float Rise;

        /// <summary>Горизонтальная длина связи.</summary>
        public float Distance;

        /// <summary>Свободная высота на всём переходе.</summary>
        public float Clearance;

        public bool Diagonal;

        /// <summary>
        /// Переход пересекает блокирующий реквизит, не накрывший центр ни одной из клеток (ограда на границе):
        /// пройти можно только прыжком через него. <see cref="HurdleTop"/> — верх реквизита, <see cref="HurdleClearance"/> —
        /// место над ним до потолка.
        /// </summary>
        public bool Hurdle;
        public float HurdleTop;
        public float HurdleClearance;

        /// <summary>
        /// Связь у реквизита: высоты пола вдоль перехода сняты по точкам (<see cref="StepUp"/>, <see cref="StepDown"/> —
        /// наибольшие ступеньки вверх и вниз, <see cref="Peak"/> — самая высокая точка). Лестница-реквизит
        /// (ступени по 0.25 через 0.5 м) поднимает клетку на 0.5, но каждая ступень ниже шага — по ней идут пешком.
        /// </summary>
        public bool Profiled;
        public float StepUp;
        public float StepDown;
        public float Peak;

        /// <summary>Высоты профиля: центр From, точки (i + 0.5) / n, центр To.</summary>
        public float[] Heights;

        /// <summary>Высота пола профиля в доле <paramref name="t"/> пути от центра From к центру To (0..1).</summary>
        public float HeightAt(float t)
        {
            if (Heights == null)
                return 0f;
            var n = Heights.Length - 2;
            if (t <= 0f)
                return Heights[0];
            if (t >= 1f)
                return Heights[n + 1];
            var i = (int)Math.Floor(t * n);
            return Heights[1 + Math.Min(Math.Max(i, 0), n - 1)];
        }

        /// <summary>Переход у реквизита проходится шагом по ступеням ниже <paramref name="step"/>.</summary>
        public bool GentleFor(float step) => Profiled && StepUp <= step + 1e-4f && StepDown <= step + 1e-4f;

        // Особые связи
        public InteractionAction Action;
        public string PointId;
        public NavCondition Condition;
    }

    /// <summary>Параметры сборки карты: пределы, шире любых профилей.</summary>
    public sealed class NavBuildSettings
    {
        public float MaxRise { get; set; } = 2f;
        public float MaxDrop { get; set; } = 8f;

        /// <summary>Перепад, при котором диагональный шаг ещё возможен (обе боковые клетки должны быть такими же).</summary>
        public float DiagonalStep { get; set; } = 0.3f;

        /// <summary>Узлы с меньшей свободной высотой не создаются.</summary>
        public float MinClearance { get; set; } = 0.5f;

        /// <summary>
        /// Каталог реквизита (Configs/Props.json). null — реквизит карты на путь не влияет (так строятся карты без каталога).
        /// Блокирующий реквизит, накрывший центр клетки, поднимает узел до своего верха; на границе клеток — барьер перехода.
        /// </summary>
        public IReadOnlyDictionary<string, PropConfig> Props { get; set; }
    }

    /// <summary>
    /// Карта пути по вокселям. Строится из <see cref="VoxelLevel"/> целиком (на сохранение или по кнопке «Пересобрать»);
    /// связь доступна персонажу, если подходит под его <see cref="MovementProfile"/>, условие выполнено и цель не закрыта барьером.
    /// </summary>
    public sealed class NavGraph
    {
        public const float MaxClearance = 8f;

        private static readonly (int dx, int dz)[] Orthogonal = { (1, 0), (-1, 0), (0, 1), (0, -1) };
        private static readonly (int dx, int dz)[] Diagonals = { (1, 1), (1, -1), (-1, 1), (-1, -1) };

        private readonly List<NavNode> nodes = new List<NavNode>();
        private readonly Dictionary<(int x, int z), List<int>> columns = new Dictionary<(int x, int z), List<int>>();
        private readonly Dictionary<Int3, int> byBlock = new Dictionary<Int3, int>();

        public IReadOnlyList<NavNode> Nodes => nodes;
        public int LinkCount { get; private set; }

        /// <summary>Версия уровня, из которой собрана карта.</summary>
        public int LevelVersion { get; private set; }

        /// <summary>Точки, связь которых не удалось построить (нет узла под точкой или нет цели).</summary>
        public List<string> Warnings { get; } = new List<string>();

        public static NavGraph Build(VoxelLevel level, NavBuildSettings settings = null)
        {
            var graph = new NavGraph();
            graph.BuildInternal(level, settings ?? new NavBuildSettings());
            return graph;
        }

        public NavNode NodeOnBlock(Int3 block) => byBlock.TryGetValue(block, out var i) ? nodes[i] : null;

        public IReadOnlyList<int> Column(int x, int z) =>
            columns.TryGetValue((x, z), out var list) ? (IReadOnlyList<int>)list : Array.Empty<int>();

        /// <summary>Узел, на котором стоит персонаж в клетке <paramref name="stand"/>: верх опоры в этой клетке или чуть ниже.</summary>
        public NavNode NodeAtStand(Int3 stand)
        {
            NavNode best = null;
            foreach (var i in Column(stand.X, stand.Z))
            {
                var n = nodes[i];
                if (n.Stand.Y == stand.Y)
                    return n;
                // Персонаж в воздухе над узлом (до 1 клетки): берём ближайший ниже.
                if (n.Surface <= stand.Y + 0.01f && n.Surface >= stand.Y - 1.01f)
                    best = n;
            }

            return best;
        }

        /// <summary>Ближайший узел под мировой точкой (x, y, z) в метрах.</summary>
        public NavNode NodeAt(float x, float y, float z)
        {
            var cx = (int)Math.Floor(x);
            var cz = (int)Math.Floor(z);
            NavNode best = null;
            foreach (var i in Column(cx, cz))
            {
                var n = nodes[i];
                if (n.Surface <= y + 0.3f && (best == null || n.Surface > best.Surface))
                    best = n;
            }

            return best;
        }

        // ------------------------------------------------------------------ сборка

        private void BuildInternal(VoxelLevel level, NavBuildSettings s)
        {
            LevelVersion = level.Version;
            BuildPropIndex(level, s);
            var barriers = BarrierIndex(level);

            // Опоры по столбцам, снизу вверх.
            var solidByColumn = new Dictionary<(int, int), List<int>>();
            foreach (var kv in level.Blocks)
            {
                if (!BlockShapes.IsSolid(kv.Value.Shape))
                    continue;
                var key = (kv.Key.X, kv.Key.Z);
                if (!solidByColumn.TryGetValue(key, out var ys))
                    solidByColumn[key] = ys = new List<int>();
                ys.Add(kv.Key.Y);
            }

            foreach (var kv in solidByColumn)
            {
                var ys = kv.Value;
                ys.Sort();
                var spans = new List<(int y, float top)>(ys.Count);
                foreach (var y in ys)
                    spans.Add((y, BlockShapes.CenterTop(level.Blocks[new Int3(kv.Key.Item1, y, kv.Key.Item2)].Shape)));
                blockSpans[kv.Key] = spans;
                for (int i = 0; i < ys.Count; i++)
                {
                    var cell = new Int3(kv.Key.Item1, ys[i], kv.Key.Item2);
                    var block = level.Blocks[cell];
                    var smoothed = SurfaceSmoothing.TryGetCorners(level, cell, out var corners);
                    var surface = smoothed ? corners.Center : cell.Y + BlockShapes.CenterTop(block.Shape);
                    var ceiling = i + 1 < ys.Count ? ys[i + 1] : surface + MaxClearance;
                    var prop = PropOnCell(cell.X, cell.Z, surface, ref ceiling, out var seamLow);
                    var standY = (int)Math.Floor(surface + 1e-3);
                    var ground = surface;
                    if (prop.HasValue)
                    {
                        // Стоять можно только на верху реквизита.
                        surface = prop.Value.Top;
                        smoothed = false;
                    }

                    var low = Math.Min(surface, seamLow);

                    var clearance = Math.Min(MaxClearance, ceiling - surface);
                    if (clearance < s.MinClearance)
                        continue;
                    var node = new NavNode
                    {
                        Index = nodes.Count,
                        Block = cell,
                        Stand = new Int3(cell.X, standY, cell.Z),
                        Surface = surface,
                        Clearance = clearance,
                        Steep = block.Shape == BlockShape.SteepSlope,
                        Smoothed = smoothed,
                        Corners = corners,
                        Prop = prop?.Id,
                        Ground = ground,
                        Low = low
                    };
                    node.Barrier = BarrierAt(barriers, node.Stand)?.Id ?? BreakableOnCell(cell.X, cell.Z, surface);
                    nodes.Add(node);
                    byBlock[cell] = node.Index;
                    if (!columns.TryGetValue(kv.Key, out var col))
                        columns[kv.Key] = col = new List<int>();
                    col.Add(node.Index);
                }
            }

            foreach (var node in nodes)
            {
                var a = level.Blocks[node.Block];
                if (node.Steep)
                    continue;
                foreach (var (dx, dz) in Orthogonal)
                {
                    foreach (var j in Column(node.Block.X + dx, node.Block.Z + dz))
                    {
                        var other = nodes[j];
                        if (other.Steep)
                            continue;
                        var b = level.Blocks[other.Block];
                        var edgeA = EdgeHeight(node, a, dx, dz);
                        var edgeB = EdgeHeight(other, b, -dx, -dz);
                        var rise = edgeB - edgeA;
                        if (rise > s.MaxRise || -rise > s.MaxDrop)
                            continue;
                        var top = Math.Max(Math.Max(edgeA, edgeB), Math.Max(node.Surface, other.Surface));
                        var clearance = Math.Min(node.Ceiling, other.Ceiling) - top;
                        if (clearance < s.MinClearance)
                            continue;
                        var link = new NavLink
                        {
                            From = node.Index, To = other.Index, Kind = NavLinkKind.Move, Rise = rise, Distance = 1f,
                            Clearance = clearance
                        };
                        SetHurdle(link, node, other, top);
                        SetProfile(link, node, a, other, b, dx, dz);
                        AddLink(node, link);
                    }
                }
            }

            // Диагонали: только по ровному, обе боковые клетки проходимы шагом (углы не срезаются).
            foreach (var node in nodes)
            {
                if (node.Steep)
                    continue;
                foreach (var (dx, dz) in Diagonals)
                {
                    var side1 = WalkNeighbour(node, dx, 0, s.DiagonalStep);
                    var side2 = WalkNeighbour(node, 0, dz, s.DiagonalStep);
                    if (side1 == null || side2 == null)
                        continue;
                    var target1 = WalkNeighbour(nodes[side1.To], 0, dz, s.DiagonalStep);
                    var target2 = WalkNeighbour(nodes[side2.To], dx, 0, s.DiagonalStep);
                    if (target1 == null || target2 == null || target1.To != target2.To)
                        continue;
                    var other = nodes[target1.To];
                    // Реквизит на углу между клетками (столб, край камня) закрывает и диагональ.
                    var probe = new NavLink();
                    SetHurdle(probe, node, other, Math.Max(node.Surface, other.Surface));
                    if (probe.Hurdle)
                        continue;
                    var clearance = Math.Min(Math.Min(side1.Clearance, side2.Clearance),
                        Math.Min(target1.Clearance, target2.Clearance));
                    AddLink(node, new NavLink
                    {
                        From = node.Index, To = other.Index, Kind = NavLinkKind.Move, Rise = other.Surface - node.Surface,
                        Distance = 1.41421356f, Clearance = clearance, Diagonal = true
                    });
                }
            }

            // Особые связи из точек взаимодействия.
            foreach (var point in level.Points)
            {
                if (!InteractionPoint.CreatesLink(point.Action) || string.IsNullOrEmpty(point.TargetPoint))
                    continue;
                var target = level.FindPoint(point.TargetPoint);
                if (target == null)
                {
                    Warnings.Add($"{point.Id}: цель {point.TargetPoint} не найдена");
                    continue;
                }

                var from = NodeAtStand(point.Cell);
                var to = NodeAtStand(target.Cell);
                if (from == null || to == null)
                {
                    Warnings.Add($"{point.Id}: под точкой {(from == null ? point.Id : target.Id)} нет опоры");
                    continue;
                }

                AddSpecial(from, to, point);
                if (point.TwoWay)
                    AddSpecial(to, from, point);
            }
        }

        /// <summary>Высота верха на краю клетки в сторону (dx, dz): середина края.</summary>
        private static float EdgeHeight(NavNode node, Block block, int dx, int dz) =>
            node.Prop != null ? node.Surface : GroundEdge(node, block, dx, dz);

        /// <summary>Высота верха опоры (без реквизита) на краю клетки в сторону (dx, dz).</summary>
        private static float GroundEdge(NavNode node, Block block, int dx, int dz)
        {
            if (node.Prop != null)
                return node.Block.Y + BlockShapes.EdgeTop(block.Shape, block.Rotation, dx, dz);
            if (!node.Smoothed)
                return node.Block.Y + BlockShapes.EdgeTop(block.Shape, block.Rotation, dx, dz);
            var c = node.Corners;
            if (dx < 0) return (c.X0Z0 + c.X0Z1) * 0.5f;
            if (dx > 0) return (c.X1Z0 + c.X1Z1) * 0.5f;
            if (dz < 0) return (c.X0Z0 + c.X1Z0) * 0.5f;
            return (c.X0Z1 + c.X1Z1) * 0.5f;
        }

        private NavLink WalkNeighbour(NavNode node, int dx, int dz, float maxStep)
        {
            foreach (var link in node.Links)
            {
                if (link.Kind != NavLinkKind.Move || link.Diagonal)
                    continue;
                var to = nodes[link.To];
                if (to.Block.X - node.Block.X == dx && to.Block.Z - node.Block.Z == dz && Math.Abs(link.Rise) <= maxStep &&
                    !link.Hurdle)
                    return link;
            }

            return null;
        }

        // ------------------------------------------------------------------ преграды

        /// <summary>Запас индекса преград: дальше этого от своей клетки преграда не закрывает (мост 8×3 — самая длинная).</summary>
        private const int BarrierReach = 10;

        /// <summary>
        /// Преграды карты (<see cref="LevelObject.BlocksPath"/>) в сеточном индексе: раньше каждый узел перебирал все объекты
        /// мира (<see cref="VoxelLevel.BarrierAt"/>), и граф пути рос быстрее мира. Порядок внутри ячейки — порядок объектов
        /// карты, поэтому находится та же преграда, что и у <see cref="VoxelLevel.BarrierAt"/>.
        /// </summary>
        private static PlanarIndex<LevelObject> BarrierIndex(VoxelLevel level)
        {
            var index = new PlanarIndex<LevelObject>();
            foreach (var o in level.Objects)
                if (o.BlocksPath)
                    index.Add(o, o.Cell.X - BarrierReach, o.Cell.Z - BarrierReach, o.Cell.X + BarrierReach + 1, o.Cell.Z + BarrierReach + 1);
            return index;
        }

        private static LevelObject BarrierAt(PlanarIndex<LevelObject> index, Int3 cell)
        {
            foreach (var o in index.At(cell.X + 0.5f, cell.Z + 0.5f))
                if (o.Covers(cell))
                    return o;
            return null;
        }

        // ------------------------------------------------------------------ реквизит

        /// <summary>Блокирующий реквизит по столбцам, которые задевает его пятно.</summary>
        private readonly Dictionary<(int x, int z), List<PropBox>> propsByColumn = new Dictionary<(int x, int z), List<PropBox>>();

        private void BuildPropIndex(VoxelLevel level, NavBuildSettings s)
        {
            if (s.Props == null || level.Props.Count == 0)
                return;
            foreach (var box in PropBoxes.Solids(PropBoxes.Build(level, s.Props), s.Props))
            {
                if (!box.Blocking)
                    continue;
                if (s.Props.TryGetValue(box.Type, out var type) && type.Breakable)
                {
                    AddBreakable(box);
                    continue;
                }

                var x0 = (int)Math.Floor(box.MinX + PropBox.Eps);
                var x1 = (int)Math.Floor(box.MaxX - PropBox.Eps);
                var z0 = (int)Math.Floor(box.MinZ + PropBox.Eps);
                var z1 = (int)Math.Floor(box.MaxZ - PropBox.Eps);
                for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!propsByColumn.TryGetValue((x, z), out var list))
                        propsByColumn[(x, z)] = list = new List<PropBox>();
                    list.Add(box);
                }
            }
        }

        /// <summary>Разрушаемый реквизит (<see cref="PropConfig.Breakable"/>) по столбцам, чей центр он накрывает.</summary>
        private readonly Dictionary<(int x, int z), List<PropBox>> breakablesByColumn = new Dictionary<(int x, int z), List<PropBox>>();

        /// <summary>
        /// Разрушаемый реквизит узел не поднимает и переходы не перегораживает: клетка под ним закрыта барьером с id
        /// реквизита (<see cref="NavNode.Barrier"/>), пока он цел — разбитый открывает её через <see cref="INavContext.IsOpen"/>.
        /// </summary>
        private void AddBreakable(PropBox box)
        {
            var x0 = (int)Math.Floor(box.MinX + PropBox.Eps);
            var x1 = (int)Math.Floor(box.MaxX - PropBox.Eps);
            var z0 = (int)Math.Floor(box.MinZ + PropBox.Eps);
            var z1 = (int)Math.Floor(box.MaxZ - PropBox.Eps);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                if (!box.Covers(x + 0.5f, z + 0.5f))
                    continue;
                if (!breakablesByColumn.TryGetValue((x, z), out var list))
                    breakablesByColumn[(x, z)] = list = new List<PropBox>();
                list.Add(box);
            }
        }

        /// <summary>Id разрушаемого реквизита, стоящего на полу <paramref name="surface"/> в клетке, или null.</summary>
        private string BreakableOnCell(int x, int z, float surface)
        {
            if (!breakablesByColumn.TryGetValue((x, z), out var list))
                return null;
            foreach (var box in list)
            {
                if (box.Base >= surface - 0.3f && box.Base < surface + 0.5f)
                    return box.Id;
            }

            return null;
        }

        /// <summary>
        /// Реквизит, накрывший центр клетки и стоящий на полу <paramref name="surface"/> (низ не выше полуметра над полом,
        /// под потолком); из нескольких — самый высокий. Реквизит, висящий выше (стоит на соседнем уступе и нависает),
        /// опускает потолок <paramref name="ceiling"/> до своего низа, как блок.
        /// </summary>
        private PropBox? PropOnCell(int x, int z, float surface, ref float ceiling, out float seamLow)
        {
            seamLow = float.PositiveInfinity;
            if (!propsByColumn.TryGetValue((x, z), out var list))
                return null;
            PropBox? best = null;
            var low = ceiling;
            foreach (var box in list)
            {
                if (!box.Covers(x + 0.5f, z + 0.5f) || box.Top <= surface + PropBox.Eps || box.Base >= ceiling)
                    continue;
                if (box.Base >= surface + 0.5f)
                {
                    low = Math.Min(low, box.Base);
                    continue;
                }

                if (best == null || box.Top > best.Value.Top)
                    best = box;
            }

            ceiling = low;
            return best ?? PropSeamOnCell(list, x, z, surface, ceiling, out seamLow);
        }

        /// <summary>Сдвиг проб от центра клетки при поиске шва реквизита и поперёк перехода в профиле, м.</summary>
        private const float Probe = 0.05f;

        /// <summary>
        /// Центр клетки лежит на шве между частями одного реквизита (ступени лестницы через 0.5 м — шов как раз в
        /// центре): все четыре пробы вокруг центра накрыты частями этого реквизита — узел встаёт на самую высокую из них.
        /// Край отдельного реквизита, проходящий через центр, накрывает только часть проб и клетку не поднимает.
        /// </summary>
        private static PropBox? PropSeamOnCell(List<PropBox> list, int x, int z, float surface, float ceiling, out float seamLow)
        {
            seamLow = float.PositiveInfinity;
            PropBox? best = null;
            var lowest = float.PositiveInfinity;
            string id = null;
            for (int i = 0; i < 4; i++)
            {
                var px = x + 0.5f + ((i & 1) == 0 ? -Probe : Probe);
                var pz = z + 0.5f + ((i & 2) == 0 ? -Probe : Probe);
                var covered = false;
                foreach (var box in list)
                {
                    if (!box.Covers(px, pz) || box.Top <= surface + PropBox.Eps || box.Base >= ceiling || box.Base >= surface + 0.5f)
                        continue;
                    if (id != null && box.Id != id)
                        return null;
                    id = box.Id;
                    covered = true;
                    if (best == null || box.Top > best.Value.Top)
                        best = box;
                    lowest = Math.Min(lowest, box.Top);
                }

                if (!covered)
                    return null;
            }

            seamLow = lowest;
            return best;
        }

        /// <summary>
        /// Профиль пола вдоль перехода от центра <paramref name="a"/> к центру <paramref name="b"/>, если в их столбцах
        /// есть блокирующий реквизит: пол — верх опоры (от центра к краю клетки), над ним — верх реквизита, стоящего на
        /// этом полу; поперёк перехода берётся выше из двух проб (переход по шву ступеней видит обе).
        /// </summary>
        private void SetProfile(NavLink link, NavNode a, Block blockA, NavNode b, Block blockB, int dx, int dz)
        {
            propsByColumn.TryGetValue((a.Block.X, a.Block.Z), out var listA);
            propsByColumn.TryGetValue((b.Block.X, b.Block.Z), out var listB);
            if (listA == null && listB == null)
                return;
            const int samples = 20;
            var edgeA = GroundEdge(a, blockA, dx, dz);
            var edgeB = GroundEdge(b, blockB, -dx, -dz);
            var ceiling = Math.Min(a.Ceiling, b.Ceiling);
            var ax = a.Block.X + 0.5f;
            var az = a.Block.Z + 0.5f;
            var prev = a.Surface;
            var heights = new float[samples + 2];
            heights[0] = a.Surface;
            float up = 0f, down = 0f, peak = Math.Max(a.Surface, b.Surface);
            for (int i = 0; i <= samples; i++)
            {
                float h;
                if (i == samples)
                    h = b.Surface;
                else
                {
                    var t = (i + 0.5f) / samples;
                    var ground = t < 0.5f ? Lerp(a.Ground, edgeA, t * 2f) : Lerp(edgeB, b.Ground, t * 2f - 1f);
                    var px = ax + dx * t;
                    var pz = az + dz * t;
                    h = ground;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var qx = px + (dx == 0 ? side * Probe : 0f);
                        var qz = pz + (dz == 0 ? side * Probe : 0f);
                        h = Math.Max(h, PropTopAt(listA, qx, qz, ground, ceiling));
                        h = Math.Max(h, PropTopAt(listB, qx, qz, ground, ceiling));
                    }
                }

                up = Math.Max(up, h - prev);
                down = Math.Max(down, prev - h);
                peak = Math.Max(peak, h);
                prev = h;
                heights[i + 1] = h;
            }

            link.Profiled = true;
            link.Heights = heights;
            link.StepUp = up;
            link.StepDown = down;
            link.Peak = peak;
        }

        /// <summary>Верх реквизита из <paramref name="list"/>, стоящего на полу <paramref name="ground"/> в точке; иначе −∞.</summary>
        private static float PropTopAt(List<PropBox> list, float x, float z, float ground, float ceiling)
        {
            var top = float.NegativeInfinity;
            if (list == null)
                return top;
            foreach (var box in list)
            {
                if (box.Covers(x, z) && box.Top > ground + PropBox.Eps && box.Base < ground + 0.5f && box.Base < ceiling)
                    top = Math.Max(top, box.Top);
            }

            return top;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>
        /// Реквизит между центрами клеток <paramref name="a"/> и <paramref name="b"/>, не накрывший ни один из центров
        /// (те клетки уже подняты), в месте прохода: выше пола перехода <paramref name="floor"/> и ниже потолка.
        /// </summary>
        private void SetHurdle(NavLink link, NavNode a, NavNode b, float floor)
        {
            if (propsByColumn.Count == 0)
                return;
            var ax = a.Block.X + 0.5f;
            var az = a.Block.Z + 0.5f;
            var bx = b.Block.X + 0.5f;
            var bz = b.Block.Z + 0.5f;
            var ceiling = Math.Min(a.Ceiling, b.Ceiling);
            var seen = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                if (!propsByColumn.TryGetValue(pass == 0 ? (a.Block.X, a.Block.Z) : (b.Block.X, b.Block.Z), out var list))
                    continue;
                foreach (var box in list)
                {
                    if (box.Covers(ax, az) || box.Covers(bx, bz) || box.Top <= floor + PropBox.Eps || box.Base >= ceiling ||
                        !box.Crosses(ax, az, bx, bz))
                        continue;
                    if (!link.Hurdle || box.Top > link.HurdleTop)
                    {
                        link.Hurdle = true;
                        link.HurdleTop = box.Top;
                    }

                    seen++;
                }
            }

            if (seen > 0)
                link.HurdleClearance = ceiling - link.HurdleTop;
        }

        private void AddSpecial(NavNode from, NavNode to, InteractionPoint point)
        {
            var dx = to.Block.X - from.Block.X;
            var dz = to.Block.Z - from.Block.Z;
            AddLink(from, new NavLink
            {
                From = from.Index, To = to.Index, Kind = NavLinkKind.Special, Rise = to.Surface - from.Surface,
                Distance = (float)Math.Sqrt(dx * dx + dz * dz), Clearance = MaxClearance, Action = point.Action,
                PointId = point.Id, Condition = point.Condition
            });
        }

        private void AddLink(NavNode node, NavLink link)
        {
            link.Index = LinkCount;
            node.Links.Add(link);
            LinkCount++;
        }

        // ------------------------------------------------------------------ ширина тела

        /// <summary>Опоры по столбцам: низ блока и высота его верха над низом (по центру).</summary>
        private readonly Dictionary<(int x, int z), List<(int y, float top)>> blockSpans = new Dictionary<(int x, int z), List<(int y, float top)>>();

        private readonly Dictionary<(float r, float h, float step), NavClearance> clearances =
            new Dictionary<(float r, float h, float step), NavClearance>();

        /// <summary>Слой проходимости для тела шириной 2·<see cref="MovementProfile.Radius"/>; null — профиль точечный.</summary>
        public NavClearance Clearance(MovementProfile profile)
        {
            if (profile == null || profile.Radius <= 0f)
                return null;
            var key = (profile.Radius, profile.Height, profile.StepHeight);
            if (!clearances.TryGetValue(key, out var layer))
                clearances[key] = layer = new NavClearance(this, profile.Radius, profile.Height, profile.StepHeight);
            return layer;
        }

        /// <summary>
        /// Препятствия для тела на узле <paramref name="node"/> в столбцах не дальше <paramref name="range"/> клеток:
        /// блоки, чей верх выше шага над полом узла (уклон пандуса в полблока — ещё пол), и блокирующий реквизит выше
        /// шага — в полосе от пола до роста <paramref name="height"/>. Разрушаемый реквизит — барьер клетки, не стена.
        /// </summary>
        internal void CollectObstacles(NavNode node, float height, float step, int range, List<NavRect> into) =>
            CollectObstacles(node, node.Low, node.Surface + Math.Min(height, node.Clearance), step, range, into);

        /// <summary>
        /// То же от пола <paramref name="floor"/> до <paramref name="ceiling"/>: для перехода по ступеням реквизита берутся
        /// все препятствия выше нижней точки профиля, а какие из них стены — решает высота пола в каждой точке пути.
        /// </summary>
        internal void CollectObstacles(NavNode node, float floor, float ceiling, float step, int range, List<NavRect> into)
        {
            var voxelStep = floor + Math.Max(step, 0.3f) + 0.25f;
            var propStep = floor + step + 0.02f;
            for (int dz = -range; dz <= range; dz++)
            for (int dx = -range; dx <= range; dx++)
            {
                var x = node.Block.X + dx;
                var z = node.Block.Z + dz;
                if ((dx != 0 || dz != 0) && blockSpans.TryGetValue((x, z), out var spans))
                {
                    // Верх стены — самый высокий блок столбца ниже потолка (стопка блоков — одна стена).
                    var wall = false;
                    var wallTop = float.NegativeInfinity;
                    foreach (var (y, top) in spans)
                    {
                        if (y >= ceiling - 0.01f)
                            break;
                        wallTop = Math.Max(wallTop, y + top);
                        wall |= y + top > voxelStep;
                    }

                    if (wall)
                        into.Add(new NavRect(x, x + 1, z, z + 1, wallTop));
                }

                if (!propsByColumn.TryGetValue((x, z), out var props))
                    continue;
                foreach (var box in props)
                {
                    if (box.Top <= propStep || box.Base >= ceiling - 0.01f)
                        continue;
                    // Коробка лежит в нескольких столбцах — добавляем один раз, из столбца её угла с меньшими X/Z.
                    var ox = Math.Max((int)Math.Floor(box.MinX + PropBox.Eps), node.Block.X - range);
                    var oz = Math.Max((int)Math.Floor(box.MinZ + PropBox.Eps), node.Block.Z - range);
                    if (ox != x || oz != z)
                        continue;
                    into.Add(new NavRect(box.MinX, box.MaxX, box.MinZ, box.MaxZ, box.Top));
                }
            }
        }

        // ------------------------------------------------------------------ фильтр по профилю

        /// <summary>Может ли персонаж с профилем стоять на узле.</summary>
        public static bool CanStand(NavNode node, MovementProfile profile, INavContext context)
        {
            if (node.Steep || node.Clearance < profile.Height)
                return false;
            return node.Barrier == null || (context != null && context.IsOpen(node.Barrier));
        }

        /// <summary>Как профиль проходит связь (<see cref="NavMove.None"/> — никак).</summary>
        public NavMove Classify(NavLink link, MovementProfile profile, INavContext context)
        {
            var move = ClassifyPoint(link, profile, context);
            if (move == NavMove.None || move == NavMove.Special || profile.Radius <= 0f)
                return move;
            // Широкое тело: в клетке цели должно быть место, а по переходу — проход без задевания углов.
            // Из клетки, где тело и так не помещается (откинуло ударом), выпускаем без проверки перехода.
            var layer = Clearance(profile);
            if (!layer.Fits(nodes[link.To]))
                return NavMove.None;
            if (layer.Fits(nodes[link.From]) && !layer.LinkClear(link, move))
                return NavMove.None;
            return move;
        }

        /// <summary>Как связь проходит точка с профилем (без учёта ширины тела).</summary>
        private NavMove ClassifyPoint(NavLink link, MovementProfile profile, INavContext context)
        {
            var to = nodes[link.To];
            if (link.Kind == NavLinkKind.Special)
            {
                if (!profile.CanUse(link.Action))
                    return NavMove.None;
                if (context != null && !context.Satisfies(link.Condition))
                    return NavMove.None;
                if (to.Barrier != null && (context == null || !context.IsOpen(to.Barrier)))
                    return NavMove.None;
                return NavMove.Special;
            }

            if (!CanStand(to, profile, context) || link.Clearance < profile.Height)
                return NavMove.None;
            if (link.Diagonal && !profile.Diagonal)
                return NavMove.None;
            // Ступени реквизита ниже шага (лестница) — пешком, сколько бы ни набралось на клетку.
            if (link.GentleFor(profile.StepHeight))
                return NavMove.Walk;
            if (link.Hurdle)
            {
                // Через реквизит на границе — только прыжком, и над ним должно хватать места.
                var over = HurdleRise(link);
                if (over > profile.StepHeight + 1e-4f)
                {
                    if (!profile.CanJump || over > profile.JumpHeight + 1e-4f || link.HurdleClearance < profile.Height ||
                        link.Rise > profile.JumpHeight + 1e-4f)
                        return NavMove.None;
                    return NavMove.Jump;
                }
            }

            if (Math.Abs(link.Rise) <= profile.StepHeight + 1e-4f)
                return NavMove.Walk;
            if (link.Diagonal)
                return NavMove.None;
            if (link.Rise > 0)
                return profile.CanJump && link.Rise <= profile.JumpHeight + 1e-4f ? NavMove.Jump : NavMove.None;
            return -link.Rise <= profile.MaxDrop + 1e-4f ? NavMove.Drop : NavMove.None;
        }

        public float Cost(NavLink link, NavMove move, MovementProfile profile)
        {
            switch (move)
            {
                case NavMove.Walk: return link.Distance + Math.Abs(link.Rise) * 0.5f;
                case NavMove.Jump: return link.Distance + profile.JumpCost + Math.Max(link.Rise, link.Hurdle ? HurdleRise(link) : 0f);
                case NavMove.Drop: return link.Distance + profile.DropCost;
                case NavMove.Special: return 1f + link.Distance * 0.5f;
                default: return float.PositiveInfinity;
            }
        }

        /// <summary>Сколько нужно подняться над полом узла <see cref="NavLink.From"/>, чтобы перепрыгнуть реквизит связи; 0 — его нет.</summary>
        public float HurdleRise(NavLink link) => link.Hurdle ? link.HurdleTop - nodes[link.From].Surface : 0f;
    }
}
