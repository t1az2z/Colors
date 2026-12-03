using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Картинка раскрытия мира: каждый кадр отдаёт шейдерам (ColorsAction/Terrain, /Scatter — Reveal.hlsl) состояние зон
    /// <c>_RevealZones[номер]</c> = центр кольца, текущий радиус, скорость. Закрытая зона — радиус −1 (серая),
    /// раскрытая — огромный радиус (кольца не видно), раскрывающаяся — радиус растёт от клетки объекта-триггера до
    /// дальнего угла зоны за <see cref="RevealConfig.DurationFor"/> (по реальному времени: кольцо идёт и во время сцены
    /// подбора). Логика (что раскрыто) — <see cref="WorldReveal"/>; здесь же опрос наборов сессии (<see cref="WorldReveal.Check"/>).
    /// Создаёт <see cref="LevelBuilder"/> на воксельной карте с раскраской.
    /// </summary>
    public sealed class WorldRevealView : MonoBehaviour
    {
        public const int MaxZones = 64;
        private const float Open = 100000f;
        private const float Closed = -1f;

        private static readonly int ZonesId = Shader.PropertyToID("_RevealZones");
        private static readonly int EdgeId = Shader.PropertyToID("_RevealEdge");
        private static readonly int EdgeColorId = Shader.PropertyToID("_RevealEdgeColor");
        private static readonly int PunchId = Shader.PropertyToID("_RevealPunch");

        private sealed class Ring
        {
            public int Index;
            public float Elapsed;
            public float Duration;
            public float Radius;
            public float Rate = 1f;
            public float OriginX;
            public float OriginZ;
        }

        /// <summary>Кольцо, ждущее отлёта камеры (<see cref="Deferred"/>): зона уже раскрыта в сессии, на карте ещё серая.</summary>
        public readonly struct HeldRing
        {
            public readonly int Index;
            public readonly RevealZone Zone;
            public readonly float OriginX;
            public readonly float OriginZ;
            public readonly float Duration;

            public HeldRing(int index, RevealZone zone, float originX, float originZ, float duration)
            {
                Index = index;
                Zone = zone;
                OriginX = originX;
                OriginZ = originZ;
                Duration = duration;
            }
        }

        private readonly List<Ring> held = new List<Ring>();

        /// <summary>
        /// Кольца с анимацией не стартуют сами, а ждут (<see cref="Held"/>), пока их не запустит отлёт камеры
        /// (<see cref="Release"/>) или не откроет сразу (<see cref="OpenHeld"/>). Ставит RevealDirector.
        /// </summary>
        public bool Deferred { get; set; }

        /// <summary>Кольцо встало в очередь (номер зоны) — сразу, в момент срабатывания триггера.</summary>
        public event System.Action<int> RingHeld;

        public int HeldCount => held.Count;

        public HeldRing Held(int i)
        {
            var r = held[i];
            return new HeldRing(r.Index, reveal.Zones[r.Index - 1], r.OriginX, r.OriginZ, r.Duration);
        }

        /// <summary>Запустить все ждущие кольца сейчас (без задержки <see cref="RevealConfig.Delay"/>).</summary>
        public void Release()
        {
            foreach (var r in held)
            {
                r.Elapsed = 0f;
                rings.RemoveAll(x => x.Index == r.Index);
                rings.Add(r);
            }

            held.Clear();
        }

        /// <summary>Открыть все ждущие зоны сразу, без кольца (персонаж умер, пока они ждали).</summary>
        public void OpenHeld()
        {
            foreach (var r in held)
                zones[r.Index].z = Open;
            held.Clear();
            Push();
        }

        /// <summary>Идущие кольца — во столько раз быстрее (пропуск отлёта).</summary>
        public void SpeedUp(float rate)
        {
            foreach (var r in rings)
                r.Rate = Mathf.Max(r.Rate, rate);
        }

        /// <summary>Доля пути кольца зоны 0..1 (1 — раскрыта или не идёт).</summary>
        public float Progress(int index)
        {
            foreach (var r in rings)
                if (r.Index == index)
                    return Mathf.Clamp01(r.Elapsed / Mathf.Max(0.01f, r.Duration));
            foreach (var r in held)
                if (r.Index == index)
                    return 0f;
            return 1f;
        }

        private readonly Vector4[] zones = new Vector4[MaxZones];
        private readonly List<Ring> rings = new List<Ring>();
        private WorldReveal reveal;
        private RevealConfig config;

        public WorldReveal Reveal => reveal;

        /// <summary>Идёт ли сейчас хоть одно кольцо.</summary>
        public bool Animating => rings.Count > 0;

        /// <summary>Текущий радиус кольца зоны (для автопрогона), м.</summary>
        public float RadiusOf(int index) => index >= 0 && index < MaxZones ? zones[index].z : Closed;

        public void Init(WorldReveal worldReveal, RevealConfig revealConfig)
        {
            if (reveal != null)
                reveal.Revealed -= OnRevealed;
            reveal = worldReveal;
            config = revealConfig ?? new RevealConfig();
            if (reveal.Zones.Count >= MaxZones)
                Debug.LogWarning($"Раскрытие: зон {reveal.Zones.Count}, шейдер знает только {MaxZones - 1}", this);
            for (int i = 0; i < MaxZones; i++)
                zones[i] = new Vector4(0f, 0f, reveal.IsRevealed(i) ? Open : Closed, config.Speed);
            reveal.Revealed += OnRevealed;
            // Триггеры, сработавшие до загрузки (сундук открыт в старом сохранении), — без анимации.
            reveal.Check(false);
            Push();
        }

        private void OnDestroy()
        {
            if (reveal != null)
                reveal.Revealed -= OnRevealed;
        }

        private void OnRevealed(int index, RevealZone zone, bool animate)
        {
            if (index <= 0 || index >= MaxZones)
                return;
            var origin = reveal.Origin(zone);
            if (!animate || origin == null)
            {
                zones[index].z = Open;
                return;
            }

            var ox = origin.Value.X + 0.5f;
            var oz = origin.Value.Z + 0.5f;
            var radius = WorldReveal.MaxRadius(zone, ox, oz) + config.EdgeWidth + config.EdgeNoise;
            var duration = config.DurationFor(radius);
            zones[index] = new Vector4(ox, oz, Closed, radius / Mathf.Max(0.01f, duration));
            rings.RemoveAll(r => r.Index == index);
            var ring = new Ring { Index = index, Elapsed = -config.Delay, Duration = duration, Radius = radius, OriginX = ox, OriginZ = oz };
            if (Deferred)
            {
                // Отлёт камеры запустит кольцо сам (Release), зона до тех пор серая.
                held.RemoveAll(r => r.Index == index);
                held.Add(ring);
                RingHeld?.Invoke(index);
                return;
            }

            rings.Add(ring);
        }

        private void Update()
        {
            if (reveal == null)
                return;
            reveal.Check();
            var dt = Time.unscaledDeltaTime;
            for (int i = rings.Count - 1; i >= 0; i--)
            {
                var r = rings[i];
                r.Elapsed += dt * r.Rate;
                if (r.Elapsed < 0f)
                    continue;
                var t = Mathf.Clamp01(r.Elapsed / r.Duration);
                // Лёгкое замедление к краю: старт резкий, к границам зоны кольцо доползает.
                var eased = 1f - (1f - t) * (1f - t) * 0.35f - (1f - t) * 0.65f;
                zones[r.Index].z = Mathf.Max(0.001f, eased * r.Radius);
                if (t >= 1f)
                {
                    zones[r.Index].z = Open;
                    rings.RemoveAt(i);
                }
            }

            Push();
        }

        private void Push()
        {
            Shader.SetGlobalVectorArray(ZonesId, zones);
            Shader.SetGlobalVector(EdgeId, new Vector4(config.EdgeWidth, config.EdgeIntensity, config.EdgeNoise, 0f));
            var color = ColorUtility.TryParseHtmlString(config.EdgeColor, out var c) ? c : Color.white;
            Shader.SetGlobalVector(EdgeColorId, new Vector4(color.r, color.g, color.b, 1f));
            Shader.SetGlobalVector(PunchId, new Vector4(config.PunchDuration, config.PunchOvershoot, 0f, 0f));
        }

        /// <summary>
        /// Без зон (старые карты) и вне карты с раскрытием: всё раскрыто — шейдеры раскраски не должны видеть пустой
        /// массив (нули = закрыто).
        /// </summary>
        public static void PushAllOpen()
        {
            var open = new Vector4[MaxZones];
            for (int i = 0; i < MaxZones; i++)
                open[i] = new Vector4(0f, 0f, Open, 1f);
            Shader.SetGlobalVectorArray(ZonesId, open);
            Shader.SetGlobalVector(PunchId, new Vector4(0.45f, 2.4f, 0f, 0f));
        }
    }
}
