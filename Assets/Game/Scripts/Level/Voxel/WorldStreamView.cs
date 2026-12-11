using System.Collections.Generic;
using System.Diagnostics;
using ColorsAction.Level;
using UnityEngine;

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
            var budget = streamer.Config.BudgetMs;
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

                if (!Advance())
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
                if (!streamer.Ready(p.x, p.z, 8f, ChunkRing.Full))
                {
                    FinishCurrent();
                    Prime(p);
                    foci.Clear();
                    velocity = Vector3.zero;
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
