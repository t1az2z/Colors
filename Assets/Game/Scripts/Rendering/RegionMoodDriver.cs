using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Настроение локаций (Configs/RegionMoods.json) в игре: каждый кадр берёт доли регионов в точке, куда смотрит камера
    /// (игрок или кадр сцены), сглаживает их и отдаёт атмосфере (<see cref="Atmosphere.SetMoods"/> — свет, небо, туман,
    /// пост-процесс), теням облаков (<see cref="CloudShadows"/>), частицам (<see cref="AmbientFx"/>) и фоновым звукам. Свет и звук действуют и на сером мире,
    /// частицы — только над раскрытым. Создаёт <see cref="LevelBuilder"/> в мире из регионов.
    /// </summary>
    public sealed class RegionMoodDriver : MonoBehaviour
    {
        private RegionMoodsConfig config;
        private RegionMoodBlend blend;
        private AmbientFx fx;
        private CloudShadows clouds;
        private readonly List<RainFx> rains = new List<RainFx>();
        private readonly Dictionary<string, Lightning> storms = new Dictionary<string, Lightning>();
        private CameraRig rig;
        private Vector3 lastPoint;
        private bool started;
        private readonly Dictionary<string, float> target = new Dictionary<string, float>();
        private readonly Dictionary<string, float> weights = new Dictionary<string, float>();
        private readonly Dictionary<string, AtmospherePreset> presets = new Dictionary<string, AtmospherePreset>();
        private readonly Dictionary<string, float> loops = new Dictionary<string, float>();
        private readonly Dictionary<MoodSound, float> nextSound = new Dictionary<MoodSound, float>();
        private readonly List<Atmosphere.Mood> moods = new List<Atmosphere.Mood>();
        private readonly List<string> order = new List<string>();

        public static RegionMoodDriver Current { get; private set; }

        /// <summary>Доли настроений сейчас (сглаженные).</summary>
        public IReadOnlyDictionary<string, float> Weights => weights;

        public AmbientFx Fx => fx;

        public CloudShadows Clouds => clouds;

        public IReadOnlyList<RainFx> Rains => rains;

        /// <summary>Гроза региона; null — нет.</summary>
        public Lightning Storm(string region) => storms.TryGetValue(region, out var s) ? s : null;

        /// <summary>Точка вместо камеры (съёмка кадров); null — камера.</summary>
        public Vector3? PointOverride { get; set; }

        public void Init(RegionMoodsConfig moodsConfig, WorldBuild world, WorldReveal reveal)
        {
            Current = this;
            config = moodsConfig;
            blend = new RegionMoodBlend(world.Map, config.Band);
            fx = new AmbientFx(config, world, reveal, transform);
            clouds = new CloudShadows(config.Clouds);
            foreach (var kv in config.Regions)
            {
                if (!string.IsNullOrEmpty(kv.Value.Atmosphere))
                {
                    var preset = ArtAssets.Load<AtmospherePreset>(kv.Value.Atmosphere);
                    if (preset == null)
                        Debug.LogWarning($"Настроение «{kv.Key}»: нет пресета Resources/{kv.Value.Atmosphere}", this);
                    presets[kv.Key] = preset;
                }

                foreach (var id in kv.Value.Ambience.Keys)
                    loops[id] = 0f;
                if (kv.Value.Rain != null)
                {
                    rains.Add(new RainFx(kv.Key, kv.Value.Rain, world.Map, transform));
                    if (!string.IsNullOrEmpty(kv.Value.Rain.Sound))
                        loops[kv.Value.Rain.Sound] = 0f;
                }

                if (kv.Value.Lightning != null)
                    storms[kv.Key] = new Lightning(kv.Value.Lightning, Random.Range(0, int.MaxValue));
            }
        }

        private void LateUpdate()
        {
            if (config == null)
                return;
            if (rig == null && (rig = FindAnyObjectByType<CameraRig>()) == null)
                return;
            var point = PointOverride ?? (rig.ShotActive ? rig.ShotLook : rig.FollowPoint);
            var flat = new Vector2(point.x - lastPoint.x, point.z - lastPoint.z);
            var snap = !started || flat.magnitude > config.SnapDistance;
            lastPoint = point;
            if (blend.Evaluate(point.x, point.z, target))
                started = true;
            if (!started)
                return;
            RegionMoodBlend.Approach(weights, target, Time.unscaledDeltaTime, snap ? 0f : config.SmoothSeconds);

            // порядок постоянный (по id): базовый Volume не меняется посреди перехода
            order.Clear();
            order.AddRange(weights.Keys);
            order.Sort(string.CompareOrdinal);
            moods.Clear();
            foreach (var id in order)
                moods.Add(new Atmosphere.Mood(presets.TryGetValue(id, out var p) ? p : null, weights[id]));
            var atmosphere = Atmosphere.Current;
            if (atmosphere != null)
            {
                atmosphere.SetMoods(moods);
                var shade = 0f;
                foreach (var w in weights)
                    shade += w.Value * (config.Of(w.Key)?.Clouds ?? 0f);
                clouds.Tick(atmosphere.Sun, shade, Time.deltaTime);
                atmosphere.Flash = TickStorms(point);
            }

            foreach (var rain in rains)
                rain.Tick(point, target.ContainsKey(rain.Region), snap);

            fx.Tick(point, weights, snap);
            UpdateSound(point);
        }

        private float TickStorms(Vector3 point)
        {
            var flash = 0f;
            foreach (var kv in storms)
            {
                weights.TryGetValue(kv.Key, out var weight);
                if (kv.Value.Tick(Time.deltaTime, weight > 0.5f) && weight > 0.2f)
                {
                    var side = Random.insideUnitCircle.normalized * 8f;
                    GameAudio.Play(config.Of(kv.Key).Lightning.Thunder, point + new Vector3(side.x, 4f, side.y));
                }

                flash += kv.Value.Level * weight;
            }

            return flash;
        }

        private void UpdateSound(Vector3 point)
        {
            order.Clear();
            order.AddRange(loops.Keys);
            foreach (var id in order)
            {
                var level = 0f;
                foreach (var w in weights)
                    if (config.Of(w.Key) is { } mood && mood.Ambience.TryGetValue(id, out var volume))
                        level += w.Value * volume;
                foreach (var rain in rains)
                    if (config.Of(rain.Region).Rain.Sound == id)
                        level += rain.Share;
                loops[id] = level;
                GameAudio.SetAmbienceLevel(id, level);
            }

            foreach (var w in weights)
            {
                var mood = config.Of(w.Key);
                if (mood == null || w.Value < 0.6f)
                    continue;
                foreach (var sound in mood.Sounds)
                {
                    if (!nextSound.TryGetValue(sound, out var at))
                    {
                        nextSound[sound] = Time.time + Random.Range(sound.MinDelay, sound.MaxDelay) * 0.5f;
                        continue;
                    }

                    if (Time.time < at)
                        continue;
                    nextSound[sound] = Time.time + Random.Range(sound.MinDelay, sound.MaxDelay);
                    var side = Random.insideUnitCircle.normalized * 8f;
                    GameAudio.Play(sound.Event, point + new Vector3(side.x, 2f, side.y));
                }
            }
        }

        private void OnDestroy()
        {
            clouds?.Dispose();
            foreach (var id in loops.Keys)
                GameAudio.SetAmbienceLevel(id, 0f);
            if (Atmosphere.Current != null)
            {
                Atmosphere.Current.SetMoods(null);
                Atmosphere.Current.Flash = 0f;
            }
            if (Current == this)
                Current = null;
        }
    }
}
