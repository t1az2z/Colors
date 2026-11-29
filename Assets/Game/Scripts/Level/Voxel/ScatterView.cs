using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Россыпь (трава, цветы, камешки) по раскрашенной карте: раскладка — <see cref="ScatterLayout"/> (логика),
    /// здесь — запекание в меши: один меш на кусок 16×16 клеток этажа и материал. Каждый кадр на россыпь не тратится
    /// ничего, кроме отсечения рендереров; тени она не отбрасывает (дёшево для веб-сборки на телефоне).
    /// Ассет — префаб по ключу из Surfaces.json (<see cref="ArtAssets"/>: MeshFilter + MeshRenderer), если его нет —
    /// заглушка из кода (<see cref="ScatterStubs"/>). Ветер — потом, вместе с настоящими ассетами травы.
    /// </summary>
    public static class ScatterView
    {
        public const string RootName = "Scatter";

        private struct Source
        {
            public Mesh Mesh;
            public Material Material;
        }

        public sealed class Stats
        {
            public int Instances;
            public int Vertices;
            public int Renderers;
        }

        /// <summary>Строит россыпь под <paramref name="parent"/>; null — рассыпать нечего.</summary>
        public static GameObject Build(VoxelLevel level, IReadOnlyDictionary<string, SurfaceConfig> surfaces,
            IReadOnlyList<PropBox> props, ScatterConfig config, Transform parent, Stats stats = null)
        {
            var instances = ScatterLayout.Build(level, surfaces, props, config);
            if (instances.Count == 0)
                return null;

            var sources = new Dictionary<string, Source>();
            var groups = new Dictionary<(int cx, int cz, int floor, Material material), List<(ScatterInstance item, Mesh mesh)>>();
            foreach (var item in instances)
            {
                if (!sources.TryGetValue(item.Asset, out var src))
                    sources[item.Asset] = src = Resolve(item.Asset);
                if (src.Mesh == null)
                    continue;
                var key = (FloorDiv(item.Cell.X), FloorDiv(item.Cell.Z), level.FloorIndexOf(item.Cell.Y), src.Material);
                if (!groups.TryGetValue(key, out var list))
                    groups[key] = list = new List<(ScatterInstance, Mesh)>();
                list.Add((item, src.Mesh));
            }

            var root = new GameObject(RootName);
            root.transform.SetParent(parent, false);
            root.isStatic = true;
            root.hideFlags = parent != null ? parent.gameObject.hideFlags : HideFlags.None;
            foreach (var kv in groups)
            {
                var mesh = Combine(kv.Value, $"Scatter_{kv.Key.cx}_{kv.Key.cz}_f{kv.Key.floor}");
                var go = new GameObject(mesh.name);
                go.hideFlags = root.hideFlags;
                go.transform.SetParent(root.transform, false);
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = kv.Key.material;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = true;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                if (stats != null)
                {
                    stats.Renderers++;
                    stats.Vertices += mesh.vertexCount;
                    stats.Instances += kv.Value.Count;
                }
            }

            return root;
        }

        private static int FloorDiv(int a) => a >= 0 ? a / VoxelLevelView.ChunkSize : (a - VoxelLevelView.ChunkSize + 1) / VoxelLevelView.ChunkSize;

        private static Source Resolve(string key)
        {
            var prefab = ArtAssets.Load<GameObject>(key);
            if (prefab != null)
            {
                var mf = prefab.GetComponentInChildren<MeshFilter>();
                var mr = prefab.GetComponentInChildren<MeshRenderer>();
                if (mf != null && mf.sharedMesh != null && mr != null && mr.sharedMaterial != null)
                    return new Source { Mesh = mf.sharedMesh, Material = mr.sharedMaterial };
                Debug.LogWarning($"Россыпь: у префаба {key} нет MeshFilter/MeshRenderer — беру заглушку");
            }

            return new Source { Mesh = ScatterStubs.MeshFor(key), Material = ScatterStubs.Material };
        }

        private static readonly List<Vector3> SrcVerts = new List<Vector3>();
        private static readonly List<Vector3> SrcNormals = new List<Vector3>();
        private static readonly List<Vector2> SrcUvs = new List<Vector2>();
        private static readonly List<int> SrcTris = new List<int>();

        private static Mesh Combine(List<(ScatterInstance item, Mesh mesh)> items, string name)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            foreach (var (item, mesh) in items)
            {
                mesh.GetVertices(SrcVerts);
                mesh.GetNormals(SrcNormals);
                mesh.GetUVs(0, SrcUvs);
                var rot = Quaternion.Euler(0f, item.Yaw, 0f);
                var pos = new Vector3(item.X, item.Y, item.Z);
                var baseIndex = verts.Count;
                for (int i = 0; i < SrcVerts.Count; i++)
                {
                    verts.Add(pos + rot * (SrcVerts[i] * item.Scale));
                    normals.Add(i < SrcNormals.Count ? rot * SrcNormals[i] : Vector3.up);
                    uvs.Add(i < SrcUvs.Count ? SrcUvs[i] : Vector2.zero);
                }

                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    mesh.GetTriangles(SrcTris, s);
                    foreach (var t in SrcTris)
                        tris.Add(baseIndex + t);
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
            combined.SetTriangles(tris, 0);
            combined.RecalculateBounds();
            combined.UploadMeshData(true);
            return combined;
        }
    }
}
