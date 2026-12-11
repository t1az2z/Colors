using System.Collections.Generic;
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
        /// То же по шагам: шаг — один рендерер (кусок 16×16, этаж, материал). Стример мира делит шаги по кадрам.
        /// </summary>
        public IEnumerable<int> BuildSteps(Transform root, string prefix, Stats stats = null)
        {
            foreach (var kv in groups)
            {
                if (root == null)
                    yield break;
                var mesh = Combine(kv.Value, $"{prefix}_{kv.Key.cx}_{kv.Key.cz}_f{kv.Key.floor}");
                var go = new GameObject(mesh.name);
                go.hideFlags = root.gameObject.hideFlags;
                go.transform.SetParent(root, false);
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = kv.Key.material;
                r.shadowCastingMode = kv.Key.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                r.receiveShadows = true;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                if (stats != null)
                {
                    stats.Renderers++;
                    stats.Vertices += mesh.vertexCount;
                    stats.Triangles += (int)(mesh.GetIndexCount(0) / 3);
                    stats.Instances += kv.Value.Count;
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

        private static SourceData SourceOf(Mesh mesh, int subMesh)
        {
            if (Sources.TryGetValue((mesh, subMesh), out var data))
                return data;
            data = new SourceData { Verts = mesh.vertices, Normals = mesh.normals, Uvs = mesh.uv, Tris = mesh.GetTriangles(subMesh) };
            Sources[(mesh, subMesh)] = data;
            return data;
        }

        private static Mesh Combine(List<Piece> pieces, string name)
        {
            var pivots = new List<Vector4>();
            var borders = new List<Vector2>();
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            var remap = new Dictionary<int, int>();
            foreach (var piece in pieces)
            {
                var src = SourceOf(piece.Mesh, piece.SubMesh);
                var normalMatrix = piece.Matrix.inverse.transpose;
                remap.Clear();
                foreach (var t in src.Tris)
                {
                    if (!remap.TryGetValue(t, out var index))
                    {
                        index = verts.Count;
                        remap[t] = index;
                        verts.Add(piece.Matrix.MultiplyPoint3x4(src.Verts[t]));
                        normals.Add(t < src.Normals.Length ? normalMatrix.MultiplyVector(src.Normals[t]).normalized : Vector3.up);
                        uvs.Add(t < src.Uvs.Length ? src.Uvs[t] : Vector2.zero);
                        pivots.Add(piece.Pivot);
                        borders.Add(piece.Border);
                    }

                    tris.Add(index);
                }
            }

            var combined = new Mesh
            {
                name = name,
                indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.DontSave
            };
            combined.SetVertices(verts);
            combined.SetNormals(normals);
            combined.SetUVs(0, uvs);
            combined.SetUVs(1, pivots);
            combined.SetUVs(2, borders);
            combined.SetTriangles(tris, 0);
            combined.RecalculateBounds();
            combined.UploadMeshData(true);
            return combined;
        }
    }
}
