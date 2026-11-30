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
        }

        private static readonly List<Vector3> Verts = new List<Vector3>();
        private static readonly List<Vector3> Normals = new List<Vector3>();
        private static readonly List<Vector2> Uvs = new List<Vector2>();
        private static readonly List<Vector4> Terrain = new List<Vector4>();
        private static readonly List<Color> Ao = new List<Color>();
        private static VoxelLevel curLevel;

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
            Verts.Clear();
            Normals.Clear();
            Uvs.Clear();
            Terrain.Clear();
            Ao.Clear();
            curLevel = level;
            writeTerrain = layersOf != null;
            var buffers = new Dictionary<string, Buffer>();
            var order = new List<string>();

            foreach (var cell in cells)
            {
                if (!level.TryGet(cell, out var block))
                    continue;
                var key = block.Color ?? string.Empty;
                if (!buffers.TryGetValue(key, out var buffer))
                {
                    buffers[key] = buffer = new Buffer();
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
            curLevel = null;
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
                    AddBox(o, new Vector3(1, h, 1), dir =>
                    {
                        if (dir == Vector3Int.up)
                            return h >= 1f && Hides(level, c.Above, sameBand, 1f);
                        if (dir == Vector3Int.down)
                            return Hides(level, c.Below, sameBand, 1f) && level.TryGet(c.Below, out var below) &&
                                   BlockShapes.FillsCell(below.Shape);
                        return Hides(level, c + new Int3(dir.x, 0, dir.z), sameBand, h);
                    }, tris);
                    return;
                }
                default:
                    AddSlope(level, c, block, sameBand, tris);
                    return;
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
