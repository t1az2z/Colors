using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Level.Navigation;
using ColorsAction.Unity.Voxel;
using Unity.Profiling;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Замер для стриминга мира (веха В0, шаг 1, Docs/WorldStreaming.html): синтетический мир из копий VerticalSlice3,
    /// разложенных сеткой со сдвигом, собирается теми же LevelBuilder / VoxelLevelView / VoxelMesher, что и игра (общий код
    /// не меняется: приватные шаги LevelBuilder — через отражение). Замеряется время постройки по частям (SurfaceMap, меши,
    /// коллайдеры, реквизит, россыпь, трава, карта пути, враги), память и стоимость кадра (CPU, число отрисовок) с камеры
    /// игрока в нескольких точках: игра как есть, 1 копия, 10 копий, 1 копия + 9 соседей только мешами (дальний вид) и
    /// они же, слитые в крупные меши по материалам. Звук выключен, сохранение — во временной папке.
    /// Меню: ColorsAction → Debug → Run Streaming Measure. Итог — <c>Logs/streaming_measure_result.txt</c>.
    /// </summary>
    public static class StreamingMeasurePlaytest
    {
        private const string Level = "VoxelLevels/VerticalSlice3";
        private const int Copies = 10;
        private const int Gap = 4;
        private const string ResultFile = "streaming_measure_result.txt";

        /// <summary>Сетка копий вокруг копии 0 (она на месте настоящей карты, игрок стоит на ней).</summary>
        private static readonly Vector2Int[] Grid =
        {
            new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(-1, 1), new Vector2Int(1, -1), new Vector2Int(-1, -1), new Vector2Int(2, 0),
        };

        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static bool wasMuted;
        private static readonly StringBuilder report = new StringBuilder();
        private static string shotDir;

        public static string LastReport { get; private set; } = "not run";

        private static string ResultPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", ResultFile));

        [MenuItem("ColorsAction/Debug/Run Streaming Measure")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Streaming measure: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "StreamingMeasureSave"))
            };
            var save = LaunchOptionsStore.NextRunOverride.SaveFolder;
            if (Directory.Exists(save))
                Directory.Delete(save, true);
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            LastReport = "starting";
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
            File.WriteAllText(ResultPath, "RUNNING — StreamingMeasure, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                    PlayModeStepper.Enable();
                report.Clear();
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "StreamingMeasure"));
                routine = Flatten(Sequence());
                waitUntil = Time.frameCount + 10;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = wasMuted;
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                {
                    report.AppendLine("ABORTED: play mode exited before the measure finished");
                    File.WriteAllText(ResultPath, "ABORTED — StreamingMeasure\n" + report);
                    LastReport = "aborted";
                }

                EditorApplication.update -= Tick;
                routine = null;
                return;
            }

            // Игрок не должен умереть, пока стоит среди врагов на точках замера.
            KeepPlayerAlive();
            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                report.AppendLine("EXCEPTION: " + e);
                more = false;
            }

            if (more && routine.Current is int frames)
                waitUntil = Time.frameCount + frames;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            File.WriteAllText(ResultPath, "DONE — StreamingMeasure, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + report);
            LastReport = report.ToString();
            Debug.Log("STREAMING MEASURE DONE\n" + report + $"result file: {ResultPath}");
            EditorApplication.ExitPlaymode();
        }

        /// <summary>Вложенные шаги (yield return IEnumerator) раскрываются по очереди; наружу идут только числа кадров.</summary>
        private static IEnumerator Flatten(IEnumerator root)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var top = stack.Peek();
                if (!top.MoveNext())
                {
                    stack.Pop();
                    continue;
                }

                if (top.Current is IEnumerator nested)
                    stack.Push(nested);
                else
                    yield return top.Current;
            }
        }

        private static GameSession sessionRef;

        private static void KeepPlayerAlive()
        {
            var vitals = sessionRef?.Vitals;
            if (vitals != null && !vitals.Health.IsDead)
                vitals.Health.Restore();
        }

        private static void Line(string text)
        {
            report.AppendLine(text);
            // Промежуточный итог на диске: если редактор упадёт на 10 копиях, цифры до этого места останутся.
            try
            {
                File.WriteAllText(ResultPath, "RUNNING — StreamingMeasure\n" + report);
            }
            catch (IOException)
            {
            }
        }

        // ------------------------------------------------------------------ контекст игры

        private sealed class Context
        {
            public LevelBuilder Builder;
            public GameBootstrap Bootstrap;
            public PlayerController Player;
            public GameSession Session;
            public VoxelLevel Source;
            public Material WorldMaterial;
            public IReadOnlyDictionary<string, PropConfig> Props;
            public IReadOnlyDictionary<string, SurfaceConfig> Surfaces;
            public ScatterConfig Scatter;
            public GrassConfig Grass;
            public RevealConfig Reveal;
            public Palette Palette;
            public Mesh EnemyMesh;
            public Material[] EnemyMaterials;
            public SurfaceArt Art;
        }

        private static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, Private)?.GetValue(o);

        // ------------------------------------------------------------------ синтетический мир

        /// <summary>Копии карты со сдвигами (в клетках): блоки, реквизит, объекты, зоны; id копий кроме 0 — с суффиксом @k.</summary>
        private static VoxelLevel Merge(VoxelLevel src, IReadOnlyList<Vector2Int> shifts, IReadOnlyList<int> copyIndex)
        {
            var blocks = new List<KeyValuePair<Int3, Block>>(src.BlockCount * shifts.Count);
            var objects = new List<LevelObject>();
            var props = new List<LevelProp>();
            var zones = new List<RevealZone>();
            for (int i = 0; i < shifts.Count; i++)
            {
                int dx = shifts[i].x, dz = shifts[i].y;
                var suffix = copyIndex[i] == 0 ? "" : "@" + copyIndex[i];
                foreach (var kv in src.Blocks)
                    blocks.Add(new KeyValuePair<Int3, Block>(new Int3(kv.Key.X + dx, kv.Key.Y, kv.Key.Z + dz), kv.Value));
                foreach (var p in src.Props)
                {
                    var c = p.Clone();
                    c.Id = p.Id + suffix;
                    c.Cell = new Int3(p.Cell.X + dx, p.Cell.Y, p.Cell.Z + dz);
                    props.Add(c);
                }

                foreach (var o in src.Objects)
                {
                    var c = o.Clone();
                    c.Id = o.Id + suffix;
                    c.Cell = new Int3(o.Cell.X + dx, o.Cell.Y, o.Cell.Z + dz);
                    objects.Add(c);
                }

                foreach (var z in src.Zones)
                {
                    var c = new RevealZone
                    {
                        Id = z.Id + suffix,
                        Trigger = z.OpenAtStart || string.IsNullOrEmpty(z.Trigger) ? z.Trigger : z.Trigger + suffix
                    };
                    foreach (var col in z.Cells)
                        c.Cells.Add(new Column(col.X + dx, col.Z + dz));
                    zones.Add(c);
                }
            }

            var level = new VoxelLevel();
            level.Reset($"{src.Name} ×{shifts.Count}", blocks, src.Floors.Select(f => f.Clone()), objects,
                new List<InteractionPoint>(), props, zones);
            return level;
        }

        private static Vector2Int[] Shifts(VoxelLevel src)
        {
            var (min, max) = src.Bounds();
            int w = max.X - min.X + 1 + Gap, d = max.Z - min.Z + 1 + Gap;
            return Grid.Take(Copies).Select(g => new Vector2Int(g.x * w, g.y * d)).ToArray();
        }

        // ------------------------------------------------------------------ постройка по частям

        private sealed class Timings
        {
            public readonly List<(string name, double ms)> Parts = new List<(string, double)>();
            public double Total => Parts.Sum(p => p.ms);

            public void Add(string name, Stopwatch sw)
            {
                Parts.Add((name, sw.Elapsed.TotalMilliseconds));
                sw.Restart();
            }
        }

        private sealed class Built
        {
            public GameObject Root;
            public VoxelLevelView View;
            public int Enemies;
            public int Chunks;
            public int Colliders;
            public int GrassClumps;
        }

        /// <summary>
        /// Постройка как <c>LevelBuilder.BuildVoxelGeometry</c> + карта пути и враги, с замером каждого шага.
        /// <paramref name="full"/> = false — дальний вид: только меши кусков, без коллайдеров, реквизита, россыпи, травы и врагов.
        /// </summary>
        private static Built Build(Context ctx, VoxelLevel level, string name, bool full, Timings t)
        {
            var built = new Built { Root = new GameObject(name) };
            var root = built.Root.transform;
            var sw = Stopwatch.StartNew();
            var boxes = PropBoxes.Build(level, ctx.Props);
            t.Add("реквизит: коробки (PropBoxes)", sw);
            if (full)
            {
                TerrainRelief.Set(new TopRelief(level, ctx.Reveal?.Edges?.Relief, boxes));
                t.Add("рельеф верха (TopRelief)", sw);
            }

            var zones = RevealTriggers.IndexByColumn(level);
            t.Add("зоны по столбцам", sw);
            var floors = Math.Max(1, level.Floors.Count);
            for (int f = 0; f < floors; f++)
            {
                var map = SurfaceMap.Build(level, f, ctx.Art.Layers, zones);
                var tex = SurfaceArt.CreateMapTexture(map);
                Object.Destroy(tex);
            }

            t.Add("SurfaceMap + текстура (отдельно, для оценки)", sw);

            var go = new GameObject("Voxel");
            go.transform.SetParent(root, false);
            go.isStatic = true;
            var view = go.AddComponent<VoxelLevelView>();
            view.BaseMaterial = ctx.WorldMaterial;
            view.Colliders = false;
            VoxelMesher.Bevel = ctx.Reveal?.Edges?.Bevel ?? 0f;
            view.Bind(level, id => ctx.Palette != null ? ctx.Palette.Get(id) : Color.white, ctx.Art);
            built.View = view;
            built.Chunks = go.transform.childCount;
            t.Add("меши кусков (VoxelLevelView.Bind, с SurfaceMap)", sw);
            if (!full)
                return built;

            foreach (Transform chunk in go.transform)
            {
                var mf = chunk.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    chunk.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                    built.Colliders++;
                }
            }

            t.Add("коллайдеры кусков (MeshCollider)", sw);

            var whole = new List<PropBox>();
            var breakable = new List<PropBox>();
            var isBreakable = typeof(LevelBuilder).GetMethod("IsBreakable", Private);
            foreach (var box in boxes)
                ((bool)isBreakable.Invoke(ctx.Builder, new object[] { box }) ? breakable : whole).Add(box);
            var withArt = PropArtView.Build(level, ctx.Props, whole, root, zones);
            t.Add("реквизит: модели (PropArtView)", sw);

            var rootField = typeof(LevelBuilder).GetField("root", Private);
            var oldRoot = rootField.GetValue(ctx.Builder);
            rootField.SetValue(ctx.Builder, root);
            try
            {
                typeof(LevelBuilder).GetMethod("BuildPropBlocks", Private).Invoke(ctx.Builder, new object[] { level, withArt });
                t.Add("реквизит: блоки-коллайдеры (BuildPropBlocks)", sw);
                typeof(LevelBuilder).GetMethod("BuildBreakableProps", Private).Invoke(ctx.Builder, new object[] { level, breakable, zones });
                t.Add("реквизит: разрушаемый (BuildBreakableProps)", sw);
            }
            finally
            {
                rootField.SetValue(ctx.Builder, oldRoot);
            }

            ScatterView.Build(level, ctx.Surfaces, boxes, ctx.Scatter, root, zones, null, ctx.Reveal?.Border, ctx.Reveal?.Edges?.Rubble);
            t.Add("россыпь и осыпь (ScatterView)", sw);
            var grass = GrassField.Build(level, ctx.Grass, boxes, ctx.Scatter, root, zones, ctx.Reveal?.Border);
            built.GrassClumps = grass != null ? grass.Clumps : 0;
            t.Add("трава (GrassField)", sw);

            var reach = new EnemyReach(level, _ => false, () => 0, ctx.Props);
            t.Add("карта пути врагов (EnemyReach / NavGraph)", sw);
            var config = VoxelPlayLayout.ToLevelConfig(level, new List<string>());
            t.Add("раскладка объектов (VoxelPlayLayout)", sw);
            if (ctx.EnemyMesh != null)
            {
                foreach (var e in config.Enemies)
                {
                    var pos = e.Y.HasValue ? new Vector3(e.X + 0.5f, e.Y.Value, e.Z + 0.5f) : new Vector3(e.X + 0.5f, 1f, e.Z + 0.5f);
                    EnemyController.Spawn(e.Type, pos, e.Yaw, root, ctx.Bootstrap, ctx.EnemyMesh, ctx.EnemyMaterials,
                        e.Color, e.AggroRadius, reach, e.AlertRadius, e.ViewAngle);
                    built.Enemies++;
                }
            }

            t.Add("враги (EnemyController.Spawn)", sw);
            WorldRevealView.PushAllOpen();
            return built;
        }

        /// <summary>
        /// Дальний вид одной копии слитыми мешами: все куски копии — по мешу на материал (32-битные индексы), куски убираются.
        /// Прототип упрощённого вида: меньше отрисовок, та же геометрия.
        /// </summary>
        private static int CombineByMaterial(Built built)
        {
            var groups = new Dictionary<Material, List<CombineInstance>>();
            var chunks = new List<GameObject>();
            foreach (Transform chunk in built.View.transform)
            {
                var mf = chunk.GetComponent<MeshFilter>();
                var mr = chunk.GetComponent<MeshRenderer>();
                if (mf == null || mr == null || mf.sharedMesh == null)
                    continue;
                var mats = mr.sharedMaterials;
                for (int s = 0; s < mf.sharedMesh.subMeshCount && s < mats.Length; s++)
                {
                    if (!groups.TryGetValue(mats[s], out var list))
                        groups[mats[s]] = list = new List<CombineInstance>();
                    list.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = s, transform = chunk.localToWorldMatrix });
                }

                chunks.Add(chunk.gameObject);
            }

            var parent = new GameObject("Far").transform;
            parent.SetParent(built.Root.transform, false);
            foreach (var g in groups)
            {
                var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, name = "Far_" + g.Key.name };
                mesh.CombineMeshes(g.Value.ToArray(), true, true);
                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = g.Key;
            }

            // Вид больше не перестраивает куски: уровень отвязан, куски с их мешами уничтожены.
            built.View.enabled = false;
            foreach (var c in chunks)
            {
                var mf = c.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                    Object.Destroy(mf.sharedMesh);
                Object.Destroy(c);
            }

            return groups.Count;
        }

        // ------------------------------------------------------------------ память и кадр

        private static ProfilerRecorder Rec(ProfilerCategory cat, string name, int capacity = 1) =>
            ProfilerRecorder.StartNew(cat, name, capacity);

        private struct Memory
        {
            public long Total, Gfx, Gc, Managed;
        }

        private static Memory ReadMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var total = Rec(ProfilerCategory.Memory, "Total Used Memory");
            using var gfx = Rec(ProfilerCategory.Memory, "Gfx Used Memory");
            using var gc = Rec(ProfilerCategory.Memory, "GC Used Memory");
            return new Memory
            {
                Total = total.Valid ? total.CurrentValue : UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong(),
                Gfx = gfx.Valid ? gfx.CurrentValue : UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver(),
                Gc = gc.Valid ? gc.CurrentValue : GC.GetTotalMemory(false),
                Managed = GC.GetTotalMemory(false),
            };
        }

        private static string Mb(long bytes) => $"{bytes / (1024.0 * 1024.0):0.0} МБ";

        private static string MemoryDelta(Memory before, Memory after) =>
            $"всего {Mb(after.Total - before.Total)}, графика {Mb(after.Gfx - before.Gfx)}, managed (GC) {Mb(after.Managed - before.Managed)}";

        /// <summary>Сколько памяти держат меши и коллайдеры под корнем (оценка по Profiler.GetRuntimeMemorySizeLong).</summary>
        private static string AssetMemory(GameObject root)
        {
            var meshes = new HashSet<Mesh>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null)
                    meshes.Add(mf.sharedMesh);
            long meshBytes = 0, verts = 0, tris = 0;
            foreach (var m in meshes)
            {
                meshBytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(m);
                verts += m.vertexCount;
                for (int s = 0; s < m.subMeshCount; s++)
                    tris += (long)m.GetIndexCount(s) / 3;
            }

            var renderers = root.GetComponentsInChildren<Renderer>(true).Length;
            var colliders = root.GetComponentsInChildren<Collider>(true).Length;
            var objects = root.GetComponentsInChildren<Transform>(true).Length;
            return $"мешей {meshes.Count} ({Mb(meshBytes)}, вершин {verts:N0}, треугольников {tris:N0}), рендереров {renderers}, " +
                   $"коллайдеров {colliders}, объектов {objects}";
        }

        private struct Frame
        {
            public double MainMs, PlayerLoopMs, RenderMs;
            public double Batches, DrawCalls, SetPass, Tris;
            public double WallMs;
        }

        /// <summary>Средние за <paramref name="frames"/> кадров: время главного потока, PlayerLoop, рендер-поток, отрисовки.</summary>
        private static IEnumerator SampleFrames(int frames, Action<Frame> done)
        {
            var main = Rec(ProfilerCategory.Internal, "Main Thread", frames);
            var loop = Rec(ProfilerCategory.Scripts, "PlayerLoop", frames);
            var render = Rec(ProfilerCategory.Internal, "Render Thread", frames);
            var batches = Rec(ProfilerCategory.Render, "Batches Count", frames);
            var draws = Rec(ProfilerCategory.Render, "Draw Calls Count", frames);
            var setPass = Rec(ProfilerCategory.Render, "SetPass Calls Count", frames);
            var tris = Rec(ProfilerCategory.Render, "Triangles Count", frames);
            var start = Time.realtimeSinceStartupAsDouble;
            var startFrame = Time.frameCount;
            yield return frames;
            var f = new Frame
            {
                MainMs = Avg(main) / 1e6,
                PlayerLoopMs = Avg(loop) / 1e6,
                RenderMs = Avg(render) / 1e6,
                Batches = Avg(batches),
                DrawCalls = Avg(draws),
                SetPass = Avg(setPass),
                Tris = Avg(tris),
                WallMs = (Time.realtimeSinceStartupAsDouble - start) * 1000.0 / Math.Max(1, Time.frameCount - startFrame),
            };
            // Счётчики отрисовок в редакторе могут не идти — тогда берём статистику вкладки Game.
            if (f.Batches <= 0)
            {
                f.Batches = UnityStats.srpBatcherDrawCalls + UnityStats.dynamicBatches + UnityStats.staticBatches + UnityStats.instancedBatches;
                f.DrawCalls = UnityStats.drawCalls;
                f.SetPass = UnityStats.setPassCalls;
                f.Tris = UnityStats.triangles;
            }

            main.Dispose();
            loop.Dispose();
            render.Dispose();
            batches.Dispose();
            draws.Dispose();
            setPass.Dispose();
            tris.Dispose();
            done(f);
        }

        private static double Avg(ProfilerRecorder r)
        {
            if (!r.Valid || r.Count == 0)
                return 0;
            double sum = 0;
            var n = 0;
            for (int i = 0; i < r.Count; i++)
            {
                var v = r.GetSample(i).Value;
                if (v <= 0)
                    continue;
                sum += v;
                n++;
            }

            return n > 0 ? sum / n : 0;
        }

        private static string Describe(Frame f) =>
            $"CPU главный поток {f.MainMs:0.00} мс (PlayerLoop {f.PlayerLoopMs:0.00}), рендер-поток {f.RenderMs:0.00} мс, " +
            $"батчей {f.Batches:0}, draw calls {f.DrawCalls:0}, SetPass {f.SetPass:0}, треугольников {f.Tris / 1000.0:0}k, " +
            $"кадр по часам {f.WallMs:0.0} мс";

        /// <summary>Точки замера: у костров копии 0 и на краю копии 0 со стороны копии 1.</summary>
        private static List<(string name, Vector3 pos)> Points(Context ctx, Vector2Int[] shifts)
        {
            var list = new List<(string, Vector3)>();
            foreach (var b in ctx.Builder.Level.Bonfires.Take(3))
                list.Add(($"костёр {b.X},{b.Z}",ctx.Builder.PointPosition(b) + new Vector3(1.5f, 0.2f, 0f)));
            // Край карты в сторону копии 1 (+X): самая восточная клетка верха на средней глубине.
            var (min, max) = ctx.Source.Bounds();
            var midZ = (min.Z + max.Z) / 2;
            Vector3? edge = null;
            for (int x = max.X; x >= min.X && edge == null; x--)
            for (int dz = 0; dz < 12 && edge == null; dz++)
            foreach (var z in new[] { midZ + dz, midZ - dz })
            {
                var top = TopAt(ctx.Source, x, z);
                if (top.HasValue)
                {
                    edge = new Vector3(x - 1.5f, top.Value + 0.2f, z + 0.5f);
                    break;
                }
            }

            if (edge.HasValue)
                list.Add(("край карты к соседу (+X)", edge.Value));
            return list;
        }

        private static int? TopAt(VoxelLevel level, int x, int z)
        {
            for (int y = 40; y >= -8; y--)
            {
                if (level.IsFull(new Int3(x, y, z)) && !level.Has(new Int3(x, y + 1, z)) && !level.Has(new Int3(x, y + 2, z)))
                    return y + 1;
            }

            return null;
        }

        private static IEnumerator MeasurePoints(Context ctx, List<(string name, Vector3 pos)> points, string label)
        {
            foreach (var (name, pos) in points)
            {
                ctx.Player.Teleport(pos, 90f);
                yield return 45;
                Frame f = default;
                yield return SampleFrames(60, x => f = x);
                Line($"    {name}: {Describe(f)}");
                Shot($"{label}_{Sanitize(name)}");
            }
        }

        private static string Sanitize(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

        private static void Shot(string name)
        {
            var cam = Camera.main;
            if (cam == null)
                return;
            Directory.CreateDirectory(shotDir);
            const int w = 960, h = 540;
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            var prev = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                cam.targetTexture = prev;
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static void WriteTimings(string title, Timings t)
        {
            Line($"  Постройка ({title}): всего {t.Total:0} мс");
            foreach (var (name, ms) in t.Parts.OrderByDescending(p => p.ms))
                Line($"    {ms,8:0} мс  {name}");
        }

        private static IEnumerator Destroy(Built built)
        {
            if (built?.Root == null)
                yield break;
            var meshes = new HashSet<Mesh>();
            foreach (var mf in built.Root.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && !EditorUtility.IsPersistent(mf.sharedMesh))
                    meshes.Add(mf.sharedMesh);
            Object.Destroy(built.Root);
            yield return 2;
            foreach (var m in meshes)
                if (m != null)
                    Object.Destroy(m);
            yield return 2;
            var op = Resources.UnloadUnusedAssets();
            while (!op.isDone)
                yield return 1;
            yield return 5;
        }

        /// <summary>
        /// Из чего складывается кадр 10 копий: та же точка с выключенными по очереди врагами, травой, россыпью, моделями
        /// реквизита (каждая часть выключается поверх предыдущих).
        /// </summary>
        private static IEnumerator FrameBreakdown(Context ctx, Built built, (string name, Vector3 pos) point)
        {
            Line($"  Кадр по частям ({point.name}), части выключаются по очереди и накопительно:");
            ctx.Player.Teleport(point.pos, 90f);
            yield return 30;
            Frame f = default;
            yield return SampleFrames(60, x => f = x);
            Line($"    всё включено: {Describe(f)}");
            var steps = new (string name, Func<Transform, bool> match)[]
            {
                ("без врагов", t => t.GetComponent<EnemyController>() != null),
                ("и без травы", t => t.GetComponent<GrassField>() != null),
                ("и без россыпи", t => t.name.StartsWith("Scatter", StringComparison.Ordinal)),
                ("и без моделей реквизита", t => t.name == PropArtView.RootName || t.name == "BreakableProps" || t.name == "Props"),
            };
            foreach (var (name, match) in steps)
            {
                var off = 0;
                foreach (Transform child in built.Root.transform)
                {
                    if (child.gameObject.activeSelf && match(child))
                    {
                        child.gameObject.SetActive(false);
                        off++;
                    }
                }

                yield return 30;
                yield return SampleFrames(60, x => f = x);
                Line($"    {name} (выключено объектов {off}): {Describe(f)}");
            }

            foreach (Transform child in built.Root.transform)
                child.gameObject.SetActive(true);
            Line("    дочерние объекты корня: " + string.Join(", ", built.Root.transform.Cast<Transform>().Select(t => t.name).Where(n => !n.StartsWith("Enemy", StringComparison.Ordinal)).Distinct()));
        }

        /// <summary>Логика раскладки травы, россыпи и графа пути отдельно от Unity-части (растёт ли быстрее числа блоков).</summary>
        private static void LayoutTimings(Context ctx, VoxelLevel level)
        {
            var boxes = PropBoxes.Build(level, ctx.Props);
            var sw = Stopwatch.StartNew();
            var clumps = GrassLayout.Build(level, ctx.Grass, boxes, ctx.Scatter);
            var grassMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var scatter = ScatterLayout.Build(level, ctx.Surfaces, boxes, ctx.Scatter);
            var scatterMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var graph = NavGraph.Build(level, new NavBuildSettings { Props = ctx.Props });
            var navMs = sw.Elapsed.TotalMilliseconds;
            Line($"  Только логика ({level.BlockCount:N0} блоков): GrassLayout {grassMs:0} мс ({clumps.Count} пучков), ScatterLayout {scatterMs:0} мс " +
                 $"({scatter.Count} штук), NavGraph {navMs:0} мс ({graph.Nodes.Count} узлов)");
        }

        // ------------------------------------------------------------------ сценарий

        private static IEnumerator Sequence()
        {
            var ctx = new Context
            {
                Builder = Object.FindAnyObjectByType<LevelBuilder>(),
                Bootstrap = Object.FindAnyObjectByType<GameBootstrap>(),
                Player = Object.FindAnyObjectByType<PlayerController>(),
            };
            if (ctx.Builder == null || ctx.Bootstrap == null || ctx.Player == null)
            {
                Line("FAIL: в сцене нет LevelBuilder / GameBootstrap / PlayerController");
                yield break;
            }

            ctx.Bootstrap.SkipMainMenu();
            yield return 90;
            ctx.Session = ctx.Bootstrap.Resolver.Resolve<GameSession>();
            sessionRef = ctx.Session;
            ctx.Source = Field<VoxelLevel>(ctx.Builder, "voxel");
            ctx.WorldMaterial = Field<Material>(ctx.Builder, "worldMaterial");
            ctx.Props = Field<IReadOnlyDictionary<string, PropConfig>>(ctx.Builder, "props");
            ctx.Surfaces = Field<IReadOnlyDictionary<string, SurfaceConfig>>(ctx.Builder, "surfaces");
            ctx.Scatter = Field<ScatterConfig>(ctx.Builder, "scatter");
            ctx.Grass = Field<GrassConfig>(ctx.Builder, "grass");
            ctx.Reveal = Field<RevealConfig>(ctx.Builder, "revealConfig");
            ctx.Palette = Field<Palette>(ctx.Builder, "palette");
            var deformer = ctx.Player.Deformer;
            ctx.EnemyMesh = deformer != null ? deformer.SourceMesh != null ? deformer.SourceMesh : deformer.GetComponent<MeshFilter>().sharedMesh : null;
            ctx.EnemyMaterials = deformer != null ? deformer.GetComponent<Renderer>().sharedMaterials : null;
            if (ctx.Source == null || ctx.Surfaces == null)
            {
                Line("FAIL: карта не воксельная или без раскраски");
                yield break;
            }

            var sw = Stopwatch.StartNew();
            ctx.Art = SurfaceArt.Load(ctx.Surfaces);
            var artMs = sw.Elapsed.TotalMilliseconds;

            var (min, max) = ctx.Source.Bounds();
            var shifts = Shifts(ctx.Source);
            var cam = Camera.main;
            Line($"Карта {Level}: блоков {ctx.Source.BlockCount:N0}, реквизита {ctx.Source.Props.Count}, объектов {ctx.Source.Objects.Count}, " +
                 $"зон {ctx.Source.Zones.Count}, этажей {ctx.Source.Floors.Count}, размер {max.X - min.X + 1}×{max.Z - min.Z + 1} клеток (y {min.Y}..{max.Y}).");
            Line($"Мир: {Copies} копий сеткой, шаг {max.X - min.X + 1 + Gap}×{max.Z - min.Z + 1 + Gap} клеток (зазор {Gap}), копия 0 — на месте карты.");
            Line($"Камера: дальняя плоскость {(cam != null ? cam.farClipPlane : 0f):0} м, FOV {(cam != null ? cam.fieldOfView : 0f):0}°. " +
                 $"Редактор в фокусе: {UnityEditorInternal.InternalEditorUtility.isApplicationActive} (без фокуса кадр по часам не показателен — смотреть CPU).");
            Line($"Загрузка ассетов раскраски (SurfaceArt.Load, один раз): {artMs:0} мс.");
            Line("");

            var points = Points(ctx, shifts);
            var generated = ctx.Builder.transform.Find("Generated");

            // 0. Игра как есть.
            Line("== 0. Игра как есть (LevelBuilder, все объекты карты) ==");
            if (generated != null)
                Line("  " + AssetMemory(generated.gameObject));
            yield return MeasurePoints(ctx, points, "0_game");
            Line("");

            if (generated != null)
                generated.gameObject.SetActive(false);
            yield return 5;
            var baseline = ReadMemory();

            // 1. Одна копия тем же конвейером.
            Line("== 1. Одна копия (синтетическая постройка, оригинал скрыт) ==");
            var level1 = Merge(ctx.Source, new[] { shifts[0] }, new[] { 0 });
            var t1 = new Timings();
            var one = Build(ctx, level1, "Synthetic_1", true, t1);
            yield return 5;
            var mem1 = ReadMemory();
            WriteTimings("1 копия", t1);
            Line($"  Память после постройки: {MemoryDelta(baseline, mem1)}");
            Line($"  {AssetMemory(one.Root)}; кусков {one.Chunks}, врагов {one.Enemies}, пучков травы {one.GrassClumps}");
            yield return MeasurePoints(ctx, points, "1_one");
            yield return FrameBreakdown(ctx, one, points[0]);
            LayoutTimings(ctx, level1);
            yield return Destroy(one);
            Line("");

            // 2. Десять копий целиком.
            Line($"== 2. {Copies} копий целиком (всё строится сразу, как сейчас) ==");
            baseline = ReadMemory();
            var sw10 = Stopwatch.StartNew();
            var level10 = Merge(ctx.Source, shifts, Enumerable.Range(0, Copies).ToList());
            var mergeMs = sw10.Elapsed.TotalMilliseconds;
            var t10 = new Timings();
            var ten = Build(ctx, level10, "Synthetic_10", true, t10);
            yield return 5;
            var mem10 = ReadMemory();
            Line($"  Слияние данных карты ({level10.BlockCount:N0} блоков): {mergeMs:0} мс");
            WriteTimings($"{Copies} копий", t10);
            Line($"  Память после постройки: {MemoryDelta(baseline, mem10)}");
            Line($"  {AssetMemory(ten.Root)}; кусков {ten.Chunks}, врагов {ten.Enemies}, пучков травы {ten.GrassClumps}");
            yield return MeasurePoints(ctx, points, "2_ten");
            yield return FrameBreakdown(ctx, ten, points[0]);
            LayoutTimings(ctx, level10);
            yield return Destroy(ten);
            level10 = null;
            Line("");

            // 3. Дальний вид: копия 0 целиком + 9 соседей только мешами (каждая — своим видом, как будущий регион).
            Line($"== 3. Копия 0 целиком + {Copies - 1} соседей только мешами (без коллайдеров, реквизита, россыпи, травы, врагов) ==");
            baseline = ReadMemory();
            var tNear = new Timings();
            var near = Build(ctx, Merge(ctx.Source, new[] { shifts[0] }, new[] { 0 }), "Near_0", true, tNear);
            var far = new List<Built>();
            var tFar = new Timings();
            for (int k = 1; k < Copies; k++)
                far.Add(Build(ctx, Merge(ctx.Source, new[] { shifts[k] }, new[] { k }), "Far_" + k, false, tFar));
            yield return 5;
            var memFar = ReadMemory();
            Line($"  Постройка одной копии дальним видом (в среднем): {tFar.Total / (Copies - 1):0} мс; " +
                 $"из них меши {tFar.Parts.Where(p => p.name.StartsWith("меши")).Sum(p => p.ms) / (Copies - 1):0} мс");
            Line($"  Память (копия 0 + {Copies - 1} дальних): {MemoryDelta(baseline, memFar)}");
            Line($"  дальние: {AssetMemory(far[0].Root)} — у одной копии");
            yield return MeasurePoints(ctx, points, "3_far");
            Line("");

            // 4. Те же соседи, слитые в крупные меши по материалам.
            Line("== 4. Соседи слиты в меши по материалам (прототип упрощённого дальнего вида) ==");
            var swCombine = Stopwatch.StartNew();
            var groups = 0;
            foreach (var b in far)
                groups += CombineByMaterial(b);
            Line($"  Слияние {Copies - 1} копий: {swCombine.Elapsed.TotalMilliseconds:0} мс, мешей {groups} (≈{groups / (float)(Copies - 1):0.0} на копию)");
            yield return 10;
            var memComb = ReadMemory();
            Line($"  Память (копия 0 + {Copies - 1} слитых): {MemoryDelta(baseline, memComb)}");
            yield return MeasurePoints(ctx, points, "4_combined");
            foreach (var b in far)
                yield return Destroy(b);
            yield return Destroy(near);
            Line("");
            Line("Снимки: " + shotDir);
        }
    }
}
