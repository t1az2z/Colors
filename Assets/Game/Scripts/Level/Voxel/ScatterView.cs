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
    /// Рисуется шейдером ColorsAction/Scatter: UV1 вершины — точка штуки и номер её зоны раскрытия, штука вырастает
    /// с панчем, когда до неё доходит кольцо раскрытия (Reveal.hlsl). Материал — копия материала ассета на этом шейдере.
    /// </summary>
    public static class ScatterView
    {
        public const string RootName = "Scatter";
        public const string ShaderName = "ColorsAction/Scatter";
        public const string MaterialKey = "Surfaces/Scatter";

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
        /// <param name="zones">Номер зоны раскрытия по столбцу (<see cref="RevealTriggers.IndexByColumn"/>); null — все 0.</param>
        public static GameObject Build(VoxelLevel level, IReadOnlyDictionary<string, SurfaceConfig> surfaces,
            IReadOnlyList<PropBox> props, ScatterConfig config, Transform parent, Dictionary<Column, int> zones = null,
            Stats stats = null)
        {
            var instances = ScatterLayout.Build(level, surfaces, props, config);
            if (instances.Count == 0)
                return null;

            var sources = new Dictionary<string, Source>();
            var groups = new Dictionary<(int cx, int cz, int floor, Material material), List<(ScatterInstance item, Mesh mesh)>>();
            var revealMaterials = new Dictionary<Material, Material>();
            foreach (var item in instances)
            {
                if (!sources.TryGetValue(item.Asset, out var src))
                    sources[item.Asset] = src = Resolve(item.Asset);
                if (src.Mesh == null)
                    continue;
                if (!revealMaterials.TryGetValue(src.Material, out var material))
                    revealMaterials[src.Material] = material = RevealMaterial(src.Material);
                var key = (FloorDiv(item.Cell.X), FloorDiv(item.Cell.Z), level.FloorIndexOf(item.Cell.Y), material);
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
                var mesh = Combine(kv.Value, $"Scatter_{kv.Key.cx}_{kv.Key.cz}_f{kv.Key.floor}", zones);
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

        private static Material template;

        /// <summary>Материал ассета на шейдере раскрытия: текстура, цвет и гладкость — из исходного.</summary>
        private static Material RevealMaterial(Material source)
        {
            if (template == null)
            {
                template = ArtAssets.Load<Material>(MaterialKey);
                if (template == null)
                {
                    var shader = Shader.Find(ShaderName);
                    if (shader == null)
                        return source;
                    template = new Material(shader) { hideFlags = HideFlags.DontSave };
                }
            }

            var m = new Material(template) { name = source.name + " (Scatter)", hideFlags = HideFlags.DontSave };
            if (source.HasProperty("_BaseMap"))
                m.SetTexture("_BaseMap", source.GetTexture("_BaseMap"));
            else if (source.mainTexture != null)
                m.SetTexture("_BaseMap", source.mainTexture);
            if (source.HasProperty("_BaseColor"))
                m.SetColor("_BaseColor", source.GetColor("_BaseColor"));
            if (source.HasProperty("_Smoothness"))
                m.SetFloat("_Smoothness", source.GetFloat("_Smoothness"));
            if (source.HasProperty("_Cutoff") && source.IsKeywordEnabled("_ALPHATEST_ON"))
                m.SetFloat("_Cutoff", source.GetFloat("_Cutoff"));
            return m;
        }

        private static int FloorDiv(int a) => a >= 0 ? a / VoxelLevelView.ChunkSize : (a - VoxelLevelView.ChunkSize + 1) / VoxelLevelView.ChunkSize;

        private static Source Resolve(string key)
        {
            var prefab = ArtAssets.Load<GameObject>(key);
            if (prefab != null)
            {
                var mf = prefab.GetComponentInChildren<MeshFilter>();
                var mr = prefab.GetComponentInChildren<MeshRenderer>();
                // Запекание читает вершины меша: в сборке без Read/Write в импорте их не прочитать — россыпь пропала бы.
                if (mf != null && mf.sharedMesh != null && !mf.sharedMesh.isReadable)
                    Debug.LogWarning($"Россыпь: меш префаба {key} без Read/Write (импорт модели) — беру заглушку");
                else if (mf != null && mf.sharedMesh != null && mr != null && mr.sharedMaterial != null)
                    return new Source { Mesh = mf.sharedMesh, Material = mr.sharedMaterial };
                else
                    Debug.LogWarning($"Россыпь: у префаба {key} нет MeshFilter/MeshRenderer — беру заглушку");
            }

            return new Source { Mesh = ScatterStubs.MeshFor(key), Material = ScatterStubs.Material };
        }

        private static readonly List<Vector3> SrcVerts = new List<Vector3>();
        private static readonly List<Vector3> SrcNormals = new List<Vector3>();
        private static readonly List<Vector2> SrcUvs = new List<Vector2>();
        private static readonly List<int> SrcTris = new List<int>();

        private static Mesh Combine(List<(ScatterInstance item, Mesh mesh)> items, string name, Dictionary<Column, int> zones)
        {
            var pivots = new List<Vector4>();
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
                var zone = zones != null && zones.TryGetValue(Column.Of(item.Cell), out var z) ? z : 0;
                var pivot = new Vector4(item.X, item.Y, item.Z, zone);
                for (int i = 0; i < SrcVerts.Count; i++)
                {
                    verts.Add(pos + rot * (SrcVerts[i] * item.Scale));
                    normals.Add(i < SrcNormals.Count ? rot * SrcNormals[i] : Vector3.up);
                    uvs.Add(i < SrcUvs.Count ? SrcUvs[i] : Vector2.zero);
                    pivots.Add(pivot);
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
            combined.SetUVs(1, pivots);
            combined.SetTriangles(tris, 0);
            combined.RecalculateBounds();
            combined.UploadMeshData(true);
            return combined;
        }
    }
}
