using ColorsAction.Animation;
using ColorsAction.Combat;
using ColorsAction.Configs;
using GameCore.Config;
using GameCore.DI;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Управление кубом игрока: ходьба/бег относительно камеры, прыжок (с подготовкой-сжатием),
    /// серия отскоков (два коротких прыжка и перекат через верх в два переворота, i-frames) и анимация деформацией.
    /// Числа — из Configs/Player.json.
    /// <para>Иерархия: Player (BoxMotor) → Body (поворот по Y) → RollPivot (центр куба) → Mesh (CubeDeformer).</para>
    /// </summary>
    [RequireComponent(typeof(BoxMotor))]
    public sealed class PlayerController : GameBehaviour
    {
        [SerializeField] private Transform body;
        [SerializeField] private Transform rollPivot;
        [SerializeField] private CubeDeformer deformer;

        private PlayerConfig config;
        private CameraConfig cameraConfig;
        private GameInput input;
        private GameSession session;
        private BoxMotor motor;
        private PlayerCombat combat;
        private PlayerLockOn lockOn;
        private Transform cameraTransform;

        private Vector3 horizontalVelocity;
        private float yaw;
        private float coyoteTimer;
        private float jumpBufferTimer;
        private float windupTimer = -1f;
        private float airTime;

        // Отскок: логика серии (какой шаг, окно комбо, буфер, пауза) — в DodgeCombo, здесь движение и анимация.
        private DodgeCombo dodge;
        private bool rolling;
        private DodgeStepConfig dodgeStep;
        private Vector3 rollDirection;
        // Направление отскока в осях куба (x — вправо, z — вперёд): задаёт ось переворота и изгиб.
        private Vector3 rollLocal = Vector3.forward;
        private int rollHalvesLanded;
        private PlayerDamageReceiver damageReceiver;

        private int controlResumedFrame;

        /// <summary>Игрок управляет персонажем. Кадр, в котором закрыли инвентарь, пропускается, чтобы B/A не сработали дважды.</summary>
        public bool HasControl => session != null && session.PlayerControl.Value && !Frozen && !Stunned && !Climbing &&
                                  Time.frameCount > controlResumedFrame;

        /// <summary>
        /// Лезет по стене на кинжалах (<see cref="PlayerClimb"/>): положением, поворотом и формой куба управляет лазание,
        /// своё движение, гравитация и ввод выключены.
        /// </summary>
        public bool Climbing { get; private set; }

        /// <summary>Оглушён статус-эффектом (<see cref="GameSession.PlayerStatus"/>): ни движения, ни атак.</summary>
        public bool Stunned => session != null && session.PlayerStatus.IsStunned;

        /// <summary>Персонаж не управляется (погиб и ждёт появления).</summary>
        public bool Frozen { get; set; }

        private Vector3 knockback;
        private IResolver resolver;

        /// <summary>Отбросить на расстояние (метры), гасится за ~0.25 с.</summary>
        public void ApplyKnockback(Vector3 distance) => knockback += distance * 4f;

        public bool Invulnerable { get; private set; }

        /// <summary>Идёт отскок (любой шаг серии).</summary>
        public bool Rolling => rolling;

        /// <summary>Индекс шага серии отскоков: текущего или последнего (-1 — ещё не было).</summary>
        public int DodgeStepIndex => dodge != null ? dodge.StepIndex : -1;
        public bool Grounded => motor != null && motor.Grounded;
        public Vector3 Forward => Quaternion.Euler(0, yaw, 0) * Vector3.forward;
        public CubeDeformer Deformer => deformer;
        public PlayerLockOn LockOn => lockOn;
        public Transform Body => body;
        public PlayerConfig Config => config;

        protected override void OnConstruct(IResolver resolver)
        {
            this.resolver = resolver;
            idle = null; // если Idle/Steps прочитали до внедрения — пересобрать с Animations.json
            config = resolver.Resolve<ConfigService>().Load<PlayerConfig>(ConfigKeys.Player);
            cameraConfig = resolver.Resolve<ConfigService>().Load<CameraConfig>(ConfigKeys.Camera);
            input = resolver.Resolve<GameInput>();
            session = resolver.Resolve<GameSession>();
            dodge = new DodgeCombo(config.Dodge);
            session.PlayerControl.Subscribe(on =>
            {
                if (on)
                    controlResumedFrame = Time.frameCount;
            }, false);
        }

        private void Start()
        {
            motor = GetComponent<BoxMotor>();
            combat = GetComponent<PlayerCombat>();
            motor.Configure(config.ColliderWidth, config.ColliderHeight, config.StepHeight);
            // Свой слой и осколки (Ignore Raycast) не мешают движению.
            motor.CollisionMask = ~((1 << gameObject.layer) | (1 << Debris.Layer));
            damageReceiver = GetComponent<PlayerDamageReceiver>();
            if (damageReceiver == null)
            {
                damageReceiver = gameObject.AddComponent<PlayerDamageReceiver>();
                damageReceiver.Construct(resolver);
            }
            lockOn = GetComponent<PlayerLockOn>();
            if (lockOn == null)
            {
                lockOn = gameObject.AddComponent<PlayerLockOn>();
                lockOn.Construct(resolver);
            }
            motor.Landed += OnLanded;
            deformer.Configure(config.Deformation.Stiffness, config.Deformation.Damping);
            deformer.Width = config.BodyWidth;
            yaw = body.eulerAngles.y;
            if (Camera.main != null)
                cameraTransform = Camera.main.transform;
            if (FindAnyObjectByType<AimMarker>() == null)
                AimMarker.Create(this, deformer.GetComponent<Renderer>()?.sharedMaterial);
        }

        /// <summary>Точка появления (старт уровня, потом — после смерти).</summary>
        public Vector3? SpawnPoint { get; private set; }
        public float SpawnYaw { get; private set; }

        /// <summary>
        /// Ниже этой высоты игрок погибает от падения (провалился за дно мира). Задаёт <see cref="LevelBuilder"/>
        /// по дну уровня (<see cref="ColorsAction.Level.LevelEdgeWalls.KillHeight(float)"/>), читает
        /// <see cref="PlayerDamageReceiver"/>. Лежит здесь, а не в приёмнике урона: тот добавляется в <see cref="Start"/>
        /// и может ещё не существовать, когда уровень строится.
        /// </summary>
        public float KillHeight { get; set; } = float.NegativeInfinity;

        public void SetSpawn(Vector3 position, float facingYaw)
        {
            SpawnPoint = position;
            SpawnYaw = facingYaw;
        }

        public void Teleport(Vector3 position, float facingYaw)
        {
            if (motor == null)
                motor = GetComponent<BoxMotor>();
            motor.Teleport(position);
            Climbing = false;
            if (rolling)
                FinishRoll();
            dodge?.Reset();
            yaw = facingYaw;
            horizontalVelocity = Vector3.zero;
            leaping = false;
            if (body != null)
                body.rotation = Quaternion.Euler(0, yaw, 0);
        }

        private void Update()
        {
            if (config == null || Climbing)
                return;
            var dt = Time.deltaTime;
            var control = HasControl;

            var move = control ? ReadMoveInput() : Vector3.zero;
            var running = control && UpdateRunState(move);
            // Медленный шаг (Ctrl на удержании) важнее бега: тихие редкие шаги, враги их не слышат.
            SlowWalking = control && input.Held(GameAction.SlowWalk);
            if (SlowWalking)
                running = false;
            RunningNow = running && !rolling && move.sqrMagnitude > 0.01f;

            if (control && input.Pressed(GameAction.Jump))
                jumpBufferTimer = config.JumpBuffer;
            else
                jumpBufferTimer -= dt;

            coyoteTimer = motor.Grounded ? config.CoyoteTime : coyoteTimer - dt;

            // Серия отскоков: нажатие во время удара, в воздухе или в конце отскока запоминается буфером
            // и срабатывает, как только станет можно; в окне комбо — следующий шаг серии.
            dodge.Tick(dt);
            if (rolling && !dodge.Active)
                UpdateRoll(1f);
            if (control && input.Pressed(GameAction.Roll))
            {
                dodge.Press();
                // Геймпад (обе схемы) и Shift во второй схеме: кнопку держат после переката — персонаж бежит, пока она зажата.
                rollHoldRun = input.RollHeldForRun();
            }
            if (control && dodge.CanBegin)
                TryStartRoll(move);

            if (rolling)
                UpdateRoll(dodge.Progress);
            else
                UpdateWalk(move, running, dt);

            UpdateJump(dt);
            // Интегрирование по средней скорости кадра: высота прыжка точно равна JumpHeight при любом FPS.
            var vBefore = motor.VerticalVelocity;
            ApplyGravity(dt);
            var verticalDelta = (vBefore + motor.VerticalVelocity) * 0.5f * dt;

            var lunge = combat != null ? combat.ConsumeLunge(Forward) : Vector3.zero;
            knockback = Vector3.MoveTowards(knockback, Vector3.zero, 16f * dt);
            motor.Move((horizontalVelocity + knockback) * dt + lunge, dt, verticalDelta);

            airTime = motor.Grounded ? 0f : airTime + dt;
            UpdateGroundAlign(dt);
            body.rotation = groundTilt * Quaternion.Euler(0, yaw, 0);
            ApplySitRoll();
            UpdateDeformation(dt);
        }

        // ------------------------------------------------------------------ ходьба

        private Vector3 ReadMoveInput()
        {
            var raw = input.MoveVector;
            if (raw.sqrMagnitude < 0.01f)
                return Vector3.zero;
            raw = Vector2.ClampMagnitude(raw, 1f);
            var camYaw = cameraTransform != null ? cameraTransform.eulerAngles.y : 0f;
            return Quaternion.Euler(0, camYaw, 0) * new Vector3(raw.x, 0, raw.y);
        }

        private bool runToggled;

        /// <summary>Перекат начат кнопкой геймпада, и её всё ещё держат: после переката — бег.</summary>
        private bool rollHoldRun;

        /// <summary>
        /// Бег: при RunToggle кнопка (Shift / L3) включает и выключает бег, а остановка (нет ввода движения)
        /// сбрасывает его. Без RunToggle — бег, пока кнопка зажата.
        /// </summary>
        private bool UpdateRunState(Vector3 move)
        {
            // Бег на удержании B после переката (геймпад, обе схемы): отпустили — снова шаг.
            // Кнопка бега (L3 / LT во второй схеме, Shift) — включает и выключает бег, как настроено в RunToggle.
            if (rollHoldRun && !input.RollHeldForRun())
                rollHoldRun = false;

            // Кнопку бега обрабатываем и во время бега на B: её нажатие не теряется.
            bool buttonRun;
            if (!config.RunToggle)
            {
                buttonRun = input.Held(GameAction.Run);
            }
            else
            {
                if (input.Pressed(GameAction.Run))
                    runToggled = !runToggled;
                if (move.sqrMagnitude < 0.01f)
                    runToggled = false;
                buttonRun = runToggled;
            }

            if (rollHoldRun && !rolling && move.sqrMagnitude > 0.01f)
                return true;
            return buttonRun;
        }

        public bool Running => runToggled;

        /// <summary>
        /// Игрок бежит прямо сейчас (кнопка бега любым способом и есть ввод движения, не перекат): враги слышат
        /// его во всём радиусе агро, а не только в поле зрения.
        /// </summary>
        public bool RunningNow { get; private set; }

        /// <summary>Зажат медленный шаг (Ctrl): скорость × <see cref="PlayerConfig.SlowWalkMultiplier"/>, бег не включается.</summary>
        public bool SlowWalking { get; private set; }

        /// <summary>
        /// Фактическая скорость по земле в долях скорости ходьбы (1 — обычный шаг, меньше — Ctrl, неполный наклон стика,
        /// блок): по ней враги слышат шаги (<see cref="HearingConfig.Audible"/>), от неё громкость шагов.
        /// </summary>
        public float SpeedFraction => config == null ? 0f : horizontalVelocity.magnitude / Mathf.Max(0.01f, config.WalkSpeed);

        private void UpdateWalk(Vector3 move, bool running, float dt)
        {
            var speed = config.WalkSpeed * (running ? config.RunMultiplier : SlowWalking ? config.SlowWalkMultiplier : 1f);
            if (combat != null)
                speed *= combat.MoveMultiplier;

            var target = move * speed;
            var accel = move.sqrMagnitude > 0.01f ? config.Acceleration : config.Deceleration;
            if (!motor.Grounded)
                accel *= config.AirControl;
            if (leaping)
            {
                // Приземлились (или так и не оторвались от земли) — полёт закончен.
                leapTime += dt;
                if (motor.Grounded && leapTime > 0.1f)
                    leaping = false;
            }

            if (!leaping)
                horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, target, accel * dt);

            // Фиксация на цели: всегда лицом к цели, движение — стрейфом.
            // Иначе схема FixedAngles: взгляд и атака — по правому стику/мыши, независимо от движения.
            if (!HasControl)
                AimPoint = null;
            var locked = LockedFacing();
            if (locked.HasValue)
                AimPoint = null;
            var aim = locked ?? (HasControl ? AimDirection() : null);
            LookAim = locked.HasValue ? null : aim;
            var facing = aim ?? move;
            var turn = locked.HasValue ? lockOn.Config.LockOnTurnSpeed
                : aim.HasValue ? config.TurnSpeed * 2f : config.TurnSpeed;
            if (facing.sqrMagnitude > 0.01f && (combat == null || !combat.LockFacing))
            {
                var targetYaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
                yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, turn * dt);
            }
        }

        /// <summary>
        /// Направление взгляда с прицела (схема Б: правый стик или мышь) в этом кадре; null — прицела нет,
        /// персонаж смотрит по движению (<see cref="Forward"/>).
        /// </summary>
        public Vector3? LookAim { get; private set; }

        // ------------------------------------------------------------------ лазание

        /// <summary>Начать лазание: отскок, удар, прыжок и инерция обрываются, дальше куб ведёт <see cref="PlayerClimb"/>.</summary>
        public void BeginClimb()
        {
            if (motor == null)
                motor = GetComponent<BoxMotor>();
            if (rolling)
                FinishRoll();
            dodge?.Reset();
            combat?.CancelAttack();
            horizontalVelocity = Vector3.zero;
            knockback = Vector3.zero;
            leaping = false;
            windupTimer = -1f;
            jumpBufferTimer = 0f;
            motor.VerticalVelocity = 0f;
            groundTilt = Quaternion.identity;
            if (rollPivot != null)
            {
                rollPivot.localRotation = Quaternion.identity;
                rollPivot.localPosition = new Vector3(0, config.ColliderHeight * 0.5f, 0);
            }
            Climbing = true;
        }

        /// <summary>Поставить лезущий куб: низ куба в <paramref name="bottom"/>, лицом по <paramref name="faceYaw"/>.</summary>
        public void ClimbPose(Vector3 bottom, float faceYaw)
        {
            transform.position = bottom;
            yaw = faceYaw;
            body.rotation = Quaternion.Euler(0, yaw, 0);
        }

        /// <summary>
        /// Конец лазания: дальше обычное движение. <paramref name="velocity"/> — скорость отрыва (падение с конца без опоры).
        /// </summary>
        public void EndClimb(Vector3 velocity)
        {
            if (!Climbing)
                return;
            Climbing = false;
            motor.Teleport(transform.position);
            horizontalVelocity = new Vector3(velocity.x, 0f, velocity.z);
            motor.VerticalVelocity = velocity.y;
            airTime = 0f;
            coyoteTimer = 0f;
            // Кадр конца лазания пропускается, как после инвентаря: F / X, которым начали лезть, не сработает ещё раз.
            controlResumedFrame = Time.frameCount;
        }

        /// <summary>Мгновенно развернуть персонажа по горизонтали (выстрел в сторону прицела).</summary>
        public void FaceNow(Vector3 direction)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return;
            yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            // Сразу, а не в следующем кадре: дуло и следы пуль выстрела уже смотрят в новую сторону.
            body.rotation = groundTilt * Quaternion.Euler(0, yaw, 0);
        }

        /// <summary>Направление на цель фиксации по горизонтали; null — фиксации нет.</summary>
        private Vector3? LockedFacing()
        {
            if (lockOn == null || !lockOn.Active)
                return null;
            var to = lockOn.TargetPoint - transform.position;
            to.y = 0f;
            return to.sqrMagnitude > 0.0025f ? to.normalized : (Vector3?)null;
        }

        /// <summary>Схема Б: точка на земле, куда смотрит и бьёт персонаж (для маркера прицела). null — прицела нет.</summary>
        public Vector3? AimPoint { get; private set; }

        public bool FixedAnglesScheme => session != null && session.ControlScheme.Value == CameraScheme.FixedAngles;

        /// <summary>
        /// Схема Б (GDD, раздел 3): направление взгляда и атаки — правый стик или курсор мыши на земле.
        /// Без ввода правым стиком на геймпаде персонаж смотрит по направлению движения (возвращается null).
        /// </summary>
        private Vector3? AimDirection()
        {
            AimPoint = null;
            if (!FixedAnglesScheme || cameraConfig == null)
                return null;
            var camYaw = cameraTransform != null ? cameraTransform.eulerAngles.y : 0f;
            // «Тип 2»: правый стик крутит камеру, взгляд — по направлению движения («Тип 3» — стик как в «Тип 1»).
            // Скриптовое направление взгляда (автотесты) работает в обеих схемах.
            var stick = input.StickTurnsCamera ? input.ScriptedAim ?? Vector2.zero : input.AimStick;
            if (stick.magnitude > cameraConfig.AimDeadzone)
            {
                var dir = Quaternion.Euler(0, camYaw, 0) * new Vector3(stick.x, 0, stick.y).normalized;
                AimPoint = GroundBelow(transform.position + dir * cameraConfig.StickAimMarkerDistance);
                return dir;
            }

            // Свободная камера (настройка): мышь крутит камеру, курсор захвачен — взгляд по движению, как у геймпада без стика.
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (input.UsingGamepad || input.FreeCamera || mouse == null || cameraTransform == null)
                return null;
            var cam = cameraTransform.GetComponent<Camera>();
            if (cam == null)
                return null;
            var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
            Vector3 point;
            // Сначала по геометрии уровня (маркер ложится на ступени), иначе — плоскость на высоте игрока.
            // Луч идёт по изогнутой картинке мира (CurvedWorld), а проверяется в плоском.
            // Невидимые стены по краю карты курсор не ловят: камера часто стоит за ними.
            if (CurvedWorld.Raycast(ray, 200f, motor.CollisionMask, out var hit, EdgeWall.Is))
                point = hit.point;
            else if (!CurvedWorld.RaycastPlane(ray, transform.position.y, 200f, out point))
                return null;

            AimPoint = point;
            var flat = point - transform.position;
            flat.y = 0;
            return flat.sqrMagnitude > 0.04f ? flat.normalized : (Vector3?)null;
        }

        private Vector3 GroundBelow(Vector3 position)
        {
            var origin = position + Vector3.up * 3f;
            return Physics.Raycast(origin, Vector3.down, out var hit, 10f, motor.CollisionMask, QueryTriggerInteraction.Ignore)
                ? hit.point
                : position;
        }

        // ------------------------------------------------------------------ прыжок

        private void UpdateJump(float dt)
        {
            if (windupTimer >= 0f)
            {
                windupTimer -= dt;
                deformer.SquashTarget = config.Deformation.JumpWindupSquash;
                if (windupTimer < 0f)
                {
                    motor.VerticalVelocity = config.JumpVelocity;
                    deformer.SetSquash(config.Deformation.JumpTakeoffStretch, 4f);
                    GameAudio.Play("player.jump");
                }

                return;
            }

            if (rolling || jumpBufferTimer <= 0f || coyoteTimer <= 0f)
                return;
            if (combat != null && combat.IsBusy)
                return;
            if (!session.Stamina.TrySpend(config.Stamina.JumpCost))
                return;

            jumpBufferTimer = 0f;
            coyoteTimer = 0f;
            if (config.JumpWindup > 0f)
            {
                windupTimer = config.JumpWindup;
                deformer.SetSquash(config.Deformation.JumpWindupSquash * 0.6f);
            }
            else
            {
                motor.VerticalVelocity = config.JumpVelocity;
                deformer.SetSquash(config.Deformation.JumpTakeoffStretch, 4f);
                GameAudio.Play("player.jump");
            }
        }

        public bool InJumpWindup => windupTimer >= 0f;

        /// <summary>Скорость по вертикали, бл/с: плюс — вверх.</summary>
        public float VerticalVelocity => motor != null ? motor.VerticalVelocity : 0f;

        /// <summary>
        /// Поворот куба ударом (удар щитом в прыжке — падение на щит): <paramref name="rotation"/> вокруг центра куба,
        /// визуал поднят на <paramref name="lift"/>. Во время переката не действует.
        /// </summary>
        public void SetAttackRotation(Quaternion rotation, float lift)
        {
            if (rolling || rollPivot == null)
                return;
            rollPivot.localRotation = rotation;
            rollPivot.localPosition = new Vector3(0, config.ColliderHeight * 0.5f + lift, 0);
        }

        /// <summary>
        /// Прыжок удара (апперкот щита): подскок на <paramref name="height"/> и полёт на <paramref name="distance"/>
        /// по горизонтали. Скорость полёта держится до приземления — попадания, фриз-кадры и ввод её не гасят.
        /// </summary>
        public void Leap(float height, Vector3 distance)
        {
            if (height <= 0f || motor == null)
                return;
            var g = config.Gravity;
            var up = Mathf.Sqrt(2f * height / g);
            var down = Mathf.Sqrt(2f * height / (g * Mathf.Max(0.01f, config.FallGravityMultiplier)));
            distance.y = 0f;
            motor.VerticalVelocity = Mathf.Sqrt(2f * g * height);
            horizontalVelocity = distance / (up + down);
            leaping = true;
            leapTime = 0f;
        }

        // Полёт прыжка удара: горизонтальная скорость не меняется до приземления.
        private bool leaping;
        private float leapTime;

        private void ApplyGravity(float dt)
        {
            if (windupTimer >= 0f)
            {
                motor.VerticalVelocity = 0f;
                return;
            }

            var g = config.Gravity * (motor.VerticalVelocity < 0f ? config.FallGravityMultiplier : 1f);
            motor.VerticalVelocity = Mathf.Max(motor.VerticalVelocity - g * dt, -config.MaxFallSpeed);
        }

        /// <summary>С какой высоты (метры) приземление звучит тяжело.</summary>
        private const float HeavyLandingHeight = 2.5f;

        private void OnLanded()
        {
            if (leaping && leapTime > 0f)
                leaping = false;
            var hurt = damageReceiver != null && damageReceiver.ReceiveFallDamage(motor.LastFallHeight);
            LandSmash();
            if (rolling)
                return;
            // Приземление: с высоты (или с уроном от падения) — тяжёлое.
            if (airTime > 0.12f)
            {
                GameAudio.Play(hurt || motor.LastFallHeight > HeavyLandingHeight ? "player.land_heavy" : "player.land");
                // Пыль одна на любую высоту: тяжёлое приземление выглядит так же, как обычное.
                ParticleFx.Play(ParticleFx.LandDust, transform.position, Color.white);
            }
            var d = config.Deformation;
            var squash = Mathf.Max(d.MaxLandSquash, d.LandSquashPerSpeed * motor.LastLandingSpeed);
            if (airTime > 0.08f)
                deformer.SetSquash(Mathf.Min(deformer.Squash, squash), -2f);
        }

        // ------------------------------------------------------------------ отскок

        private bool TryStartRoll(Vector3 move)
        {
            if (!motor.Grounded || windupTimer >= 0f)
                return false;
            if (combat != null && !combat.CanInterruptForRoll)
                return false;
            if (!session.Stamina.TrySpend(dodge.PendingStep.StaminaCost))
                return false;

            // Без направления движения — отскок назад, лицом к прежнему направлению.
            // С фиксацией на цели куб остаётся лицом к цели и прыгает в сторону ввода: вбок — через бок, назад — назад.
            var backward = move.sqrMagnitude <= 0.01f;
            rollDirection = backward ? -Forward : move.normalized;
            var locked = lockOn != null && lockOn.Active;
            if (!backward && !locked)
                yaw = Mathf.Atan2(rollDirection.x, rollDirection.z) * Mathf.Rad2Deg;
            rollLocal = Quaternion.Inverse(Quaternion.Euler(0, yaw, 0)) * rollDirection;
            rollLocal.y = 0f;
            // Только через грани куба: вперёд, назад, влево, вправо — без перекатов через рёбра по диагонали.
            rollLocal = SnapToAxis(rollLocal);
            rollDirection = Quaternion.Euler(0, yaw, 0) * rollLocal;
            dodgeStep = config.Dodge.Steps[dodge.Begin()];
            rolling = true;
            leaping = false;
            rollHalvesLanded = 0;
            rollPivot.localRotation = Quaternion.identity;
            combat?.CancelAttack();
            // Подготовка к прыжку: сжатие, изгиб и сжатие в сторону отскока.
            // Короткий прыжок: мгновенно сплющен и сразу распрямляется в вытягивание; перекат — толчок пружины вниз.
            var takeoff = dodgeStep.TakeoffSquash < 0f;
            if (takeoff)
                deformer.SetSquash(dodgeStep.TakeoffSquash, 2f);
            deformer.Impulse(takeoff ? 0f : -1.5f, RollPlane * (dodgeStep.Bend * 12f));
            deformer.ImpulseDirectional(RollPlane, -dodgeStep.DirSquash * 14f);
            GameAudio.Play("player.roll");
            return true;
        }

        /// <summary>Поза отскока в момент <paramref name="t"/> (доля шага 0..1); при t ≥ 1 — приземление и конец.</summary>
        private void UpdateRoll(float t)
        {
            var step = dodgeStep;
            var pose = step.Sample(t);
            Invulnerable = dodge.Invulnerable;

            // Перекат: прыжок-переворот 1 → стоит "на голове" (пауза, сплющен) → прыжок-переворот 2 → на "ноги".
            // Короткий отскок: один прыжок без переворота.
            horizontalVelocity = rollDirection * pose.Speed;

            var u = pose.PhaseProgress;
            var arc = Mathf.Sin(u * Mathf.PI);
            if (pose.Phase == 1)
            {
                deformer.BendTarget = Vector2.zero;
                deformer.DirSquashTarget = 0f;
                deformer.SquashTarget = step.LandSquash;
            }
            else
            {
                deformer.BendTarget = RollPlane * (arc * step.Bend);
                // Короткий прыжок вытягивается в полёте; перекат держит форму.
                deformer.SquashTarget = arc * step.Stretch;
                // В полёте куб чуть сжат вдоль направления отскока.
                deformer.DirSquashAxis = RollPlane;
                deformer.DirSquashTarget = -arc * step.DirSquash;
            }

            // Переворот вокруг оси, перпендикулярной направлению: вперёд — через "лицо",
            // назад — через спину, вбок (с фиксацией) — через бок. Куб при этом смотрит туда же, куда смотрел.
            rollPivot.localRotation = Quaternion.AngleAxis(pose.Angle, Vector3.Cross(Vector3.up, rollLocal));
            rollPivot.localPosition = new Vector3(0, config.ColliderHeight * 0.5f + pose.Hop, 0);

            // Удары о землю: приземление на "голову", толчок во второй прыжок, приземление на "ноги".
            if (pose.Stage > rollHalvesLanded)
            {
                if (pose.Stage == 1 || pose.Stage == 3)
                    deformer.SetSquash(step.LandSquash * 1.4f, -1.5f);
                else if (pose.Stage == 2)
                    deformer.SetSquash(config.Deformation.JumpTakeoffStretch, 3f);
                // Пыль касания: на «голову» — облачко побольше (короткая пауза может проскочить за кадр — тогда по
                // переходу сразу во второй толчок), на «ноги» и в конце короткого прыжка — меньше.
                if (motor.Grounded)
                {
                    var dustRotation = Quaternion.LookRotation(rollDirection);
                    if (step.Flip && rollHalvesLanded < 1 && pose.Stage >= 1)
                        ParticleFx.Play(ParticleFx.RollDust, transform.position, dustRotation, Color.white);
                    if (pose.Stage == 3)
                        ParticleFx.Play(ParticleFx.RollDustSmall, transform.position, dustRotation, Color.white);
                }
                rollHalvesLanded = pose.Stage;
            }

            RollSmash();
            if (t >= 1f)
                FinishRoll();
        }

        private readonly Collider[] smashOverlap = new Collider[16];

        /// <summary>
        /// Кувырок ломает то, во что упирается (<see cref="IRollBreakable"/>: бочки, малые ящики): сфера чуть впереди куба
        /// по направлению отскока — цель ломается раньше, чем коллайдер остановит кувырок.
        /// </summary>
        private void RollSmash()
        {
            var half = config.ColliderHeight * 0.5f;
            var center = transform.position + Vector3.up * half + rollDirection * (half * 0.8f);
            var count = Physics.OverlapSphereNonAlloc(center, half + 0.05f, smashOverlap, ~(1 << gameObject.layer),
                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                smashOverlap[i].GetComponentInParent<IRollBreakable>()?.RollInto(rollDirection);
        }

        /// <summary>
        /// Приземление ломает то, на что встал куб (<see cref="ILandBreakable"/>: бочки, малые ящики): тонкая коробка
        /// под подошвой, чуть уже куба — соседние предметы, которых он касается боком, целы.
        /// </summary>
        private void LandSmash()
        {
            const float depth = 0.05f;
            var side = config.ColliderWidth * 0.5f - 0.03f;
            var count = Physics.OverlapBoxNonAlloc(transform.position + Vector3.down * depth, new Vector3(side, depth, side),
                smashOverlap, Quaternion.identity, motor.CollisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                smashOverlap[i].GetComponentInParent<ILandBreakable>()?.LandOn(motor.LastFallHeight);
        }

        private void FinishRoll()
        {
            rolling = false;
            Invulnerable = false;
            rollPivot.localRotation = Quaternion.identity;
            rollPivot.localPosition = new Vector3(0, config.ColliderHeight * 0.5f, 0);
            horizontalVelocity *= 0.1f;
            deformer.BendTarget = Vector2.zero;
            deformer.SquashTarget = 0f;
            deformer.DirSquashTarget = 0f;
        }

        /// <summary>Направление отскока в осях изгиба куба (x — вбок, y — вперёд).</summary>
        private Vector2 RollPlane => new Vector2(rollLocal.x, rollLocal.z);

        /// <summary>Направление текущего отскока в осях куба (для автотестов).</summary>
        public Vector3 RollLocalDirection => rollLocal;

        /// <summary>Ближайшая из четырёх осей куба (±X, ±Z) на плоскости.</summary>
        private static Vector3 SnapToAxis(Vector3 v)
        {
            if (v.sqrMagnitude < 0.0001f)
                return Vector3.forward;
            return Mathf.Abs(v.x) > Mathf.Abs(v.z)
                ? new Vector3(Mathf.Sign(v.x), 0f, 0f)
                : new Vector3(0f, 0f, Mathf.Sign(v.z));
        }

        // ------------------------------------------------------------------ слопы

        private Quaternion groundTilt = Quaternion.identity;
        private float groundOffset;
        private float reliefOffset;

        /// <summary>
        /// На слопе куб ложится на поверхность: наклон по нормали и опускание до высоты под центром
        /// (коллизия — выровненный бокс, он касается слопа только верхней кромкой).
        /// </summary>
        private void UpdateGroundAlign(float dt)
        {
            var targetTilt = Quaternion.identity;
            var targetOffset = 0f;
            if (motor.Grounded && !rolling)
            {
                var origin = transform.position + Vector3.up * (config.ColliderHeight * 0.5f);
                if (Physics.Raycast(origin, Vector3.down, out var hit, config.ColliderHeight, motor.CollisionMask,
                        QueryTriggerInteraction.Ignore) && hit.normal.y > 0.7f)
                {
                    targetTilt = Quaternion.FromToRotation(Vector3.up, hit.normal);
                    targetOffset = Mathf.Clamp(hit.point.y - transform.position.y, -config.StepHeight, 0f);
                }
            }

            var k = 1f - Mathf.Exp(-dt * 18f);
            groundTilt = Quaternion.Slerp(groundTilt, targetTilt, k);
            groundOffset = Mathf.Lerp(groundOffset, targetOffset, k);
            // неровный верх раскрытых блоков (TerrainRelief): только вид, коллизия кубическая
            reliefOffset = Voxel.TerrainRelief.Smooth(reliefOffset, transform.position, motor.Grounded, dt);
            body.localPosition = new Vector3(0f, groundOffset + reliefOffset, 0f);
        }

        // ------------------------------------------------------------------ деформация

        /// <summary>
        /// Форма куба каждый кадр. Цикл шагов (покачивание, сжатие на шаге и вытягивание между шагами) и дыхание —
        /// прямые добавки <see cref="CubeDeformer.DirectSquash"/>/<see cref="CubeDeformer.DirectBend"/>; осмотр по
        /// сторонам — добавки к скручиванию и поклону; глаза — взгляд и моргание. Числа — Configs/Animations.json → "player".
        /// Отклик на прыжки, приземления, удары и перекаты — пружины деформера (Player.json → "deformation").
        /// </summary>
        private void UpdateDeformation(float dt)
        {
            EnsureAnimation();
            UpdateIdle(dt);
            var speed = horizontalVelocity.magnitude;
            steps.Tick(dt, speed, config.WalkSpeed, config.WalkSpeed * config.RunMultiplier,
                motor.Grounded && !rolling && windupTimer < 0f && !leaping);
            if (steps.Stepped)
            {
                var run = steps.RunBlend > 0.5f;
                // Медленнее ходьбы шаги тише (и реже — StepCycle): Player.json slowStepVolume.
                if (run)
                    GameAudio.Play("player.run_step");
                else
                    GameAudio.PlayQuiet("player.step", config.StepVolume(speed / Mathf.Max(0.01f, config.WalkSpeed)));
                // Бег: пара пылинок из-под задней кромки куба на каждый шаг.
                if (run)
                {
                    var dir = speed > 0.1f ? horizontalVelocity / speed : Forward;
                    ParticleFx.Play(ParticleFx.RunDust, transform.position - dir * (config.ColliderWidth * 0.45f),
                        Quaternion.LookRotation(dir), Color.white);
                }
            }
            deformer.DirectBend = new Vector2(steps.Sway, 0f);
            var sit = sitPose.Weight;
            deformer.DirectSquash = steps.Squash + idle.BreathSquash + idle.Squash + sitPose.Squash * sit;
            deformer.TwistOffset = idle.Twist;
            // Прицел дробовика: куб изгибается вверх-вниз на цель, глаза следом (PlayerCombat.AimBodyPitch).
            var aimPitch = combat != null ? combat.AimBodyPitch : 0f;
            var aimEyes = combat != null ? combat.AimEyeLift : 0f;
            deformer.PitchOffset = idle.Pitch + sitPose.Pitch * sit + aimPitch;
            deformer.EyeOffset = new Vector2(idle.EyeX, idle.EyeY + sitPose.LookDown * sit + aimEyes);
            deformer.EyeBlink = Mathf.Max(idle.Blink, sitPose.EyesClosed * sit);
            deformer.EyeClosedScale = animConfig.Blink.Closed;
            if (rolling)
                return;

            if (windupTimer < 0f)
            {
                // На земле форму ведёт цикл шагов; в воздухе чуть вытянут при подъёме и сплющен при падении.
                deformer.BendTarget = Vector2.zero;
                deformer.SquashTarget = motor.Grounded ? 0f : Mathf.Clamp(motor.VerticalVelocity * 0.015f, -0.08f, 0.12f);
            }

            // Наклон вперёд по ходу движения; на бегу сильнее (скорость больше).
            var local = Quaternion.Inverse(body.rotation) * horizontalVelocity;
            deformer.LeanTarget = new Vector2(local.x, local.z) * animConfig.Move.Lean / Mathf.Max(0.1f, config.WalkSpeed);
        }

        // ------------------------------------------------------------------ поза «сидит» (главное меню)

        /// <summary>Поза «сидит»: <see cref="Weight"/> 0 — стоит, 1 — сидит; остальное — добавки к форме куба.</summary>
        public struct SitPose
        {
            public float Weight;
            public float Squash;
            public float Pitch;
            public float EyesClosed;
            public float LookDown;

            /// <summary>Лечь на бок: поворот вокруг оси взгляда, градусы (плюс — на правый бок). Куб опускается на грань.</summary>
            public float Roll;
        }

        /// <summary>
        /// Поза «лежит на боку» (<see cref="SitPose.Roll"/>): куб поворачивается вокруг оси взгляда и ложится на боковую
        /// грань — центр опускается до половины ширины, а не уходит вбок.
        /// </summary>
        private void ApplySitRoll()
        {
            var roll = sitPose.Roll * sitPose.Weight;
            if (Mathf.Abs(roll) < 0.01f)
                return;
            var a = roll * Mathf.Deg2Rad;
            var half = 0.5f * (deformer != null ? deformer.Width : 1f);
            var s = Mathf.Abs(Mathf.Sin(a));
            // Центр куба (0, 0.5) после поворота вокруг точки у ног — вернуть на место и опустить на боковую грань.
            var offset = new Vector3(0.5f * Mathf.Sin(a), Mathf.Lerp(0.5f, half, s) - 0.5f * Mathf.Cos(a), 0f);
            body.rotation = body.rotation * Quaternion.Euler(0f, 0f, roll);
            body.localPosition = new Vector3(0f, groundOffset + reliefOffset, 0f) + Quaternion.Euler(0f, yaw, 0f) * offset;
        }

        private SitPose sitPose;

        /// <summary>
        /// Персонаж сидит (главное меню, позже — отдых у костра): куб пониже и пошире, чуть клонится вперёд, глаза
        /// прикрыты. Дыхание и моргание идут поверх. Вес 0 — обычная форма.
        /// </summary>
        public void SetSit(SitPose pose) => sitPose = pose;

        // ------------------------------------------------------------------ анимации покоя

        private CubeAnimationConfig animConfig;
        private StepCycle steps;
        private CubeIdleAnimator idle;
        private float idleYaw;

        /// <summary>Анимации покоя (дыхание, моргание, осмотр): для автотестов и снимков.</summary>
        public CubeIdleAnimator Idle
        {
            get
            {
                EnsureAnimation();
                return idle;
            }
        }

        /// <summary>Цикл шагов (покачивание и сжатие-вытягивание): для автотестов и снимков.</summary>
        public StepCycle Steps
        {
            get
            {
                EnsureAnimation();
                return steps;
            }
        }

        /// <summary>Прервать анимации покоя (по игроку ударили).</summary>
        public void InterruptIdle() => idle?.Interrupt();

        private void EnsureAnimation()
        {
            if (idle != null)
                return;
            ConfigTable<CubeAnimationConfig> table = null;
            var configs = resolver?.Resolve<ConfigService>();
            if (configs != null && configs.Exists(CubeAnimationConfig.Key))
                table = configs.LoadTable<CubeAnimationConfig>(CubeAnimationConfig.Key);
            animConfig = CubeAnimationConfig.Resolve(table, CubeAnimationConfig.PlayerId, CubeAnimationConfig.PlayerId);
            steps = new StepCycle(animConfig.Move);
            idle = new CubeIdleAnimator(animConfig, GetHashCode());
            idleYaw = yaw;
        }

        /// <summary>
        /// Покой: стоит на земле и ничего не делает (не идёт, не бьёт, не блокирует, не в отскоке и не в прыжке) — дышит,
        /// моргает, через несколько секунд осматривается. Любое действие (нажатие, ввод движения, поворот, фиксация на
        /// цели, колесо оружия, удар по игроку) прерывает осмотр и моргание и обнуляет счётчик покоя.
        /// </summary>
        private void UpdateIdle(float dt)
        {
            var standing = !Frozen && !Stunned && motor.Grounded && !rolling && windupTimer < 0f && !leaping
                           && horizontalVelocity.sqrMagnitude < 0.04f && knockback.sqrMagnitude < 0.01f
                           && (combat == null || combat.Calm);
            var turned = Mathf.Abs(Mathf.DeltaAngle(idleYaw, yaw)) > 0.5f;
            idleYaw = yaw;
            var action = turned || WeaponWheel.IsOpen || (lockOn != null && lockOn.Active) || (HasControl && ActionPressed());
            idle.Tick(dt, standing, action);
        }

        private static readonly GameAction[] IdleBreakers =
        {
            GameAction.Jump, GameAction.Roll, GameAction.Primary, GameAction.Secondary, GameAction.Interact,
            GameAction.Run, GameAction.LockOn, GameAction.Wheel, GameAction.Inventory
        };

        private bool ActionPressed()
        {
            if (input == null)
                return false;
            if (input.MoveVector.sqrMagnitude > 0.01f)
                return true;
            foreach (var a in IdleBreakers)
                if (input.Pressed(a) || input.Held(a))
                    return true;
            return false;
        }
    }
}
