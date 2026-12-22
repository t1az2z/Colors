using System;
using System.Collections.Generic;
using GameCore;

namespace ColorsAction.Level
{
    /// <summary>Что построено у куска мира (<see cref="ChunkKey"/>). Полное кольцо включает всё среднее.</summary>
    public enum ChunkRing
    {
        /// <summary>Ничего: только данные мира в памяти.</summary>
        None = 0,

        /// <summary>Меши и крупный реквизит, без коллайдеров, травы и россыпи; враги спят.</summary>
        Middle = 1,

        /// <summary>Всё: меши, коллайдеры, реквизит, россыпь, трава, живые враги, карта пути.</summary>
        Full = 2
    }

    /// <summary>Радиусы колец и бюджет постройки (Configs/Streaming.json, <see cref="Key"/>).</summary>
    [Preserve]
    public sealed class StreamingConfig
    {
        public const string Key = "Streaming";

        /// <summary>Полное кольцо: расстояние от точки фокуса до ближайшей клетки куска, м.</summary>
        public float FullRadius { get; set; } = 48f;

        /// <summary>Среднее кольцо, м.</summary>
        public float MiddleRadius { get; set; } = 64f;

        /// <summary>
        /// Полное кольцо для кусков, которые видно с высоты (<see cref="StreamView"/>), м: трава, россыпь и враги не
        /// пропадают в кадре. Дальше их прячет туман. Не меньше <see cref="FullRadius"/>.
        /// </summary>
        public float ViewFullRadius { get; set; } = 72f;

        /// <summary>Среднее кольцо для кусков, которые видно с высоты, м (предел дальности). 0 — кольца без учёта вида.</summary>
        public float ViewRadius { get; set; } = 128f;

        /// <summary>Запас при выгрузке, м: кусок опускается в кольцо ниже, только отойдя на столько дальше радиуса.</summary>
        public float Hysteresis { get; set; } = 8f;

        /// <summary>Сколько метров приближения даёт кусок по ходу движения в очереди (куски впереди строятся первыми).</summary>
        public float ForwardBias { get; set; } = 24f;

        /// <summary>Бюджет постройки за кадр, мс (работа сверх него переносится на следующий кадр).</summary>
        public float BudgetMs { get; set; } = 2.5f;

        /// <summary>С какого расстояния от камеры (м) деревья куска 16×16 переходят на уровень детализации 1 и 2.</summary>
        public float[] TreeLodDistances { get; set; } = { 40f, 80f };
    }

    /// <summary>Точка, вокруг которой строятся кольца: игрок (с его скоростью) или камера отлёта на раскрытие.</summary>
    public readonly struct StreamFocus
    {
        public readonly float X;
        public readonly float Z;
        public readonly float VelocityX;
        public readonly float VelocityZ;

        /// <summary>Срочная точка (отлёт камеры): её куски строятся раньше кусков игрока.</summary>
        public readonly bool Urgent;

        public StreamFocus(float x, float z, float velocityX = 0f, float velocityZ = 0f, bool urgent = false)
        {
            X = x;
            Z = z;
            VelocityX = velocityX;
            VelocityZ = velocityZ;
            Urgent = urgent;
        }
    }

    /// <summary>Шаг постройки: кусок поднять или опустить на одно кольцо (<see cref="From"/> → <see cref="To"/>).</summary>
    public readonly struct StreamJob
    {
        public readonly ChunkKey Key;
        public readonly ChunkRing From;
        public readonly ChunkRing To;

        public StreamJob(ChunkKey key, ChunkRing from, ChunkRing to)
        {
            Key = key;
            From = from;
            To = to;
        }

        public bool Up => To > From;

        public override string ToString() => $"{Key}: {From} → {To}";
    }

    /// <summary>
    /// Стриминг мира по кускам 64×64 (шаг 3, Docs/WorldStreaming.html): какой кусок в каком кольце должен быть вокруг точек
    /// фокуса и в каком порядке строить. Сам ничего не строит: Unity-сторона берёт шаги <see cref="TryNext"/> в пределах
    /// бюджета кадра и докладывает <see cref="Complete"/>. Опускание (выгрузка) идёт раньше подъёма — оно дешёвое и
    /// освобождает память; подъём — по расстоянию до ближайшей точки фокуса минус бонус по ходу движения, срочные точки
    /// (отлёт камеры) — первыми. Кусок поднимается/опускается по одному кольцу за шаг.
    /// </summary>
    public sealed class WorldStreamer
    {
        private readonly HashSet<ChunkKey> chunks;
        private readonly Dictionary<ChunkKey, ChunkRing> built = new Dictionary<ChunkKey, ChunkRing>();
        private readonly Dictionary<ChunkKey, ChunkRing> target = new Dictionary<ChunkKey, ChunkRing>();
        private readonly List<(StreamJob job, float score)> pending = new List<(StreamJob, float)>();
        private readonly Dictionary<ChunkKey, (float min, float max)> heights = new Dictionary<ChunkKey, (float, float)>();
        private int next;

        /// <summary>Что видит камера: куски в кадре строятся и за пределами обычных радиусов. null — только радиусы.</summary>
        public StreamView? View { get; set; }

        /// <summary>Самый низкий блок мира (<see cref="SetHeights"/>) — земля для горизонта <see cref="StreamView"/>.</summary>
        public float GroundY { get; private set; }

        /// <summary>Высоты содержимого кусков (низ и верх, м); без них <see cref="View"/> не действует.</summary>
        public void SetHeights(IEnumerable<KeyValuePair<ChunkKey, (float min, float max)>> values)
        {
            heights.Clear();
            GroundY = float.MaxValue;
            foreach (var kv in values)
            {
                if (!chunks.Contains(kv.Key))
                    continue;
                heights[kv.Key] = kv.Value;
                GroundY = Math.Min(GroundY, kv.Value.min);
            }

            if (heights.Count == 0)
                GroundY = 0f;
        }

        public StreamingConfig Config { get; }

        /// <param name="existing">Куски, в которых что-то есть (<see cref="WorldChunks.All"/>): пустые не строятся.</param>
        public WorldStreamer(IEnumerable<ChunkKey> existing, StreamingConfig config = null)
        {
            chunks = new HashSet<ChunkKey>(existing ?? Array.Empty<ChunkKey>());
            Config = config ?? new StreamingConfig();
        }

        /// <summary>Что построено у куска сейчас.</summary>
        public ChunkRing Built(ChunkKey key) => built.TryGetValue(key, out var r) ? r : ChunkRing.None;

        /// <summary>Какое кольцо куску нужно по последнему <see cref="Update"/>.</summary>
        public ChunkRing Target(ChunkKey key) => target.TryGetValue(key, out var r) ? r : ChunkRing.None;

        /// <summary>Построенные куски (не <see cref="ChunkRing.None"/>).</summary>
        public IReadOnlyDictionary<ChunkKey, ChunkRing> BuiltChunks => built;

        /// <summary>Сколько шагов ждёт в очереди после последнего <see cref="Update"/>.</summary>
        public int Pending => pending.Count - next;

        /// <summary>Расстояние от точки до ближайшей клетки куска по горизонтали, м (0 — точка внутри).</summary>
        public static float Distance(ChunkKey key, float x, float z)
        {
            var dx = Math.Max(Math.Max(key.MinX - x, 0f), x - (key.MaxX + 1));
            var dz = Math.Max(Math.Max(key.MinZ - z, 0f), z - (key.MaxZ + 1));
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Пересчитать нужные кольца и очередь по точкам фокуса. Дёшево: можно звать каждый кадр.</summary>
        public void Update(IReadOnlyList<StreamFocus> foci)
        {
            target.Clear();
            pending.Clear();
            next = 0;
            if (foci == null || foci.Count == 0)
                foci = Array.Empty<StreamFocus>();

            var full = Config.FullRadius;
            var middle = Math.Max(Config.MiddleRadius, full);
            var reach = middle + Config.Hysteresis;
            foreach (var f in foci)
            {
                foreach (var key in ChunkKey.Covering((int)Math.Floor(f.X - reach), (int)Math.Floor(f.Z - reach),
                             (int)Math.Floor(f.X + reach), (int)Math.Floor(f.Z + reach)))
                {
                    if (!chunks.Contains(key))
                        continue;
                    var d = Distance(key, f.X, f.Z);
                    var have = Built(key);
                    // запас: построенное держится до радиуса + Hysteresis
                    var ring = d <= full || (have == ChunkRing.Full && d <= full + Config.Hysteresis) ? ChunkRing.Full
                        : d <= middle || (have >= ChunkRing.Middle && d <= middle + Config.Hysteresis) ? ChunkRing.Middle
                        : ChunkRing.None;
                    if (ring > Target(key))
                        target[key] = ring;
                }
            }

            if (View.HasValue && Config.ViewRadius > 0f)
                AddVisible(View.Value);

            // опускание — всё построенное, что выше нужного
            foreach (var kv in built)
            {
                var want = Target(kv.Key);
                if (kv.Value > want)
                    pending.Add((new StreamJob(kv.Key, kv.Value, kv.Value - 1), float.MinValue));
            }

            // подъём — по очереди
            foreach (var kv in target)
            {
                var have = Built(kv.Key);
                if (kv.Value <= have)
                    continue;
                pending.Add((new StreamJob(kv.Key, have, have + 1), Score(kv.Key, foci, have)));
            }

            pending.Sort((a, b) => a.score.CompareTo(b.score));
        }

        /// <summary>На сколько выше считается камера для уже построенного куска, м: запас от прыжков и ступенек.</summary>
        private const float HoldHeight = 4f;

        /// <summary>Поднять кольца кусков, которые видит камера (с высоты видно дальше обычных радиусов).</summary>
        private void AddVisible(StreamView view)
        {
            var full = Math.Max(Config.ViewFullRadius, Config.FullRadius);
            var hold = view.Raised(HoldHeight);
            foreach (var kv in heights)
            {
                var key = kv.Key;
                var have = Built(key);
                if (Target(key) == ChunkRing.Full)
                    continue;
                var d = Distance(key, view.X, view.Z);
                var slack = have != ChunkRing.None ? Config.Hysteresis : 0f;
                if (d > Config.ViewRadius + slack)
                    continue;
                // дальний угол куска — не дальше диагонали от ближней клетки
                var far = Math.Min(d + WorldChunks.Size * 1.42f, Config.ViewRadius + slack);
                if (!view.Sees(d, far, kv.Value.min, kv.Value.max)
                    && (have == ChunkRing.None || !hold.Sees(Math.Max(0f, d - slack), far, kv.Value.min, kv.Value.max)))
                    continue;
                var ring = d <= full + (have == ChunkRing.Full ? Config.Hysteresis : 0f) ? ChunkRing.Full : ChunkRing.Middle;
                if (ring > Target(key))
                    target[key] = ring;
            }
        }

        /// <summary>
        /// Очередь подъёма: расстояние до ближайшей точки фокуса минус бонус по ходу движения; срочные точки — на 10 км
        /// раньше; среднее кольцо раньше полного у того же расстояния (сначала увидеть, потом трава).
        /// </summary>
        private float Score(ChunkKey key, IReadOnlyList<StreamFocus> foci, ChunkRing have)
        {
            var best = float.MaxValue;
            var cx = key.MinX + WorldChunks.Size * 0.5f;
            var cz = key.MinZ + WorldChunks.Size * 0.5f;
            foreach (var f in foci)
            {
                var d = Distance(key, f.X, f.Z);
                var speed = (float)Math.Sqrt(f.VelocityX * f.VelocityX + f.VelocityZ * f.VelocityZ);
                if (speed > 0.1f)
                {
                    var tx = cx - f.X;
                    var tz = cz - f.Z;
                    var len = (float)Math.Sqrt(tx * tx + tz * tz);
                    if (len > 0.01f)
                        d -= Config.ForwardBias * (tx * f.VelocityX + tz * f.VelocityZ) / (len * speed);
                }

                if (f.Urgent)
                    d -= 10000f;
                best = Math.Min(best, d);
            }

            return best + (have == ChunkRing.None ? 0f : 8f);
        }

        /// <summary>Следующий шаг очереди. Шаг не изменит состояние, пока не доложен <see cref="Complete"/>.</summary>
        public bool TryNext(out StreamJob job)
        {
            while (next < pending.Count)
            {
                job = pending[next++].job;
                if (Built(job.Key) == job.From)
                    return true;
            }

            job = default;
            return false;
        }

        /// <summary>Шаг выполнен: кусок теперь в кольце <see cref="StreamJob.To"/>.</summary>
        public void Complete(StreamJob job)
        {
            if (job.To == ChunkRing.None)
                built.Remove(job.Key);
            else
                built[job.Key] = job.To;
        }

        /// <summary>
        /// Готовы ли куски вокруг точки: все куски в радиусе <paramref name="radius"/> м построены не ниже
        /// <paramref name="atLeast"/> (отлёт камеры ждёт этого перед полётом).
        /// </summary>
        public bool Ready(float x, float z, float radius, ChunkRing atLeast)
        {
            foreach (var key in ChunkKey.Covering((int)Math.Floor(x - radius), (int)Math.Floor(z - radius),
                         (int)Math.Floor(x + radius), (int)Math.Floor(z + radius)))
            {
                if (chunks.Contains(key) && Distance(key, x, z) <= radius && Built(key) < atLeast)
                    return false;
            }

            return true;
        }
    }
}
