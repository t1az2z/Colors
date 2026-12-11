using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.States;
using ColorsAction.Unity.Voxel;
using GameCore.Config;
using GameCore.DI;
using GameCore.Fsm;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Отлёт камеры на раскрытие зоны мира (Configs/RevealCinematic.json, <see cref="RevealCinematicConfig"/>).
    /// <para>Очередь: кольца с анимацией не стартуют сами (<see cref="WorldRevealView.Deferred"/>), а ждут, пока нет
    /// других сцен — подбора предмета (<see cref="PickupSequence"/>), инвентаря, паузы, колеса оружия. В игре отлёт
    /// идёт через <see cref="RevealCinematicConfig.StartDelay"/> после триггера (враг успевает расколоться), у костра —
    /// через <see cref="RevealCinematicConfig.BonfireDelay"/> после начала отдыха, и меню костра ждёт его конца
    /// (<see cref="CinematicGate"/>). Сцена подбора, раскрывшая зону, отдаёт камеру прямо с крупного плана
    /// (<see cref="TakeHandOff"/>). Персонаж умер, пока кольцо ждало, — зона открывается сразу, без сцены.</para>
    /// <para>Сцена: в игре мир застывает (<see cref="GameTimeScale.SetCinematic"/>), HUD гаснет; камера отлетает вверх и
    /// назад к точке кольца (угол поворота — обычный, наклон круче, расстояние по размеру зоны —
    /// <see cref="RevealFraming"/>), кольцо стартует на подлёте, взгляд плавно смещается к центру зоны с лёгким
    /// наездом, затем камера возвращается к персонажу. Esc / Start — пропуск: кольцо доигрывает быстрее, камера
    /// возвращается сразу. Всё по реальному времени. Создаётся бутстрапом.</para>
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public sealed class RevealDirector : GameBehaviour
    {
        private enum Phase
        {
            Idle,
            FlyOut,
            Hold,
            FlyBack
        }

        private struct Pose
        {
            public float Yaw;
            public float Pitch;
            public float Distance;
            public Vector3 Look;
        }

        public static RevealDirector Instance { get; private set; }

        /// <summary>Идёт отлёт (пауза, инвентарь и колесо оружия в это время не открываются, Esc/Start — пропуск).</summary>
        public static bool Playing => Instance != null && Instance.phase != Phase.Idle;

        /// <summary>Esc / Start этого кадра принадлежит отлёту: он идёт или кончился в этом же кадре (директор работает
        /// раньше бутстрапа, и Esc последнего кадра иначе открыл бы паузу).</summary>
        public static bool OwnsPause => Playing || (Instance != null && Instance.endFrame == Time.frameCount);

        /// <summary>Ждут ли кольца отлёта: сцена подбора тогда не возвращает камеру, а отдаёт её (<see cref="TakeHandOff"/>).</summary>
        public static bool WantsHandOff => Instance != null && Instance.phase == Phase.Idle && Instance.Ready && Instance.view.HeldCount > 0;

        /// <summary>
        /// Сцена подбора кончилась на крупном плане: отлёт начинается сразу с этого кадра (мир уже стоит, камера —
        /// в кадре сцены). false — отлёта не будет, сцена возвращает камеру сама.
        /// </summary>
        public static bool TakeHandOff()
        {
            if (!WantsHandOff)
                return false;
            return Instance.Begin(true);
        }

        private RevealCinematicConfig config;
        private GameSession session;
        private StateMachine fsm;
        private CinematicGate gate;
        private GameInput input;

        private WorldRevealView view;
        private CameraRig rig;
        private PlayerController player;
        private PlayerCombat combat;
        private float nextFind;

        private float pendingSince = -1f;
        private float bonfireSince = -1f;
        private bool wasBonfire;

        private Phase phase;
        private int endFrame = -1;
        private float phaseTime;
        private float phaseLength;
        private float sinceRelease;
        private bool released;
        private float holdFor;
        private bool skipped;
        private bool frozeWorld;
        private RevealFrame frame;
        private float lookY;
        private float shotYaw;
        private Pose from;
        private readonly List<int> indices = new List<int>();

        // Размытие дальнего плана (Gaussian DoF атмосферы считается от камеры ~22 м): в отлёте камера дальше — начало и
        // конец размытия сдвигаются на столько же, свой Volume поверх атмосферы.
        private Volume dofVolume;
        private DepthOfField dof;
        private float dofStart = 32f;
        private float dofEnd = 70f;
        private bool dofActive;

        public RevealCinematicConfig Config => config;

        /// <summary>Номера зон текущего отлёта (для автотестов).</summary>
        public IReadOnlyList<int> Indices => indices;

        /// <summary>Расстояние кадра раскрытия текущего отлёта (для автотестов), м.</summary>
        public float FrameDistance => frame.Distance;

        public bool Skipped => skipped;

        private bool Ready => config != null && config.Enabled && view != null && view.Reveal != null;

        protected override void OnConstruct(IResolver resolver)
        {
            var configs = resolver.Resolve<ConfigService>();
            config = configs.Exists(RevealCinematicConfig.Key)
                ? configs.Load<RevealCinematicConfig>(RevealCinematicConfig.Key)
                : new RevealCinematicConfig();
            session = resolver.Resolve<GameSession>();
            fsm = resolver.Resolve<StateMachine>();
            gate = resolver.Resolve<CinematicGate>();
            input = resolver.Resolve<GameInput>();
        }

        private void OnEnable()
        {
            Instance = this;
            // Снова включён: очередь колец — снова наша (OnDisable её отпускал).
            if (view != null && config != null)
                view.Deferred = config.Enabled;
        }

        private void OnDisable()
        {
            if (phase != Phase.Idle)
                End();
            // Без директора очереди нет: ждущие кольца — сразу, флаг снят (иначе меню костра ждало бы вечно).
            if (view != null)
            {
                view.Deferred = false;
                view.Release();
            }

            if (gate != null)
                gate.Busy = false;
            if (Instance == this)
                Instance = null;
        }

        private void OnDestroy()
        {
            if (view != null)
                view.RingHeld -= OnHeld;
            if (dofVolume != null)
            {
                Destroy(dofVolume.sharedProfile);
                Destroy(dofVolume.gameObject);
            }
        }

        private void Update()
        {
            if (config == null || fsm == null)
                return;
            FindView();
            if (view == null)
            {
                // Вида раскрытия нет (уровень без зон или он выгружен): ждать нечего — иначе флаг застрянет и меню
                // костра не откроется.
                if (phase != Phase.Idle)
                    End();
                gate.Busy = false;
                return;
            }

            if (!config.Enabled)
            {
                // Выключено на ходу: идущий отлёт кончается, всё ждущее — сразу кольцом, дальше без очереди.
                if (phase != Phase.Idle)
                    End();
                view.Deferred = false;
                view.Release();
                gate.Busy = false;
                return;
            }

            var atBonfire = fsm.Current is BonfireState;
            if (atBonfire && !wasBonfire)
                bonfireSince = Time.unscaledTime;
            wasBonfire = atBonfire;

            if (phase == Phase.Idle)
                TryStart();
            else
                Tick();
            gate.Busy = phase != Phase.Idle || view.HeldCount > 0;
        }

        private void FindView()
        {
            if (view != null || Time.unscaledTime < nextFind)
                return;
            nextFind = Time.unscaledTime + 0.25f;
            view = FindAnyObjectByType<WorldRevealView>();
            if (view == null)
                return;
            view.Deferred = config.Enabled;
            view.RingHeld += OnHeld;
        }

        /// <summary>Сколько отлёт ждёт готовности кусков у зоны (мир по кускам), не дольше, с.</summary>
        private const float StreamWaitMax = 3f;

        /// <summary>Радиус вокруг точки кольца, где куски должны быть построены до отлёта, м (кадр отлёта ≈ ±25 м).</summary>
        private const float StreamReadyRadius = 40f;

        private void OnHeld(int index)
        {
            if (pendingSince < 0f)
                pendingSince = Time.unscaledTime;
            // Мир по кускам: куски у раскрываемой зоны — в очередь первыми, отлёт подождёт их (TryStart).
            SetStreamFocus();
            // Сразу, в кадре срабатывания: костёр не должен успеть открыть меню.
            if (gate != null)
                gate.Busy = true;
        }

        // ------------------------------------------------------------------ очередь

        private void TryStart()
        {
            if (view.HeldCount == 0)
            {
                pendingSince = -1f;
                return;
            }

            if (pendingSince < 0f)
                pendingSince = Time.unscaledTime;
            // Персонаж умер, пока кольцо ждало: зона просто открывается, без сцены.
            if (session.Vitals.Health.IsDead)
            {
                view.OpenHeld();
                pendingSince = -1f;
                ClearStreamFocus();
                return;
            }

            // Сцена подбора сама отдаст камеру (TakeHandOff), другие сцены, пауза и колесо — переждать.
            if (PickupSequence.Playing || GameTimeScale.Paused || WeaponWheel.IsOpen)
                return;
            if (rig == null)
                rig = FindAnyObjectByType<CameraRig>();
            if (rig == null)
            {
                // Камеры нет (тестовая сцена) — кольца без отлёта.
                view.Release();
                pendingSince = -1f;
                return;
            }

            if (rig.ShotActive)
                return;
            var now = Time.unscaledTime;
            if (fsm.Current is PlayState)
            {
                if (now - pendingSince < config.StartDelay)
                    return;
            }
            else if (fsm.Current is BonfireState)
            {
                if (now - Mathf.Max(pendingSince, bonfireSince) < config.BonfireDelay)
                    return;
            }
            else
            {
                return;
            }

            // Мир по кускам: у зоны ещё не построен вид — подождать (не дольше StreamWaitMax).
            if (!StreamReady() && now - pendingSince < StreamWaitMax + config.StartDelay)
                return;
            Begin(false);
        }

        // ------------------------------------------------------------------ сцена

        /// <returns>false — отлёта не будет (нет камеры): кольца пущены сразу, сцена подбора доделывает конец сама.</returns>
        private bool Begin(bool handOff)
        {
            if (rig == null)
                rig = FindAnyObjectByType<CameraRig>();
            if (rig == null)
            {
                view.Release();
                return false;
            }

            if (player == null)
            {
                player = FindAnyObjectByType<PlayerController>();
                combat = player != null ? player.GetComponent<PlayerCombat>() : null;
            }

            // Кадр по всем ждущим кольцам: точки колец и их зоны.
            indices.Clear();
            var origins = new List<(float X, float Z)>();
            var zones = new List<RevealZone>();
            var ySum = 0f;
            for (int i = 0; i < view.HeldCount; i++)
            {
                var h = view.Held(i);
                indices.Add(h.Index);
                origins.Add((h.OriginX, h.OriginZ));
                zones.Add(h.Zone);
                var cell = view.Reveal.Origin(h.Zone);
                ySum += cell != null ? cell.Value.Y : (player != null ? player.transform.position.y : 0f);
            }

            var cam = UnityEngine.Camera.main;
            frame = RevealFraming.Frame(origins, zones, config, rig.FieldOfView, cam != null ? cam.aspect : 16f / 9f);
            lookY = ySum / Mathf.Max(1, origins.Count) + config.LookHeight;

            from = handOff && rig.ShotActive
                ? new Pose { Yaw = rig.ShotYaw, Pitch = rig.ShotPitch, Distance = rig.ShotDistance, Look = rig.ShotLook }
                : NormalPose();
            // Угол поворота — обычный (кратчайшим путём): игрок не теряет, где что.
            shotYaw = from.Yaw + Mathf.DeltaAngle(from.Yaw, rig.Yaw);

            // Сцена подбора отдаёт уже застывший мир (её SetCinematic(true) не снят) — снимать его теперь нам.
            frozeWorld = handOff || fsm.Current is PlayState;
            if (frozeWorld)
            {
                GameTimeScale.SetCinematic(true);
                if (player != null)
                {
                    player.Frozen = true;
                    if (player.Deformer != null)
                        player.Deformer.UnscaledTime = true;
                }

                if (combat != null)
                    combat.UnscaledTime = true;
            }

            HudFade.Set(this, 0f, config.HudFade);
            BeginDepthOfField();
            phase = Phase.FlyOut;
            phaseTime = 0f;
            phaseLength = config.FlyOut;
            sinceRelease = 0f;
            released = false;
            skipped = false;
            holdFor = config.HoldMin;
            pendingSince = -1f;
            Tick(0f);
            return true;
        }

        private void Tick() => Tick(Mathf.Min(Time.unscaledDeltaTime, 1f / 20f));

        private void Tick(float dt)
        {
            if (!skipped && phase != Phase.FlyBack && input != null && input.Pressed(GameAction.Pause))
                Skip();

            phaseTime += dt;
            if (released)
                sinceRelease += dt;
            var k = Mathf.Clamp01(phaseTime / Mathf.Max(0.01f, phaseLength));
            switch (phase)
            {
                case Phase.FlyOut:
                    if (!released && k >= config.RingStart)
                        ReleaseRings();
                    Apply(Blend(from, ShotPose(), Smooth(k)));
                    if (k >= 1f)
                    {
                        if (!released)
                            ReleaseRings();
                        Enter(Phase.Hold, float.MaxValue);
                    }

                    break;
                case Phase.Hold:
                    Apply(ShotPose());
                    if (sinceRelease >= holdFor)
                    {
                        from = ShotPose();
                        Enter(Phase.FlyBack, config.FlyBack);
                    }

                    break;
                case Phase.FlyBack:
                    Apply(Blend(from, NormalPose(), Smooth(k)));
                    if (k >= 1f)
                        End();
                    break;
            }
        }

        private void Enter(Phase next, float length)
        {
            phase = next;
            phaseTime = 0f;
            phaseLength = length;
        }

        private void ReleaseRings()
        {
            released = true;
            sinceRelease = 0f;
            var longest = 0f;
            for (int i = 0; i < view.HeldCount; i++)
                longest = Mathf.Max(longest, view.Held(i).Duration);
            holdFor = config.HoldFor(longest);
            view.Release();
        }

        /// <summary>Esc / Start: кольца доигрывают быстрее, камера сразу возвращается.</summary>
        private void Skip()
        {
            skipped = true;
            if (!released)
                ReleaseRings();
            view.SpeedUp(config.SkipRingSpeed);
            from = Current();
            Enter(Phase.FlyBack, config.SkipFlyBack);
        }

        /// <summary>Срочная точка стримера — середина ждущих колец (WorldStreamView.UrgentFocus).</summary>
        private void SetStreamFocus()
        {
            var stream = WorldStreamView.Current;
            if (stream == null || view == null || view.HeldCount == 0)
                return;
            float x = 0f, z = 0f;
            for (int i = 0; i < view.HeldCount; i++)
            {
                var h = view.Held(i);
                x += h.OriginX;
                z += h.OriginZ;
            }

            stream.UrgentFocus = new Vector3(x / view.HeldCount, 0f, z / view.HeldCount);
        }

        private static void ClearStreamFocus()
        {
            if (WorldStreamView.Current != null)
                WorldStreamView.Current.UrgentFocus = null;
        }

        /// <summary>Построен ли средний вид у срочной точки (мира не по кускам — всегда да).</summary>
        private static bool StreamReady()
        {
            var stream = WorldStreamView.Current;
            if (stream == null || stream.Streamer == null || !stream.UrgentFocus.HasValue)
                return true;
            var f = stream.UrgentFocus.Value;
            return stream.Streamer.Ready(f.x, f.z, StreamReadyRadius, ChunkRing.Middle);
        }

        private void End()
        {
            phase = Phase.Idle;
            ClearStreamFocus();
            endFrame = Time.frameCount;
            if (rig != null)
                rig.ClearShot();
            if (frozeWorld)
            {
                GameTimeScale.SetCinematic(false);
                if (player != null)
                {
                    player.Frozen = false;
                    if (player.Deformer != null)
                        player.Deformer.UnscaledTime = false;
                }

                if (combat != null)
                    combat.UnscaledTime = false;
            }

            frozeWorld = false;
            if (dofVolume != null)
                dofVolume.weight = 0f;
            dofActive = false;
            HudFade.Set(this, 1f, config.HudFade);
            if (gate != null && view != null)
                gate.Busy = view.HeldCount > 0;
        }

        // ------------------------------------------------------------------ кадры

        /// <summary>Кадр раскрытия: смотрит на точку кольца, за время кадра взгляд уходит к центру зоны с лёгким наездом.</summary>
        private Pose ShotPose()
        {
            var u = released ? Smooth(Mathf.Clamp01(sinceRelease / Mathf.Max(0.01f, holdFor))) : 0f;
            var look = new Vector3(Mathf.Lerp(frame.StartX, frame.EndX, u), lookY, Mathf.Lerp(frame.StartZ, frame.EndZ, u));
            return new Pose { Yaw = shotYaw, Pitch = config.Pitch, Distance = frame.Distance * Mathf.Lerp(1f, config.HoldZoom, u), Look = look };
        }

        private Pose NormalPose() =>
            new Pose { Yaw = rig.Yaw, Pitch = rig.Pitch, Distance = rig.Distance, Look = rig.FollowPoint };

        private Pose Current() => rig.ShotActive
            ? new Pose { Yaw = rig.ShotYaw, Pitch = rig.ShotPitch, Distance = rig.ShotDistance, Look = rig.ShotLook }
            : NormalPose();

        private static Pose Blend(Pose a, Pose b, float w) => new Pose
        {
            Yaw = a.Yaw + Mathf.DeltaAngle(a.Yaw, b.Yaw) * w,
            Pitch = Mathf.Lerp(a.Pitch, b.Pitch, w),
            // Расстояние — по логарифму: отлёт с 4 м до 40 м идёт на глаз равномерно.
            Distance = Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(0.1f, a.Distance)), Mathf.Log(Mathf.Max(0.1f, b.Distance)), w)),
            Look = Vector3.Lerp(a.Look, b.Look, w)
        };

        private void Apply(Pose p)
        {
            rig.SetShot(p.Yaw, p.Pitch, p.Distance, p.Look, centerWorld: true);
            if (!dofActive)
                return;
            var extra = Mathf.Max(0f, p.Distance - rig.Distance);
            dof.gaussianStart.value = dofStart + extra;
            dof.gaussianEnd.value = dofEnd + extra;
            dofVolume.weight = 1f;
        }

        /// <summary>Запомнить размытие атмосферы (стек ещё без нашего Volume) и поднять свой Volume поверх.</summary>
        private void BeginDepthOfField()
        {
            var stack = VolumeManager.instance.stack;
            var current = stack != null ? stack.GetComponent<DepthOfField>() : null;
            dofActive = current != null && current.IsActive() && current.mode.value == DepthOfFieldMode.Gaussian;
            if (!dofActive)
            {
                if (dofVolume != null)
                    dofVolume.weight = 0f;
                return;
            }

            if (dofVolume == null)
            {
                var go = new GameObject("RevealCinematic DoF") { hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(transform, false);
                dofVolume = go.AddComponent<Volume>();
                // Новый Volume — с весом 1: погасить сразу, иначе ниже не запомнятся числа атмосферы.
                dofVolume.weight = 0f;
                dofVolume.isGlobal = true;
                dofVolume.priority = 1000f;
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.hideFlags = HideFlags.HideAndDontSave;
                dof = profile.Add<DepthOfField>();
                dof.gaussianStart.overrideState = true;
                dof.gaussianEnd.overrideState = true;
                dofVolume.sharedProfile = profile;
            }

            if (dofVolume.weight <= 0f)
            {
                dofStart = current.gaussianStart.value;
                dofEnd = current.gaussianEnd.value;
            }

            dofVolume.weight = 0f;
        }

        private static float Smooth(float x) => x * x * (3f - 2f * x);
    }
}
