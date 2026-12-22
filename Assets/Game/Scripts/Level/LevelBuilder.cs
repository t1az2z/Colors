using System.Collections.Generic;
using System.IO;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Level.Navigation;
using ColorsAction.Unity.Voxel;
using GameCore.Config;
using GameCore.DI;
using GameCore.Events;
using GameCore.Newtonsoft;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Строит уровень из карты высот (<see cref="LevelConfig"/>): столбики кубов 1×1, объединённые в меши по чанкам 16×16
    /// с MeshCollider; ставит игрока на точку появления, раскладывает предметы, манекены, подсказки на полу, двери-срезки,
    /// двери на ключ (ключ роняет враг), костры, стопки ящиков и разводные мосты, обносит карту невидимыми стенами. Отдых у костра (и смерть игрока) возрождает врагов.
    /// Воксельный уровень из веб-редактора (ключ "VoxelLevels/…") строится через <see cref="VoxelLevelView"/>, его объекты
    /// переводит <see cref="VoxelPlayLayout"/>. Какой уровень грузить — Game.json или окно «Параметры запуска».
    /// В редакторе показывает превью уровня (не сохраняется в сцену).
    /// </summary>
    [ExecuteAlways]
    public sealed class LevelBuilder : GameBehaviour
    {
        private const int ChunkSize = 16;

        [SerializeField] private Material worldMaterial;

        /// <summary>
        /// Ключ ColorsAction/Lit: свет закрытых зон у реквизита уровня (серые блоки, двери, сундуки — World.mat).
        /// Игрок, враги, оружие — без него.
        /// </summary>
        public const string RevealLightKeyword = "_REVEAL_LIGHT";

        /// <summary>
        /// Объект со своим цветом (синие ящики): в закрытых зонах без серости объектов (Reveal.json light.closedObjectTint),
        /// свет закрытых зон остаётся. Метка — _SpecColor.a &lt; 0 (в metallic-режиме _SpecColor не используется).
        /// </summary>
        public static void KeepOwnColor(Material material)
        {
            if (material == null || !material.HasProperty("_SpecColor"))
                return;
            var c = material.GetColor("_SpecColor");
            c.a = -1f;
            material.SetColor("_SpecColor", c);
        }

        /// <summary>Серый цвет нераскрытого мира (в шейдерах — <c>_WorldGrey</c>).</summary>
        public static Color WorldGrey { get; private set; } = new Color(0.86f, 0.86f, 0.88f);

        [SerializeField] private GameObject dummyPrefab;
        [SerializeField] private PlayerController player;
        [SerializeField] private TMP_FontAsset hintFont;
        [SerializeField] private string editorPreviewLevel = "Levels/Test";

        private LevelConfig level;
        private VoxelLevel voxel;

        /// <summary>Мир из регионов (ключ <c>World/…</c>) или null — для отладки локаций и карты (<see cref="WorldDebugView"/>).</summary>
        private WorldBuild worldBuild;
        private WorldNames worldNames;
        private WorldDebugView worldDebug;

        /// <summary>Мир из регионов: строится кусками вокруг игрока (<see cref="WorldStreamView"/>), конфиг колец.</summary>
        private StreamingConfig streaming;

        private StreamSleepers sleepers;
        private ArtStreamLayer artLayer;
        private PropBlockStreamLayer propBlockLayer;

        /// <summary>Мир по кускам: вид строит стример (ключ мира и Play Mode).</summary>
        private bool Streamed => streaming != null && Application.isPlaying;

        /// <summary>Кого стример усыпляет вне полного кольца: враги и боссы.</summary>
        private IEnumerable<Component> Sleepers()
        {
            foreach (var e in enemies)
                yield return e;
            foreach (var b in bosses)
                yield return b;
        }

        /// <summary>Каталог реквизита (Configs/Props.json) для серых блоков и карты пути врагов (только воксельные уровни).</summary>
        private IReadOnlyDictionary<string, PropConfig> props;

        /// <summary>Каталог поверхностей (Configs/Surfaces.json) и правила россыпи — только если на карте есть раскраска.</summary>
        private IReadOnlyDictionary<string, SurfaceConfig> surfaces;
        private ScatterConfig scatter;
        private GrassConfig grass;

        /// <summary>Трава островков под точками подсказок (Grass.json; есть и на картах без травяных блоков).</summary>
        private GrassConfig hintGrass;

        private ColorsAction.Inventory.ItemDatabase items;
        private RevealConfig revealConfig;
        private FoliageConfig foliage;
        private RegionMoodsConfig regionMoods;

        /// <summary>Раскрытие мира (зоны карты, <see cref="WorldReveal"/>) — только воксельные карты с раскраской.</summary>
        private WorldReveal reveal;

        /// <summary>Может ли враг дойти до игрока (только воксельные уровни).</summary>
        private EnemyReach reach;

        /// <summary>
        /// Мир из регионов: карта пути врагов — данные всего мира (запросы достижимости идут через весь граф), поэтому не
        /// по кускам, а целиком, но в фоновом потоке, пока строится остальное (рост линейный: ≈55 мс на карту среза).
        /// </summary>
        private System.Threading.Tasks.Task<EnemyReach> reachTask;
        private Palette palette;
        private GameConfig game;
        private WaterConfig water;
        private GameBootstrap bootstrap;
        private GameInput input;
        private InputGlyphs glyphs;
        private GameSession session;
        private CombatDirector director;
        private Transform root;
        private readonly List<HintMarker> hints = new List<HintMarker>();
        private readonly List<EnemyController> enemies = new List<EnemyController>();
        private readonly List<BossController> bosses = new List<BossController>();

        /// <summary>Радиус тишины у костра перед боссом (Audio.json <c>music.bossBonfireRadius</c>).</summary>
        private float bossBonfireRadius = 8f;

        /// <summary>Типы боссов (Configs/Bosses.json), null — файла нет.</summary>
        private IReadOnlyDictionary<string, BossConfig> bossTypes;

        /// <summary>Срез перекрытий над игроком (Configs/FloorCut.json), null — файла нет: срез выключен.</summary>
        private FloorCutConfig floorCut;
        private readonly List<System.IDisposable> subscriptions = new List<System.IDisposable>();

        public LevelConfig Level => level;

        /// <summary>Время этапов загрузки уровня (мс): данные, геометрия, стриминг, объекты — для экрана загрузки и замеров.</summary>
        public static readonly List<(string Stage, long Ms)> LoadTimings = new List<(string, long)>();

        protected override void OnConstruct(IResolver resolver)
        {
            LoadTimings.Clear();
            var loadWatch = System.Diagnostics.Stopwatch.StartNew();
            OnConstructCore(resolver);
            LoadTimings.Add(("data", loadWatch.ElapsedMilliseconds));
        }

        private void OnConstructCore(IResolver resolver)
        {
            var configs = resolver.Resolve<ConfigService>();
            resolver.TryResolve(out items);
            game = configs.Load<GameConfig>(ConfigKeys.Game);
            if (configs.Exists(ColorsAction.Audio.AudioConfig.Key))
                bossBonfireRadius = configs.Load<ColorsAction.Audio.AudioConfig>(ColorsAction.Audio.AudioConfig.Key).Music.BossBonfireRadius;
            if (configs.Exists(BossConfig.Key))
                bossTypes = configs.LoadTable<BossConfig>(BossConfig.Key);
            water = configs.Load<WaterConfig>(WaterConfig.Key);
            if (configs.Exists(GrassConfig.Key))
                hintGrass = configs.Load<GrassConfig>(GrassConfig.Key);
            if (configs.Exists(FoliageConfig.Key))
                foliage = configs.Load<FoliageConfig>(FoliageConfig.Key);
            if (configs.Exists(FloorCutConfig.Key))
                floorCut = configs.Load<FloorCutConfig>(FloorCutConfig.Key);
            var launch = resolver.TryResolve<LaunchOptions>(out var l) ? l : LaunchOptions.None;
            var key = launch.LevelKey(game);
            palette = resolver.Resolve<Palette>();
            resolver.TryResolve(out loading);
            var isWorld = WorldManifest.IsWorldKey(key);
            if (LevelKeys.IsVoxel(key) || isWorld)
            {
                if (isWorld)
                {
                    // Мир из регионов манифеста (Docs/WorldStreaming.html, шаг 2): пока строится целиком, без колец.
                    var world = WorldLayout.Build(configs.Load<WorldManifest>(key), k => configs.Exists(k) ? configs.Load<VoxelLevelData>(k) : null);
                    if (world.Problems.Count > 0)
                        Debug.LogWarning($"Мир {key}: \n" + string.Join("\n", world.Problems), this);
                    voxel = world.Level;
                    worldBuild = world;
                    // настроения локаций: своя земля — до любой постройки, свет и частицы — RegionMoodDriver
                    if (configs.Exists(RegionMoodsConfig.Key))
                    {
                        regionMoods = configs.Load<RegionMoodsConfig>(RegionMoodsConfig.Key);
                        RegionPaint.Apply(voxel, world.Map, regionMoods);
                    }
                    if (configs.Exists(WorldNames.Key))
                        worldNames = configs.Load<WorldNames>(WorldNames.Key);
                    streaming = configs.Exists(StreamingConfig.Key) ? configs.Load<StreamingConfig>(StreamingConfig.Key) : new StreamingConfig();
                }
                else
                {
                    voxel = configs.Load<VoxelLevelData>(key).ToLevel();
                }
                if (voxel.Props.Count > 0)
                    props = configs.LoadTable<PropConfig>(ConfigKeys.Props);
                if (HasSurfaces(voxel))
                {
                    surfaces = configs.LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
                    scatter = configs.Load<ScatterConfig>(ConfigKeys.Scatter);
                    if (configs.Exists(GrassConfig.Key))
                        grass = configs.Load<GrassConfig>(GrassConfig.Key);
                    revealConfig = configs.Load<RevealConfig>(RevealConfig.Key);
                }
                var skipped = new List<string>();
                level = VoxelPlayLayout.ToLevelConfig(voxel, skipped);
                if (skipped.Count > 0)
                    Debug.LogWarning($"Уровень {key}: пропущено в игре —\n" + string.Join("\n", skipped), this);
            }
            else
            {
                level = configs.Load<LevelConfig>(key);
            }

            bootstrap = resolver.Resolve<GameBootstrap>();
            input = resolver.Resolve<GameInput>();
            glyphs = resolver.Resolve<InputGlyphs>();
            session = resolver.Resolve<GameSession>();
            director = resolver.Resolve<CombatDirector>();
            var events = resolver.Resolve<IEventBus>();
            // Отдых у костра (и смерть, если так настроено в Game.json) возрождает всех врагов уровня.
            subscriptions.Add(events.Subscribe<BonfireRested>(RespawnEnemies));
            // Первый отдых у костра раскрывает его зоны мира (повторный ничего не меняет).
            subscriptions.Add(events.Subscribe<BonfireRested>(e => reveal?.Fire(e.BonfireId)));
            if (streaming != null && voxel != null && Application.isPlaying)
            {
                var source = voxel;
                var catalog = props;
                reachTask = System.Threading.Tasks.Task.Run(() => new EnemyReach(source, IsOpenForEnemies,
                    () => session.OpenedShortcuts.Count + session.BrokenCrates.Count + session.OpenedBridges.Count +
                          session.OpenedKeyDoors.Count, catalog));
            }
            subscriptions.Add(events.Subscribe<PlayerRespawned>(() =>
            {
                if (game.RespawnEnemiesOnDeath)
                    RespawnEnemies();
            }));
        }

        private void OnDestroy()
        {
            foreach (var s in subscriptions)
                s.Dispose();
            subscriptions.Clear();
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                BuildEditorPreview();
#endif
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                ClearRoot();
#endif
        }

        /// <summary>Загрузка под экраном загрузки (null или не начата — уровень строится сразу в Start, как раньше).</summary>
        private ColorsAction.States.LevelLoading loading;

        /// <summary>Бюджет кадра стриминга под экраном загрузки, мс: кадры должны идти, но мир — строиться быстро.</summary>
        private const float LoadingBudgetMs = 24f;

        private System.Collections.IEnumerator Start()
        {
            if (!Application.isPlaying || level == null)
                yield break;
            if (loading != null && loading.Active)
            {
                yield return LoadUnderScreen();
                yield break;
            }

            BuildNow();
        }

        /// <summary>
        /// Постройка под экраном загрузки: кадр на показ экрана, геометрия, объекты, затем кольца стриминга вокруг игрока
        /// с увеличенным бюджетом по кадрам (экран живёт). Время стоит, пока не кончится (<see cref="GameTimeScale.SetLoading"/>).
        /// </summary>
        private System.Collections.IEnumerator LoadUnderScreen()
        {
            GameTimeScale.SetLoading(true);
            try
            {
                loading.Report(0.05f, "screen");
                yield return null; // экран загрузки показался
                ClearRoot();
                var w = System.Diagnostics.Stopwatch.StartNew();
                if (voxel != null)
                    BuildVoxelGeometry(voxel);
                else
                    BuildGeometry(level);
                LoadTimings.Add(("geometry", w.ElapsedMilliseconds));
                loading.Report(0.2f, "geometry");
                yield return null;
                while (reachTask != null && !reachTask.IsCompleted)
                    yield return null;
                w.Restart();
                SpawnEntities(level);
                LoadTimings.Add(("entities", w.ElapsedMilliseconds));
                loading.Report(0.3f, "entities");
                yield return null;
                w.Restart();
                var stream = StartStreaming(false);
                if (sleepers != null)
                    sleepers.Sweep();
                if (voxel != null)
                    BuildClimbs(voxel);
                if (stream != null)
                {
                    stream.LoadingBudgetMs = LoadingBudgetMs;
                    // стример берёт фокус у игрока (он уже на своём месте: старт карты или костёр из сохранения)
                    var frames = 0;
                    while (frames < 2 || !stream.Idle)
                    {
                        frames++;
                        var built = stream.Streamer.BuiltChunks.Count;
                        var all = built + stream.Streamer.Pending;
                        loading.Report(0.3f + 0.7f * (all > 0 ? built / (float)all : 0f), "streaming");
                        if (w.Elapsed.TotalSeconds > 60)
                        {
                            Debug.LogWarning("Загрузка: стриминг не успел за 60 с — дальше по ходу игры", this);
                            break;
                        }

                        yield return null;
                    }

                    stream.LoadingBudgetMs = null;
                    LoadTimings.Add(("streaming", w.ElapsedMilliseconds));
                }

                Debug.Log("Загрузка уровня (экран загрузки), мс: " + string.Join(", ", LoadTimings.ConvertAll(s => $"{s.Stage} {s.Ms}")), this);
            }
            finally
            {
                GameTimeScale.SetLoading(false);
                loading.Complete();
            }
        }

        private void BuildNow()
        {
            ClearRoot();
            var w = System.Diagnostics.Stopwatch.StartNew();
            if (voxel != null)
            {
                BuildVoxelGeometry(voxel);
                LoadTimings.Add(("geometry", w.ElapsedMilliseconds));
                w.Restart();
                StartStreaming();
                LoadTimings.Add(("streaming", w.ElapsedMilliseconds));
            }
            else
            {
                BuildGeometry(level);
                LoadTimings.Add(("geometry", w.ElapsedMilliseconds));
            }

            w.Restart();
            SpawnEntities(level);
            LoadTimings.Add(("entities", w.ElapsedMilliseconds));
            // мир по кускам: враги вне полного кольца спят с первого кадра
            if (sleepers != null)
                sleepers.Sweep();
            if (voxel != null)
                BuildClimbs(voxel);
            Debug.Log("Загрузка уровня, мс: " + string.Join(", ", LoadTimings.ConvertAll(s => $"{s.Stage} {s.Ms}")), this);
        }

        /// <summary>
        /// Мир из регионов: стример кусков 64×64 (Docs/WorldStreaming.html, шаг 3). Сразу строит кольца вокруг точки
        /// появления, остальное — по кадрам вокруг игрока.
        /// </summary>
        private WorldStreamView StartStreaming(bool prime = true)
        {
            var view = root != null ? root.GetComponentInChildren<VoxelLevelView>() : null;
            if (streaming == null || view == null || !view.Streamed)
                return null;
            var keys = new HashSet<ChunkKey>();
            foreach (var cell in voxel.Blocks.Keys)
                keys.Add(ChunkKey.Of(cell));
            // куски без блоков, но с объектами (враги, боссы) или центром реквизита (слои реквизита ключуют по нему):
            // иначе стример их не поднимет — реквизит не появится, враги там не проснутся
            foreach (var o in voxel.Objects)
                keys.Add(ChunkKey.Of(o.Cell));
            // высоты кусков: стример строит дальние куски, которые видно с высоты (StreamView)
            var heights = new Dictionary<ChunkKey, (float min, float max)>();
            void Extend(ChunkKey key, float min, float max) =>
                heights[key] = heights.TryGetValue(key, out var h) ? (Mathf.Min(h.min, min), Mathf.Max(h.max, max)) : (min, max);
            foreach (var cell in voxel.Blocks.Keys)
                Extend(ChunkKey.Of(cell), cell.Y, cell.Y + 1f);
            foreach (var box in PropBoxes.Build(voxel, props))
            {
                var key = ChunkKey.Of(Mathf.FloorToInt(box.CenterX), Mathf.FloorToInt(box.CenterZ));
                keys.Add(key);
                Extend(key, box.Base, box.Top);
            }

            var stream = view.gameObject.AddComponent<WorldStreamView>();
            var streamer = new WorldStreamer(keys, streaming);
            streamer.SetHeights(heights);
            stream.Init(streamer, new VoxelStreamLayer(view));
            if (artLayer != null)
                stream.AddLayer(artLayer);
            if (propBlockLayer != null)
                stream.AddLayer(propBlockLayer);
            sleepers = view.gameObject.AddComponent<StreamSleepers>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (prime)
                stream.Prime(PointPosition(level.Spawn));
            sleepers.Init(stream, Sleepers);
            if (prime)
                Debug.Log($"Стриминг: {keys.Count} кусков мира, у точки появления построено {stream.Streamer.BuiltChunks.Count} " +
                          $"({view.MeshChunkCount} кусков меша) за {watch.ElapsedMilliseconds} мс", this);
            return stream;
        }

        /// <summary>Дорожки лазания на кинжалах (раздел climbs карты): выступы на стенах и точки «залезть» у концов.</summary>
        private void BuildClimbs(VoxelLevel source)
        {
            foreach (var problem in ClimbRules.Problems(source))
                Debug.LogWarning("Лазание: " + problem, this);
            foreach (var route in source.Climbs)
            {
                var go = new GameObject($"Climb_{route.Id}");
                go.transform.SetParent(root, false);
                go.AddComponent<ClimbWall>().Init(route, source, worldMaterial);
                bootstrap.Inject(go);
            }
        }

        // ------------------------------------------------------------------ геометрия

        private void ClearRoot()
        {
            var existing = transform.Find("Generated");
            if (existing != null)
            {
                if (Application.isPlaying)
                    Destroy(existing.gameObject);
                else
                    DestroyImmediate(existing.gameObject);
            }

            root = null;
        }

        private void CreateRoot()
        {
            root = new GameObject("Generated").transform;
            root.SetParent(transform, false);
            if (!Application.isPlaying)
                root.gameObject.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
        }

        /// <summary>Воксельный уровень: куски 16×16 по этажам с MeshCollider, цвет блоков — из палитры.</summary>
        private void BuildVoxelGeometry(VoxelLevel source)
        {
            CreateRoot();
            var go = new GameObject("Voxel");
            go.transform.SetParent(root, false);
            go.isStatic = true;
            var view = go.AddComponent<VoxelLevelView>();
            view.BaseMaterial = worldMaterial;
            view.Colliders = true;
            // мир из регионов — меши и коллайдеры только в кольцах вокруг игрока (шаг 3 стриминга)
            view.Streamed = streaming != null && Application.isPlaying;
            // скосы верхних рёбер раскрытых блоков (Reveal.json edges.bevel), коллизия остаётся кубической
            VoxelMesher.Bevel = revealConfig?.Edges?.Bevel ?? 0f;
            var boxes = PropBoxes.Build(source, props);
            // неровный верх раскрытых блоков (Reveal.json edges.relief): меш, трава, россыпь, вид персонажей
            TerrainRelief.Set(surfaces != null ? new TopRelief(source, revealConfig?.Edges?.Relief, boxes) : null);
            var art = surfaces != null ? SurfaceArt.Load(surfaces) : null;
            view.Bind(source, id => palette != null ? palette.Get(id) : Color.white, art);
            // срез перекрытий над игроком (мост, пещера, крыша) — только вид, FloorCut.hlsl
            if (Application.isPlaying && floorCut != null)
                go.AddComponent<FloorCutView>().Init(source, floorCut);
            // серый мир до раскрытия для реквизита и листвы (ColorsAction/Foliage, режим «серое»)
            if (worldMaterial != null && worldMaterial.HasProperty("_BaseColor"))
            {
                WorldGrey = worldMaterial.GetColor("_BaseColor");
                Shader.SetGlobalColor("_WorldGrey", WorldGrey);
            }

            // палитра листвы (Configs/Foliage.json): плющ кита замка и, если включено, листва кита природы
            FoliagePalette.Apply(foliage);
            // палитры листвы по локациям мира (Foliage.json regions), в обычных картах — общая
            FoliagePalette.ApplyRegions(foliage, worldBuild?.Map, grass);
            // номера зон для шейдеров (в мире больше 63 зон — слоты RevealSlots)
            var zones = RevealSlots.ByColumn(source);
            // Разрушаемый реквизит (бочки, малые ящики) — не в общем запечённом куске: свой объект, модель и коллайдер.
            var whole = new List<PropBox>();
            var breakable = new List<PropBox>();
            foreach (var box in boxes)
                (IsBreakable(box) ? breakable : whole).Add(box);
            // у границы с закрытой зоной россыпь и трава реже и ниже (Reveal.json border)
            var border = revealConfig?.Border;
            HashSet<string> withArt;
            if (view.Streamed)
            {
                // мир по кускам: модели реквизита, россыпь и трава — в кольцах стримера (ArtStreamLayer)
                MeshLodByDistance.Distances = streaming.TreeLodDistances;
                artLayer = new ArtStreamLayer(source, props, whole, boxes, surfaces, scatter, grass, border,
                    revealConfig?.Edges?.Rubble, zones, root);
                withArt = artLayer.WithArt;
            }
            else
                withArt = PropArtView.Build(source, props, whole, root, zones);
            BuildPropBlocks(source, withArt);
            BuildBreakableProps(source, breakable, zones);
            if (surfaces == null)
            {
                if (withArt.Count > 0)
                    WorldRevealView.PushAllOpen();
                return;
            }

            if (!view.Streamed)
            {
                // и осыпь у подножия стен и углов уступов (Reveal.json edges.rubble) — той же россыпью
                ScatterView.Build(source, surfaces, boxes, scatter, root, zones, null, border, revealConfig?.Edges?.Rubble);
                // густая трава (Grass.json): GPU instancing, ветер и расступание в шейдере
                GrassField.Build(source, grass, boxes, scatter, root, zones, border);
            }
            if (session != null)
            {
                reveal = new WorldReveal(source, session);
                go.AddComponent<WorldRevealView>().Init(reveal, revealConfig, source);
                foreach (var spot in RevealSpots.Bonfires(source, revealConfig?.Bonfire))
                {
                    var grey = RevealSpots.Unpainted(source, spot, revealConfig.Bonfire.HeightTolerance);
                    if (grey.Count > 0)
                        Debug.LogWarning($"Раскрытие: у костра {spot} {grey.Count} клеток без раскраски — пятна там не видно", this);
                }
                foreach (var problem in RevealTriggers.Problems(source))
                    Debug.LogWarning("Раскрытие: " + problem, this);
            }
            else
                WorldRevealView.PushAllOpen();
        }

        private static bool HasSurfaces(VoxelLevel level)
        {
            foreach (var b in level.Blocks.Values)
            {
                if (b.Surface != null || b.Body != null)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Нераскрашенный мир: на месте каждого реквизита карты (раздел props) — серый блок его размера, сдвига и поворота
        /// (<see cref="PropBoxes"/>). Блокирующий по каталогу — с BoxCollider (мешает проходу), декоративный — без.
        /// Цвет — «без цвета» палитры, материал на <see cref="CurvedWorld.FindLit"/>, чтобы блок изгибался с миром.
        /// У реквизита с моделью (<paramref name="withArt"/>, <see cref="PropArtView"/>) блок невидим: остаётся только коллайдер.
        /// Реквизит с твёрдыми частями (<see cref="PropConfig.Solids"/>: арка, лестница) — по блоку на часть.
        /// </summary>
        private void BuildPropBlocks(VoxelLevel source, HashSet<string> withArt)
        {
            if (source.Props.Count == 0)
                return;
            var parent = new GameObject("Props").transform;
            parent.SetParent(root, false);
            var material = new Material(CurvedWorld.FindLit()) { name = "PropGreybox (runtime)", enableInstancing = true };
            // свет закрытых зон по карте зон столбцов (Reveal.hlsl, WorldRevealView)
            material.EnableKeyword(RevealLightKeyword);
            var color = palette != null ? palette.Get("none") : new Color(0.62f, 0.63f, 0.65f);
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            material.color = color;
            if (Streamed)
            {
                propBlockLayer = StreamedPropBlocks(source, withArt, parent, material);
                return;
            }

            var parts = new List<PropBox>();
            foreach (var whole in PropBoxes.Build(source, props))
            {
                if (IsBreakable(whole))
                    continue;
                parts.Clear();
                PropBoxes.AddSolids(whole, props, parts);
                for (int i = 0; i < parts.Count; i++)
                    BuildPropBlock(parts[i], parts.Count > 1 ? $"Prop_{whole.Id}_{i}" : $"Prop_{whole.Id}", parent, material, withArt);
            }
        }

        /// <summary>
        /// Зона раскрытия разводного моста целиком: мост серый или раскрашен весь, а не по клеткам. Первая зона, которую
        /// раскрывает сам мост (опустил — кольцо от его середины сразу красит его), иначе зона столбца его середины
        /// (<see cref="WorldReveal.BridgeMiddle"/>). 0 — ни того ни другого (по столбцам деталей) или зон нет вовсе
        /// (мир раскрыт целиком); −1 — карта без раскраски (грейбокс): мост остаётся серым.
        /// </summary>
        private int BridgeZone(LevelBridge bridge)
        {
            if (reveal == null || voxel == null)
                return -1;
            if (voxel.Zones.Count == 0)
                return 0;
            // номер для шейдера (_SpecColor.a): в мире больше 63 зон — слот RevealSlots
            for (int i = 0; i < voxel.Zones.Count; i++)
                if (voxel.Zones[i].Trigger == bridge.Id)
                    return RevealSlots.Of(voxel).SlotOf(i + 1);
            var anchor = DrawBridgeShape.AnchorOf(new Int3(bridge.X, 0, bridge.Z), bridge.Yaw);
            var middle = WorldReveal.BridgeMiddle(anchor, bridge.Yaw);
            return RevealSlots.ByColumn(voxel).TryGetValue(new Column(middle.X, middle.Z), out var index) ? index : 0;
        }

        /// <summary>
        /// Мир по кускам: серые блоки и разрушаемый реквизит строит стример (<see cref="PropBlockStreamLayer"/>):
        /// видимые блоки и разрушаемое — в среднем кольце, коллайдеры — только в полном.
        /// </summary>
        private PropBlockStreamLayer StreamedPropBlocks(VoxelLevel source, HashSet<string> withArt, Transform parent, Material material)
        {
            var blockParts = new List<PropBlockStreamLayer.Part>();
            var breakableBoxes = new List<PropBox>();
            var parts = new List<PropBox>();
            foreach (var whole in PropBoxes.Build(source, props))
            {
                if (IsBreakable(whole))
                {
                    breakableBoxes.Add(whole);
                    continue;
                }

                var art = withArt != null && withArt.Contains(whole.Id);
                parts.Clear();
                PropBoxes.AddSolids(whole, props, parts);
                for (int i = 0; i < parts.Count; i++)
                {
                    // у реквизита с моделью блок невидим: нужен только как коллайдер, и только блокирующий
                    if (art && !parts[i].Blocking)
                        continue;
                    blockParts.Add(new PropBlockStreamLayer.Part(parts[i],
                        parts.Count > 1 ? $"Prop_{whole.Id}_{i}" : $"Prop_{whole.Id}", !art));
                }
            }

            Transform breakableParent = null;
            var variants = new Dictionary<string, int>();
            foreach (var p in source.Props)
                variants[p.Id] = p.Variant;
            var zones = RevealSlots.ByColumn(source);
            return new PropBlockStreamLayer(blockParts, breakableBoxes,
                (part, colliderOnly) =>
                {
                    var go = BuildPropBlock(part.Box, part.Name, parent, material, null);
                    if (go == null)
                        return null;
                    if (colliderOnly)
                        go.GetComponent<MeshRenderer>().enabled = false;
                    else if (go.TryGetComponent<Collider>(out var c))
                        c.enabled = false; // коллайдер включит полное кольцо
                    return go;
                },
                box =>
                {
                    if (breakableParent == null)
                    {
                        breakableParent = new GameObject("BreakableProps").transform;
                        breakableParent.SetParent(root, false);
                    }

                    return BuildBreakable(source, box, variants, breakableParent, zones);
                });
        }

        private bool IsBreakable(PropBox box) => props != null && props.TryGetValue(box.Type, out var t) && t.Breakable;

        /// <summary>
        /// Разрушаемый реквизит (<see cref="PropConfig.Breakable"/>): объект <see cref="BreakableProp"/> в начале корня
        /// со своей моделью (<see cref="PropArtView.BuildOne"/>) и коллайдером. Разбитые раньше не строятся.
        /// </summary>
        private void BuildBreakableProps(VoxelLevel source, List<PropBox> boxes, Dictionary<Column, int> zones)
        {
            if (boxes.Count == 0)
                return;
            if (Streamed)
                return; // мир по кускам: строит PropBlockStreamLayer
            var parent = new GameObject("BreakableProps").transform;
            parent.SetParent(root, false);
            var variants = new Dictionary<string, int>();
            foreach (var p in source.Props)
                variants[p.Id] = p.Variant;
            foreach (var box in boxes)
                BuildBreakable(source, box, variants, parent, zones);
        }

        private Material breakableGreybox;

        /// <summary>Один разрушаемый реквизит; null — разбит раньше.</summary>
        private GameObject BuildBreakable(VoxelLevel source, PropBox box, Dictionary<string, int> variants, Transform parent,
            Dictionary<Column, int> zones)
        {
            {
                if (Application.isPlaying && session != null && session.BrokenCrates.Contains(box.Id))
                    return null;
                var go = new GameObject($"Breakable_{box.Id}");
                go.transform.SetParent(parent, false);
                var model = PropArtView.BuildOne(source, props, box, variants.TryGetValue(box.Id, out var v) ? v : 0, go.transform, zones);
                if (model == null && breakableGreybox == null)
                {
                    breakableGreybox = new Material(CurvedWorld.FindLit()) { name = "PropGreybox (runtime)" };
                    breakableGreybox.EnableKeyword(RevealLightKeyword);
                    var grey = palette != null ? palette.Get("none") : new Color(0.62f, 0.63f, 0.65f);
                    if (breakableGreybox.HasProperty("_BaseColor"))
                        breakableGreybox.SetColor("_BaseColor", grey);
                }

                var type = props[box.Type];
                go.AddComponent<BreakableProp>().Init(box, Palette.Parse(type.Icon), model, breakableGreybox);
                if (Application.isPlaying && bootstrap != null)
                    bootstrap.Inject(go);
                return go;
            }
        }

        private static GameObject BuildPropBlock(PropBox box, string name, Transform parent, Material material, HashSet<string> withArt)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(box.CenterX, box.Base + box.Size.H * 0.5f, box.CenterZ);
            go.transform.localRotation = Quaternion.Euler(0f, box.Yaw, 0f);
            go.transform.localScale = new Vector3(box.Size.W, box.Size.H, box.Size.D);
            go.isStatic = true;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            var art = withArt != null && withArt.Contains(box.Id);
            if (art)
                renderer.enabled = false;
            if (!box.Blocking && art)
            {
                if (Application.isPlaying)
                    Destroy(go);
                else
                    DestroyImmediate(go);
                return null;
            }

            if (!box.Blocking)
            {
                var collider = go.GetComponent<Collider>();
                if (Application.isPlaying)
                    Destroy(collider);
                else
                    DestroyImmediate(collider);
            }

            return go;
        }

        private void BuildGeometry(LevelConfig config)
        {
            CreateRoot();

            for (int cz = 0; cz < config.Length; cz += ChunkSize)
            for (int cx = 0; cx < config.Width; cx += ChunkSize)
            {
                var mesh = BuildChunk(config, cx, cz);
                if (mesh == null)
                    continue;
                var go = new GameObject($"Chunk_{cx / ChunkSize}_{cz / ChunkSize}");
                go.transform.SetParent(root, false);
                go.isStatic = true;
                go.hideFlags = root.gameObject.hideFlags;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = worldMaterial;
                r.shadowCastingMode = ShadowCastingMode.On;
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
        }

        /// <summary>
        /// Верх столбика — четырёхугольник по высотам углов (<see cref="LevelConfig.TopCorners"/>): перепады до
        /// SlopeMaxStep становятся слопами. Боковые грани — только там, где сосед ниже, от его кромки до своей.
        /// UV в мировых метрах, текстура рисует тонкую рамку на каждом кубе 1×1.
        /// </summary>
        private static Mesh BuildChunk(LevelConfig config, int cx, int cz)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int z = cz; z < Mathf.Min(cz + ChunkSize, config.Length); z++)
            for (int x = cx; x < Mathf.Min(cx + ChunkSize, config.Width); x++)
            {
                if (config.HeightSteps(x, z) == LevelConfig.Hole)
                    continue;
                config.TopCorners(x, z, out var h00, out var h01, out var h11, out var h10);

                // Верх (возможно, наклонный).
                Top(verts, normals, uvs, tris,
                    new Vector3(x, h00, z), new Vector3(x, h01, z + 1), new Vector3(x + 1, h11, z + 1), new Vector3(x + 1, h10, z));

                // Бока: -X, +X, -Z, +Z. Кромка соседа берётся по его углам на общей стороне.
                Side(config, verts, normals, uvs, tris, x, z, -1, 0, h00, h01);
                Side(config, verts, normals, uvs, tris, x, z, 1, 0, h10, h11);
                Side(config, verts, normals, uvs, tris, x, z, 0, -1, h00, h10);
                Side(config, verts, normals, uvs, tris, x, z, 0, 1, h01, h11);
            }

            if (verts.Count == 0)
                return null;
            var mesh = new Mesh { name = $"LevelChunk_{cx}_{cz}", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static void Top(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t,
            Vector3 p00, Vector3 p01, Vector3 p11, Vector3 p10)
        {
            // Диагональ выбираем так, чтобы излом шёл вдоль слопа, а не поперёк (меньше "седла").
            var splitMain = Mathf.Abs(p00.y - p11.y) <= Mathf.Abs(p01.y - p10.y);
            if (splitMain)
            {
                Tri(v, n, uv, t, p00, p01, p11);
                Tri(v, n, uv, t, p00, p11, p10);
            }
            else
            {
                Tri(v, n, uv, t, p00, p01, p10);
                Tri(v, n, uv, t, p01, p11, p10);
            }
        }

        private static void Tri(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t, Vector3 a, Vector3 b, Vector3 c)
        {
            var i = v.Count;
            var normal = Vector3.Cross(b - a, c - a).normalized;
            v.Add(a); v.Add(b); v.Add(c);
            n.Add(normal); n.Add(normal); n.Add(normal);
            uv.Add(new Vector2(a.x, a.z)); uv.Add(new Vector2(b.x, b.z)); uv.Add(new Vector2(c.x, c.z));
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        /// <param name="ownA">Высота своего угла в начале стороны (меньшая координата вдоль стороны).</param>
        /// <param name="ownB">Высота своего угла в конце стороны.</param>
        private static void Side(LevelConfig config, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t,
            int x, int z, int dx, int dz, float ownA, float ownB)
        {
            var nx = x + dx;
            var nz = z + dz;
            float nbA, nbB;
            if (config.InBounds(nx, nz) && config.HeightSteps(nx, nz) != LevelConfig.Hole)
            {
                config.TopCorners(nx, nz, out var m00, out var m01, out var m11, out var m10);
                // Общая сторона у соседа — противоположная.
                if (dx == -1) { nbA = m10; nbB = m11; }
                else if (dx == 1) { nbA = m00; nbB = m01; }
                else if (dz == -1) { nbA = m01; nbB = m11; }
                else { nbA = m00; nbB = m10; }
            }
            else
            {
                nbA = nbB = -config.Depth;
            }

            var loA = Mathf.Min(nbA, ownA);
            var loB = Mathf.Min(nbB, ownB);
            if (ownA <= loA + 1e-4f && ownB <= loB + 1e-4f)
                return;

            // Точки стороны: A — меньшая координата вдоль стороны.
            Vector3 a, b;
            if (dx != 0)
            {
                var sx = dx < 0 ? x : x + 1;
                a = new Vector3(sx, 0, z);
                b = new Vector3(sx, 0, z + 1);
            }
            else
            {
                var sz = dz < 0 ? z : z + 1;
                a = new Vector3(x, 0, sz);
                b = new Vector3(x + 1, 0, sz);
            }

            var aLo = new Vector3(a.x, loA, a.z);
            var aHi = new Vector3(a.x, ownA, a.z);
            var bLo = new Vector3(b.x, loB, b.z);
            var bHi = new Vector3(b.x, ownB, b.z);
            var normal = new Vector3(dx, 0, dz);
            var along = dx != 0 ? z : x;

            // Обход по часовой, если смотреть снаружи (с нормали).
            var flip = (dx == -1) || (dz == 1);
            var i = v.Count;
            if (!flip)
            {
                v.Add(aLo); v.Add(aHi); v.Add(bHi); v.Add(bLo);
                uv.Add(new Vector2(along, loA)); uv.Add(new Vector2(along, ownA));
                uv.Add(new Vector2(along + 1, ownB)); uv.Add(new Vector2(along + 1, loB));
            }
            else
            {
                v.Add(bLo); v.Add(bHi); v.Add(aHi); v.Add(aLo);
                uv.Add(new Vector2(along + 1, loB)); uv.Add(new Vector2(along + 1, ownB));
                uv.Add(new Vector2(along, ownA)); uv.Add(new Vector2(along, loA));
            }

            for (int k = 0; k < 4; k++)
                n.Add(normal);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        // ------------------------------------------------------------------ объекты

        public Vector3 CellPosition(int x, int z) => new Vector3(x + 0.5f, level.SurfaceHeight(x, z, 0.5f, 0.5f), z + 0.5f);

        /// <summary>Место объекта: высота опоры из точки (воксельный уровень) или с карты высот.</summary>
        public Vector3 PointPosition(LevelPoint p) =>
            p.Y.HasValue ? new Vector3(p.X + 0.5f, p.Y.Value, p.Z + 0.5f) : CellPosition(p.X, p.Z);

        private void SpawnEntities(LevelConfig config)
        {
            if (player != null)
            {
                var spawn = PointPosition(config.Spawn);
                player.Teleport(spawn, config.Spawn.Yaw);
                player.SetSpawn(spawn, config.Spawn.Yaw);
            }

            var pickups = new Pickup[config.Items.Count];
            for (int i = 0; i < config.Items.Count; i++)
            {
                var item = config.Items[i];
                // Островок травы под предметом остаётся и после подбора (и после загрузки сохранения).
                SpawnItemGrass(item.Item, PointPosition(item));
                // Уже подобран (сохранение): на месте пусто.
                if (session != null && session.PickedItems.Contains(item.SaveId))
                    continue;
                var go = new GameObject($"Pickup_{item.Item}");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(PointPosition(item), Quaternion.Euler(0, item.Yaw, 0));
                pickups[i] = go.AddComponent<Pickup>();
                pickups[i].Init(item.Item, item.SaveId);
                // Ключ на земле (на арене врага, с которого он будет падать): открывает свою дверь.
                if (!string.IsNullOrEmpty(item.Key))
                    pickups[i].InitKey(item.Key);
                bootstrap.Inject(go);
            }

            SpawnGroundKeys();

            if (dummyPrefab != null)
            {
                foreach (var d in config.Dummies)
                {
                    var go = Instantiate(dummyPrefab, PointPosition(d), Quaternion.Euler(0, d.Yaw, 0), root);
                    go.name = "TrainingDummy";
                    bootstrap.Inject(go);
                }
            }

            SpawnEnemies(config);
            SpawnBosses(config);

            // Двери-срезки: открываются только с лицевой стороны (yaw), дальше открыты навсегда. Стоящие вплотную
            // в линию — одна широкая дверь (ShortcutDoorGroups); doors[i] — дверь, в которую попала клетка i.
            var doors = new ShortcutDoor[config.Doors.Count];
            foreach (var group in ShortcutDoorGroups.Build(config.Doors))
            {
                var first = config.Doors[group.Doors[0]];
                var ids = new string[group.Width];
                for (int k = 0; k < ids.Length; k++)
                    ids[k] = config.Doors[group.Doors[k]].Id;
                var position = PointPosition(first) + new Vector3(group.CenterX - first.X, 0f, group.CenterZ - first.Z);
                var go = new GameObject($"ShortcutDoor_{first.Id}" + (group.Width > 1 ? $"_x{group.Width}" : ""));
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(position, Quaternion.Euler(0, group.Yaw, 0));
                var door = go.AddComponent<ShortcutDoor>();
                door.Init(ids, first.Height, worldMaterial);
                foreach (var i in group.Doors)
                    doors[i] = door;
                bootstrap.Inject(go);
            }

            SpawnHints(config, pickups, doors);

            // Двери на ключ: открываются с любой стороны ключом, который выпадает из врага (LevelEnemy.Key). Стоящие
            // вплотную в линию — одна широкая дверь (KeyDoorGroups): один замок, один ключ от любой клетки.
            foreach (var group in KeyDoorGroups.Build(config.KeyDoors))
            {
                var first = config.KeyDoors[group.Doors[0]];
                var ids = new string[group.Width];
                for (int k = 0; k < ids.Length; k++)
                    ids[k] = config.KeyDoors[group.Doors[k]].Id;
                var position = PointPosition(first) + new Vector3(group.CenterX - first.X, 0f, group.CenterZ - first.Z);
                var go = new GameObject($"KeyDoor_{first.Id}" + (group.Width > 1 ? $"_x{group.Width}" : ""));
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(position, Quaternion.Euler(0, group.Yaw, 0));
                go.AddComponent<KeyDoor>().Init(ids, first.Height, worldMaterial);
                bootstrap.Inject(go);
            }

            // Стопки ломаемых ящиков: закрывают проход, пока их не разобьют мечом (Configs/Crates.json).
            foreach (var c in config.Crates)
            {
                if (session != null && session.BrokenCrates.Contains(c.Id))
                    continue;
                var go = new GameObject($"Crates_{c.Id}");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(PointPosition(c), Quaternion.Euler(0, CrateStackShape.SnapYaw(c.Yaw), 0));
                go.AddComponent<CrateStack>().Init(c.Id, c.Height, worldMaterial);
                bootstrap.Inject(go);
            }

            // Разводные мосты: дальняя створка поднята на цепи, выстрел из дробовика её опускает (Configs/Bridges.json).
            foreach (var b in config.Bridges)
            {
                var go = new GameObject($"Bridge_{b.Id}");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(PointPosition(b), Quaternion.Euler(0, DrawBridgeShape.SnapYaw(b.Yaw), 0));
                var drawBridge = go.AddComponent<DrawBridge>();
                drawBridge.Init(b.Id, worldMaterial, BridgeZone(b));
                // Створка легла на берег — раскрыть зоны, у которых мост триггер (кольцо от середины моста).
                drawBridge.Lowered += lowered => reveal?.Fire(lowered.Id);
                bootstrap.Inject(go);
            }

            // Цветные барьеры (заглушка): убираются на E / X, если есть оружие их цвета; соседние одного цвета — вместе.
            var barriers = new List<ColorBarrier>();
            foreach (var b in config.Barriers)
            {
                var go = new GameObject($"Barrier_{b.Id}");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(PointPosition(b), Quaternion.identity);
                var barrier = go.AddComponent<ColorBarrier>();
                barrier.Init(b.Id, b.Color, b.Height, worldMaterial);
                barriers.Add(barrier);
                bootstrap.Inject(go);
            }

            ColorBarrier.BuildGroups(barriers);

            // Переходы по точкам (заглушка): лифт, кольца шуангоу, плот — по объекту на каждый рабочий конец.
            foreach (var l in config.Links)
            {
                var a = PointPosition(l.A);
                var bEnd = PointPosition(l.B);
                SpawnLinkEnd(l, true, a, bEnd);
                if (l.TwoWay)
                    SpawnLinkEnd(l, false, bEnd, a);
            }

            // Сундуки с ресурсами: открываются на E / X, ресурс летит к игроку. Открытые стоят открытыми.
            foreach (var c in config.Chests)
            {
                var go = new GameObject($"Chest_{c.Id}");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(PointPosition(c), Quaternion.Euler(0, c.Yaw, 0));
                go.AddComponent<Chest>().Init(c.Id, c.Item, c.Count, worldMaterial);
                bootstrap.Inject(go);
            }

            // Костры: отдых, возрождение врагов, точка возрождения, апгрейды оружия.
            foreach (var b in config.Bonfires)
            {
                var go = new GameObject($"Bonfire_{b.Id}");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(PointPosition(b), Quaternion.Euler(0, b.Yaw, 0));
                go.AddComponent<Bonfire>().Init(b.Id, RestPoint(config, b), b.Yaw, worldMaterial);
                bootstrap.Inject(go);
                // Сохранение: игрок просыпается у последнего костра, после смерти появляется там же.
                if (player != null && session != null && b.Id == session.LastBonfire)
                {
                    var rest = RestPoint(config, b);
                    player.Teleport(rest, b.Yaw);
                    player.SetSpawn(rest, b.Yaw);
                    LastBonfirePosition = PointPosition(b);
                }
            }

            SpawnBossBonfireZones(config);
            BuildEdgeWalls(config);

            if (worldBuild != null && regionMoods != null && Application.isPlaying && GetComponent<RegionMoodDriver>() == null)
                gameObject.AddComponent<RegionMoodDriver>().Init(regionMoods, worldBuild, reveal);

            // Отладка мира: имя локации, имена костров, карта на M (только редактор и dev-сборка).
            if (worldBuild != null && worldDebug == null)
                worldDebug = WorldDebugView.Create(transform, worldBuild, worldNames, palette);
        }

        /// <summary>Боссы карты (Configs/Bosses.json). Побеждённый не появляется — на его месте лежит невзятая награда.</summary>
        private void SpawnBosses(LevelConfig config)
        {
            bosses.Clear();
            if (config.Bosses.Count == 0)
                return;
            var playerMesh = player != null ? player.Deformer : null;
            var mesh = playerMesh != null && playerMesh.SourceMesh != null
                ? playerMesh.SourceMesh
                : playerMesh != null ? playerMesh.GetComponent<MeshFilter>().sharedMesh : null;
            var materials = playerMesh != null ? playerMesh.GetComponent<Renderer>().sharedMaterials : null;
            foreach (var b in config.Bosses)
            {
                if (session != null && session.DefeatedBosses.Contains(b.Id))
                {
                    SpawnBossDrop(b, PointPosition(b));
                    continue;
                }

                if (mesh == null)
                    continue;
                var boss = BossController.Spawn(b, PointPosition(b), root, bootstrap, mesh, materials);
                bosses.Add(boss);
                var spawnPoint = b;
                boss.Defeated += at =>
                {
                    session?.DefeatedBosses.Add(spawnPoint.Id);
                    // Зоны мира босса раскрывает подбор его награды (WorldReveal.Check), а не сама победа;
                    // награды нет — раскрывает победа.
                    if (!SpawnBossDrop(spawnPoint, at))
                        reveal?.Fire(spawnPoint.Id);
                };
            }
        }

        /// <summary>
        /// Награда за босса (Bosses.json <c>drop</c>) на земле, пока её не подобрали (<see cref="LevelBoss.DropSaveId"/>).
        /// Подбирается сценой подбора (Items.json <c>pickupScene</c>), её подбор раскрывает зоны босса.
        /// false — награды у босса нет.
        /// </summary>
        private bool SpawnBossDrop(LevelBoss boss, Vector3 position)
        {
            if (bossTypes == null || !bossTypes.TryGetValue(boss.Type ?? string.Empty, out var type) || type == null || string.IsNullOrEmpty(type.Drop))
                return false;
            // Без сессии награду не подобрать (её подбор не запишется) — пусть зоны раскроет победа.
            if (root == null || session == null)
                return false;
            SpawnItemGrass(type.Drop, position);
            if (session.PickedItems.Contains(boss.DropSaveId))
                return true;
            var go = new GameObject($"Pickup_{type.Drop}");
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, boss.Yaw, 0f));
            go.AddComponent<Pickup>().Init(type.Drop, boss.DropSaveId);
            bootstrap.Inject(go);
            return true;
        }

        /// <summary>
        /// Костры перед боссом: рядом с ними нет музыки, пока ближайший к костру босс карты не побеждён
        /// (<see cref="BossBonfireZone"/>). Босса на карте нет — тишина всегда.
        /// </summary>
        private void SpawnBossBonfireZones(LevelConfig config)
        {
            foreach (var b in config.Bonfires)
            {
                if (!b.BeforeBoss)
                    continue;
                string bossId = null;
                var best = float.MaxValue;
                foreach (var boss in config.Bosses)
                {
                    var d = (boss.X - b.X) * (boss.X - b.X) + (boss.Z - b.Z) * (boss.Z - b.Z);
                    if (d < best)
                    {
                        best = d;
                        bossId = boss.Id;
                    }
                }

                var id = bossId;
                BossBonfireZone.Create(root, b.Id, PointPosition(b), bossBonfireRadius,
                    () => id == null || session == null || !session.DefeatedBosses.Contains(id));
            }
        }

        /// <summary>Костёр, у которого игрок проснулся (из сохранения), null — сохранения нет или костра нет на карте.</summary>
        public Vector3? LastBonfirePosition { get; private set; }

        private void SpawnLinkEnd(LevelLink link, bool endA, Vector3 at, Vector3 other)
        {
            var go = new GameObject($"Link_{link.Id}_{(endA ? "A" : "B")}");
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(at, Quaternion.identity);
            go.AddComponent<PassageLink>().Init(link, endA, other, worldMaterial);
            bootstrap.Inject(go);
        }

        /// <summary>
        /// Ключи, которые лежали на земле при сохранении (<see cref="GameSession.GroundKeys"/>): кладутся на те же места.
        /// Уже подобранные и потраченные не создаются.
        /// </summary>
        private void SpawnGroundKeys()
        {
            if (session == null)
                return;
            foreach (var pair in session.GroundKeys)
            {
                var door = pair.Key;
                if (!session.DroppedKeys.Contains(door) || session.OpenedKeyDoors.Contains(door) || session.HasKey(door))
                    continue;
                var spot = pair.Value;
                var go = new GameObject($"Key_{door}");
                go.transform.SetParent(root, false);
                go.transform.SetPositionAndRotation(new Vector3(spot.X, spot.Y, spot.Z), Quaternion.Euler(0f, spot.Yaw, 0f));
                go.AddComponent<Pickup>().InitKey(door);
                bootstrap.Inject(go);
            }
        }

        /// <summary>Враги: тело — тот же скруглённый куб, что у игрока (исходный меш и материалы берём у него).</summary>
        private void SpawnEnemies(LevelConfig config)
        {
            enemies.Clear();
            if (player == null || config.Enemies.Count == 0)
                return;
            var playerMesh = player.Deformer;
            var mesh = playerMesh != null && playerMesh.SourceMesh != null
                ? playerMesh.SourceMesh
                : playerMesh != null ? playerMesh.GetComponent<MeshFilter>().sharedMesh : null;
            var materials = playerMesh != null ? playerMesh.GetComponent<Renderer>().sharedMaterials : null;
            if (mesh == null)
                return;
            if (reach == null && reachTask != null)
            {
                reach = reachTask.Result;
                reachTask = null;
            }
            if (voxel != null && reach == null)
                reach = new EnemyReach(voxel, IsOpenForEnemies,
                    () => session.OpenedShortcuts.Count + session.BrokenCrates.Count + session.OpenedBridges.Count +
                          session.OpenedKeyDoors.Count, props);
            foreach (var e in config.Enemies)
            {
                var enemy = EnemyController.Spawn(e.Type, PointPosition(e), e.Yaw, root, bootstrap, mesh, materials,
                    e.Color, e.AggroRadius, reach, e.AlertRadius, e.ViewAngle);
                enemies.Add(enemy);
                // Смерть врага раскрывает его зоны мира (возрождённый у костра враг — уже ничего).
                if (!string.IsNullOrEmpty(e.Id))
                {
                    var id = e.Id;
                    enemy.Died += _ => reveal?.Fire(id);
                }
                // Ключ выпадает один раз: возрождённый у костра враг его уже не носит.
                if (!string.IsNullOrEmpty(e.Key) && !session.DroppedKeys.Contains(e.Key) && !session.OpenedKeyDoors.Contains(e.Key))
                {
                    enemy.KeyDoor = e.Key;
                    enemy.Died += DropKey;
                }
            }
        }

        /// <summary>Враг с ключом погиб: ключ ложится на пол под ним и лежит, пока игрок его не подберёт.</summary>
        private void DropKey(EnemyController enemy)
        {
            var door = enemy.KeyDoor;
            // Утонул или упал ниже дна: ключ лёг бы туда, где его не достать. Возрождённый у костра враг понесёт его снова.
            if (string.IsNullOrEmpty(door) || root == null || enemy.FellOut || !session.DroppedKeys.Add(door))
                return;
            var position = enemy.transform.position;
            // Враг мог погибнуть в воздухе (отброшен ударом): ключ опускается на пол под ним.
            var mask = ~(1 << EnemyController.EnemyLayer);
            if (!Physics.Raycast(position + Vector3.up * 0.5f, Vector3.down, out var hit, 30f, mask, QueryTriggerInteraction.Ignore))
            {
                // Погиб над пропастью: ключ лёг бы туда, где его не достать, а дверь не открылась бы никогда.
                // Не роняем — возрождённый у костра враг снова понесёт ключ.
                session.DroppedKeys.Remove(door);
                return;
            }

            position = hit.point;
            // Сохранение: ключ снова ляжет сюда, если его не подобрать до выхода.
            session.GroundKeys[door] = new GroundSpot(position.x, position.y, position.z, enemy.transform.eulerAngles.y);
            var go = new GameObject($"Key_{door}");
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, enemy.transform.eulerAngles.y, 0f));
            go.AddComponent<Pickup>().InitKey(door);
            bootstrap.Inject(go);
        }

        /// <summary>Открыт ли проход для врагов: дверь-срезка или дверь на ключ открыта, ящики разбиты, мост опущен.</summary>
        private bool IsOpenForEnemies(string id) =>
            session.OpenedShortcuts.Contains(id) || session.BrokenCrates.Contains(id) || session.OpenedBridges.Contains(id) ||
            session.OpenedKeyDoors.Contains(id);

        /// <summary>
        /// Все враги уровня заново на своих местах и в исходном состоянии (живые убираются, погибшие возвращаются).
        /// Очередь атак <see cref="CombatDirector"/> и фиксация игрока сбрасываются, новые враги не помнят игрока.
        /// </summary>
        public void RespawnEnemies()
        {
            if (!Application.isPlaying || level == null || root == null)
                return;
            if (player != null && player.LockOn != null)
                player.LockOn.Release();
            foreach (var e in enemies)
            {
                if (e == null)
                    continue;
                // Сразу выключаем: Destroy сработает в конце кадра, а старый враг не должен успеть встать в очередь атак.
                e.gameObject.SetActive(false);
                Destroy(e.gameObject);
            }

            enemies.Clear();
            director?.Clear();
            SpawnEnemies(level);
            // мир по кускам: новые враги вне полного кольца сразу спят (иначе упадут сквозь непостроенный пол)
            if (sleepers != null)
                sleepers.Sweep();
        }

        /// <summary>Под предметом на земле (кроме ключа и второй руки — щит лежит вместе с мечом) — островок травы, как у точек подсказок, но ниже и с пустой серединой.</summary>
        private void SpawnItemGrass(string itemId, Vector3 position)
        {
            var grassConfig = grass ?? hintGrass;
            if (grassConfig == null || root == null || items == null || !items.Exists(itemId) || items.Get(itemId).Kind == ItemKind.Key
                || items.IsOffhandOnly(itemId))
                return;
            var patch = GrassPatch.Create(root, position, ItemGrassRadius, ItemGrassHeight, ItemGrassClear, grassConfig);
            patch.name = "ItemGrass_" + itemId;
        }

        private const float ItemGrassRadius = 0.8f;
        private const float ItemGrassHeight = 0.5f;
        private const float ItemGrassClear = 0.25f;

        /// <summary>
        /// Подсказки на полу. Привязанные к предметам и дверям (<see cref="HintTargets"/>) гаснут навсегда, когда всё
        /// подобрано / открыто; выполненные (<see cref="GameSession.CompletedHints"/>) не создаются вовсе.
        /// </summary>
        private void SpawnHints(LevelConfig config, Pickup[] pickups, ShortcutDoor[] doors)
        {
            var itemIndices = new List<int>();
            var doorIndices = new List<int>();
            foreach (var hint in config.Hints)
            {
                if (session != null && session.CompletedHints.Contains(hint.Id))
                    continue;
                var marker = HintMarker.Create(root, PointPosition(hint), hint.Action, glyphs, hintFont, hint.Yaw, grass ?? hintGrass);
                hints.Add(marker);
                HintTargets.Resolve(config, hint, itemIndices, doorIndices);
                if (itemIndices.Count == 0 && doorIndices.Count == 0)
                    continue;

                var boundPickups = new List<Pickup>();
                foreach (var i in itemIndices)
                    boundPickups.Add(pickups[i]);
                var boundDoors = new List<ShortcutDoor>();
                foreach (var i in doorIndices)
                    if (!boundDoors.Contains(doors[i]))
                        boundDoors.Add(doors[i]);
                var id = hint.Id;
                marker.BindTargets(() =>
                {
                    // Подобранный предмет уничтожается (== null), дверь остаётся открытой.
                    foreach (var p in boundPickups)
                        if (p != null && p.Available)
                            return false;
                    foreach (var d in boundDoors)
                        if (d != null && !d.IsOpen)
                            return false;
                    return true;
                }, () => session?.CompletedHints.Add(id),
                    boundPickups.Count == 0 && hint.Action == "interact" ? HintMarker.OpenKey : null);
            }
        }

        /// <summary>
        /// Где игрок появляется после смерти у костра: соседняя клетка в сторону его поворота (yaw), если на неё можно
        /// встать; иначе — рядом с костром в ту же сторону.
        /// </summary>
        private Vector3 RestPoint(LevelConfig config, LevelBonfire b)
        {
            var yaw = b.Yaw * Mathf.Deg2Rad;
            var dx = Mathf.RoundToInt(Mathf.Sin(yaw));
            var dz = Mathf.RoundToInt(Mathf.Cos(yaw));
            int x = b.X + dx, z = b.Z + dz;
            var own = PointPosition(b);
            if (voxel != null)
            {
                if ((dx != 0 || dz != 0) && VoxelPlayLayout.TryStandNear(voxel, x, z, own.y, 0.3f, out var h))
                    return new Vector3(x + 0.5f, h, z + 0.5f);
            }
            else if ((dx != 0 || dz != 0) && config.InBounds(x, z) && config.HeightSteps(x, z) != LevelConfig.Hole)
            {
                var p = CellPosition(x, z);
                if (Mathf.Abs(p.y - own.y) <= 0.3f)
                    return p;
            }

            return own + new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)) * 1.1f;
        }

        /// <summary>Невидимые стены по внешнему краю карты (<see cref="LevelEdgeWalls"/>): с уровня не упасть.</summary>
        private void BuildEdgeWalls(LevelConfig config)
        {
            var walls = new GameObject("EdgeWalls").transform;
            walls.SetParent(root, false);
            var i = 0;
            var offset = Vector3.zero;
            List<WallBox> boxes;
            float killHeight;
            if (voxel != null)
            {
                var (min, max) = voxel.Bounds();
                offset = new Vector3(min.X, 0f, min.Z);
                boxes = LevelEdgeWalls.Build(max.X - min.X + 1, max.Z - min.Z + 1, min.Y - 2f, max.Y + 1 + LevelEdgeWalls.Headroom);
                killHeight = LevelEdgeWalls.KillHeight(min.Y);
                killHeight = BuildWater(min.X, min.Z, max.X + 1, max.Z + 1, min.Y, killHeight);
            }
            else
            {
                boxes = LevelEdgeWalls.Build(config);
                killHeight = LevelEdgeWalls.KillHeight(config);
                killHeight = BuildWater(0f, 0f, config.Width, config.Length, -config.Depth, killHeight);
            }

            // Провалился в дыру ниже дна мира — смерть и возрождение у костра.
            // Через контроллер: PlayerDamageReceiver добавляется в его Start и к этому моменту может ещё не появиться.
            if (player != null)
                player.KillHeight = killHeight;

            foreach (var w in boxes)
            {
                var go = new GameObject($"Wall{i++}");
                go.transform.SetParent(walls, false);
                go.isStatic = true;
                go.AddComponent<EdgeWall>();
                var box = go.AddComponent<BoxCollider>();
                box.center = offset + new Vector3(w.CenterX, w.CenterY, w.CenterZ);
                box.size = new Vector3(w.SizeX, w.SizeY, w.SizeZ);
            }
        }

/// <summary>
        /// Вода вокруг карты (<see cref="Water"/>, Configs/Water.json). Возвращает высоту смерти с учётом воды:
        /// упавший в воду тонет, как только скрылся под поверхностью (<see cref="WaterLayout.KillHeight"/>).
        /// </summary>
        private float BuildWater(float minX, float minZ, float maxX, float maxZ, float bottom, float killHeight)
        {
            if (water == null || !water.Enabled)
                return killHeight;
            var layout = WaterLayout.Build(water, minX, minZ, maxX, maxZ, bottom);
            var go = new GameObject("Water");
            go.transform.SetParent(root, false);
            go.AddComponent<Water>().Init(water, layout, player != null ? player.transform : null,
                BuildShore(minX, minZ, maxX, maxZ, bottom));
            return WaterLayout.KillHeight(killHeight, layout);
        }

        /// <summary>
        /// Расстояние до берега для пены и мелководья: суша — клетки, где у поверхности воды стоит твёрдый блок
        /// (воксельная карта) или вся карта (карта высот — её дно сплошное).
        /// </summary>
        private WaterShore BuildShore(float minX, float minZ, float maxX, float maxZ, float bottom)
        {
            var cellsX = Mathf.RoundToInt(maxX - minX);
            var cellsZ = Mathf.RoundToInt(maxZ - minZ);
            var maxDistance = Mathf.Max(2f, water.DepthFade * 2f, water.FoamWidth * 2f);
            if (voxel == null)
                return WaterShore.Build(minX, minZ, cellsX, cellsZ, (x, z) => true, maxDistance);
            var y = Mathf.FloorToInt(bottom + Mathf.Max(0f, water.SurfaceAboveBottom));
            var x0 = Mathf.RoundToInt(minX);
            var z0 = Mathf.RoundToInt(minZ);
            return WaterShore.Build(minX, minZ, cellsX, cellsZ, (x, z) => voxel.IsSolid(new Int3(x0 + x, y, z0 + z)), maxDistance);
        }

#if UNITY_EDITOR
        private void BuildEditorPreview()
        {
            ClearRoot();
            var path = Path.Combine(Application.streamingAssetsPath, "Configs");
            var service = new ConfigService(new FileConfigSource(path), new NewtonsoftConfigSerializer());
            if (!service.Exists(editorPreviewLevel))
                return;
            try
            {
                BuildGeometry(service.Load<LevelConfig>(editorPreviewLevel));
            }
            catch (System.Exception e)
            {
                Debug.LogException(e, this);
            }
        }

        [ContextMenu("Rebuild Editor Preview")]
        private void RebuildPreview()
        {
            if (!Application.isPlaying)
                BuildEditorPreview();
        }
#endif
    }
}
