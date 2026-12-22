using System.Collections.Generic;
using System.Diagnostics;
using ColorsAction.Level;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Слой постройки куска мира для стримера: перевести кусок <see cref="ChunkKey"/> из кольца в кольцо по шагам
    /// (каждый шаг — небольшая работа, стример делит их по кадрам в пределах бюджета).
    /// </summary>
    public interface IStreamLayer
    {
        IEnumerable<int> Apply(ChunkKey key, ChunkRing from, ChunkRing to);
    }

    /// <summary>
    /// Стриминг мира в игре (Docs/WorldStreaming.html, шаг 3): каждый кадр точки фокуса (игрок со скоростью; отлёт камеры
    /// на раскрытие — <see cref="UrgentFocus"/>) → <see cref="WorldStreamer"/> → шаги слоёв (<see cref="IStreamLayer"/>:
    /// меши и коллайдеры <see cref="VoxelLevelView"/>, дальше — реквизит, трава, враги) в пределах
    /// <see cref="StreamingConfig.BudgetMs"/> за кадр. Начатый шаг доводится до конца в следующих кадрах.
    /// Создаёт <see cref="LevelBuilder"/> для мира из регионов (ключ World/…).
    /// </summary>
    public sealed class WorldStreamView : MonoBehaviour
    {
        /// <summary>Значение шага слоя «жду (фоновую работу) — до следующего кадра», чтобы не жечь бюджет ожиданием.</summary>
        public const int WaitFrame = 1;

        /// <summary>
        /// Загрузка под экраном загрузки: бюджет кадра больше обычного, а непостроенное под игроком не строится разом
        /// (<see cref="Prime"/>), — экран загрузки должен жить. null — обычная игра.
        /// </summary>
        public float? LoadingBudgetMs { get; set; }

        private readonly List<IStreamLayer> layers = new List<IStreamLayer>();
        private readonly List<StreamFocus> foci = new List<StreamFocus>();
        private readonly Stopwatch watch = new Stopwatch();
        private WorldStreamer streamer;
        private StreamJob? current;
        private IEnumerator<int> steps;
        private int layerIndex;
        private Transform player;
        private Vector3 lastPlayer;
        private Vector3 velocity;
        private bool hasLast;

        public static WorldStreamView Current { get; private set; }

        public WorldStreamer Streamer => streamer;

        public IReadOnlyList<IStreamLayer> Layers => layers;

        /// <summary>Срочная точка фокуса (центр раскрываемой зоны на время отлёта камеры), null — нет.</summary>
        public Vector3? UrgentFocus { get; set; }

        /// <summary>Сколько мс ушло на постройку в последнем кадре.</summary>
        public float LastFrameMs { get; private set; }

        /// <summary>Самый долгий кадр постройки с начала, мс (без <see cref="Prime"/>).</summary>
        public float MaxFrameMs { get; private set; }

        /// <summary>Самые долгие шаги слоёв (мс → слой и кусок), для замера рывков; держит 8 худших.</summary>
        public readonly SortedList<float, string> SlowSteps = new SortedList<float, string>();

        private void NoteStep(float ms)
        {
            if (Time.frameCount <= 5 || ms < 4f || current == null)
                return;
            if (SlowSteps.Count >= 8 && ms <= SlowSteps.Keys[0])
                return;
            var layer = layerIndex < layers.Count ? layers[layerIndex].GetType().Name : "?";
            while (SlowSteps.ContainsKey(ms))
                ms += 0.001f;
            SlowSteps[ms] = $"{layer} {current.Value}";
            if (SlowSteps.Count > 8)
                SlowSteps.RemoveAt(0);
        }

        /// <summary>Выполнено шагов (кусок → кольцо) с начала.</summary>
        public int JobsDone { get; private set; }

        /// <summary>Сколько раз пришлось строить без бюджета (старт и игрок на непостроенном месте).</summary>
        public int Primes { get; private set; }

        /// <summary>Нет ни текущего шага, ни очереди.</summary>
        public bool Idle => current == null && streamer != null && streamer.Pending == 0;

        public void Init(WorldStreamer worldStreamer, params IStreamLayer[] streamLayers)
        {
            streamer = worldStreamer;
            layers.Clear();
            layers.AddRange(streamLayers);
            Current = this;
        }

        public void AddLayer(IStreamLayer layer) => layers.Add(layer);

        /// <summary>Сразу, без бюджета, построить всё вокруг точки (старт игры: игроку нужен пол под ногами).</summary>
        public void Prime(Vector3 at)
        {
            Primes++;
            foci.Clear();
            foci.Add(new StreamFocus(at.x, at.z));
            for (int guard = 0; guard < 8; guard++)
            {
                streamer.Update(foci);
                if (streamer.Pending == 0)
                    break;
                while (streamer.TryNext(out var job))
                {
                    foreach (var layer in layers)
                    foreach (var _ in layer.Apply(job.Key, job.From, job.To))
                    {
                    }

                    streamer.Complete(job);
                    JobsDone++;
                }
            }
        }

        private void OnDestroy()
        {
            if (Current == this)
                Current = null;
        }

        private void Update()
        {
            if (streamer == null)
                return;
            UpdateFoci();
            UpdateView();
            var budget = LoadingBudgetMs ?? streamer.Config.BudgetMs;
            watch.Restart();
            while (watch.Elapsed.TotalMilliseconds < budget)
            {
                if (current == null)
                {
                    streamer.Update(foci);
                    if (!streamer.TryNext(out var job))
                        break;
                    current = job;
                    layerIndex = 0;
                    steps = null;
                }

                var before = watch.Elapsed.TotalMilliseconds;
                StreamProbe.Label = null;
                var gc = StreamProbe.Enabled ? System.GC.CollectionCount(0) : 0;
                var more = Advance();
                var stepMs = watch.Elapsed.TotalMilliseconds - before;
                NoteStep((float)stepMs);
                if (StreamProbe.Enabled)
                {
                    var name = layerIndex < layers.Count ? layers[layerIndex].GetType().Name : "end";
                    StreamProbe.Note(System.GC.CollectionCount(0) != gc ? "GC in " + name : name, stepMs);
                }
                if (!more)
                {
                    streamer.Complete(current.Value);
                    JobsDone++;
                    current = null;
                }
                else if (steps != null && steps.Current == WaitFrame)
                    break;
            }

            LastFrameMs = (float)watch.Elapsed.TotalMilliseconds;
            if (Time.frameCount > 5)
                MaxFrameMs = Mathf.Max(MaxFrameMs, LastFrameMs);
        }

        /// <summary>Довести начатую работу до конца сейчас.</summary>
        private void FinishCurrent()
        {
            if (current == null)
                return;
            while (Advance())
            {
            }

            streamer.Complete(current.Value);
            JobsDone++;
            current = null;
        }

        /// <summary>Один шаг текущей работы; false — работа кончилась.</summary>
        private bool Advance()
        {
            var job = current.Value;
            while (layerIndex < layers.Count)
            {
                steps ??= layers[layerIndex].Apply(job.Key, job.From, job.To).GetEnumerator();
                if (steps.MoveNext())
                    return true;
                steps.Dispose();
                steps = null;
                layerIndex++;
            }

            return false;
        }

        // ------------------------------------------------------------------ оверлей (F8, редактор и dev-сборка)

        /// <summary>Показывать карту кусков: кольца, точки фокуса, очередь, время кадра.</summary>
        public static bool Overlay { get; set; }

        private Texture2D pixel;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void LateUpdate()
        {
            if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
                Overlay = !Overlay;
        }

        private void OnGUI()
        {
            if (!Overlay || streamer == null)
                return;
            if (pixel == null)
                pixel = Texture2D.whiteTexture;
            const int cell = 14;
            const int radius = 6;
            var center = player != null ? player.position : Vector3.zero;
            var c = ChunkKey.Of(Mathf.FloorToInt(center.x), Mathf.FloorToInt(center.z));
            var size = (radius * 2 + 1) * cell;
            var x0 = 12f;
            var y0 = 12f;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(x0 - 6, y0 - 6, size + 12, size + 92), pixel);
            for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                var key = new ChunkKey(c.X + dx, c.Z + dz);
                var ring = streamer.Built(key);
                var want = streamer.Target(key);
                GUI.color = ring == ChunkRing.Full ? new Color(0.35f, 0.85f, 0.4f, 0.9f)
                    : ring == ChunkRing.Middle ? new Color(0.95f, 0.8f, 0.3f, 0.9f)
                    : want != ChunkRing.None ? new Color(0.5f, 0.6f, 0.95f, 0.6f) : new Color(1f, 1f, 1f, 0.12f);
                // север вверх: z растёт вверх по экрану
                GUI.DrawTexture(new Rect(x0 + (dx + radius) * cell + 1, y0 + (radius - dz) * cell + 1, cell - 2, cell - 2), pixel);
            }

            void Dot(Vector3 p, Color color)
            {
                var px = x0 + (p.x / WorldChunks.Size - c.X + radius) * cell;
                var py = y0 + (radius + 1 - (p.z / WorldChunks.Size - c.Z)) * cell;
                GUI.color = color;
                GUI.DrawTexture(new Rect(px - 3, py - 3, 6, 6), pixel);
            }

            Dot(center, Color.white);
            if (UrgentFocus.HasValue)
                Dot(UrgentFocus.Value, Color.red);
            GUI.color = Color.white;
            var sleepers = GetComponent<StreamSleepers>();
            GUI.Label(new Rect(x0, y0 + size + 4, 420, 84),
                $"куски: построено {streamer.BuiltChunks.Count}, в очереди {streamer.Pending}{(current != null ? $", идёт {current.Value}" : "")}\n" +
                $"кадр постройки {LastFrameMs:F1} мс (бюджет {streamer.Config.BudgetMs}), худший {MaxFrameMs:F1} мс\n" +
                $"шагов {JobsDone}, без бюджета {Primes}" + (sleepers != null ? $", враги: спят {sleepers.Sleeping}, живы {sleepers.Awake}" : "") +
                "\nзелёный — полное кольцо, жёлтый — среднее, синий — ждёт; F8 — скрыть");
        }
#endif

        private CameraRig rig;

        /// <summary>
        /// Что видит камера с этой высоты — для колец стримера. Крупный план сцены (подбор, бэкстаб) не в счёт: остаётся
        /// вид обычной камеры, иначе из-за пары секунд сцены грузился бы весь мир.
        /// </summary>
        private void UpdateView()
        {
            if (rig == null)
                rig = FindFirstObjectByType<CameraRig>();
            var cam = Camera.main;
            if (rig == null || cam == null || (rig.ShotActive && !rig.ShotCentersWorld))
                return;
            var center = CurvedWorld.Center;
            var at = cam.transform.position;
            var back = new Vector2(at.x - center.x, at.z - center.z).magnitude;
            var pitch = Mathf.DeltaAngle(0f, cam.transform.eulerAngles.x);
            streamer.View = new StreamView(center.x, center.z, at.y, back, pitch, cam.fieldOfView, cam.aspect,
                CurvedWorld.Curvature, CurvedWorld.FlatRadius, streamer.GroundY);
        }

        private void UpdateFoci()
        {
            foci.Clear();
            if (player == null)
            {
                var pc = FindFirstObjectByType<PlayerController>();
                player = pc != null ? pc.transform : null;
            }

            if (player != null)
            {
                var p = player.position;
                // под игроком не построено полное кольцо (телепорт к костру, загрузка сохранения) — сразу, без бюджета
                if (!LoadingBudgetMs.HasValue && !streamer.Ready(p.x, p.z, 8f, ChunkRing.Full))
                {
                    FinishCurrent();
                    Prime(p);
                    foci.Clear();
                    velocity = Vector3.zero;
                    // скачок телепорта — не скорость: иначе куски «по ходу» несколько кадров считались бы в его сторону
                    hasLast = false;
                }

                if (hasLast && Time.deltaTime > 0f)
                    velocity = Vector3.Lerp(velocity, (p - lastPlayer) / Time.deltaTime, 0.2f);
                lastPlayer = p;
                hasLast = true;
                foci.Add(new StreamFocus(p.x, p.z, velocity.x, velocity.z));
            }

            if (UrgentFocus.HasValue)
                foci.Add(new StreamFocus(UrgentFocus.Value.x, UrgentFocus.Value.z, urgent: true));
        }
    }

    /// <summary>Слой мешей и коллайдеров блоков: <see cref="VoxelLevelView.SetArea"/>.</summary>
    public sealed class VoxelStreamLayer : IStreamLayer
    {
        private readonly VoxelLevelView view;

        public VoxelStreamLayer(VoxelLevelView view) => this.view = view;

        public IEnumerable<int> Apply(ChunkKey key, ChunkRing from, ChunkRing to) => view.SetArea(key, to);
    }
}
