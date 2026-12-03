using System;
using System.Collections.Generic;
using ColorsAction.Audio;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.States;
using GameCore.Config;
using GameCore.DI;
using GameCore.Events;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Звук игры: пул 2D-голосов для разовых звуков (лимит <see cref="AudioConfig.Voices"/> с приоритетами), две дорожки
    /// музыки с переходом (тема меню ↔ тема исследования), фоновые лупы (ветер, болото, вода), лупы-источники в мире
    /// (костёр — громче вблизи). Банк событий — Configs/Audio.json, клипы — <see cref="SoundLibrary"/>.
    /// <para>Всё 2D: затухание с расстоянием и панорама считаются кодом, без 3D-звука, AudioMixer и фильтров (веб-билд).
    /// «Глухой» мир (колесо оружия, пауза, утопление) — тише и чуть ниже по высоте (<see cref="MuffleConfig"/>).</para>
    /// <para>Громкость: общая — <see cref="AudioListener.volume"/>, музыка и эффекты — <see cref="ApplyVolumes"/> (из настроек).
    /// Время — реальное: звук не зависит от замедления, фриз-кадров и паузы.</para>
    /// Создаёт и регистрирует в DI <see cref="GameBootstrap"/>; игровой код зовёт <see cref="GameAudio"/>.
    /// </summary>
    public sealed class AudioService : MonoBehaviour
    {
        /// <summary>Единственный сервис сцены (для <see cref="GameAudio"/>).</summary>
        public static AudioService Instance { get; private set; }

        /// <summary>Громкость музыки и эффектов 0..1 из настроек (до создания сервиса тоже запоминается).</summary>
        public static float MusicVolume { get; private set; } = 0.8f;

        public static float EffectsVolume { get; private set; } = 1f;

        public static void ApplyVolumes(float music, float effects)
        {
            MusicVolume = AudioMix.Clamp01(music);
            EffectsVolume = AudioMix.Clamp01(effects);
        }

        private sealed class Voice
        {
            public AudioSource Source;
            public bool Busy;
            public string Event;
            public int Priority;
            public double Started;
            public int Serial;
            public float Volume;
            public float Pitch;
            public SoundCategory Category;
            public bool IgnoreMuffle;
            public bool HasPoint;
            public Vector3 Point;
            public float MinDistance;
            public float MaxDistance;
        }

        private sealed class Pending
        {
            public double At;
            public string Event;
            public bool HasPoint;
            public Vector3 Point;
            public int Index;
            public float Volume = 1f;
        }

        private sealed class Ambience
        {
            public AudioSource Source;
            public AmbienceLoopConfig Config;
            public float Level = 1f;

            /// <summary>Своя фаза наплывов громкости и высоты (<see cref="AmbienceLoopConfig.VolumeDrift"/>).</summary>
            public float Phase;
        }

        private sealed class Emitter
        {
            public Transform Target;
            public string Event;
            public SoundEventConfig Config;
            public AudioSource Source;

            /// <summary>Своя высота источника (разброс <see cref="SoundEventConfig.Pitch"/>) и фаза колебаний.</summary>
            public float Pitch = 1f;
            public float Phase;
        }

        private AudioConfig config = new AudioConfig();
        private SoundLibrary library;
        private Func<object> currentState;
        private readonly List<Voice> voices = new List<Voice>();
        private readonly List<VoiceSlot> slots = new List<VoiceSlot>();
        private readonly List<Pending> pending = new List<Pending>();
        private readonly Dictionary<string, Ambience> ambience = new Dictionary<string, Ambience>();
        private readonly List<Emitter> emitters = new List<Emitter>();
        private readonly Dictionary<string, int> lastVariant = new Dictionary<string, int>();
        private readonly Dictionary<string, double> lastPlayed = new Dictionary<string, double>();
        private readonly HashSet<string> warned = new HashSet<string>();
        private readonly AudioSource[] music = new AudioSource[2];
        private readonly MusicCrossfade crossfade = new MusicCrossfade();
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();
        private CoinSeries coins;
        private GameSession session;
        private Transform listener;
        private float listenerSearch;
        private float muffle;
        private int serial;

        /// <summary>Игрок тонет (звуки глохнут до возрождения).</summary>
        public bool Drowning { get; set; }

        /// <summary>Сейчас глухой мир (0..1): колесо, пауза, утопление.</summary>
        public float Muffle => muffle;

        /// <summary>Сколько разовых звуков сыграно за игру (для автотестов).</summary>
        public int PlayedCount { get; private set; }

        /// <summary>id последнего сыгранного события (для автотестов).</summary>
        public string LastEvent { get; private set; }

        public static AudioService Create(Transform parent)
        {
            var go = new GameObject("Audio");
            go.transform.SetParent(parent, false);
            return go.AddComponent<AudioService>();
        }

        private void Awake()
        {
            Instance = this;
            library = Resources.Load<SoundLibrary>(SoundLibrary.Resource);
            if (library == null)
                Debug.LogWarning($"Звук: нет Resources/{SoundLibrary.Resource} (меню ColorsAction/Audio/Rebuild Sound Library).");
            for (int i = 0; i < 2; i++)
                music[i] = NewSource("Music" + i, true);
            combatLayer = NewSource("MusicCombatLayer", true);
            cinematicTheme = NewSource("MusicCinematic", false);
        }

        /// <summary>Конфиг, события игры и чтение текущего состояния (меню/игра/пауза) для музыки и приглушения.</summary>
        public void Init(IResolver resolver, Func<object> state)
        {
            currentState = state;
            var configs = resolver.Resolve<ConfigService>();
            if (configs.Exists(AudioConfig.Key))
                config = configs.Load<AudioConfig>(AudioConfig.Key) ?? new AudioConfig();
            coins = new CoinSeries(6, config.CoinSeriesReset);

            var voiceCount = Mathf.Clamp(config.Voices, 4, 64);
            while (voices.Count < voiceCount)
                voices.Add(new Voice { Source = NewSource("Voice" + voices.Count, false) });
            for (int i = 0; i < voices.Count; i++)
                slots.Add(default);

            foreach (var pair in config.Ambience)
            {
                if (pair.Value == null)
                    continue;
                var a = new Ambience { Source = NewSource("Ambience_" + pair.Key, true), Config = pair.Value, Level = pair.Value.Driven ? 0f : 1f,
                    Phase = UnityEngine.Random.value * 6.28f };
                a.Source.clip = Clip(pair.Value.Clip);
                ambience[pair.Key] = a;
            }

            if (resolver.TryResolve<IEventBus>(out var events))
            {
                subscriptions.Add(events.Subscribe<ItemPickedUp>(e =>
                {
                    if (e.Item?.KeyFor != null)
                        Play("item.key_pickup");
                }));
                subscriptions.Add(events.Subscribe<BonfireRested>(_ => Play("world.campfire_rest")));
                subscriptions.Add(events.Subscribe<PlayerRespawned>(_ => Drowning = false));
            }

            if (resolver.TryResolve<GameSession>(out session))
                session.Stamina.SpendFailed += OnStaminaEmpty;
        }

        private void OnDestroy()
        {
            foreach (var s in subscriptions)
                s.Dispose();
            subscriptions.Clear();
            if (session != null)
                session.Stamina.SpendFailed -= OnStaminaEmpty;
            if (Instance == this)
                Instance = null;
        }

        private void OnStaminaEmpty() => Play("player.stamina_empty");

        private AudioSource NewSource(string name, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0f;
            s.dopplerLevel = 0f;
            return s;
        }

#if UNITY_EDITOR
        /// <summary>Только редактор: последние сыгранные события «кадр событие → клип» (для проверки звука из CLI).</summary>
        public static readonly List<string> DebugRecent = new List<string>();
#endif

        private AudioClip Clip(string key)
        {
            var clip = library != null ? library.Get(key) : null;
            if (clip == null && !string.IsNullOrEmpty(key) && warned.Add(key))
                Debug.LogWarning($"Звук: нет клипа «{key}» в SoundLibrary.");
            return clip;
        }

        // ------------------------------------------------------------------ разовые звуки

        /// <summary>
        /// Сыграть событие банка. <paramref name="at"/> — точка в мире (затухание и панорама), null — без затухания.
        /// <paramref name="index"/> — вариант для <see cref="SoundPick.Index"/>. Возвращает ручку голоса (остановить — <see cref="Stop"/>).
        /// </summary>
        /// <param name="volume">Доля громкости события (тихие шаги медленной ходьбы); 1 — как в Audio.json.</param>
        public SoundHandle Play(string eventId, Vector3? at = null, int index = 0, float volume = 1f)
        {
            // Вибрация геймпада по тем же id (Configs/Rumble.json), до проверок звука: кулдаун и голоса у неё свои.
            Rumble.Sound(eventId, at.HasValue ? DistanceTo(at.Value) : 0f);
            if (string.IsNullOrEmpty(eventId) || !config.Events.TryGetValue(eventId, out var e) || e == null)
            {
                if (!string.IsNullOrEmpty(eventId) && warned.Add("event:" + eventId))
                    Debug.LogWarning($"Звук: нет события «{eventId}» в Audio.json.");
                return default;
            }

            var now = Time.unscaledTimeAsDouble;
            if (e.Cooldown > 0f && lastPlayed.TryGetValue(eventId, out var last) && now - last < e.Cooldown)
                return default;
            lastPlayed[eventId] = now;
            if (e.Delay > 0f)
            {
                pending.Add(new Pending { At = now + e.Delay, Event = eventId, HasPoint = at.HasValue, Point = at ?? default, Index = index, Volume = volume });
                return default;
            }

            return StartVoice(eventId, e, at, index, now, volume);
        }

        private SoundHandle StartVoice(string eventId, SoundEventConfig e, Vector3? at, int index, double now, float volume = 1f)
        {
            if (e.Clips == null || e.Clips.Length == 0)
                return default;
            int variant;
            switch (e.Pick)
            {
                case SoundPick.Index:
                    variant = SoundPicker.Index(e.Clips.Length, index);
                    break;
                case SoundPick.Series:
                    variant = SoundPicker.Index(e.Clips.Length, coins.Next(now));
                    break;
                default:
                    lastVariant.TryGetValue(eventId, out var previous);
                    variant = SoundPicker.Random(e.Clips.Length, lastVariant.ContainsKey(eventId) ? previous : -1, UnityEngine.Random.value);
                    break;
            }

            lastVariant[eventId] = variant;
            var clip = Clip(e.Clips[variant]);
            if (clip == null)
                return default;
            if (e.SurviveReload)
            {
                PlayDetached(clip, e);
                PlayedCount++;
                LastEvent = eventId;
                return default;
            }
#if UNITY_EDITOR
            // Отладка из CLI: какие события и клипы реально звучали (последние 64).
            DebugRecent.Add($"{Time.frameCount} {eventId} → {clip.name}");
            if (DebugRecent.Count > 64)
                DebugRecent.RemoveAt(0);
#endif
            // Далеко — не тратим голос.
            if (at.HasValue && e.MaxDistance > 0f && DistanceGain(at.Value, e) <= 0f)
                return default;

            for (int i = 0; i < voices.Count; i++)
            {
                var v = voices[i];
                slots[i] = new VoiceSlot { Busy = v.Busy, Priority = v.Priority, Started = v.Started, Event = v.Event };
            }

            var slot = VoiceAllocator.Choose(slots, eventId, e.Priority, e.MaxInstances);
            if (slot < 0)
                return default;
            var voice = voices[slot];
            voice.Source.Stop();
            voice.Busy = true;
            voice.Event = eventId;
            voice.Priority = e.Priority;
            voice.Started = now;
            voice.Serial = ++serial;
            voice.Volume = e.Volume * Mathf.Clamp01(volume);
            voice.Pitch = AudioMix.Pitch(e.Pitch, UnityEngine.Random.value);
            voice.Category = e.Category;
            voice.IgnoreMuffle = e.IgnoreMuffle || e.Category == SoundCategory.Ui;
            voice.HasPoint = at.HasValue && e.MaxDistance > 0f;
            voice.Point = at ?? default;
            voice.MinDistance = e.MinDistance;
            voice.MaxDistance = e.MaxDistance;
            voice.Source.clip = clip;
            voice.Source.loop = e.Loop;
            voice.Source.time = e.Start > 0f ? Mathf.Min(e.Start, Mathf.Max(0f, clip.length - 0.02f)) : 0f;
            ApplyVoice(voice);
            voice.Source.Play();
            PlayedCount++;
            LastEvent = eventId;
            return new SoundHandle(slot, voice.Serial);
        }

        /// <summary>
        /// Звук, который переживёт перезагрузку сцены (<see cref="SoundEventConfig.SurviveReload"/>): свой источник
        /// с DontDestroyOnLoad, удаляется, когда доиграет.
        /// </summary>
        private void PlayDetached(AudioClip clip, SoundEventConfig e)
        {
            var go = new GameObject("Sound_" + clip.name);
            DontDestroyOnLoad(go);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0f;
            s.dopplerLevel = 0f;
            s.ignoreListenerPause = true;
            s.clip = clip;
            s.pitch = AudioMix.Pitch(e.Pitch, UnityEngine.Random.value);
            s.volume = AudioMix.Volume(e.Volume, AudioMix.CategoryVolume(e.Category, MusicVolume, EffectsVolume), 1f, 1f);
            s.time = e.Start > 0f ? Mathf.Min(e.Start, Mathf.Max(0f, clip.length - 0.02f)) : 0f;
            s.Play();
            Destroy(go, clip.length / Mathf.Max(0.1f, s.pitch) + 0.1f);
        }

        /// <summary>Остановить звук по ручке (заряд дробовика сорвался).</summary>
        public void Stop(SoundHandle handle)
        {
            if (!handle.Valid || handle.Voice >= voices.Count)
                return;
            var v = voices[handle.Voice];
            if (v.Serial != handle.Serial || !v.Busy)
                return;
            v.Source.Stop();
            v.Busy = false;
        }

        public bool IsPlaying(SoundHandle handle) =>
            handle.Valid && handle.Voice < voices.Count && voices[handle.Voice].Serial == handle.Serial && voices[handle.Voice].Busy;

        // ------------------------------------------------------------------ лупы

        /// <summary>Громкость фонового лупа, который ведёт игра (<see cref="AmbienceLoopConfig.Driven"/>), 0..1.</summary>
        public void SetAmbienceLevel(string id, float level)
        {
            if (ambience.TryGetValue(id, out var a))
                a.Level = AudioMix.Clamp01(level);
        }

        /// <summary>Луп-источник в мире (костёр): звучит, пока игрок ближе <see cref="SoundEventConfig.MaxDistance"/>.</summary>
        public void AddEmitter(string eventId, Transform target)
        {
            if (target == null || !config.Events.TryGetValue(eventId, out var e) || e?.Clips == null || e.Clips.Length == 0)
                return;
            var source = NewSource("Loop_" + eventId, true);
            source.clip = Clip(e.Clips[0]);
            emitters.Add(new Emitter
            {
                Target = target, Event = eventId, Config = e, Source = source,
                Pitch = AudioMix.Pitch(e.Pitch, UnityEngine.Random.value), Phase = UnityEngine.Random.value * 100f,
            });
        }

        public void RemoveEmitter(Transform target)
        {
            for (int i = emitters.Count - 1; i >= 0; i--)
            {
                if (emitters[i].Target != target)
                    continue;
                if (emitters[i].Source != null)
                    Destroy(emitters[i].Source.gameObject);
                emitters.RemoveAt(i);
            }
        }

        // ------------------------------------------------------------------ кадр

        private void Update()
        {
            var dt = Time.unscaledDeltaTime;
            var now = Time.unscaledTimeAsDouble;
            FindListener(dt);

            var state = currentState?.Invoke();
            var muffled = WeaponWheel.IsOpen || state is PauseState || Drowning;
            muffle = AudioMix.Approach(muffle, muffled ? 1f : 0f, dt, config.Muffle.Fade);

            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (p.At > now)
                    continue;
                pending.RemoveAt(i);
                if (config.Events.TryGetValue(p.Event, out var e) && e != null)
                    StartVoice(p.Event, e, p.HasPoint ? p.Point : (Vector3?)null, p.Index, now, p.Volume);
            }

            foreach (var v in voices)
            {
                if (!v.Busy)
                    continue;
                if (!v.Source.isPlaying)
                {
                    v.Busy = false;
                    continue;
                }

                ApplyVoice(v);
            }

            UpdateMusic(state, dt);
            // Лупы мира (ветер, болото, вода, костры) — только в игре: в главном меню звучит свой эмбиент (волны).
            // Исключение — меню у костра перед боссом: там остаётся эмбиент мира.
            var inGame = state != null && !(state is BootState) && (!(state is MainMenuState) || MusicOverride.Quiet);
            var inMenu = state is MainMenuState && !inGame;
            worldLoops = AudioMix.Approach(worldLoops, inGame ? 1f : 0f, dt, config.Music.Crossfade);
            menuLoops = AudioMix.Approach(menuLoops, inMenu ? 1f : 0f, dt, config.Music.Crossfade);
            UpdateLoops();
        }

        /// <summary>Громкость лупов мира 0..1: 0 в главном меню, к 1 за время перехода музыки после «Начать игру».</summary>
        private float worldLoops;

        /// <summary>Громкость эмбиента меню (<see cref="AmbienceLoopConfig.Menu"/>) 0..1: 1 в главном меню, гаснет после старта.</summary>
        private float menuLoops;

        private void ApplyVoice(Voice v)
        {
            var gain = v.HasPoint ? AudioMix.DistanceGain(DistanceTo(v.Point), v.MinDistance, v.MaxDistance) : 1f;
            var m = v.IgnoreMuffle ? 1f : AudioMix.Muffled(muffle, config.Muffle.WorldVolume);
            v.Source.volume = AudioMix.Volume(v.Volume, AudioMix.CategoryVolume(v.Category, MusicVolume, EffectsVolume), m, gain);
            v.Source.pitch = v.Pitch * (v.IgnoreMuffle ? 1f : AudioMix.Muffled(muffle, config.Muffle.WorldPitch));
            v.Source.panStereo = v.HasPoint ? PanOf(v.Point) : 0f;
        }

        private void UpdateMusic(object state, float dt)
        {
            var cfg = config.Music;
            // До конца загрузки (BootState) тема не выбирается: иначе первые кадры начали бы тему исследования под меню.
            var started = -1;
            if (state != null && !(state is BootState))
            {
                // Бой с боссом — его тема вместо остальной музыки; у костра перед боссом — тишина (остаётся эмбиент).
                var track = state is MainMenuState ? (string.IsNullOrEmpty(cfg.Menu) ? null : cfg.Menu) : cfg.Exploration;
                // После старта из меню тема исследования вступает, когда камера отъехала от персонажа (MainMenuStage).
                if (!(state is MainMenuState) && (MainMenuStage.InMenu || MainMenuStage.Leaving))
                    track = null;
                if (MusicOverride.BossTheme != null)
                    track = MusicOverride.BossTheme;
                else if (MusicOverride.Quiet)
                    track = null;
                crossfade.Play(track);
                started = crossfade.Started;
            }

            if (started >= 0)
            {
                var s = music[started];
                s.clip = Clip(crossfade.Track(started));
                var layer = crossfade.Track(started) == cfg.Exploration && !string.IsNullOrEmpty(cfg.CombatLayer) ? Clip(cfg.CombatLayer) : null;
                if (s.clip != null && layer != null)
                {
                    // Тема исследования и боевой слой — с одного dspTime: одинаковой длины, зациклены, идут в такт.
                    var at = AudioSettings.dspTime + ScheduleLead;
                    s.PlayScheduled(at);
                    combatLayer.Stop();
                    combatLayer.clip = layer;
                    combatLayer.volume = 0f;
                    combatLayer.PlayScheduled(at);
                    combatSlot = started;
                }
                else if (s.clip != null && !ContinueTheme(s, music[1 - started], crossfade.Track(started), crossfade.Track(1 - started)))
                {
                    s.Play();
                }
            }

            crossfade.Tick(dt, cfg.Crossfade);
            // Бой — хоть один враг заметил игрока: слой быстро проявляется, после боя долго гаснет.
            combatGain = AudioMix.CombatGain(combatGain, InCombat(), dt, cfg.CombatFadeIn, cfg.CombatFadeOut);
            // Сцена подбора: тема исследования и боевой слой уходят, звучит своя тема сцены.
            var cinematic = PickupSequence.Playing;
            cinematicDuck = AudioMix.CombatGain(cinematicDuck, !cinematic, dt, cfg.CinematicFadeIn, cfg.CinematicFadeOut);
            if (cinematicTheme.isPlaying)
                cinematicTheme.volume = AudioMix.Volume(cfg.Volume * cfg.PickupThemeVolume, MusicVolume, 1f, 1f);
            var m = AudioMix.Muffled(muffle, config.Muffle.MusicVolume) * cinematicDuck;
            for (int i = 0; i < 2; i++)
            {
                var s = music[i];
                var gain = crossfade.Gain(i);
                if (gain <= 0f || crossfade.Track(i) == null)
                {
                    if (s.isPlaying)
                        s.Stop();
                    if (i == combatSlot)
                    {
                        combatLayer.Stop();
                        combatSlot = -1;
                    }

                    continue;
                }

                s.volume = AudioMix.Volume(cfg.Volume, MusicVolume, m, gain);
                // Слой звучит всегда, пока звучит тема (вне боя — на нуле), и уходит вместе с ней при переходе.
                if (i == combatSlot)
                    combatLayer.volume = AudioMix.Volume(cfg.Volume * cfg.CombatVolume, MusicVolume, m, gain * combatGain);
            }
        }

        /// <summary>
        /// Стадии боя с боссом — части одной темы одинаковой длины (<see cref="MusicConfig.BossPhases"/>): новая часть
        /// вступает с того же места, где звучит уходящая, и переход идёт в такт. true — запущено здесь.
        /// </summary>
        private bool ContinueTheme(AudioSource incoming, AudioSource outgoing, string track, string previous)
        {
            var phases = config.Music.BossPhases;
            if (phases == null || track == null || previous == null || System.Array.IndexOf(phases, track) < 0 ||
                System.Array.IndexOf(phases, previous) < 0 || outgoing == null || !outgoing.isPlaying || outgoing.clip == null ||
                incoming.clip == null || Mathf.Abs(outgoing.clip.length - incoming.clip.length) > 0.05f)
                return false;
            var at = AudioSettings.dspTime + ScheduleLead;
            var seconds = (double)outgoing.timeSamples / outgoing.clip.frequency + ScheduleLead;
            incoming.timeSamples = (int)(seconds * incoming.clip.frequency) % Mathf.Max(1, incoming.clip.samples);
            incoming.PlayScheduled(at);
            return true;
        }

        private AudioSource cinematicTheme;
        private float cinematicDuck = 1f;

        /// <summary>
        /// Тема сцены подбора — с начала сцены (вызывает <see cref="PickupSequence"/>): через PlayScheduled на ближайший
        /// dspTime, чтобы клип стартовал с точностью до сэмпла; таймлайн сцены идёт по тому же реальному времени.
        /// </summary>
        public void PlayPickupTheme()
        {
            var clip = Clip(config.Music.PickupTheme);
            if (clip == null)
                return;
            cinematicTheme.Stop();
            cinematicTheme.clip = clip;
            cinematicTheme.volume = AudioMix.Volume(config.Music.Volume * config.Music.PickupThemeVolume, MusicVolume, 1f, 1f);
            cinematicTheme.PlayScheduled(AudioSettings.dspTime);
            PlayedCount++;
            LastEvent = "music.pickup_theme";
        }

        /// <summary>Звучит тема сцены подбора (для автотестов).</summary>
        public bool PickupThemePlaying => cinematicTheme != null && cinematicTheme.isPlaying;

        /// <summary>Запас перед общим стартом темы и боевого слоя, секунды dsp (оба клипа успевают подготовиться).</summary>
        private const double ScheduleLead = 0.1;

        private AudioSource combatLayer;
        private int combatSlot = -1;
        private float combatGain;

        /// <summary>Громкость боевого слоя 0..1 (для автотестов).</summary>
        public float CombatGain => combatGain;

        /// <summary>Какой-нибудь живой враг заметил игрока (не спокоен).</summary>
        private static bool InCombat()
        {
            foreach (var enemy in EnemyController.All)
            {
                var brain = enemy != null ? enemy.Brain : null;
                // Тихий бэкстаб по спокойному врагу — ещё не бой.
                if (brain != null && brain.State != EnemyState.Idle && brain.State != EnemyState.Dead && !enemy.StealthStabbed)
                    return true;
            }

            return false;
        }

        private void UpdateLoops()
        {
            var muffled = AudioMix.Muffled(muffle, config.Muffle.WorldVolume);
            var m = muffled * worldLoops;
            var pitch = AudioMix.Muffled(muffle, config.Muffle.WorldPitch);
            var now = Time.unscaledTimeAsDouble;
            foreach (var a in ambience.Values)
            {
                if (a.Source.clip == null)
                    continue;
                // Наплывы: громкость и высота медленно и неровно гуляют, у каждого лупа своя фаза.
                var c = a.Config;
                var swell = 1f + AudioMix.Drift(now, c.DriftSpeed, a.Phase, c.VolumeDrift);
                var bend = 1f + AudioMix.Drift(now, c.DriftSpeed * 0.6f, a.Phase + 2.3f, c.PitchDrift);
                var volume = AudioMix.Volume(Mathf.Min(1f, c.Volume * swell), EffectsVolume, c.Menu ? muffled * menuLoops : m, a.Level);
                Loop(a.Source, volume, pitch * bend, 0f);
            }

            for (int i = emitters.Count - 1; i >= 0; i--)
            {
                var e = emitters[i];
                if (e.Target == null || e.Source == null)
                {
                    if (e.Source != null)
                        Destroy(e.Source.gameObject);
                    emitters.RemoveAt(i);
                    continue;
                }

                if (e.Source.clip == null)
                    continue;
                var point = e.Target.position;
                var gain = DistanceGain(point, e.Config);
                // Короткий луп (костёр) не звучит одинаково: громкость и высота плавно гуляют, у каждого источника — своя фаза.
                var c = e.Config;
                var swell = 1f + AudioMix.Drift(now, c.DriftSpeed, e.Phase, c.VolumeDrift);
                var bend = 1f + AudioMix.Drift(now, c.DriftSpeed * 0.7f, e.Phase + 3.1f, c.PitchDrift);
                var volume = AudioMix.Volume(Mathf.Min(1f, c.Volume * swell), EffectsVolume, m, gain);
                Loop(e.Source, volume, pitch * e.Pitch * bend, PanOf(point));
            }
        }

        /// <summary>Луп звучит, пока громкость больше нуля; новый старт — со случайного места, чтобы не звучать одинаково.</summary>
        private static void Loop(AudioSource s, float volume, float pitch, float pan)
        {
            if (volume <= 0.001f)
            {
                if (s.isPlaying)
                    s.Stop();
                return;
            }

            s.volume = volume;
            s.pitch = pitch;
            s.panStereo = pan;
            if (!s.isPlaying)
            {
                s.time = UnityEngine.Random.value * Mathf.Max(0f, s.clip.length - 0.1f);
                s.Play();
            }
        }

        // ------------------------------------------------------------------ слушатель

        private void FindListener(float dt)
        {
            if (listener != null)
                return;
            listenerSearch -= dt;
            if (listenerSearch > 0f)
                return;
            listenerSearch = 0.5f;
            var player = FindAnyObjectByType<PlayerController>();
            listener = player != null ? player.transform : null;
        }

        private Vector3 ListenerPoint
        {
            get
            {
                if (listener != null)
                    return listener.position;
                var cam = Camera.main;
                return cam != null ? cam.transform.position : Vector3.zero;
            }
        }

        private float DistanceTo(Vector3 point) => Vector3.Distance(ListenerPoint, point);

        private float DistanceGain(Vector3 point, SoundEventConfig e) => AudioMix.DistanceGain(DistanceTo(point), e.MinDistance, e.MaxDistance);

        private float PanOf(Vector3 point)
        {
            var cam = Camera.main;
            if (cam == null || config.Pan <= 0f)
                return 0f;
            var right = cam.transform.right;
            right.y = 0f;
            var side = Vector3.Dot(point - ListenerPoint, right.normalized);
            return Mathf.Clamp(side / Mathf.Max(0.1f, config.PanDistance), -1f, 1f) * config.Pan;
        }
    }

    /// <summary>Ручка звучащего голоса (остановить звук, проверить, звучит ли он).</summary>
    public readonly struct SoundHandle
    {
        public readonly int Voice;
        public readonly int Serial;

        public SoundHandle(int voice, int serial)
        {
            Voice = voice;
            Serial = serial;
        }

        public bool Valid => Serial > 0;
    }

    /// <summary>
    /// Короткие вызовы звука для игрового кода: без сервиса (тесты, сцена без бутстрапа) — молча ничего.
    /// id событий — ключи <c>events</c> в Configs/Audio.json.
    /// </summary>
    public static class GameAudio
    {
        public static SoundHandle Play(string eventId) => AudioService.Instance != null ? AudioService.Instance.Play(eventId) : default;

        public static SoundHandle Play(string eventId, Vector3 at) => AudioService.Instance != null ? AudioService.Instance.Play(eventId, at) : default;

        /// <summary>Тише обычного: <paramref name="volume"/> — доля громкости события (шаги медленной ходьбы).</summary>
        public static SoundHandle PlayQuiet(string eventId, float volume) =>
            AudioService.Instance != null ? AudioService.Instance.Play(eventId, null, 0, volume) : default;

        /// <summary>Вариант по номеру (<see cref="SoundPick.Index"/>): удар серии, сила трещины.</summary>
        public static SoundHandle PlayIndex(string eventId, int index, Vector3? at = null) =>
            AudioService.Instance != null ? AudioService.Instance.Play(eventId, at, index) : default;

        public static void Stop(SoundHandle handle) => AudioService.Instance?.Stop(handle);

        /// <summary>Звук попадания оружием по цели с учётом цвета: обычный, сильный, слабый; антипод — сильный со слоем.</summary>
        public static void Hit(ItemConfig weapon, ColorEffect effect, Vector3 at)
        {
            var family = weapon != null && weapon.IsRanged ? "shotgun" : "sword";
            switch (effect)
            {
                case ColorEffect.Weak:
                    Play($"hit.{family}.weak", at);
                    break;
                case ColorEffect.Strong:
                    Play($"hit.{family}.strong", at);
                    break;
                case ColorEffect.Antipode:
                    Play($"hit.{family}.strong", at);
                    Play("hit.strong_layer", at);
                    break;
                default:
                    Play($"hit.{family}.normal", at);
                    break;
            }
        }

        public static void SetAmbienceLevel(string id, float level) => AudioService.Instance?.SetAmbienceLevel(id, level);

        public static void PlayPickupTheme() => AudioService.Instance?.PlayPickupTheme();

        public static void AddEmitter(string eventId, Transform target) => AudioService.Instance?.AddEmitter(eventId, target);

        public static void RemoveEmitter(Transform target) => AudioService.Instance?.RemoveEmitter(target);

        public static bool Drowning
        {
            get => AudioService.Instance != null && AudioService.Instance.Drowning;
            set
            {
                if (AudioService.Instance != null)
                    AudioService.Instance.Drowning = value;
            }
        }
    }
}
