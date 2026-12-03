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
            foreach (var kv in groups)
            {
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
            }
        }

        private static int FloorDiv(int a) => a >= 0 ? a / VoxelLevelView.ChunkSize : (a - VoxelLevelView.ChunkSize + 1) / VoxelLevelView.ChunkSize;

        private static readonly List<Vector3> SrcVerts = new List<Vector3>();
        private static readonly List<Vector3> SrcNormals = new List<Vector3>();
        private static readonly List<Vector2> SrcUvs = new List<Vector2>();
        private static readonly List<int> SrcTris = new List<int>();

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
                var mesh = piece.Mesh;
                mesh.GetVertices(SrcVerts);
                mesh.GetNormals(SrcNormals);
                mesh.GetUVs(0, SrcUvs);
                mesh.GetTriangles(SrcTris, piece.SubMesh);
                var normalMatrix = piece.Matrix.inverse.transpose;
                remap.Clear();
                foreach (var t in SrcTris)
                {
                    if (!remap.TryGetValue(t, out var index))
                    {
                        index = verts.Count;
                        remap[t] = index;
                        verts.Add(piece.Matrix.MultiplyPoint3x4(SrcVerts[t]));
                        normals.Add(t < SrcNormals.Count ? normalMatrix.MultiplyVector(SrcNormals[t]).normalized : Vector3.up);
                        uvs.Add(t < SrcUvs.Count ? SrcUvs[t] : Vector2.zero);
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
