using System.Collections.Generic;
using System.Threading.Tasks;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Арт-слой мира по кускам (Docs/WorldStreaming.html, шаг 3): в среднем кольце — модели реквизита куска
    /// (<see cref="PropArtView"/>, реквизит по центру коробки), в полном — ещё россыпь с осыпью и густая трава.
    /// Раскладка россыпи, осыпи и травы — в фоновом потоке (чистая логика, общий <see cref="LayoutContext"/> мира),
    /// запекание мешей и буферы травы — в главном. Серые блоки реквизита с коллайдерами строятся на весь мир сразу
    /// (дёшево), как и разрушаемый реквизит.
    /// </summary>
    public sealed class ArtStreamLayer : IStreamLayer
    {
        private readonly VoxelLevel level;
        private readonly IReadOnlyDictionary<string, PropConfig> catalog;
        private readonly IReadOnlyDictionary<string, SurfaceConfig> surfaces;
        private readonly GrassConfig grass;
        private readonly RevealRubbleConfig rubble;
        private readonly Dictionary<Column, int> zones;
        private readonly RevealBorders borders;
        private readonly LayoutContext context;
        private readonly WorldChunks chunks;
        private readonly Dictionary<ChunkKey, List<PropBox>> boxesByChunk = new Dictionary<ChunkKey, List<PropBox>>();
        private readonly Transform parent;
        private readonly GrassField field;
        private readonly Dictionary<ChunkKey, GameObject> propArt = new Dictionary<ChunkKey, GameObject>();
        private readonly Dictionary<ChunkKey, GameObject> scatterArt = new Dictionary<ChunkKey, GameObject>();

        /// <summary>id реквизита, у которых нашлась модель (серый блок такого реквизита невидим) — на весь мир.</summary>
        public HashSet<string> WithArt { get; }

        public int PropAreas => propArt.Count;
        public int ScatterAreas => scatterArt.Count;
        public GrassField Grass => field;

        public ArtStreamLayer(VoxelLevel level, IReadOnlyDictionary<string, PropConfig> catalog, IReadOnlyList<PropBox> artBoxes,
            IReadOnlyList<PropBox> allBoxes, IReadOnlyDictionary<string, SurfaceConfig> surfaces, ScatterConfig scatter,
            GrassConfig grass, RevealBorderConfig border, RevealRubbleConfig rubble, Dictionary<Column, int> zones, Transform parent)
        {
            this.level = level;
            this.catalog = catalog;
            this.surfaces = surfaces;
            this.grass = grass;
            this.rubble = rubble;
            this.zones = zones;
            this.parent = parent;
            borders = new RevealBorders(level, zones, (border ?? new RevealBorderConfig()).PlantWidth + 0.5f);
            context = LayoutContext.Create(level, allBoxes, scatter);
            chunks = WorldChunks.Build(level);
            foreach (var box in artBoxes ?? new List<PropBox>())
            {
                var key = ChunkKey.Of(Mathf.FloorToInt(box.CenterX), Mathf.FloorToInt(box.CenterZ));
                if (!boxesByChunk.TryGetValue(key, out var list))
                    boxesByChunk[key] = list = new List<PropBox>();
                list.Add(box);
            }

            // есть ли модель — по каталогу и префабам; сам меш строится только в кольце
            WithArt = PropArtView.WithModels(level, catalog, artBoxes);

            if (surfaces != null)
                field = GrassField.CreateStreamed(grass, parent);
        }

        public IEnumerable<int> Apply(ChunkKey key, ChunkRing from, ChunkRing to)
        {
            if (from == ChunkRing.None && to == ChunkRing.Middle)
            {
                if (boxesByChunk.TryGetValue(key, out var boxes))
                {
                    StreamProbe.Label = "prop prepare";
                    var batch = PropArtView.Prepare(level, catalog, boxes, zones);
                    yield return 0;
                    if (batch != null && !batch.Empty)
                    {
                        var holder = new GameObject($"PropArt_{key}");
                        holder.transform.SetParent(parent, false);
                        holder.isStatic = true;
                        propArt[key] = holder;
                        foreach (var step in batch.BuildSteps(holder.transform, "Props"))
                            yield return step;
                    }
                }
            }
            else if (from == ChunkRing.Middle && to == ChunkRing.Full)
            {
                var chunk = chunks.Get(key);
                if (chunk == null || surfaces == null)
                    yield break;
                var cells = chunk.Blocks;
                var task = Task.Run(() =>
                {
                    var instances = ScatterLayout.Build(context, surfaces, cells);
                    instances.AddRange(EdgeRubble.Build(context, rubble, cells));
                    var clumps = grass != null ? GrassLayout.Build(context, grass, cells) : new List<GrassClump>();
                    return (instances, clumps);
                });
                while (!task.IsCompleted)
                    yield return WorldStreamView.WaitFrame;
                if (task.IsFaulted)
                {
                    Debug.LogException(task.Exception);
                    yield break;
                }

                var (scatter, grassClumps) = task.Result;
                RevealMeshBatch batch = null;
                foreach (var step in ScatterView.PrepareSteps(level, scatter, zones, borders, VoxelLevelView.MeshStepMs, b => batch = b))
                {
                    StreamProbe.Label = "scatter prepare";
                    yield return step;
                }

                StreamProbe.Label = "scatter prepare";
                yield return 0;
                if (batch != null)
                {
                    var go = new GameObject($"Scatter_{key}");
                    go.transform.SetParent(parent, false);
                    go.isStatic = true;
                    scatterArt[key] = go;
                    foreach (var step in batch.BuildSteps(go.transform, "Scatter"))
                        yield return step;
                }
                if (field != null && grassClumps.Count > 0)
                {
                    // по куску 16×16 за шаг: трава большого куска мира не ложится в один кадр
                    foreach (var step in field.AddAreaSteps(key, grassClumps, zones, borders))
                    {
                        StreamProbe.Label = "grass";
                        yield return step;
                    }
                }
            }
            else if (from == ChunkRing.Full && to == ChunkRing.Middle)
            {
                StreamProbe.Label = "scatter drop";
                Destroy(scatterArt, key);
                field?.RemoveArea(key);
            }
            else if (from == ChunkRing.Middle && to == ChunkRing.None)
            {
                StreamProbe.Label = "prop drop";
                Destroy(propArt, key);
            }
        }

        private static void Destroy(Dictionary<ChunkKey, GameObject> map, ChunkKey key)
        {
            if (!map.TryGetValue(key, out var go))
                return;
            map.Remove(key);
            if (go == null)
                return;
            // меши запечённых кусков — свои (DontSave), уничтожать вместе с объектом
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null)
                    Object.Destroy(mf.sharedMesh);
            Object.Destroy(go);
        }
    }
}
