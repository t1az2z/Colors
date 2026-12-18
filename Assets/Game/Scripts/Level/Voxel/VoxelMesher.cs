using System;
using System.Collections.Generic;
using ColorsAction.Level;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Собирает меш куска воксельного уровня: грани, закрытые соседним полным кубом того же этажа, отбрасываются.
    /// Каждому цвету — свой сабмеш (порядок в <see cref="Result.Colors"/>). UV в мировых метрах, как у LevelBuilder.
    /// С раскраской (<paramref name="layersOf"/> в <see cref="Build"/>) — ещё UV1 для шейдера ColorsAction/Terrain:
    /// x — слой верха блока (у бока — 0, если верх блока закрыт: травяной кромки нет), y — слой боков,
    /// z — высота верхней кромки над вершиной (у бока под закрытым верхом — верх стены: столбец полных блоков выше), w — номер зоны раскрытия мира (0 — вне зон). См. TerrainForwardPass.hlsl.
    /// Там же — запечённый AO в цвете вершины (r: 1 — открыто, 0 — угол зажат с обеих сторон): по трём соседним
    /// клеткам у угла грани (две боковые и диагональная), как в воксельных играх; шейдер — _VoxelAO.
    /// </summary>
    public static class VoxelMesher
    {
        public sealed class Result
        {
            public Mesh Mesh;

            /// <summary>Id цвета сабмеша; null — цвет мира.</summary>
            public readonly List<string> Colors = new List<string>();
        }

        private sealed class Buffer
        {
            public readonly List<int> Triangles = new List<int>();
            public bool Used;
        }

        /// <summary>
        /// Вершины строящегося меша. У обычной постройки — общий набор; у постройки по шагам (<see cref="BuildSteps"/>)
        /// — свой, он подставляется на время каждого шага (между шагами может пройти обычная постройка).
        /// </summary>
        private sealed class Lists
        {
            public readonly List<Vector3> Verts = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<Vector4> Terrain = new List<Vector4>();
            public readonly List<Color> Ao = new List<Color>();
            // UV2: сдвиг скоса вершины (xyz, м) — шейдер Terrain выпускает его при раскрытии (EdgeBevel, Reveal.json edges).
            public readonly List<Vector4> BevelOff = new List<Vector4>();
            // UV3: градиент затухания неровного верха (xy, 1/м) — нормаль рельефа в шейдере; затухание — UV2.w.
            public readonly List<Vector2> ReliefGrad = new List<Vector2>();
            // треугольники по цвету (сабмеш) и порядок сабмешей; списки переиспользуются между постройками
            public readonly Dictionary<string, Buffer> Buffers = new Dictionary<string, Buffer>();
            public readonly List<string> Order = new List<string>();

            public void Clear()
            {
                foreach (var b in Buffers.Values)
                {
                    b.Triangles.Clear();
                    b.Used = false;
                }

                Order.Clear();
                Verts.Clear();
                Normals.Clear();
                Uvs.Clear();
                Terrain.Clear();
                Ao.Clear();
                BevelOff.Clear();
                ReliefGrad.Clear();
            }
        }

        private static readonly Lists Shared = new Lists();
        // свои списки постройки по шагам — из запаса: меньше мусора, меньше пауз сборщика при стриминге
        private static readonly Stack<Lists> Spare = new Stack<Lists>();
        private static Lists cur = Shared;
        private static List<Vector3> Verts => cur.Verts;
        private static List<Vector3> Normals => cur.Normals;
        private static List<Vector2> Uvs => cur.Uvs;
        private static List<Vector4> Terrain => cur.Terrain;
        private static List<Color> Ao => cur.Ao;
        private static List<Vector4> BevelOff => cur.BevelOff;
        private static List<Vector2> ReliefGrad => cur.ReliefGrad;
        private static VoxelLevel curLevel;
        private static Func<Int3, int> curZoneOf;

        /// <summary>Скос верхних открытых рёбер раскрашенных кубов, м (0 — нет; ставит LevelBuilder из Reveal.json edges).</summary>
        public static float Bevel { get; set; }

        /// <summary>Сетка верха клетки с неровным верхом: <see cref="ReliefGrid"/>×<see cref="ReliefGrid"/> квадов.</summary>
        public const int ReliefGrid = 3;

        // Слои текущего блока для UV1; writeTerrain — писать ли UV1 вообще.
        private static bool writeTerrain;
        private static float curTop, curSide, curLip, curZone;
        // На сколько верх стены (столбец полных блоков над этим в том же этаже) выше верха блока — для боков:
        // UV1.z бока = верх стены, от него идут подтёки грейбокса (Greybox.hlsl).
        private static float curWallExtra;

        /// <param name="cells">Клетки куска.</param>
        /// <param name="sameBand">Лежит ли соседняя клетка в том же этаже (грани между этажами не отсекаются).</param>
        /// <param name="layersOf">Слои раскраски блока (верх — поверхность, бока — тело); null — без UV1 (мир не раскрашен).</param>
        /// <param name="zoneOf">Номер зоны раскрытия по клетке (0 — вне зон); null — 0.</param>
        public static Result Build(VoxelLevel level, IEnumerable<Int3> cells, Func<Int3, bool> sameBand, string name,
            Func<Block, SurfaceLayers.Pair> layersOf = null, Func<Int3, int> zoneOf = null)
        {
            cur = Shared;
            cur.Clear();
            var buffers = cur.Buffers;
            var order = cur.Order;
            var probe = StreamProbe.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
            Enter(level, layersOf, zoneOf);
            foreach (var cell in cells)
                AddCell(level, cell, sameBand, layersOf, zoneOf, buffers, order);
            if (probe != null)
            {
                StreamProbe.Note("~mesher", probe.Elapsed.TotalMilliseconds, "cells");
                probe.Restart();
            }

            var result = Finish(name, buffers, order);
            if (probe != null)
                StreamProbe.Note("~mesher", probe.Elapsed.TotalMilliseconds, "upload");
            Leave();
            return result;
        }

        /// <summary>
        /// То же по шагам (стример мира): клетки идут, пока шаг не займёт <paramref name="stepMs"/>, потом пауза до
        /// следующего шага; в конце — <paramref name="done"/> с результатом (null — пусто). Свои списки вершин, поэтому
        /// обычная постройка между шагами ничего не портит. Уровень между шагами не должен меняться (иначе меш
        /// устареет: вызывающий пересобирает кусок, см. <c>VoxelLevelView</c>).
        /// </summary>
        public static IEnumerable<int> BuildSteps(VoxelLevel level, IReadOnlyList<Int3> cells, Func<Int3, bool> sameBand, string name,
            Func<Block, SurfaceLayers.Pair> layersOf, Func<Int3, int> zoneOf, double stepMs, Action<Result> done)
        {
            var mine = Spare.Count > 0 ? Spare.Pop() : new Lists();
            mine.Clear();
            var buffers = mine.Buffers;
            var order = mine.Order;
            var watch = new System.Diagnostics.Stopwatch();
            var i = 0;
            while (i < cells.Count)
            {
                watch.Restart();
                cur = mine;
                Enter(level, layersOf, zoneOf);
                // не меньше 16 клеток за шаг, чтобы не дробить на пустяки
                for (var n = 0; i < cells.Count && (n < 16 || watch.Elapsed.TotalMilliseconds < stepMs); i++, n++)
                    AddCell(level, cells[i], sameBand, layersOf, zoneOf, buffers, order);
                Leave();
                cur = Shared;
                if (i < cells.Count)
                    yield return 0;
            }

            cur = mine;
            Enter(level, layersOf, zoneOf);
            var result = Finish(name, buffers, order);
            Leave();
            cur = Shared;
            mine.Clear();
            Spare.Push(mine);
            done(result);
        }

        private static void Enter(VoxelLevel level, Func<Block, SurfaceLayers.Pair> layersOf, Func<Int3, int> zoneOf)
        {
            curLevel = level;
            curZoneOf = zoneOf;
            writeTerrain = layersOf != null;
        }

        private static void Leave()
        {
            curLevel = null;
            curZoneOf = null;
        }

        private static void AddCell(VoxelLevel level, Int3 cell, Func<Int3, bool> sameBand, Func<Block, SurfaceLayers.Pair> layersOf,
            Func<Int3, int> zoneOf, Dictionary<string, Buffer> buffers, List<string> order)
        {
            if (!level.TryGet(cell, out var block))
                return;
            var key = block.Color ?? string.Empty;
            if (!buffers.TryGetValue(key, out var buffer))
                buffers[key] = buffer = new Buffer();
            if (!buffer.Used)
            {
                buffer.Used = true;
                order.Add(key);
            }

            if (writeTerrain)
            {
                var pair = layersOf(block);
                if (block.Surface == null && block.Body == null)
                    pair = InheritedFromAbove(level, cell, sameBand, layersOf, pair);
                curTop = pair.Top;
                curSide = pair.Side;
                curLip = pair.Top;
                curZone = zoneOf != null ? zoneOf(cell) : 0;
                curWallExtra = 0f;
            }

            AddBlock(level, cell, block, sameBand, buffer.Triangles);
        }

        private static Result Finish(string name, Dictionary<string, Buffer> buffers, List<string> order)
        {
            if (Verts.Count == 0)
                return null;

            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(Verts);
            mesh.SetNormals(Normals);
            mesh.SetUVs(0, Uvs);
            if (writeTerrain)
            {
                mesh.SetUVs(1, Terrain);
                mesh.SetColors(Ao);
                while (BevelOff.Count < Verts.Count)
                    BevelOff.Add(Vector4.zero);
                mesh.SetUVs(2, BevelOff);
                if (ReliefGrad.Count > 0)
                {
                    while (ReliefGrad.Count < Verts.Count)
                        ReliefGrad.Add(Vector2.zero);
                    mesh.SetUVs(3, ReliefGrad);
                }
            }
            mesh.subMeshCount = order.Count;
            var result = new Result { Mesh = mesh };
            for (int i = 0; i < order.Count; i++)
            {
                mesh.SetTriangles(buffers[order[i]].Triangles, i);
                result.Colors.Add(order[i].Length == 0 ? null : order[i]);
            }

            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return result;
        }

        // ------------------------------------------------------------------ запечённый AO

        /// <summary>Занята ли точка блоком (декор не затеняет; невысокие блоки — до своего верха).</summary>
        private static bool Occupied(Vector3 point)
        {
            var cell = new Int3(Mathf.FloorToInt(point.x), Mathf.FloorToInt(point.y), Mathf.FloorToInt(point.z));
            if (!curLevel.TryGet(cell, out var b) || b.Shape == BlockShape.Decor)
                return false;
            return BlockShapes.FillsCell(b.Shape) || point.y - cell.Y < BlockShapes.CenterTop(b.Shape) - 1e-3f;
        }

        /// <summary>
        /// AO угла <paramref name="p"/> грани с нормалью <paramref name="normal"/> и центром <paramref name="center"/>:
        /// 1 — открыто, 0 — зажат. Слой клеток перед гранью у угла: две боковые и диагональная (обе боковые — полная тень).
        /// </summary>
        public static float VertexAo(Vector3 p, Vector3 normal, Vector3 center)
        {
            var an = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
            Vector3 n, t1, t2;
            if (an.y >= an.x && an.y >= an.z) { n = new Vector3(0, Mathf.Sign(normal.y), 0); t1 = Vector3.right; t2 = Vector3.forward; }
            else if (an.x >= an.z) { n = new Vector3(Mathf.Sign(normal.x), 0, 0); t1 = Vector3.up; t2 = Vector3.forward; }
            else { n = new Vector3(0, 0, Mathf.Sign(normal.z)); t1 = Vector3.right; t2 = Vector3.up; }

            var d = p - center;
            var s1 = Mathf.Abs(Vector3.Dot(d, t1)) < 1e-3f ? 0f : Mathf.Sign(Vector3.Dot(d, t1));
            var s2 = Mathf.Abs(Vector3.Dot(d, t2)) < 1e-3f ? 0f : Mathf.Sign(Vector3.Dot(d, t2));
            var q = p + n * 0.5f;
            var e1 = t1 * (0.5f * s1);
            var e2 = t2 * (0.5f * s2);
            var side1 = s1 != 0f && Occupied(q + e1 - e2);
            var side2 = s2 != 0f && Occupied(q - e1 + e2);
            var corner = s1 != 0f && s2 != 0f && Occupied(q + e1 + e2);
            if (side1 && side2)
                return 0f;
            return 1f - ((side1 ? 1 : 0) + (side2 ? 1 : 0) + (corner ? 1 : 0)) / 3f;
        }

        /// <summary>
        /// Некрашеный блок под раскрашенным (нижний ряд стены, который не докрасили): бока — тело ближайшего
        /// раскрашенного блока выше в том же столбце и этаже; верх остаётся своим (он закрыт или блок сам по себе серый).
        /// Иначе такой блок остаётся грейбоксом и в раскрытой зоне выглядит нераскрытым.
        /// </summary>
        private static SurfaceLayers.Pair InheritedFromAbove(VoxelLevel level, Int3 cell, Func<Int3, bool> sameBand,
            Func<Block, SurfaceLayers.Pair> layersOf, SurfaceLayers.Pair own)
        {
            for (var up = cell.Above; sameBand(up) && level.TryGet(up, out var b); up = up.Above)
            {
                if (b.Surface == null && b.Body == null)
                    continue;
                var above = layersOf(b);
                return above.Side == SurfaceLayers.Grey ? own : new SurfaceLayers.Pair(own.Top, above.Side);
            }

            return own;
        }

        // ------------------------------------------------------------------ формы

        private static bool Hides(VoxelLevel level, Int3 neighbour, Func<Int3, bool> sameBand, float height)
        {
            if (!level.TryGet(neighbour, out var b) || !sameBand(neighbour))
                return false;
            if (BlockShapes.FillsCell(b.Shape))
                return true;
            // Соседний «плоский» блок не ниже этой грани тоже её закрывает (два полублока рядом).
            return (b.Shape == BlockShape.ThreeQuarter || b.Shape == BlockShape.Half || b.Shape == BlockShape.Step) && BlockShapes.CenterTop(b.Shape) >= height - 1e-4f;
        }

        private static void AddBlock(VoxelLevel level, Int3 c, Block block, Func<Int3, bool> sameBand, List<int> tris)
        {
            var o = new Vector3(c.X, c.Y, c.Z);
            switch (block.Shape)
            {
                case BlockShape.Decor:
                    AddBox(o + new Vector3(0.2f, 0f, 0.2f), new Vector3(0.6f, 0.6f, 0.6f), null, tris);
                    return;
                case BlockShape.Full:
                case BlockShape.ThreeQuarter:
                case BlockShape.Half:
                case BlockShape.Step:
                {
                    var h = BlockShapes.CenterTop(block.Shape);
                    if (SurfaceSmoothing.TryGetCorners(level, c, out var corners))
                    {
                        AddSmoothBox(level, c, corners, sameBand, tris);
                        return;
                    }

                    if (writeTerrain && h >= 1f && Hides(level, c.Above, sameBand, 1f))
                    {
                        curLip = 0f;
                        for (var up = c.Above; Hides(level, up, sameBand, 1f); up = up.Above)
                            curWallExtra += 1f;
                    }
                    var first = Verts.Count;
                    // неровный верх (TerrainRelief): верх — сеткой, затухание у границ в вершинах
                    var relief = writeTerrain && h >= 1f && TerrainRelief.Current != null && TerrainRelief.Current.Level == level &&
                                 TerrainRelief.Current.Holds(c);
                    AddBox(o, new Vector3(1, h, 1), dir =>
                    {
                        if (dir == Vector3Int.up)
                            return relief || (h >= 1f && Hides(level, c.Above, sameBand, 1f));
                        if (dir == Vector3Int.down)
                            return Hides(level, c.Below, sameBand, 1f) && level.TryGet(c.Below, out var below) &&
                                   BlockShapes.FillsCell(below.Shape);
                        return Hides(level, c + new Int3(dir.x, 0, dir.z), sameBand, h);
                    }, tris);
                    if (relief)
                        AddReliefTop(c, tris);
                    if (writeTerrain && Bevel > 0f && EdgeBevel.CanBevel(block))
                        AddBevel(level, c, sameBand, first, tris);
                    return;
                }
                default:
                    AddSlope(level, c, block, sameBand, tris);
                    return;
            }
        }

        // ------------------------------------------------------------------ скосы рёбер (EdgeBevel)

        private static readonly Int3[] Sides = { new Int3(-1, 0, 0), new Int3(1, 0, 0), new Int3(0, 0, -1), new Int3(0, 0, 1) };

        /// <summary>
        /// Закрывает ли соседняя клетка <paramref name="n"/> ребро верха клетки <paramref name="c"/> для скоса. Строже, чем
        /// отсечение граней: верх закрыт любым блоком сверху (сглаженная ступень, полублок), сторона — ещё и соседом,
        /// чей верх у общей стороны доходит до кромки (слоп, сглаженная ступень), или блоком над соседом (стена,
        /// нависшая над пустотой): скос там дал бы выемку-щель под ним.
        /// </summary>
        private static bool BevelCovers(VoxelLevel level, Int3 c, Int3 n, Func<Int3, bool> sameBand)
        {
            if (n.Y > c.Y)
                return level.TryGet(n, out var above) && above.Shape != BlockShape.Decor;
            if (Hides(level, n, sameBand, 1f))
                return true;
            // над соседней клеткой стоит стена (камень над пустотой у песка): её низ — на кромке, скос открыл бы щель
            // под стеной, сквозь которую видно пустоту и воду под ней
            if (level.TryGet(n.Above, out var wall) && wall.Shape != BlockShape.Decor)
                return true;
            if (!level.TryGet(n, out var b) || b.Shape == BlockShape.Decor || !sameBand(n))
                return false;
            int dx = c.X - n.X, dz = c.Z - n.Z;
            var top = SurfaceSmoothing.TryGetCorners(level, n, out var k)
                ? k.EdgeMax(dx, dz) - n.Y
                : Math.Max(BlockShapes.TopAt(b.Shape, b.Rotation, dx > 0 ? 1f : 0f, dz > 0 ? 1f : 0f),
                    BlockShapes.TopAt(b.Shape, b.Rotation, dx < 0 ? 0f : dx > 0 ? 1f : 1f, dz < 0 ? 0f : dz > 0 ? 1f : 1f));
            return top > 1f - EdgeBevel.MaxSize - 1e-3f;
        }

        private static bool BevelsEdge(VoxelLevel level, Int3 cell, Func<Int3, bool> sameBand, Int3 side)
        {
            if (!level.TryGet(cell, out var b) || !EdgeBevel.CanBevel(b) || SurfaceSmoothing.TryGetCorners(level, cell, out _))
                return false;
            var open = EdgeBevel.OpenEdges(cell, n => BevelCovers(level, cell, n, sameBand));
            return EdgeBevel.Drops(open, side.X, side.Z);
        }

        /// <summary>
        /// Скос открытых верхних рёбер куба: вершины меша остаются на кубе (коллизия и закрытая зона — куб), сдвиг —
        /// в UV2. Верх у открытой стороны сдвигается внутрь, верх бока — вниз, между ними полоса скоса (в кубе
        /// нулевой площади). На стыке с соседом без такого же скоса (не раскрашен, другая зона) — крышка-треугольник.
        /// </summary>
        private static void AddBevel(VoxelLevel level, Int3 c, Func<Int3, bool> sameBand, int first, List<int> tris)
        {
            var open = EdgeBevel.OpenEdges(c, n => BevelCovers(level, c, n, sameBand));
            if (open == EdgeMask.None)
                return;
            var top = c.Y + 1f;
            while (BevelOff.Count < Verts.Count)
                BevelOff.Add(Vector4.zero);
            // сдвиги уже добавленных вершин куба
            for (int i = first; i < Verts.Count; i++)
            {
                var p = Verts[i];
                if (Mathf.Abs(p.y - top) > 1e-4f)
                    continue;
                var n = Normals[i];
                var s = EdgeBevel.SizeAt(p.x, p.z, Bevel);
                if (n.y > 0.5f)
                {
                    // сдвигаются только углы; вершины сетки неровного верха лежат на сторонах, через которые рельеф идёт
                    // к соседу (у соседа там те же вершины без сдвига), — их не трогаем, иначе стык расходится.
                    // Затухание рельефа (w) сохраняем.
                    var fx = p.x - c.X;
                    var fz = p.z - c.Z;
                    var corner = (fx < 1e-4f || fx > 1f - 1e-4f) && (fz < 1e-4f || fz > 1f - 1e-4f);
                    var off = corner ? TopOffset(p, c, open) : Vector4.zero;
                    off.w = BevelOff[i].w;
                    BevelOff[i] = off;
                }
                else if (Mathf.Abs(n.y) < 0.5f && EdgeBevel.Drops(open, Mathf.RoundToInt(n.x), Mathf.RoundToInt(n.z)))
                    BevelOff[i] = new Vector4(0f, -s, 0f, 0f);
            }

            var zone = curZoneOf != null ? curZoneOf(c) : 0;
            var relief = TerrainRelief.Current != null && TerrainRelief.Current.Level == level && TerrainRelief.Current.Holds(c);
            foreach (var d in Sides)
            {
                if (!EdgeBevel.Drops(open, d.X, d.Z))
                    continue;
                // ребро стороны d: два угла k0 → k1 вдоль перпендикуляра a (в плюс, внутри клетки)
                var a = new Int3(Math.Abs(d.Z), 0, Math.Abs(d.X));
                var ux0 = d.X != 0 ? (d.X > 0 ? 1 : 0) : 0;
                var uz0 = d.Z != 0 ? (d.Z > 0 ? 1 : 0) : 0;
                var k0 = new Vector3(c.X + ux0, top, c.Z + uz0);
                var k1 = k0 + new Vector3(a.X, 0f, a.Z);
                var outward = new Vector3(d.X, 1f, d.Z).normalized;
                var t0 = TopOffset(k0, c, open);
                var t1 = TopOffset(k1, c, open);
                var s0 = new Vector4(0f, -EdgeBevel.SizeAt(k0.x, k0.z, Bevel), 0f, 0f);
                var s1 = new Vector4(0f, -EdgeBevel.SizeAt(k1.x, k1.z, Bevel), 0f, 0f);
                AddBevelFace(new[] { k0, k1, k1, k0 }, new[] { t0, t1, s1, s0 }, outward, tris);

                // крышки на концах ребра, где соседняя сторона закрыта, а у соседа нет такого же скоса
                for (int e = 0; e < 2; e++)
                {
                    var side = e == 0 ? new Int3(-a.X, 0, -a.Z) : a;
                    var k = e == 0 ? k0 : k1;
                    if (EdgeBevel.Drops(open, side.X, side.Z))
                        continue; // угол двух открытых сторон — полосы сходятся
                    var nb = c + side;
                    var same = BevelsEdge(level, nb, sameBand, d) && (curZoneOf == null || curZoneOf(nb) == zone);
                    if (same)
                        continue;
                    var t = e == 0 ? t0 : t1;
                    var s = e == 0 ? s0 : s1;
                    AddBevelFace(new[] { k, k, k }, new[] { Vector4.zero, t, s }, new Vector3(-side.X, 0f, -side.Z), tris);
                    // неровный верх продолжается к соседу: клин между сдвинутым углом и поднятой стороной
                    if (relief && TerrainRelief.Current.Continues(c, side.X, side.Z))
                        AddReliefSeamFill(c, d, side, k, t, tris);
                }
            }
        }

        /// <summary>
        /// Верх держащей клетки (<see cref="TopRelief.Holds"/>) — сеткой <see cref="ReliefGrid"/>×<see cref="ReliefGrid"/>:
        /// вершины на кубе, в UV2.w — затухание у границ, в UV3 — его градиент; подъём и нормаль — шейдер (TerrainBevelOS).
        /// AO — билинейно от углов, как у обычного верха. Затухание везде 0 — обычный квад.
        /// <para>Без щелей: на сторонах, через которые рельеф продолжается к соседу (<see cref="TopRelief.Continues"/>), —
        /// те же вершины, что у соседа; на остальных сторонах рельеф 0 по всей длине и там только углы — без Т-стыков с
        /// полосой скоса и верхом соседа. Кольцо от края к внутренней сетке сшивается по периметру.</para>
        /// </summary>
        private static void AddReliefTop(Int3 c, List<int> tris)
        {
            var relief = TerrainRelief.Current;
            const int n = ReliefGrid;
            const int row = n + 1;
            var top = c.Y + 1f;
            var fades = new float[row * row];
            var grads = new Vector2[row * row];
            var any = false;
            for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                var k = j * row + i;
                fades[k] = ReliefGridFade(relief, c, i, j, out grads[k]);
                any |= fades[k] > 0f;
            }

            if (!any)
            {
                Quad(new Vector3(c.X, top, c.Z), new Vector3(c.X, top, c.Z + 1), new Vector3(c.X + 1, top, c.Z + 1),
                    new Vector3(c.X + 1, top, c.Z), Vector3Int.up, tris);
                return;
            }

            var center = new Vector3(c.X + 0.5f, top, c.Z + 0.5f);
            var ao00 = VertexAo(new Vector3(c.X, top, c.Z), Vector3.up, center);
            var ao10 = VertexAo(new Vector3(c.X + 1, top, c.Z), Vector3.up, center);
            var ao01 = VertexAo(new Vector3(c.X, top, c.Z + 1), Vector3.up, center);
            var ao11 = VertexAo(new Vector3(c.X + 1, top, c.Z + 1), Vector3.up, center);
            while (BevelOff.Count < Verts.Count)
                BevelOff.Add(Vector4.zero);
            while (ReliefGrad.Count < Verts.Count)
                ReliefGrad.Add(Vector2.zero);
            var index = new int[row * row];
            for (int k = 0; k < index.Length; k++)
                index[k] = -1;

            int V(int i, int j)
            {
                var k = j * row + i;
                if (index[k] >= 0)
                    return index[k];
                float u = (float)i / n, v = (float)j / n;
                var p = ReliefGridPoint(c, i, j);
                index[k] = Verts.Count;
                Verts.Add(p);
                Normals.Add(Vector3.up);
                Uvs.Add(new Vector2(p.x, p.z));
                Terrain.Add(new Vector4(curTop, curSide, top, curZone));
                Ao.Add(AoColor(Mathf.Lerp(Mathf.Lerp(ao00, ao10, u), Mathf.Lerp(ao01, ao11, u), v)));
                BevelOff.Add(new Vector4(0f, 0f, 0f, fades[k]));
                ReliefGrad.Add(grads[k]);
                return index[k];
            }

            // внешний контур против часовой (сверху): z0 → x1 → z1 → x0, параметр — доля периметра 0..4
            var keepZ0 = relief.Continues(c, 0, -1);
            var keepX1 = relief.Continues(c, 1, 0);
            var keepZ1 = relief.Continues(c, 0, 1);
            var keepX0 = relief.Continues(c, -1, 0);
            var outer = new List<(int v, float t)>();
            for (int i = 0; i < n; i++)
                if (i == 0 || keepZ0) outer.Add((V(i, 0), (float)i / n));
            for (int j = 0; j < n; j++)
                if (j == 0 || keepX1) outer.Add((V(n, j), 1f + (float)j / n));
            for (int i = n; i > 0; i--)
                if (i == n || keepZ1) outer.Add((V(i, n), 2f + (float)(n - i) / n));
            for (int j = n; j > 0; j--)
                if (j == n || keepX0) outer.Add((V(0, j), 3f + (float)(n - j) / n));
            // внутренний контур — углы внутренней сетки, напротив углов клетки
            var inner = new[] { V(1, 1), V(n - 1, 1), V(n - 1, n - 1), V(1, n - 1) };
            int ia = 0, ib = 0, count = outer.Count;
            while (ia < count || ib < 4)
            {
                var ta = ia < count ? outer[(ia + 1) % count].t + (ia + 1 >= count ? 4f : 0f) : float.MaxValue;
                var tb = ib < 4 ? (ib + 1) + 0f : float.MaxValue;
                if (ta <= tb)
                {
                    TriUp(outer[ia % count].v, outer[(ia + 1) % count].v, inner[ib % 4], tris);
                    ia++;
                }
                else
                {
                    TriUp(outer[ia % count].v, inner[(ib + 1) % 4], inner[ib % 4], tris);
                    ib++;
                }
            }

            // внутренняя сетка
            for (int j = 1; j < n - 1; j++)
            for (int i = 1; i < n - 1; i++)
            {
                TriUp(V(i, j), V(i, j + 1), V(i + 1, j + 1), tris);
                TriUp(V(i, j), V(i + 1, j + 1), V(i + 1, j), tris);
            }
        }

        /// <summary>Точка сетки верха (<paramref name="i"/>, <paramref name="j"/> — 0..ReliefGrid) — одна формула для всех.</summary>
        private static Vector3 ReliefGridPoint(Int3 c, int i, int j) =>
            new Vector3(c.X + (float)i / ReliefGrid, c.Y + 1f, c.Z + (float)j / ReliefGrid);

        private static float ReliefGridFade(TopRelief relief, Int3 c, int i, int j, out Vector2 grad)
        {
            // клетка точки — своя: на правой/дальней кромке FadeAt взял бы соседа
            var x = c.X + Mathf.Clamp((float)i / ReliefGrid, 1e-4f, 1f - 1e-4f);
            var z = c.Z + Mathf.Clamp((float)j / ReliefGrid, 1e-4f, 1f - 1e-4f);
            var f = relief.FadeAt(x, c.Y, z, out var gx, out var gz);
            grad = new Vector2(gx, gz);
            return f;
        }

        /// <summary>Треугольник верха по индексам: обход — лицом вверх (как верх в <see cref="Quad"/>).</summary>
        private static void TriUp(int a, int b, int c, List<int> tris)
        {
            var up = Vector3.Cross(Verts[b] - Verts[a], Verts[c] - Verts[a]).y >= 0f;
            tris.Add(a);
            tris.Add(up ? b : c);
            tris.Add(up ? c : b);
        }

        /// <summary>
        /// Щель-клин на стыке неровного верха с соседом, у которого нет такого же скоса: угол этой клетки сдвинут скосом
        /// внутрь, у соседа — нет, а следующая вершина стороны поднята рельефом. Треугольник (угол куба, сдвинутый угол,
        /// следующая вершина) в плоскости стыка закрывает клин с обеих сторон; на ровном верхе он нулевой площади.
        /// </summary>
        private static void AddReliefSeamFill(Int3 c, Int3 d, Int3 side, Vector3 corner, Vector4 inset, List<int> tris)
        {
            var relief = TerrainRelief.Current;
            const int n = ReliefGrid;
            var ux = Mathf.RoundToInt(corner.x - c.X);
            var uz = Mathf.RoundToInt(corner.z - c.Z);
            // от угла внутрь клетки по направлению −d — следующая вершина стороны
            var i = d.X != 0 ? (ux == 0 ? 1 : n - 1) : ux * n;
            var j = d.Z != 0 ? (uz == 0 ? 1 : n - 1) : uz * n;
            var fade = ReliefGridFade(relief, c, i, j, out var grad);
            if (fade <= 0f)
                return;
            while (BevelOff.Count < Verts.Count)
                BevelOff.Add(Vector4.zero);
            while (ReliefGrad.Count < Verts.Count)
                ReliefGrad.Add(Vector2.zero);
            var first = Verts.Count;
            var points = new[] { corner, corner, ReliefGridPoint(c, i, j) };
            var offs = new[] { Vector4.zero, inset, new Vector4(0f, 0f, 0f, fade) };
            var normal = new Vector3(side.X, 0f, side.Z);
            for (int k = 0; k < 3; k++)
            {
                Verts.Add(points[k]);
                Normals.Add(normal);
                Uvs.Add(new Vector2(points[k].x, points[k].z));
                Terrain.Add(new Vector4(curTop, curSide, points[k].y, curZone));
                Ao.Add(AoColor(1f));
                BevelOff.Add(offs[k]);
                ReliefGrad.Add(k == 2 ? grad : Vector2.zero);
            }

            // с обеих сторон: какая выше — зависит от рельефа
            tris.Add(first); tris.Add(first + 1); tris.Add(first + 2);
            tris.Add(first); tris.Add(first + 2); tris.Add(first + 1);
        }

        private static Vector4 TopOffset(Vector3 corner, Int3 c, EdgeMask open)
        {
            var s = EdgeBevel.SizeAt(corner.x, corner.z, Bevel);
            var (dx, dz) = EdgeBevel.TopInset(Mathf.RoundToInt(corner.x - c.X), Mathf.RoundToInt(corner.z - c.Z), open, s);
            return new Vector4(dx, 0f, dz, 0f);
        }

        /// <summary>Грань скоса (3 или 4 вершины): позиции на кубе, сдвиги — в UV2; обход — по позициям со сдвигом.</summary>
        private static void AddBevelFace(Vector3[] cube, Vector4[] off, Vector3 normal, List<int> tris)
        {
            var count = cube.Length;
            var p = new Vector3[count];
            for (int k = 0; k < count; k++)
                p[k] = cube[k] + (Vector3)off[k];
            var flip = Vector3.Dot(Vector3.Cross(p[1] - p[0], p[2] - p[0]), normal) < 0f;
            var i = Verts.Count;
            for (int k = 0; k < count; k++)
            {
                Verts.Add(cube[k]);
                Normals.Add(normal);
                Uvs.Add(new Vector2(cube[k].x, cube[k].z));
                Terrain.Add(new Vector4(curTop, curSide, cube[k].y, curZone));
                Ao.Add(AoColor(VertexAo(cube[k], Vector3.up, cube[k] - normal * 0.1f)));
                BevelOff.Add(off[k]);
            }

            // как у Quad: cross(b − a, c − a) смотрит наружу
            for (int t = 1; t + 1 < count; t++)
            {
                tris.Add(i);
                tris.Add(flip ? i + t + 1 : i + t);
                tris.Add(flip ? i + t : i + t + 1);
            }
        }

        private static readonly Vector3Int[] Dirs =
            { Vector3Int.up, Vector3Int.down, Vector3Int.left, Vector3Int.right, new Vector3Int(0, 0, -1), new Vector3Int(0, 0, 1) };

        private static void AddBox(Vector3 o, Vector3 size, Func<Vector3Int, bool> hidden, List<int> tris)
        {
            float x0 = o.x, y0 = o.y, z0 = o.z, x1 = o.x + size.x, y1 = o.y + size.y, z1 = o.z + size.z;
            foreach (var d in Dirs)
            {
                if (hidden != null && hidden(d))
                    continue;
                Vector3 a, b, cc, e;
                if (d == Vector3Int.up) { a = new Vector3(x0, y1, z0); b = new Vector3(x0, y1, z1); cc = new Vector3(x1, y1, z1); e = new Vector3(x1, y1, z0); }
                else if (d == Vector3Int.down) { a = new Vector3(x0, y0, z0); b = new Vector3(x1, y0, z0); cc = new Vector3(x1, y0, z1); e = new Vector3(x0, y0, z1); }
                else if (d == Vector3Int.left) { a = new Vector3(x0, y0, z1); b = new Vector3(x0, y1, z1); cc = new Vector3(x0, y1, z0); e = new Vector3(x0, y0, z0); }
                else if (d == Vector3Int.right) { a = new Vector3(x1, y0, z0); b = new Vector3(x1, y1, z0); cc = new Vector3(x1, y1, z1); e = new Vector3(x1, y0, z1); }
                else if (d.z < 0) { a = new Vector3(x0, y0, z0); b = new Vector3(x0, y1, z0); cc = new Vector3(x1, y1, z0); e = new Vector3(x1, y0, z0); }
                else { a = new Vector3(x1, y0, z1); b = new Vector3(x1, y1, z1); cc = new Vector3(x0, y1, z1); e = new Vector3(x0, y0, z1); }
                Quad(a, b, cc, e, d, tris);
            }
        }

        /// <summary>Плоский блок с наклонённым верхом (сглаженная ступенька): верх по четырём углам, бока до углов.</summary>
        private static void AddSmoothBox(VoxelLevel level, Int3 c, SurfaceSmoothing.Corners k, Func<Int3, bool> sameBand, List<int> tris)
        {
            float x0 = c.X, z0 = c.Z, x1 = c.X + 1, z1 = c.Z + 1, y0 = c.Y;
            var a = new Vector3(x0, k.X0Z0, z0);
            var b = new Vector3(x0, k.X0Z1, z1);
            var d = new Vector3(x1, k.X1Z1, z1);
            var e = new Vector3(x1, k.X1Z0, z0);
            // Верх: диагональ выбирается так, чтобы складка шла вдоль перепада.
            if (Mathf.Abs(k.X0Z0 - k.X1Z1) <= Mathf.Abs(k.X0Z1 - k.X1Z0))
            {
                Tri(a, b, d, tris);
                Tri(a, d, e, tris);
            }
            else
            {
                Tri(b, d, e, tris);
                Tri(b, e, a, tris);
            }

            if (!(level.TryGet(c.Below, out var below) && BlockShapes.FillsCell(below.Shape) && sameBand(c.Below)))
                Quad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x0, y0, z1), Vector3Int.down, tris);
            if (!Hides(level, c + new Int3(-1, 0, 0), sameBand, k.EdgeMax(-1, 0)))
                Quad(new Vector3(x0, y0, z1), new Vector3(x0, k.X0Z1, z1), new Vector3(x0, k.X0Z0, z0), new Vector3(x0, y0, z0), Vector3Int.left, tris);
            if (!Hides(level, c + new Int3(1, 0, 0), sameBand, k.EdgeMax(1, 0)))
                Quad(new Vector3(x1, y0, z0), new Vector3(x1, k.X1Z0, z0), new Vector3(x1, k.X1Z1, z1), new Vector3(x1, y0, z1), Vector3Int.right, tris);
            if (!Hides(level, c + new Int3(0, 0, -1), sameBand, k.EdgeMax(0, -1)))
                Quad(new Vector3(x0, y0, z0), new Vector3(x0, k.X0Z0, z0), new Vector3(x1, k.X1Z0, z0), new Vector3(x1, y0, z0), new Vector3Int(0, 0, -1), tris);
            if (!Hides(level, c + new Int3(0, 0, 1), sameBand, k.EdgeMax(0, 1)))
                Quad(new Vector3(x1, y0, z1), new Vector3(x1, k.X1Z1, z1), new Vector3(x0, k.X0Z1, z1), new Vector3(x0, y0, z1), new Vector3Int(0, 0, 1), tris);
        }

        /// <summary>Треугольник верха (нормаль своя у каждого, чтобы свет на складке был честным).</summary>
        private static void Tri(Vector3 a, Vector3 b, Vector3 c, List<int> tris)
        {
            var normal = Vector3.Cross(b - a, c - a).normalized;
            if (normal.y < 0)
            {
                (b, c) = (c, b);
                normal = -normal;
            }

            var i = Verts.Count;
            Verts.Add(a);
            Verts.Add(b);
            Verts.Add(c);
            for (int k = 0; k < 3; k++)
                Normals.Add(normal);
            Uvs.Add(new Vector2(a.x, a.z));
            Uvs.Add(new Vector2(b.x, b.z));
            Uvs.Add(new Vector2(c.x, c.z));
            if (writeTerrain)
            {
                Terrain.Add(new Vector4(curTop, curSide, a.y, curZone));
                Terrain.Add(new Vector4(curTop, curSide, b.y, curZone));
                Terrain.Add(new Vector4(curTop, curSide, c.y, curZone));
                // UV2 — по вершине на каждую, как у Quad (иначе сдвиги скосов съезжают на чужие вершины)
                BevelOff.Add(Vector4.zero);
                BevelOff.Add(Vector4.zero);
                BevelOff.Add(Vector4.zero);
                var center = (a + b + c) / 3f;
                Ao.Add(AoColor(VertexAo(a, normal, center)));
                Ao.Add(AoColor(VertexAo(b, normal, center)));
                Ao.Add(AoColor(VertexAo(c, normal, center)));
            }
            tris.Add(i);
            tris.Add(i + 1);
            tris.Add(i + 2);
        }

        /// <summary>
        /// Слоп строится в локальной рамке «подъём к +Z», затем поворачивается вокруг центра клетки.
        /// Высоты: low у z = 0, high у z = 1.
        /// </summary>
        private static void AddSlope(VoxelLevel level, Int3 c, Block block, Func<Int3, bool> sameBand, List<int> tris)
        {
            var low = BlockShapes.EdgeTop(block.Shape, 0, 0, -1);
            var high = BlockShapes.EdgeTop(block.Shape, 0, 0, 1);
            var rot = block.Rotation;
            var o = new Vector3(c.X, c.Y, c.Z);

            Vector3 P(float x, float y, float z)
            {
                float rx = x, rz = z;
                for (int i = 0; i < rot; i++)
                {
                    var t = rx;
                    rx = rz;
                    rz = 1 - t;
                }

                return o + new Vector3(rx, y, rz);
            }

            Vector3Int D(int x, int y, int z)
            {
                int rx = x, rz = z;
                for (int i = 0; i < rot; i++)
                {
                    var t = rx;
                    rx = rz;
                    rz = -t;
                }

                return new Vector3Int(rx, y, rz);
            }

            bool SideHidden(Vector3Int d, float h) => Hides(level, c + new Int3(d.x, 0, d.z), sameBand, h);

            // Наклонный верх.
            Quad(P(0, low, 0), P(0, high, 1), P(1, high, 1), P(1, low, 0), Vector3.zero, tris);
            // Низ.
            if (!(level.TryGet(c.Below, out var below) && BlockShapes.FillsCell(below.Shape) && sameBand(c.Below)))
                Quad(P(0, 0, 0), P(1, 0, 0), P(1, 0, 1), P(0, 0, 1), Vector3Int.down, tris);
            // Задняя (высокая) грань.
            var back = D(0, 0, 1);
            if (!SideHidden(back, high))
                Quad(P(1, 0, 1), P(1, high, 1), P(0, high, 1), P(0, 0, 1), back, tris);
            // Передняя (низкая) грань, если низ слопа выше пола клетки.
            var front = D(0, 0, -1);
            if (low > 0 && !SideHidden(front, low))
                Quad(P(0, 0, 0), P(0, low, 0), P(1, low, 0), P(1, 0, 0), front, tris);
            // Боковые трапеции.
            var left = D(-1, 0, 0);
            if (!SideHidden(left, high))
                Quad(P(0, 0, 1), P(0, high, 1), P(0, low, 0), P(0, 0, 0), left, tris);
            var right = D(1, 0, 0);
            if (!SideHidden(right, high))
                Quad(P(1, 0, 0), P(1, low, 0), P(1, high, 1), P(1, 0, 1), right, tris);
        }

        /// <summary>
        /// Четырёхугольник; нормаль считается из вершин, порядок обхода выправляется под лицевую сторону.
        /// Четырёхугольник может быть вырожден в треугольник (бок слопа, у которого низ на полу: две вершины совпадают),
        /// поэтому нормаль берётся по обеим диагоналям, а не по первым трём вершинам: иначе она нулевая,
        /// шейдер получает NaN и bloom раздувает грань в чёрное пятно с белым ореолом.
        /// </summary>
        private static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 expected, List<int> tris)
        {
            var normal = Vector3.Cross(c - a, d - b).normalized;
            if (normal == Vector3.zero)
            {
                if (expected == Vector3.zero)
                    return; // Грань нулевой площади: рисовать нечего.
                normal = expected.normalized;
            }

            if (expected != Vector3.zero && Vector3.Dot(normal, expected) < 0)
            {
                (b, d) = (d, b);
                normal = -normal;
            }

            // AO углов; диагональ квада — по более тёмной паре, иначе затенение ложится «треугольником».
            float ao0 = 1f, ao1 = 1f, ao2 = 1f, ao3 = 1f;
            if (writeTerrain)
            {
                var center = (a + b + c + d) * 0.25f;
                ao0 = VertexAo(a, normal, center);
                ao1 = VertexAo(b, normal, center);
                ao2 = VertexAo(c, normal, center);
                ao3 = VertexAo(d, normal, center);
            }

            var i = Verts.Count;
            Verts.Add(a);
            Verts.Add(b);
            Verts.Add(c);
            Verts.Add(d);
            for (int k = 0; k < 4; k++)
            {
                Normals.Add(normal);
                var p = k == 0 ? a : k == 1 ? b : k == 2 ? c : d;
                var an = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
                Uvs.Add(an.y >= an.x && an.y >= an.z ? new Vector2(p.x, p.z) : an.x >= an.z ? new Vector2(p.z, p.y) : new Vector2(p.x, p.y));
                if (writeTerrain)
                {
                    // Верх — свой слой; бок — кромка своего верха (если он открыт) и высота кромки над вершиной.
                    var up = normal.y > 0.5f;
                    var edge = p.y;
                    if (!up)
                    {
                        if (SameColumn(p, a)) edge = Mathf.Max(edge, a.y);
                        if (SameColumn(p, b)) edge = Mathf.Max(edge, b.y);
                        if (SameColumn(p, c)) edge = Mathf.Max(edge, c.y);
                        if (SameColumn(p, d)) edge = Mathf.Max(edge, d.y);
                        edge += curWallExtra;
                    }

                    Terrain.Add(new Vector4(up ? curTop : curLip, curSide, edge, curZone));
                    Ao.Add(AoColor(k == 0 ? ao0 : k == 1 ? ao1 : k == 2 ? ao2 : ao3));
                    BevelOff.Add(Vector4.zero);
                }
            }

            if (ao0 + ao2 > ao1 + ao3 + 1e-4f)
            {
                tris.Add(i);
                tris.Add(i + 1);
                tris.Add(i + 3);
                tris.Add(i + 1);
                tris.Add(i + 2);
                tris.Add(i + 3);
                return;
            }

            tris.Add(i);
            tris.Add(i + 1);
            tris.Add(i + 2);
            tris.Add(i);
            tris.Add(i + 2);
            tris.Add(i + 3);
        }

        private static Color AoColor(float ao) => new Color(ao, ao, ao, 1f);

        private static bool SameColumn(Vector3 p, Vector3 q) => Mathf.Abs(p.x - q.x) < 1e-4f && Mathf.Abs(p.z - q.z) < 1e-4f;
    }
}
