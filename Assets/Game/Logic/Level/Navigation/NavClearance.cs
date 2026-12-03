using System;
using System.Collections.Generic;

namespace ColorsAction.Level.Navigation
{
    /// <summary>Препятствие на плане (метры): стена-столбец вокселей или твёрдая часть реквизита.</summary>
    public readonly struct NavRect
    {
        public readonly float MinX, MaxX, MinZ, MaxZ;

        /// <summary>Верх препятствия (у реквизита — верх части; у стены вокселей — бесконечность).</summary>
        public readonly float Top;

        public NavRect(float minX, float maxX, float minZ, float maxZ, float top = float.PositiveInfinity)
        {
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
            Top = top;
        }

        /// <summary>
        /// Расстояние Чебышёва от точки до прямоугольника: тело врага — бокс по осям (<c>BoxMotor</c>), поэтому
        /// бокс с полушириной r в точке (x, z) задевает препятствие, только если это расстояние меньше r.
        /// </summary>
        public float Distance(float x, float z)
        {
            var dx = Math.Max(Math.Max(MinX - x, x - MaxX), 0f);
            var dz = Math.Max(Math.Max(MinZ - z, z - MaxZ), 0f);
            return Math.Max(dx, dz);
        }
    }

    /// <summary>
    /// Слой карты пути для тела шире точки: профиль с <see cref="MovementProfile.Radius"/> (полуширина бокса врага).
    /// Для каждого узла — стоит ли тело в клетке (есть ли в ней место, где бокс не задевает стены и реквизит в
    /// полосе высот от шага до роста) и куда в клетке его вести (<see cref="Point"/>: ближе к центру, но с запасом
    /// от препятствий — у стены большой враг идёт по середине прохода, а не вплотную). Для связей — проходит ли бокс
    /// по отрезку между точками узлов (диагональ мимо угла колонны — только если угол не задевается).
    /// Считается лениво и кэшируется: геометрия уровня в игре не меняется.
    /// </summary>
    public sealed class NavClearance
    {
        /// <summary>Допуск: на сколько бокс может «зайти» в препятствие (кожа контроллера).</summary>
        public const float Tolerance = 0.02f;

        /// <summary>Запас, который точка узла старается держать от препятствий сверх радиуса.</summary>
        public const float Margin = 0.1f;

        /// <summary>Шаг проверки отрезка, м.</summary>
        private const float SampleStep = 0.1f;

        /// <summary>Сдвиги точки от центра клетки, которые пробуются (центр — первым).</summary>
        private static readonly float[] Offsets = { 0f, -0.1f, 0.1f, -0.2f, 0.2f, -0.3f, 0.3f, -0.4f, 0.4f };

        private readonly NavGraph graph;
        private readonly int range;
        private byte[] nodeState = Array.Empty<byte>(); // 0 — не считано, 1 — помещается, 2 — нет
        private float[] px = Array.Empty<float>();
        private float[] pz = Array.Empty<float>();
        private List<NavRect>[] obstacles = Array.Empty<List<NavRect>>();
        private byte[] linkState = Array.Empty<byte>();
        private readonly List<NavRect> scratch = new List<NavRect>();
        private readonly List<NavRect> stairs = new List<NavRect>();
        private bool[] hasEntry = Array.Empty<bool>();
        private float[] entryX = Array.Empty<float>();
        private float[] entryZ = Array.Empty<float>();

        public float Radius { get; }
        public float Height { get; }
        public float Step { get; }

        internal NavClearance(NavGraph graph, float radius, float height, float step)
        {
            this.graph = graph;
            Radius = radius;
            Height = height;
            Step = step;
            // Точка узла — до 0.4 от центра, тело — ещё на радиус: столько клеток вокруг может его задеть.
            range = (int)Math.Ceiling(radius + 0.4f + 0.5f - 1e-4f);
        }

        /// <summary>Помещается ли тело в клетке узла.</summary>
        public bool Fits(NavNode node)
        {
            Ensure(node);
            return nodeState[node.Index] == 1;
        }

        /// <summary>Куда в клетке узла вести тело (метры). Не помещается — центр клетки.</summary>
        public void Point(NavNode node, out float x, out float z)
        {
            Ensure(node);
            x = px[node.Index];
            z = pz[node.Index];
        }

        /// <summary>Препятствия вокруг узла в полосе высот тела над его полом.</summary>
        public IReadOnlyList<NavRect> Obstacles(NavNode node)
        {
            Ensure(node);
            return obstacles[node.Index];
        }

        /// <summary>
        /// Проходит ли тело по связи (от точки узла до точки узла). Шаг — с препятствиями обоих узлов;
        /// прыжок и спрыгивание — с препятствиями верхнего (уступ под ним стеной не считается).
        /// </summary>
        public bool LinkClear(NavLink link, NavMove move)
        {
            if (link.Kind == NavLinkKind.Special)
                return true;
            EnsureLinks();
            var state = linkState[link.Index];
            if (state == 0)
            {
                var from = graph.Nodes[link.From];
                var to = graph.Nodes[link.To];
                Point(from, out var ax, out var az);
                Point(to, out var bx, out var bz);
                bool clear;
                if (move == NavMove.Walk && link.GentleFor(Step))
                {
                    clear = StairsClear(link, from, to, ax, az, bx, bz);
                    if (!clear)
                    {
                        // Узкий пролёт лестницы: сперва встать в своей клетке напротив точки цели, затем идти прямо.
                        var ex = to.Block.X == from.Block.X ? bx : ax;
                        var ez = to.Block.Z == from.Block.Z ? bz : az;
                        if (Math.Abs(ex - ax) + Math.Abs(ez - az) > 1e-3f &&
                            Math.Abs(ex - (from.Block.X + 0.5f)) <= 0.5f && Math.Abs(ez - (from.Block.Z + 0.5f)) <= 0.5f &&
                            MinDistance(ex, ez, Obstacles(from), null) >= Radius - Tolerance &&
                            SegmentClear(ax, az, ex, ez, Obstacles(from), null, Tolerance) &&
                            StairsClear(link, from, to, ex, ez, bx, bz))
                        {
                            EnsureEntries();
                            hasEntry[link.Index] = true;
                            entryX[link.Index] = ex;
                            entryZ[link.Index] = ez;
                            clear = true;
                        }
                    }
                }
                else if (move == NavMove.Walk)
                    clear = SegmentClear(ax, az, bx, bz, Obstacles(from), Obstacles(to), Tolerance);
                else
                {
                    var upper = to.Surface >= from.Surface ? to : from;
                    clear = SegmentClear(ax, az, bx, bz, Obstacles(upper), null, Tolerance);
                }

                // Шаг и прыжок по одной связи дают одну геометрию: кэшируем по связи.
                linkState[link.Index] = state = clear ? (byte)1 : (byte)2;
            }

            return state == 1;
        }

        /// <summary>
        /// Куда в клетке <see cref="NavLink.From"/> встать перед переходом <paramref name="link"/>: обычно точка узла, а перед
        /// узким пролётом лестницы — место напротив точки цели (переход проверен <see cref="LinkClear"/>).
        /// </summary>
        public void Entry(NavLink link, out float x, out float z)
        {
            if (link != null && link.Index < hasEntry.Length && hasEntry[link.Index])
            {
                x = entryX[link.Index];
                z = entryZ[link.Index];
                return;
            }

            Point(graph.Nodes[link != null ? link.From : 0], out x, out z);
        }

        /// <summary>Проходит ли тело по ступеням перехода <paramref name="link"/> из (x, z) до точки его цели.</summary>
        public bool StairsClearFrom(NavLink link, float x, float z)
        {
            var from = graph.Nodes[link.From];
            var to = graph.Nodes[link.To];
            Point(to, out var bx, out var bz);
            return StairsClear(link, from, to, x, z, bx, bz);
        }

        /// <summary>
        /// Проходит ли тело по ступеням реквизита от (ax, az) до (bx, bz). Тело — бокс, как у контроллера: стоит на самом
        /// высоком, что под ним (ступени, бортики, пол профиля по линии перехода), и на каждом шаге пути может подняться
        /// не больше чем на шаг профиля. Бортик лестницы, на который тело наезжает вместе со ступенью, — подъём на две
        /// ступени: стена; ступень впереди — шаг.
        /// </summary>
        private bool StairsClear(NavLink link, NavNode from, NavNode to, float ax, float az, float bx, float bz)
        {
            var low = float.PositiveInfinity;
            foreach (var h in link.Heights)
                low = Math.Min(low, h);
            var top = Math.Min(Math.Min(from.Ceiling, to.Ceiling), link.Peak + Height);
            stairs.Clear();
            // Всё, что выше нижней точки профиля: и низкая ступень поднимает пол под телом.
            var floor = low - Step - 0.02f;
            graph.CollectObstacles(from, floor, top, Step, range, stairs);
            graph.CollectObstacles(to, floor, top, Step, range, stairs);
            var cx = from.Block.X + 0.5f;
            var cz = from.Block.Z + 0.5f;
            var lx = to.Block.X - from.Block.X;
            var lz = to.Block.Z - from.Block.Z;
            var dx = bx - ax;
            var dz = bz - az;
            var len = (float)Math.Sqrt(dx * dx + dz * dz);
            var n = Math.Max(1, (int)Math.Ceiling(len / SampleStep));
            var need = Radius - Tolerance;
            var previous = float.NaN;
            for (int i = 0; i <= n; i++)
            {
                var t = (float)i / n;
                var x = ax + dx * t;
                var z = az + dz * t;
                var support = link.HeightAt((x - cx) * lx + (z - cz) * lz);
                foreach (var r in stairs)
                {
                    if (r.Distance(x, z) < need)
                        support = Math.Max(support, r.Top);
                }

                if (!float.IsNaN(previous) && support > previous + Step + 0.02f)
                    return false;
                previous = support;
            }

            return true;
        }

        private void EnsureEntries()
        {
            if (hasEntry.Length >= graph.LinkCount)
                return;
            Array.Resize(ref hasEntry, graph.LinkCount);
            Array.Resize(ref entryX, graph.LinkCount);
            Array.Resize(ref entryZ, graph.LinkCount);
        }

        /// <summary>Свободен ли для тела отрезок (ax, az) — (bx, bz) среди препятствий узлов <paramref name="nodes"/>.</summary>
        public bool SegmentClear(float ax, float az, float bx, float bz, IReadOnlyList<NavNode> nodes, float tolerance = Tolerance)
        {
            scratch.Clear();
            foreach (var n in nodes)
                scratch.AddRange(Obstacles(n));
            return SegmentClear(ax, az, bx, bz, scratch, null, tolerance);
        }

        /// <summary>Наименьший зазор (расстояние Чебышёва) от точки до препятствий узла.</summary>
        public float ClearanceAt(NavNode node, float x, float z) => MinDistance(x, z, Obstacles(node), null);

        private bool SegmentClear(float ax, float az, float bx, float bz, IReadOnlyList<NavRect> a, IReadOnlyList<NavRect> b,
            float tolerance)
        {
            var dx = bx - ax;
            var dz = bz - az;
            var len = (float)Math.Sqrt(dx * dx + dz * dz);
            var n = Math.Max(1, (int)Math.Ceiling(len / SampleStep));
            var need = Radius - tolerance;
            for (int i = 0; i <= n; i++)
            {
                var t = (float)i / n;
                if (MinDistance(ax + dx * t, az + dz * t, a, b) < need)
                    return false;
            }

            return true;
        }

        private static float MinDistance(float x, float z, IReadOnlyList<NavRect> a, IReadOnlyList<NavRect> b)
        {
            var best = float.PositiveInfinity;
            if (a != null)
                foreach (var r in a)
                    best = Math.Min(best, r.Distance(x, z));
            if (b != null)
                foreach (var r in b)
                    best = Math.Min(best, r.Distance(x, z));
            return best;
        }

        private void Ensure(NavNode node)
        {
            var count = graph.Nodes.Count;
            if (nodeState.Length < count)
            {
                nodeState = new byte[count];
                px = new float[count];
                pz = new float[count];
                obstacles = new List<NavRect>[count];
            }

            var i = node.Index;
            if (nodeState[i] != 0)
                return;
            var list = new List<NavRect>();
            graph.CollectObstacles(node, Height, Step, range, list);
            obstacles[i] = list;

            var cx = node.Block.X + 0.5f;
            var cz = node.Block.Z + 0.5f;
            var need = Radius - Tolerance;
            var want = Radius + Margin;
            var bestX = cx;
            var bestZ = cz;
            var bestClear = -1f;
            var bestOff = float.PositiveInfinity;
            var fits = false;
            if (list.Count == 0 || MinDistance(cx, cz, list, null) >= want)
                fits = true;
            else
            {
                foreach (var ox in Offsets)
                foreach (var oz in Offsets)
                {
                    var x = cx + ox;
                    var z = cz + oz;
                    var clear = MinDistance(x, z, list, null);
                    if (clear < need)
                        continue;
                    // Предпочтение: зазор до радиуса с запасом, затем ближе к центру.
                    var capped = Math.Min(clear, want);
                    var off = ox * ox + oz * oz;
                    if (capped > bestClear + 1e-4f || (Math.Abs(capped - bestClear) <= 1e-4f && off < bestOff))
                    {
                        bestClear = capped;
                        bestOff = off;
                        bestX = x;
                        bestZ = z;
                        fits = true;
                    }
                }
            }

            nodeState[i] = fits ? (byte)1 : (byte)2;
            px[i] = fits ? bestX : cx;
            pz[i] = fits ? bestZ : cz;
        }

        private void EnsureLinks()
        {
            if (linkState.Length < graph.LinkCount)
                Array.Resize(ref linkState, graph.LinkCount);
        }
    }
}
