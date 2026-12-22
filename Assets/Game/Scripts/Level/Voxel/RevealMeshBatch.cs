using System.Collections.Generic;
using System.Threading.Tasks;
using ColorsAction.Level;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Запекание штук арт-слоя (россыпь, реквизит) в общие меши для шейдера ColorsAction/Foliage: группа — кусок 16×16
    /// клеток, этаж, материал и тень; у каждой вершины в UV1 — точка штуки (xyz, её низ) и номер её зоны раскрытия (w),
    /// в UV2 — граница с другой зоной (россыпь у неё реже и меньше, пока та закрыта; у реквизита — нули).
    /// Каждый подмеш исходного меша идёт со своим материалом (у куста с цветами — листья и цветы).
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
                        tris += source.Tris.Length / 3;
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

                var job = (jobs[n].name, jobs[n].material, jobs[n].shadows, count: jobs[n].pieces.Count, task: tasks[n]);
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
                if (stats != null)
                {
                    stats.Renderers++;
                    stats.Vertices += mesh.vertexCount;
                    stats.Triangles += (int)(mesh.GetIndexCount(0) / 3);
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
            public int[] Tris;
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
            // листва — карточки с вырезкой, их не упрощаем; у ствола на камере игры разницы не видно
            var wood = !material.HasProperty(CutoffId) || material.GetFloat(CutoffId) <= 0f;
            var lod = wood ? Mathf.Min(WoodLod, mesh.lodCount - 1) : 0;
            data = new SourceData { Verts = mesh.vertices, Normals = mesh.normals, Uvs = mesh.uv, Tris = mesh.GetTriangles(subMesh, lod, true) };
            Sources[(mesh, subMesh)] = data;
            return data;
        }

        /// <summary>Вершины группы, готовые к отдаче в Mesh.</summary>
        private sealed class MeshData
        {
            public readonly List<Vector3> Verts = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<Vector4> Pivots = new List<Vector4>();
            public readonly List<Vector2> Borders = new List<Vector2>();
            public readonly List<int> Tris = new List<int>();
            public readonly Dictionary<int, int> Remap = new Dictionary<int, int>();

            public void Clear()
            {
                Verts.Clear();
                Normals.Clear();
                Uvs.Clear();
                Pivots.Clear();
                Borders.Clear();
                Tris.Clear();
                Remap.Clear();
            }
        }

        /// <summary>Уровень Mesh LOD для стволов (каждый — примерно вдвое легче); у моделей без уровней берётся полный меш.</summary>
        private const int WoodLod = 3;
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
            foreach (var src in sources)
                tris += src.Tris.Length;
            if (d.Tris.Capacity < tris)
            {
                d.Tris.Capacity = tris;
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
                foreach (var t in src.Tris)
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

                    d.Tris.Add(index);
                }
            }

            return d;
        }

        private static Mesh Upload(MeshData d, string name)
        {
            var combined = new Mesh
            {
                name = name,
                indexFormat = d.Verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.DontSave
            };
            combined.SetVertices(d.Verts);
            combined.SetNormals(d.Normals);
            combined.SetUVs(0, d.Uvs);
            combined.SetUVs(1, d.Pivots);
            combined.SetUVs(2, d.Borders);
            combined.SetTriangles(d.Tris, 0);
            combined.RecalculateBounds();
            combined.UploadMeshData(true);
            return combined;
        }
    }
}
