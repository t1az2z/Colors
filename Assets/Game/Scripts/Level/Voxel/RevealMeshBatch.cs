using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ColorsAction.Level;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Запекание штук арт-слоя (россыпь, реквизит) в общие меши для шейдера ColorsAction/Foliage: группа — кусок 16×16
    /// клеток, этаж, материал и тень; у каждой вершины в UV1 — точка штуки (xyz, её низ) и номер её зоны раскрытия (w),
    /// в UV2 — граница с другой зоной (россыпь у неё реже и меньше, пока та закрыта; у реквизита — нули).
    /// Каждый подмеш исходного меша идёт со своим материалом (у куста с цветами — листья и цветы).
    /// У моделей с Mesh LOD (деревья) в меш куска кладутся <see cref="LodLevels"/> уровня: стволы — уровнями Mesh LOD, листва —
    /// каждой n-й карточкой, увеличенной под ту же площадь кроны; уровень выбирает <see cref="MeshLodByDistance"/>.
    /// </summary>
    public sealed class RevealMeshBatch
    {
        private struct Piece
        {
            public Mesh Mesh;
            public int SubMesh;
            public Matrix4x4 Matrix;
            public Vector4 Pivot;
            public Vector2 Border;
        }

        public sealed class Stats
        {
            public int Instances;
            public int Vertices;
            public int Triangles;
            public int Renderers;
        }

        private readonly Dictionary<(int cx, int cz, int floor, Material material, bool shadows), List<Piece>> groups =
            new Dictionary<(int, int, int, Material, bool), List<Piece>>();

        private readonly VoxelLevel level;

        public RevealMeshBatch(VoxelLevel level)
        {
            this.level = level;
        }

        /// <summary>Добавить штуку: меш с материалами по подмешам, матрица в мир, клетка (кусок и этаж), точка и зона.</summary>
        /// <param name="border">Граница с другой зоной (<see cref="GrassField.PackBorder"/>, UV2): у неё штука реже и меньше, пока та закрыта; реквизит — без границы.</param>
        public void Add(Mesh mesh, IReadOnlyList<Material> materials, Matrix4x4 matrix, Int3 cell, Vector3 pivot, int zone, bool shadows,
            Vector2 border = default)
        {
            if (mesh == null || materials == null || materials.Count == 0)
                return;
            var floor = level.FloorIndexOf(cell.Y);
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var material = materials[Mathf.Min(s, materials.Count - 1)];
                if (material == null)
                    continue;
                var key = (FloorDiv(cell.X), FloorDiv(cell.Z), floor, material, shadows);
                if (!groups.TryGetValue(key, out var list))
                    groups[key] = list = new List<Piece>();
                list.Add(new Piece { Mesh = mesh, SubMesh = s, Matrix = matrix, Pivot = new Vector4(pivot.x, pivot.y, pivot.z, zone), Border = border });
            }
        }

        public bool Empty => groups.Count == 0;

        /// <summary>Строит рендереры под <paramref name="root"/>.</summary>
        public void Build(Transform root, string prefix, Stats stats = null)
        {
            foreach (var _ in BuildSteps(root, prefix, stats))
            {
            }
        }

        /// <summary>
        /// То же по шагам: шаг — один рендерер (кусок 16×16, этаж, материал; тяжёлая группа — несколько). Стример мира делит шаги по кадрам.
        /// Вершины групп считаются в фоновых задачах (чистая математика над прочитанными заранее мешами), не больше
        /// <see cref="Ahead"/> групп вперёд; главный поток ждёт готовую группу (<see cref="WorldStreamView.WaitFrame"/>)
        /// и отдаёт её в Mesh.
        /// </summary>
        public IEnumerable<int> BuildSteps(Transform root, string prefix, Stats stats = null)
        {
            // исходные меши читаются в главном потоке (Mesh API), дальше задачи работают только с массивами
            var jobs = new List<(string name, Material material, bool shadows, List<Piece> pieces, SourceData[] sources)>(groups.Count);
            foreach (var kv in groups)
            {
                // густой лес: группа тяжелее MaxTriangles делится на несколько мешей, иначе отдача одного меша — заметный рывок
                var name = $"{prefix}_{kv.Key.cx}_{kv.Key.cz}_f{kv.Key.floor}";
                for (int i = 0; i < kv.Value.Count;)
                {
                    var pieces = new List<Piece>();
                    var sources = new List<SourceData>();
                    for (int tris = 0; i < kv.Value.Count; i++)
                    {
                        var source = SourceOf(kv.Value[i].Mesh, kv.Value[i].SubMesh, kv.Key.material);
                        tris += source.Tris[0].Length / 3;
                        if (tris > MaxTriangles && pieces.Count > 0)
                            break;
                        pieces.Add(kv.Value[i]);
                        sources.Add(source);
                    }

                    jobs.Add((name, kv.Key.material, kv.Key.shadows, pieces, sources.ToArray()));
                }
            }

            var tasks = new Task<MeshData>[jobs.Count];
            for (int n = 0; n < jobs.Count; n++)
            {
                for (int k = n; k < jobs.Count && k < n + Ahead; k++)
                {
                    if (tasks[k] != null)
                        continue;
                    var (_, _, _, pieces, sources) = jobs[k];
                    tasks[k] = Task.Run(() => Compute(pieces, sources));
                }

                var job = (jobs[n].name, jobs[n].material, jobs[n].shadows, count: jobs[n].pieces.Count, lods: HasLods(jobs[n].sources), task: tasks[n]);
                while (!job.task.IsCompleted)
                    yield return WorldStreamView.WaitFrame;
                if (root == null)
                    yield break;
                if (job.task.IsFaulted)
                {
                    Debug.LogException(job.task.Exception);
                    continue;
                }

                StreamProbe.Label = prefix + " bake";
                var data = job.task.Result;
                var triangles = data.Tris[0].Count / 3; // подробный уровень; Upload дописывает остальные
                var mesh = Upload(data, job.name);
                BakedMeshes.Own(root.gameObject, mesh);
                if (Spare.Count < Ahead + 2)
                    Spare.Add(data);
                var go = new GameObject(mesh.name);
                go.hideFlags = root.gameObject.hideFlags;
                go.transform.SetParent(root, false);
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = job.material;
                r.shadowCastingMode = job.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                r.receiveShadows = true;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                if (job.lods)
                    MeshLodByDistance.Add(root.gameObject, r, mesh.bounds);
                if (stats != null)
                {
                    stats.Renderers++;
                    stats.Vertices += mesh.vertexCount;
                    stats.Triangles += triangles;
                    stats.Instances += job.count;
                }

                yield return 0;
            }
        }

        private static int FloorDiv(int a) => a >= 0 ? a / VoxelLevelView.ChunkSize : (a - VoxelLevelView.ChunkSize + 1) / VoxelLevelView.ChunkSize;

        /// <summary>Данные исходного меша (подмеша), прочитанные один раз: раньше каждая штука копировала их заново.</summary>
        private sealed class SourceData
        {
            public Vector3[] Verts;
            public Vector3[] Normals;
            public Vector2[] Uvs;
            public int[][] Tris; // по уровням; у моделей без уровней — один
        }

        private static readonly Dictionary<(Mesh, int), SourceData> Sources = new Dictionary<(Mesh, int), SourceData>();

        /// <summary>
        /// Забыть прочитанные исходные меши. Вызывается редактором после импорта моделей: Unity переиспользует тот же
        /// объект Mesh при реимпорте, а перезагрузка домена при входе в Play Mode выключена, поэтому без очистки батчи
        /// собирались бы из старой геометрии до следующей перекомпиляции.
        /// </summary>
        public static void ClearSourceCache() => Sources.Clear();

        private static SourceData SourceOf(Mesh mesh, int subMesh, Material material)
        {
            if (Sources.TryGetValue((mesh, subMesh), out var data))
                return data;
            var wood = !material.HasProperty(CutoffId) || material.GetFloat(CutoffId) <= 0f;
            data = new SourceData { Verts = mesh.vertices, Normals = mesh.normals, Uvs = mesh.uv };
            int[] Level(int lod) => mesh.GetTriangles(subMesh, Mathf.Min(lod, mesh.lodCount - 1), true);
            if (mesh.lodCount < 2)
                data.Tris = new[] { Level(0) };
            else if (wood)
                data.Tris = System.Array.ConvertAll(WoodLods, Level);
            else
            {
                // листву-карточки Mesh LOD съедает целиком — прореживаем сами; хвоя — не карточки, ей уровни подходят
                var full = Level(0);
                data.Tris = new int[LodLevels][];
                data.Tris[0] = full;
                for (int l = 1; l < LodLevels; l++)
                    data.Tris[l] = ThinCards(data, full, CardSteps[l]) ?? Level(LeafLods[l]);
            }

            Sources[(mesh, subMesh)] = data;
            return data;
        }

        private static bool HasLods(SourceData[] sources)
        {
            foreach (var s in sources)
                if (s.Tris.Length > 1)
                    return true;
            return false;
        }

        /// <summary>
        /// Каждая <paramref name="step"/>-я карточка листвы (отдельный четырёхугольник), увеличенная вокруг своего центра, чтобы
        /// крона осталась такой же плотной. Новые вершины дописываются в <paramref name="data"/>. null — меш не из карточек.
        /// </summary>
        private static int[] ThinCards(SourceData data, int[] tris, int step)
        {
            if (tris.Length % 6 != 0)
                return null;
            var verts = new List<Vector3>(data.Verts);
            var normals = new List<Vector3>(data.Normals);
            var uvs = new List<Vector2>(data.Uvs);
            var result = new List<int>(tris.Length / step + 6);
            var scale = Mathf.Sqrt(step) * CardFill;
            var corners = new Dictionary<int, int>();
            for (int i = 0, card = 0; i < tris.Length; i += 6, card++)
            {
                corners.Clear();
                var center = Vector3.zero;
                for (int k = 0; k < 6; k++)
                    if (corners.TryAdd(tris[i + k], 0))
                        center += data.Verts[tris[i + k]];
                if (corners.Count != 4)
                    return null;
                if (card % step != 0)
                    continue;
                center /= 4f;
                for (int k = 0; k < 6; k++)
                {
                    var t = tris[i + k];
                    if (corners[t] == 0)
                    {
                        corners[t] = verts.Count;
                        verts.Add(center + (data.Verts[t] - center) * scale);
                        normals.Add(t < data.Normals.Length ? data.Normals[t] : Vector3.up);
                        uvs.Add(t < data.Uvs.Length ? data.Uvs[t] : Vector2.zero);
                    }

                    result.Add(corners[t]);
                }
            }

            data.Verts = verts.ToArray();
            data.Normals = normals.ToArray();
            data.Uvs = uvs.ToArray();
            return result.ToArray();
        }

        /// <summary>Вершины группы, готовые к отдаче в Mesh.</summary>
        private sealed class MeshData
        {
            public readonly List<Vector3> Verts = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<Vector4> Pivots = new List<Vector4>();
            public readonly List<Vector2> Borders = new List<Vector2>();
            public readonly List<int>[] Tris = { new List<int>(), new List<int>(), new List<int>() }; // по уровням
            public int Levels;
            public readonly Dictionary<int, int> Remap = new Dictionary<int, int>();

            public void Clear()
            {
                Verts.Clear();
                Normals.Clear();
                Uvs.Clear();
                Pivots.Clear();
                Borders.Clear();
                foreach (var t in Tris)
                    t.Clear();
                Remap.Clear();
            }
        }

        /// <summary>Сколько уровней детализации у склеенных деревьев.</summary>
        public const int LodLevels = 3;

        /// <summary>
        /// Уровни Mesh LOD (каждый — примерно вдвое легче) для стволов и хвои по нашим уровням и шаг прореживания карточек листвы.
        /// Стволы и вблизи не полные: на камере игры разницы не видно.
        /// </summary>
        private static readonly int[] WoodLods = { 3, 4, 6 };
        private static readonly int[] LeafLods = { 0, 3, 5 };
        private static readonly int[] CardSteps = { 1, 3, 8 };

        /// <summary>Доля от «той же площади» у увеличенных карточек: ровно та же площадь раздувает силуэт кроны.</summary>
        private const float CardFill = 0.9f;
        private static readonly int CutoffId = Shader.PropertyToID("_Cutoff");

        /// <summary>Больше треугольников в один меш не склеивается (одна штука тяжелее — отдельным мешем).</summary>
        private const int MaxTriangles = 30000;

        /// <summary>Сколько групп считается в фоне впереди той, что отдаётся в Mesh.</summary>
        private const int Ahead = 3;

        /// <summary>Запас списков вершин: задачи берут, главный поток после отдачи в Mesh возвращает — меньше мусора и пауз сборщика.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentBag<MeshData> Spare =
            new System.Collections.Concurrent.ConcurrentBag<MeshData>();

        /// <summary>Склейка штук группы в мировые вершины — без Unity API, можно в фоновом потоке.</summary>
        private static MeshData Compute(List<Piece> pieces, SourceData[] sources)
        {
            if (!Spare.TryTake(out var d))
                d = new MeshData();
            d.Clear();
            var remap = d.Remap;
            var tris = 0;
            d.Levels = HasLods(sources) ? LodLevels : 1;
            foreach (var src in sources)
                tris += src.Tris[0].Length;
            if (d.Tris[0].Capacity < tris)
            {
                d.Tris[0].Capacity = tris;
                d.Verts.Capacity = tris;
                d.Normals.Capacity = tris;
                d.Uvs.Capacity = tris;
                d.Pivots.Capacity = tris;
                d.Borders.Capacity = tris;
            }

            for (int p = 0; p < pieces.Count; p++)
            {
                var piece = pieces[p];
                var src = sources[p];
                var normalMatrix = piece.Matrix.inverse.transpose;
                remap.Clear();
                for (int l = 0; l < d.Levels; l++)
                foreach (var t in src.Tris[Mathf.Min(l, src.Tris.Length - 1)])
                {
                    if (!remap.TryGetValue(t, out var index))
                    {
                        index = d.Verts.Count;
                        remap[t] = index;
                        d.Verts.Add(piece.Matrix.MultiplyPoint3x4(src.Verts[t]));
                        d.Normals.Add(t < src.Normals.Length ? normalMatrix.MultiplyVector(src.Normals[t]).normalized : Vector3.up);
                        d.Uvs.Add(t < src.Uvs.Length ? src.Uvs[t] : Vector2.zero);
                        d.Pivots.Add(piece.Pivot);
                        d.Borders.Add(piece.Border);
                    }

                    d.Tris[l].Add(index);
                }
            }

            return d;
        }

        /// <summary>Вершина на видеокарте: нормаль — байты, граница зоны — половинная точность (44 байта вместо 56). Точка штуки
        /// (uv1) и uv0 — полные: по точке считается хеш цвета, uv коры уходит далеко за 1.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct PackedVertex
        {
            public static readonly VertexAttributeDescriptor[] Layout =
            {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float16, 2)
            };

            private readonly Vector3 position;
            private readonly sbyte nx, ny, nz, nw;
            private readonly Vector2 uv;
            private readonly Vector4 pivot;
            private readonly ushort borderX, borderY;

            public PackedVertex(Vector3 position, Vector3 normal, Vector2 uv, Vector4 pivot, Vector2 border)
            {
                this.position = position;
                nx = (sbyte)Mathf.RoundToInt(Mathf.Clamp(normal.x, -1f, 1f) * 127f);
                ny = (sbyte)Mathf.RoundToInt(Mathf.Clamp(normal.y, -1f, 1f) * 127f);
                nz = (sbyte)Mathf.RoundToInt(Mathf.Clamp(normal.z, -1f, 1f) * 127f);
                nw = 0;
                this.uv = uv;
                this.pivot = pivot;
                borderX = Mathf.FloatToHalf(border.x);
                borderY = Mathf.FloatToHalf(border.y);
            }
        }

        private static Mesh Upload(MeshData d, string name)
        {
            var combined = new Mesh
            {
                name = name,
                indexFormat = d.Verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.DontSave
            };
            var count = d.Verts.Count;
            var packed = new NativeArray<PackedVertex>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < count; i++)
                packed[i] = new PackedVertex(d.Verts[i], d.Normals[i], d.Uvs[i], d.Pivots[i], d.Borders[i]);
            combined.SetVertexBufferParams(count, PackedVertex.Layout);
            combined.SetVertexBufferData(packed, 0, 0, count, 0, MeshUpdateFlags.DontRecalculateBounds);
            packed.Dispose();
            var ranges = new MeshLodRange[d.Levels];
            ranges[0] = new MeshLodRange(0, (uint)d.Tris[0].Count);
            for (int l = 1; l < d.Levels; l++)
            {
                ranges[l] = new MeshLodRange((uint)d.Tris[0].Count, (uint)d.Tris[l].Count);
                d.Tris[0].AddRange(d.Tris[l]);
            }

            combined.SetTriangles(d.Tris[0], 0);
            if (d.Levels > 1)
            {
                combined.lodCount = d.Levels;
                combined.SetLods(ranges, 0, MeshUpdateFlags.DontRecalculateBounds);
            }

            combined.RecalculateBounds();
            combined.UploadMeshData(true);
            return combined;
        }
    }
}
