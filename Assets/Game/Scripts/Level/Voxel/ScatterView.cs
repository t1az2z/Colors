using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Россыпь (трава, цветы, клевер, галька) по раскрашенной карте: раскладка — <see cref="ScatterLayout"/> (логика),
    /// здесь — запекание в меши (<see cref="RevealMeshBatch"/>): один меш на кусок 16×16 клеток этажа и материал.
    /// Каждый кадр на россыпь не тратится ничего, кроме отсечения рендереров; тени она не отбрасывает (дёшево для
    /// веб-сборки на телефоне). Ассет — префаб по ключу из Surfaces.json (<see cref="ArtAssets"/>: MeshFilter +
    /// MeshRenderer, материалы по подмешам; модели кита природы — Resources/Nature, делает NatureKitBuilder), если его
    /// нет — заглушка из кода (<see cref="ScatterStubs"/>). Рисуется шейдером ColorsAction/Foliage: штука вырастает
    /// с панчем, когда до неё доходит кольцо раскрытия, и качается от ветра. Материал не на этом шейдере — копия шаблона.
    /// </summary>
    public static class ScatterView
    {
        public const string RootName = "Scatter";
        public const string ShaderName = "ColorsAction/Foliage";
        public const string MaterialKey = "Surfaces/Scatter";

        private struct Source
        {
            public Mesh Mesh;
            public Material[] Materials;
        }

        /// <summary>Строит россыпь под <paramref name="parent"/>; null — рассыпать нечего.</summary>
        /// <param name="zones">Номер зоны раскрытия по столбцу (<see cref="RevealTriggers.IndexByColumn"/>); null — все 0.</param>
        /// <param name="rubble">Осыпь у краёв раскрытых блоков (<see cref="EdgeRubble"/>, Reveal.json edges.rubble); null — нет.</param>
        public static GameObject Build(VoxelLevel level, IReadOnlyDictionary<string, SurfaceConfig> surfaces,
            IReadOnlyList<PropBox> props, ScatterConfig config, Transform parent, Dictionary<Column, int> zones = null,
            RevealMeshBatch.Stats stats = null, RevealBorderConfig border = null, RevealRubbleConfig rubble = null)
        {
            var borders = new RevealBorders(level, zones, (border ?? new RevealBorderConfig()).PlantWidth + 0.5f);
            var instances = ScatterLayout.Build(level, surfaces, props, config);
            instances.AddRange(EdgeRubble.Build(level, props, config, rubble));
            return BuildInstances(level, instances, parent, zones, borders, RootName, stats);
        }

        /// <summary>
        /// Запечь готовые штуки россыпи (<see cref="ScatterLayout"/>, <see cref="EdgeRubble"/>) под <paramref name="parent"/>:
        /// так строится и кусок мира при стриминге (раскладка — в фоне). null — нечего.
        /// </summary>
        public static GameObject BuildInstances(VoxelLevel level, List<ScatterInstance> instances, Transform parent,
            Dictionary<Column, int> zones, RevealBorders borders, string name = RootName, RevealMeshBatch.Stats stats = null)
        {
            var batch = Prepare(level, instances, zones, borders);
            if (batch == null || batch.Empty)
                return null;
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.isStatic = true;
            root.hideFlags = parent != null ? parent.gameObject.hideFlags : HideFlags.None;
            batch.Build(root.transform, "Scatter", stats);
            if (stats != null)
                stats.Instances = instances.Count;
            return root;
        }

        /// <summary>Пакет штук россыпи без постройки рендереров (мир по кускам строит его по шагам). null — нечего.</summary>
        public static RevealMeshBatch Prepare(VoxelLevel level, List<ScatterInstance> instances, Dictionary<Column, int> zones,
            RevealBorders borders)
        {
            RevealMeshBatch result = null;
            foreach (var _ in PrepareSteps(level, instances, zones, borders, double.MaxValue, b => result = b))
            {
            }

            return result;
        }

        /// <summary>
        /// То же по шагам (стример мира): штуки идут, пока шаг не займёт <paramref name="stepMs"/>; в конце —
        /// <paramref name="done"/> с батчем (null — пусто).
        /// </summary>
        public static IEnumerable<int> PrepareSteps(VoxelLevel level, List<ScatterInstance> instances, Dictionary<Column, int> zones,
            RevealBorders borders, double stepMs, System.Action<RevealMeshBatch> done)
        {
            if (instances == null || instances.Count == 0)
            {
                done(null);
                yield break;
            }

            var sources = new Dictionary<string, Source>();
            var batch = new RevealMeshBatch(level);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var n = 0;
            foreach (var item in instances)
            {
                if (++n % 64 == 0 && watch.Elapsed.TotalMilliseconds > stepMs)
                {
                    yield return 0;
                    watch.Restart();
                }

                if (!sources.TryGetValue(item.Asset, out var src))
                    sources[item.Asset] = src = Resolve(item.Asset);
                if (src.Mesh == null)
                    continue;
                var zone = zones != null && zones.TryGetValue(Column.Of(item.Cell), out var z) ? z : 0;
                // на неровном верхе — на рельеф (TerrainRelief; у краёв и в закрытой зоне он сходит к 0)
                var pos = new Vector3(item.X, item.Y + TerrainRelief.HeightAt(item.X, item.Y, item.Z), item.Z);
                var matrix = Matrix4x4.TRS(pos, Quaternion.Euler(0f, item.Yaw, 0f), Vector3.one * item.Scale);
                batch.Add(src.Mesh, src.Materials, matrix, item.Cell, pos, zone, false,
                    GrassField.PackBorder(borders.At(item.Cell, item.X, item.Z)));
            }

            done(batch.Empty ? null : batch);
        }

        private static Material template;
        private static readonly Dictionary<Material, Material> Converted = new Dictionary<Material, Material>();

        /// <summary>Материал на шейдере ColorsAction/Foliage: свой — как есть, иначе копия шаблона с текстурой и цветом исходного.</summary>
        public static Material RevealMaterial(Material source)
        {
            if (source == null || source.shader != null && source.shader.name == ShaderName)
                return source;
            if (Converted.TryGetValue(source, out var done) && done != null)
                return done;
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

            var m = new Material(template) { name = source.name + " (Foliage)", hideFlags = HideFlags.DontSave };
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
            Converted[source] = m;
            return m;
        }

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
                    return new Source { Mesh = mf.sharedMesh, Materials = Convert(mr.sharedMaterials) };
                else
                    Debug.LogWarning($"Россыпь: у префаба {key} нет MeshFilter/MeshRenderer — беру заглушку");
            }

            return new Source { Mesh = ScatterStubs.MeshFor(key), Materials = new[] { RevealMaterial(ScatterStubs.Material) } };
        }

        public static Material[] Convert(Material[] materials)
        {
            var result = new Material[materials.Length];
            for (int i = 0; i < materials.Length; i++)
                result[i] = RevealMaterial(materials[i]);
            return result;
        }
    }
}
