using System;
using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>
    /// Срез перекрытий над игроком (Configs/FloorCut.json, Docs/Floors.html): что скрыть, чтобы камера сверху видела
    /// игрока под мостом, в пещере, в комнате с крышей. Только вид — коллизия и карта пути не меняются.
    /// <para>Высота среза — пол под игроком (<see cref="FloorUnder"/>, целый уровень <see cref="FloorLevel"/>) плюс
    /// <c>heightAbove</c>: всё, что выше, может скрыться.</para>
    /// <para>Столбец «с перекрытием» (<see cref="Overhang"/>): в нём есть твёрдый блок не ниже среза и пустая клетка
    /// между полом и срезом — то есть сверху что-то нависает над местом, где можно стоять. Сплошной столбец (обрыв,
    /// стена) перекрытием не считается.</para>
    /// <para>Вариант (а) — круг вокруг игрока, включается, когда перекрытие над телом игрока (<see cref="Covered"/>).
    /// Вариант (б) — связная крыша (<see cref="Roof"/>): столбцы с перекрытием, связанные по сторонам со столбцами
    /// игрока, плюс <c>roofDilate</c> столбцов вокруг (стены комнаты, края оврага).</para>
    /// Блоки карты читаются один раз и обновляются при изменении уровня (<see cref="VoxelLevel.Version"/>).
    /// </summary>
    public sealed class FloorCut
    {
        private readonly VoxelLevel level;
        private readonly Dictionary<Column, List<(int y, float top, bool full)>> columns = new Dictionary<Column, List<(int, float, bool)>>();
        private int version = int.MinValue;

        public FloorCut(VoxelLevel level)
        {
            this.level = level ?? throw new ArgumentNullException(nameof(level));
        }

        /// <summary>Целый уровень пола по высоте верха под ногами: слоп и ступень дают пол ближайшего снизу блока.</summary>
        public static int FloorLevel(float floorTop) => (int)Math.Floor(floorTop + 0.25f);

        /// <summary>Высота среза над полом <paramref name="floorTop"/>, м.</summary>
        public static int CutHeight(float floorTop, int heightAbove) => FloorLevel(floorTop) + heightAbove;

        /// <summary>
        /// Верх самого высокого твёрдого блока в столбце точки, не выше ног (<paramref name="y"/> + 0.3), м; null —
        /// под точкой пусто. В прыжке и падении — пол, над которым игрок сейчас.
        /// </summary>
        public float? FloorUnder(float x, float y, float z)
        {
            Refresh();
            if (!columns.TryGetValue(new Column((int)Math.Floor(x), (int)Math.Floor(z)), out var list))
                return null;
            float? best = null;
            foreach (var (_, top, _) in list)
            {
                if (top <= y + 0.3f && (best == null || top > best.Value))
                    best = top;
            }

            return best;
        }

        /// <summary>
        /// Есть ли над местом, где стоят на уровне <paramref name="floor"/>, перекрытие выше среза <paramref name="cut"/>:
        /// твёрдый блок с y ≥ cut и хотя бы одна не целиком занятая клетка с y в [floor, cut). Слоп или полублок, на котором
        /// стоит игрок, клетку не занимает: над ним воздух (крытый пандус при срезе «пол + 1»).
        /// </summary>
        public bool Overhang(Column column, int floor, int cut)
        {
            Refresh();
            if (!columns.TryGetValue(column, out var list))
                return false;
            bool above = false;
            int filled = 0;
            foreach (var (y, _, full) in list)
            {
                if (y >= cut)
                    above = true;
                else if (y >= floor && full)
                    filled++;
            }

            return above && filled < cut - floor;
        }

        /// <summary>
        /// Нужна ли столбцу «крышка» разреза на высоте <paramref name="cut"/>: клетки cut − 1 и cut — целые блоки, то есть
        /// срез проходит сквозь сплошную толщу. Внутри толщи у меша граней нет, и без крышки сквозь срезанное место видно
        /// пустоту под миром. Где под срезом пусто (комната, тропа под мостом) или срез по верху блока — крышка не нужна.
        /// </summary>
        public bool CapAt(Column column, int cut)
        {
            Refresh();
            if (!columns.TryGetValue(column, out var list))
                return false;
            bool below = false, at = false;
            foreach (var (y, _, full) in list)
            {
                if (y == cut - 1 && full)
                    below = true;
                else if (y == cut && full)
                    at = true;
            }

            return below && at;
        }

        /// <summary>Клетка (<paramref name="column"/>, <paramref name="y"/>) — целый блок (у меша между двумя такими граней нет).</summary>
        public bool FullAt(Column column, int y)
        {
            Refresh();
            if (!columns.TryGetValue(column, out var list))
                return false;
            foreach (var (by, _, full) in list)
            {
                if (by == y)
                    return full;
            }

            return false;
        }

        /// <summary>Самый высокий блок столбца (y клетки); пустой столбец — int.MinValue.</summary>
        public int MaxY(Column column)
        {
            Refresh();
            if (!columns.TryGetValue(column, out var list))
                return int.MinValue;
            int max = int.MinValue;
            foreach (var (y, _, _) in list)
                max = Math.Max(max, y);
            return max;
        }

        /// <summary>
        /// Боковые грани разреза: где срезанный столбец из <paramref name="hidden"/> соседствует (по стороне) со
        /// столбцом не из набора и оба на высоте y ≥ <paramref name="cut"/> — целые блоки. Меш между ними граней не
        /// строит, и сквозь срез видно внутренность соседа. Возвращает (срезанный столбец, сосед, y).
        /// </summary>
        public IEnumerable<(Column hidden, Column neighbour, int y)> SectionFaces(ICollection<Column> hidden, int cut)
        {
            foreach (var c in hidden)
            {
                for (int i = 0; i < 4; i++)
                {
                    var n = new Column(c.X + (i == 0 ? 1 : i == 1 ? -1 : 0), c.Z + (i == 2 ? 1 : i == 3 ? -1 : 0));
                    if (hidden.Contains(n))
                        continue;
                    int top = Math.Min(MaxY(n), MaxY(c));
                    for (int y = cut; y <= top; y++)
                    {
                        if (FullAt(n, y) && FullAt(c, y))
                            yield return (c, n, y);
                    }
                }
            }
        }

        /// <summary>Перекрытие над телом игрока: любой столбец, в который заходит круг радиуса <paramref name="radius"/>.</summary>
        public bool Covered(float x, float z, float radius, int floor, int cut)
        {
            foreach (var c in BodyColumns(x, z, radius))
            {
                if (Overhang(c, floor, cut))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Связная крыша над игроком: столбцы с перекрытием (<see cref="Overhang"/>), связанные по сторонам со столбцами
        /// тела, плюс <paramref name="dilate"/> столбцов вокруг (по Чебышёву). Над игроком перекрытия нет — пусто.
        /// Поиск останавливается на <paramref name="maxColumns"/> столбцах крыши.
        /// <para>С <paramref name="reach"/> &gt; 0 крыша ещё тянется на столько столбцов в сторону камеры
        /// (<paramref name="towardCameraX"/>, <paramref name="towardCameraZ"/> — шаг −1..1 по осям): стены оврага или
        /// холма между камерой и игроком тоже срезаются (до расширения на <paramref name="dilate"/>).</para>
        /// </summary>
        public HashSet<Column> Roof(float x, float z, float radius, int floor, int cut, int dilate, int maxColumns,
            int towardCameraX = 0, int towardCameraZ = 0, int reach = 0)
        {
            var roof = new HashSet<Column>();
            var queue = new Queue<Column>();
            foreach (var c in BodyColumns(x, z, radius))
            {
                if (Overhang(c, floor, cut) && roof.Add(c))
                    queue.Enqueue(c);
            }

            while (queue.Count > 0 && roof.Count < maxColumns)
            {
                var c = queue.Dequeue();
                for (int i = 0; i < 4; i++)
                {
                    var n = new Column(c.X + (i == 0 ? 1 : i == 1 ? -1 : 0), c.Z + (i == 2 ? 1 : i == 3 ? -1 : 0));
                    if (!roof.Contains(n) && Overhang(n, floor, cut))
                    {
                        roof.Add(n);
                        queue.Enqueue(n);
                    }
                }
            }

            if (roof.Count > 0 && reach > 0 && (towardCameraX != 0 || towardCameraZ != 0))
            {
                foreach (var c in new List<Column>(roof))
                {
                    for (int k = 1; k <= reach; k++)
                        roof.Add(new Column(c.X + towardCameraX * k, c.Z + towardCameraZ * k));
                }
            }

            if (dilate <= 0 || roof.Count == 0)
                return roof;
            var result = new HashSet<Column>(roof);
            foreach (var c in roof)
            {
                for (int dx = -dilate; dx <= dilate; dx++)
                for (int dz = -dilate; dz <= dilate; dz++)
                    result.Add(new Column(c.X + dx, c.Z + dz));
            }

            return result;
        }

        /// <summary>
        /// Шаг к камере по осям (−1..1) по направлению взгляда камеры (<paramref name="forwardX"/>, <paramref name="forwardZ"/>,
        /// по горизонтали): одна из 8 сторон, ось берётся, если её доля не меньше ~0.38 (угол до 67.5°).
        /// </summary>
        public static (int x, int z) TowardCamera(float forwardX, float forwardZ)
        {
            var len = (float)Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            if (len < 1e-4f)
                return (0, 0);
            float bx = -forwardX / len, bz = -forwardZ / len;
            return (Math.Abs(bx) >= 0.38f ? Math.Sign(bx) : 0, Math.Abs(bz) >= 0.38f ? Math.Sign(bz) : 0);
        }

        /// <summary>Столбцы, в которые заходит круг тела (центр и до 3 соседей).</summary>
        public static IEnumerable<Column> BodyColumns(float x, float z, float radius)
        {
            int x0 = (int)Math.Floor(x - radius), x1 = (int)Math.Floor(x + radius);
            int z0 = (int)Math.Floor(z - radius), z1 = (int)Math.Floor(z + radius);
            for (int cx = x0; cx <= x1; cx++)
            for (int cz = z0; cz <= z1; cz++)
                yield return new Column(cx, cz);
        }

        private void Refresh()
        {
            if (version == level.Version)
                return;
            version = level.Version;
            columns.Clear();
            foreach (var kv in level.Blocks)
            {
                if (!BlockShapes.IsSolid(kv.Value.Shape))
                    continue;
                var c = Column.Of(kv.Key);
                if (!columns.TryGetValue(c, out var list))
                    columns[c] = list = new List<(int, float, bool)>();
                list.Add((kv.Key.Y, kv.Key.Y + BlockShapes.MaxTop(kv.Value.Shape), BlockShapes.FillsCell(kv.Value.Shape)));
            }
        }
    }
}
