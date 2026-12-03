using System.Collections.Generic;
using System.IO;
using System.Text;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using GameCore.Config;
using GameCore.Newtonsoft;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Щели в меше мира после скосов (edges.bevel) и неровного верха (edges.relief). Каждая карта собирается
    /// <see cref="VoxelMesher"/> целиком; сдвиги вершин считаются как в шейдере Terrain (TerrainBevelOS): скос × доля
    /// раскрытия, подъём = высота × шум × затухание × доля. Доля — 1, 0.5, перелёт 1.25 и разная по зонам (чётные 1,
    /// нечётные 0.3). Ребро, которое принадлежит одному треугольнику и не лежит на другом ребре той же прямой
    /// (Т-стык), — щель. Рёбра, открытые и без скосов (край карты, стыки полублоков), не считаются (выводятся к сведению).
    /// Ещё щель — скос, опущенный под нависшую стену (<see cref="UnderWall"/>): меш замкнут, но под стеной видно пустоту.
    /// Меш строится по этажам, как в игре.
    /// Меню ColorsAction → Checks → Voxel Seams; итог — <see cref="LastReport"/>.
    /// </summary>
    public static class VoxelSeamCheck
    {
        public static readonly string[] Maps =
        {
            "VerticalSlice3", "VerticalSlice3_Small", "RevealTest", "PaintTest", "NatureTest", "CastleTest", "BridgeTest",
            "BossTest", "PropTest", "Test"
        };

        private static readonly (string name, System.Func<float, float> share)[] Scenarios =
        {
            ("1", z => 1f), ("0.5", z => 0.5f), ("zones", z => (int)z % 2 == 0 ? 1f : 0.3f), ("1.25", z => 1.25f)
        };

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Checks/Voxel Seams")]
        public static int Run()
        {
            var configs = new ConfigService(new FileConfigSource(Path.Combine(Application.streamingAssetsPath, "Configs")),
                new NewtonsoftConfigSerializer());
            var reveal = configs.Load<RevealConfig>(RevealConfig.Key);
            var oldBevel = VoxelMesher.Bevel;
            var oldRelief = TerrainRelief.Current;
            var log = new StringBuilder();
            var total = 0;
            try
            {
                foreach (var map in Maps)
                    total += CheckMap(configs, reveal, map, log);
            }
            finally
            {
                VoxelMesher.Bevel = oldBevel;
                TerrainRelief.Set(oldRelief);
            }

            LastReport = (total == 0 ? "PASS" : "FAIL") + $": щелей {total}\n{log}";
            if (total == 0)
                Debug.Log("Voxel seams: " + LastReport);
            else
                Debug.LogWarning("Voxel seams: " + LastReport);
            return total;
        }

        private static int CheckMap(ConfigService configs, RevealConfig reveal, string map, StringBuilder log)
        {
            var level = configs.Load<VoxelLevelData>("VoxelLevels/" + map).ToLevel();
            var zones = RevealTriggers.IndexByColumn(level);
            var relief = new TopRelief(level, reveal.Edges?.Relief);

            // как в игре (VoxelLevelView): меш по этажам, грани между этажами не отсекаются
            VoxelMesher.Bevel = 0f;
            TerrainRelief.Set(null);
            var plain = BuildFloors(level, zones, map);
            if (plain.Count == 0)
            {
                log.AppendLine(map + ": пусто");
                return 0;
            }

            // открытые рёбра без скосов и рельефа: дыры самой воксельной сетки — считаются отдельно
            var plainEdges = Edges(plain, null, _ => 1f);
            var baseline = new HashSet<((int, int, int), (int, int, int))>();
            foreach (var kv in plainEdges)
                if (kv.Value.count == 1)
                    baseline.Add(kv.Key);
            var holes = Cracks(plainEdges, null, out var holesWhere);
            Destroy(plain);

            VoxelMesher.Bevel = reveal.Edges?.Bevel ?? 0f;
            TerrainRelief.Set(relief);
            var built = BuildFloors(level, zones, map);
            var worst = 0;
            foreach (var (name, share) in Scenarios)
            {
                var cracks = Cracks(Edges(built, relief, share), baseline, out var where);
                worst = Mathf.Max(worst, cracks);
                if (cracks > 0)
                    log.AppendLine($"{map} доля {name}: щелей от скосов/рельефа {cracks}{where}");
            }

            var under = UnderWall(level, built, out var underWhere);
            if (under > 0)
                log.AppendLine($"{map}: скосов под стеной {under}{underWhere}");
            worst += under;

            Destroy(built);
            // дыры сетки без скосов — старые стыки сглаживания/ступенек, к скосам не относятся: к сведению, в итог не идут
            if (holes > 0)
                log.AppendLine($"{map}: к сведению, открытых рёбер сетки без скосов {holes}{holesWhere}");
            if (worst == 0)
                log.AppendLine(map + ": 0");
            return worst;
        }

        private static List<Mesh> BuildFloors(VoxelLevel level, Dictionary<Column, int> zones, string map)
        {
            var meshes = new List<Mesh>();
            var byFloor = new Dictionary<int, List<Int3>>();
            foreach (var c in level.Blocks.Keys)
            {
                var f = level.FloorIndexOf(c.Y);
                if (!byFloor.TryGetValue(f, out var list))
                    byFloor[f] = list = new List<Int3>();
                list.Add(c);
            }

            foreach (var kv in byFloor)
            {
                var (from, to) = level.FloorRange(kv.Key);
                var r = VoxelMesher.Build(level, kv.Value, c => c.Y >= from && c.Y < to, map, b => default,
                    c => zones.TryGetValue(Column.Of(c), out var z) ? z : 0);
                if (r != null)
                    meshes.Add(r.Mesh);
            }

            return meshes;
        }

        private static void Destroy(List<Mesh> meshes)
        {
            foreach (var m in meshes)
                Object.DestroyImmediate(m);
        }

        private static Dictionary<((int, int, int), (int, int, int)), (int count, Vector3 a, Vector3 b)> Edges(List<Mesh> meshes,
            TopRelief relief, System.Func<float, float> share)
        {
            var edges = new Dictionary<((int, int, int), (int, int, int)), (int count, Vector3 a, Vector3 b)>();
            foreach (var m in meshes)
                AddEdges(edges, m, Shifted(m, relief, share));
            return edges;
        }

        /// <summary>Позиции вершин, как их сдвигает шейдер Terrain при доле раскрытия зоны.</summary>
        private static Vector3[] Shifted(Mesh mesh, TopRelief relief, System.Func<float, float> share)
        {
            var v = mesh.vertices;
            var terrain = new List<Vector4>();
            var bevel = new List<Vector4>();
            mesh.GetUVs(1, terrain);
            mesh.GetUVs(2, bevel);
            var pos = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var s = share(terrain.Count > 0 ? terrain[i].w : 0f);
                var off = bevel.Count > 0 ? bevel[i] : Vector4.zero;
                var p = v[i] + (Vector3)off * s;
                if (relief != null && off.w > 0f)
                    p.y += relief.Height * TopRelief.Noise01(v[i].x, v[i].z) * off.w * s;
                pos[i] = p;
            }

            return pos;
        }

        /// <summary>
        /// Скос, опущенный под стену: верх бока клетки опущен скосом, а над соседней клеткой (за этим боком) стоит блок —
        /// стена, нависшая над пустотой (камень над водой у песка). Меш у обоих замкнут, открытых рёбер нет, но между
        /// опущенной кромкой и низом стены — щель, сквозь неё видно пустоту и воду. Считаются рёбра верха боковых граней.
        /// </summary>
        private static int UnderWall(VoxelLevel level, List<Mesh> meshes, out string where)
        {
            var found = new HashSet<(int, int, int, int, int)>();
            var sb = new StringBuilder();
            var bevel = new List<Vector4>();
            foreach (var m in meshes)
            {
                var v = m.vertices;
                bevel.Clear();
                m.GetUVs(2, bevel);
                if (bevel.Count == 0)
                    continue;
                for (int sm = 0; sm < m.subMeshCount; sm++)
                {
                    var t = m.GetTriangles(sm);
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        var n = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                        if (n.sqrMagnitude < 1e-12f || Mathf.Abs(n.normalized.y) > 0.1f)
                            continue;
                        var d = Mathf.Abs(n.x) > Mathf.Abs(n.z)
                            ? new Vector3(Mathf.Sign(n.x), 0f, 0f)
                            : new Vector3(0f, 0f, Mathf.Sign(n.z));
                        for (int e = 0; e < 3; e++)
                        {
                            int ia = t[i + e], ib = t[i + (e + 1) % 3];
                            if (bevel[ia].y > -1e-5f || bevel[ib].y > -1e-5f || Mathf.Abs(v[ia].y - v[ib].y) > 1e-4f)
                                continue;
                            var q = (v[ia] + v[ib]) * 0.5f + d * 0.25f + Vector3.up * 0.25f;
                            var cell = new Int3(Mathf.FloorToInt(q.x), Mathf.FloorToInt(q.y), Mathf.FloorToInt(q.z));
                            if (!level.TryGet(cell, out var wall) || wall.Shape == BlockShape.Decor)
                                continue;
                            if (found.Add((cell.X, cell.Y, cell.Z, (int)d.x, (int)d.z)) && sb.Length < 400)
                                sb.Append(' ').Append(cell);
                        }
                    }
                }
            }

            where = sb.ToString();
            return found.Count;
        }

        /// <summary>Точка с точностью 0.2 мм — точно, без хеша (совпадение хеша давало ложные щели).</summary>
        private static (int, int, int) Key(Vector3 p) =>
            (Mathf.RoundToInt(p.x * 5000f), Mathf.RoundToInt(p.y * 5000f), Mathf.RoundToInt(p.z * 5000f));

        private static bool Less((int, int, int) a, (int, int, int) b) =>
            a.Item1 != b.Item1 ? a.Item1 < b.Item1 : a.Item2 != b.Item2 ? a.Item2 < b.Item2 : a.Item3 < b.Item3;

        private static void AddEdges(Dictionary<((int, int, int), (int, int, int)), (int count, Vector3 a, Vector3 b)> edges, Mesh mesh, Vector3[] pos)
        {
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                var t = mesh.GetTriangles(sm);
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (Vector3.Cross(pos[t[i + 1]] - pos[t[i]], pos[t[i + 2]] - pos[t[i]]).sqrMagnitude < 1e-12f)
                        continue;
                    for (int e = 0; e < 3; e++)
                    {
                        var a = pos[t[i + e]];
                        var b = pos[t[i + (e + 1) % 3]];
                        var ka = Key(a);
                        var kb = Key(b);
                        if (ka == kb)
                            continue;
                        var k = Less(ka, kb) ? (ka, kb) : (kb, ka);
                        edges[k] = edges.TryGetValue(k, out var old) ? (old.count + 1, a, b) : (1, a, b);
                    }
                }
            }
        }

        private static int Cracks(Dictionary<((int, int, int), (int, int, int)), (int count, Vector3 a, Vector3 b)> edges, HashSet<((int, int, int), (int, int, int))> baseline,
            out string where)
        {
            var all = new List<(Vector3 a, Vector3 b, bool open, ((int, int, int), (int, int, int)) key)>();
            foreach (var kv in edges)
                all.Add((kv.Value.a, kv.Value.b, kv.Value.count == 1, kv.Key));
            // сетка 0.5 м: рёбра по клеткам, через которые проходят
            var grid = new Dictionary<(int, int, int), List<int>>();
            for (int i = 0; i < all.Count; i++)
            {
                var lo = Vector3.Min(all[i].a, all[i].b);
                var hi = Vector3.Max(all[i].a, all[i].b);
                for (int x = Mathf.FloorToInt(lo.x * 2); x <= Mathf.FloorToInt(hi.x * 2); x++)
                for (int y = Mathf.FloorToInt(lo.y * 2); y <= Mathf.FloorToInt(hi.y * 2); y++)
                for (int z = Mathf.FloorToInt(lo.z * 2); z <= Mathf.FloorToInt(hi.z * 2); z++)
                {
                    if (!grid.TryGetValue((x, y, z), out var list))
                        grid[(x, y, z)] = list = new List<int>();
                    list.Add(i);
                }
            }

            var count = 0;
            var sb = new StringBuilder();
            for (int i = 0; i < all.Count; i++)
            {
                if (!all[i].open || (baseline != null && baseline.Contains(all[i].key)))
                    continue;
                var mid = (all[i].a + all[i].b) * 0.5f;
                var dir = (all[i].b - all[i].a).normalized;
                if (OnOther(all, grid, mid, dir, i))
                    continue;
                count++;
                if (sb.Length < 400)
                    sb.Append(' ').Append(mid.ToString("0.00"));
            }

            where = sb.ToString();
            return count;
        }

        /// <summary>Лежит ли точка на другом ребре той же прямой (Т-стык — щели нет).</summary>
        private static bool OnOther(List<(Vector3 a, Vector3 b, bool open, ((int, int, int), (int, int, int)) key)> all,
            Dictionary<(int, int, int), List<int>> grid, Vector3 q, Vector3 dir, int self)
        {
            if (!grid.TryGetValue((Mathf.FloorToInt(q.x * 2), Mathf.FloorToInt(q.y * 2), Mathf.FloorToInt(q.z * 2)), out var list))
                return false;
            foreach (var j in list)
            {
                if (j == self)
                    continue;
                var a = all[j].a;
                var d = all[j].b - a;
                var len = d.magnitude;
                if (len < 1e-6f)
                    continue;
                var u = d / len;
                if (Vector3.Cross(u, dir).magnitude > 1e-3f)
                    continue;
                var t = Vector3.Dot(q - a, u);
                if (t < -1e-4f || t > len + 1e-4f)
                    continue;
                if ((a + u * t - q).magnitude < 2e-4f)
                    return true;
            }

            return false;
        }
    }
}
