using ColorsAction.Configs;
using GameCore.Config;
using GameCore.DI;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Изометрическая камера на Cinemachine: CinemachineCamera + Orbital Follow (вертикаль фиксирована — наклон из конфига)
    /// + Rotation Composer. Горизонталь вращается свободно движением мыши (курсор спрятан) и правым стиком,
    /// колесо — приближение. Числа — Configs/Camera.json. Пока открыт инвентарь, камера не вращается, курсор свободен.
    /// </summary>
    public sealed class CameraRig : GameBehaviour
    {
        [SerializeField] private CinemachineCamera virtualCamera;
        [SerializeField] private Transform followTarget;

        private CameraConfig config;
        private GameInput input;
        private GameSession session;
        private CinemachineOrbitalFollow orbit;
        private PlayerLockOn lockOn;
        private float yaw;
        private float targetYaw;
        private float distance;

        // Схема Б: поворот на 90° как твин фиксированной длительности.
        private float tweenFrom;
        private float tweenTime = 1f;
        private CameraScheme lastScheme;

        // Свободная камера (настройка): текущая скорость поворота, °/с — разгон и торможение плавные.
        private bool lastFree;
        private float freeTurnSpeed;
        private CurvedWorld curvedWorld;

        // Смерть игрока: камера остаётся смотреть на место гибели (иначе при падении за мир летит вниз за телом).
        private PlayerDamageReceiver playerDamage;
        private Transform deathAnchor;
        private bool followingDeath;

        // Кадр сцены (подбор предмета): камера стоит там, куда её ставит сцена, ввод не крутит её.
        private bool shotActive;
        private Transform shotAnchor;
        private CinemachineBrain brain;
        private bool brainIgnoredTimeScale;
        private Vector3 trackerDamping;

        /// <summary>Текущий угол камеры по горизонтали, градусы (куда смотрит камера).</summary>
        public float Yaw => yaw;

        /// <summary>Обычный наклон камеры, градусы.</summary>
        public float Pitch => config != null ? config.Pitch : 35f;

        /// <summary>Обычное расстояние до игрока (с учётом приближения колесом).</summary>
        public float Distance => distance;

        /// <summary>Точка, за которой обычно следит камера.</summary>
        public Vector3 FollowPoint => followTarget != null ? followTarget.position : transform.position;

        public bool ShotActive => shotActive;

        /// <summary>Кадр сцены переносит центр мира в точку взгляда (отлёт на раскрытие), а не показывает крупный план.</summary>
        public bool ShotCentersWorld { get; private set; }

        /// <summary>Последний кадр сцены (<see cref="SetShot"/>): угол, наклон, расстояние, точка взгляда — следующая сцена продолжает с него.</summary>
        public float ShotYaw { get; private set; }

        public float ShotPitch { get; private set; }

        public float ShotDistance { get; private set; }

        public Vector3 ShotLook { get; private set; }

        /// <summary>Вертикальный угол обзора камеры, градусы.</summary>
        public float FieldOfView => config != null ? config.FieldOfView : 25f;

        /// <summary>
        /// Насколько камера сейчас ближе обычного (доля расстояния, 0 — как обычно): бэкстаб подъезжает к игроку.
        /// Подъезд и возврат плавные — радиус и так сглаживается в <see cref="Apply"/>.
        /// </summary>
        public float ExtraZoom { get; set; }

        /// <summary>
        /// Поставить камеру кадром сцены: угол по горизонтали <paramref name="shotYaw"/>, наклон, расстояние и точка
        /// взгляда. Вызывается каждый кадр сцены; пока кадр задан, мышь, стик и фиксация камеру не двигают, а Cinemachine
        /// считает по реальному времени (мир в сцене стоит). Свой угол и приближение камера помнит — после
        /// <see cref="ClearShot"/> продолжает с них. <paramref name="centerWorld"/> — изгиб мира и туман считать от точки
        /// взгляда, а не от игрока (кадр далеко от игрока: отлёт на раскрытие зоны); сцена сама ведёт точку от игрока и
        /// обратно, поэтому центр не прыгает.
        /// </summary>
        public void SetShot(float shotYaw, float shotPitch, float shotDistance, Vector3 lookAt, bool centerWorld = false)
        {
            if (orbit == null)
                return;
            if (!shotActive)
            {
                shotActive = true;
                if (shotAnchor == null)
                    shotAnchor = new GameObject("CameraShotAnchor").transform;
                brain = brain != null ? brain : FindBrain();
                if (brain != null)
                {
                    brainIgnoredTimeScale = brain.IgnoreTimeScale;
                    brain.IgnoreTimeScale = true;
                }

                // Сцена сама ведёт точку плавно: запаздывание слежения дало бы рывки.
                trackerDamping = orbit.TrackerSettings.PositionDamping;
                orbit.TrackerSettings.PositionDamping = Vector3.zero;
                virtualCamera.Follow = shotAnchor;
            }

            shotAnchor.position = lookAt;
            ShotYaw = shotYaw;
            ShotPitch = shotPitch;
            ShotDistance = shotDistance;
            ShotLook = lookAt;
            ShotCentersWorld = centerWorld;
            if (curvedWorld != null)
            {
                curvedWorld.CenterOverride = centerWorld ? lookAt : (Vector3?)null;
                curvedWorld.Tick();
            }
            orbit.HorizontalAxis.Value = Mathf.Repeat(shotYaw + 180f, 360f) - 180f;
            orbit.VerticalAxis.Value = shotPitch;
            orbit.Radius = shotDistance;
        }

        /// <summary>Игрок перенесён (путешествие между кострами): камера сразу у него, без перелёта через весь мир.</summary>
        public void Warp()
        {
            if (virtualCamera != null)
                virtualCamera.PreviousStateIsValid = false;
        }

        /// <summary>Вернуть обычную камеру (сцена кончилась): следит за игроком, ввод снова её крутит.</summary>
        public void ClearShot()
        {
            if (!shotActive)
                return;
            shotActive = false;
            if (curvedWorld != null)
            {
                curvedWorld.CenterOverride = null;
                curvedWorld.Tick();
            }
            if (brain != null)
                brain.IgnoreTimeScale = brainIgnoredTimeScale;
            if (orbit != null)
                orbit.TrackerSettings.PositionDamping = trackerDamping;
            virtualCamera.Follow = followingDeath && deathAnchor != null ? deathAnchor : followTarget;
            Apply();
        }

        private CinemachineBrain FindBrain()
        {
            var main = UnityEngine.Camera.main;
            return main != null ? main.GetComponent<CinemachineBrain>() : FindAnyObjectByType<CinemachineBrain>();
        }

        public CameraScheme Scheme => session != null ? session.ControlScheme.Value : CameraScheme.FreeOrbit;

        protected override void OnConstruct(IResolver resolver)
        {
            config = resolver.Resolve<ConfigService>().Load<CameraConfig>(ConfigKeys.Camera);
            input = resolver.Resolve<GameInput>();
            session = resolver.Resolve<GameSession>();
        }

        private void Start()
        {
            orbit = virtualCamera.GetComponent<CinemachineOrbitalFollow>();
            var lens = virtualCamera.Lens;
            lens.FieldOfView = config.FieldOfView;
            lens.NearClipPlane = 0.5f;
            lens.FarClipPlane = 300f;
            virtualCamera.Lens = lens;
            if (followTarget != null)
                virtualCamera.Follow = followTarget;

            yaw = targetYaw = config.StartYaw;
            lastScheme = Scheme;
            distance = config.Distance;
            orbit.OrbitStyle = CinemachineOrbitalFollow.OrbitStyles.Sphere;
            orbit.VerticalAxis.Range = new Vector2(-10f, 89f);
            orbit.TrackerSettings.PositionDamping = Vector3.one * config.FollowDamping;
            Apply();
            orbit.ForceCameraPosition(virtualCamera.transform.position, virtualCamera.transform.rotation);

            // Искривление мира к горизонту: центр — игрок (за ним следует камера).
            curvedWorld = new CurvedWorld(config.CurvedWorld, followTarget);
            curvedWorld.Tick();
        }

        private void LateUpdate() => curvedWorld?.Tick();

        private void OnDestroy()
        {
            curvedWorld?.Dispose();
            curvedWorld = null;
            if (deathAnchor != null)
                Destroy(deathAnchor.gameObject);
            if (shotAnchor != null)
                Destroy(shotAnchor.gameObject);
        }

        private void Update()
        {
            if (config == null || orbit == null)
                return;
            if (shotActive)
                return;

            UpdateDeathFollow();

            // Колесо оружия открыто: мышь и правый стик выбирают сектор, курсор свободен.
            var control = session.PlayerControl.Value && !WeaponWheel.IsOpen;
            // Без управления (колесо, сцена) разгон свободного поворота сбрасывается: после — без остаточного доворота.
            if (!control)
                freeTurnSpeed = 0f;
            // Свободная камера — настройка поверх схемы FixedAngles: вместо четырёх углов камера крутится плавно (кнопки,
            // стик, мышь — курсор захвачен, взгляд персонажа идёт по движению), а при фиксации следит за целью.
            var free = input.FreeCamera && Scheme == CameraScheme.FixedAngles;
            var fixedAngles = Scheme == CameraScheme.FixedAngles && !free;
            if (Scheme != lastScheme || free != lastFree)
            {
                lastScheme = Scheme;
                lastFree = free;
                freeTurnSpeed = 0f;
                if (fixedAngles)
                    StartTurn(NearestFixedAngle(yaw));
                else
                    targetYaw = yaw;
            }
            if (config.LockCursor)
            {
                var wanted = control && !fixedAngles && Application.isFocused ? CursorLockMode.Locked : CursorLockMode.None;
                if (Cursor.lockState != wanted)
                {
                    Cursor.lockState = wanted;
                    Cursor.visible = wanted != CursorLockMode.Locked;
                }
            }

            if (control && fixedAngles)
            {
                // Схема 2: четыре угла на LB/RB (Q/E), мышь и правый стик заняты направлением взгляда.
                // Альтернативная схема геймпада: поворот — правым стиком влево-вправо, а при фиксации на цели
                // стик меняет цель (PlayerLockOn) и камеру не крутит. Инверсия из настроек меняет направление.
                var stickTurns = input.StickTurnsCamera && input.UsingGamepad;
                if (stickTurns && lockOn == null && followTarget != null)
                    lockOn = followTarget.GetComponentInParent<PlayerLockOn>();
                var blocked = stickTurns && lockOn != null && lockOn.Active;
                var step = input.InvertCamera ? -config.FixedAngleStep : config.FixedAngleStep;
                if (!blocked && input.Pressed(GameAction.CameraLeft))
                    StartTurn(targetYaw - step);
                if (!blocked && input.Pressed(GameAction.CameraRight))
                    StartTurn(targetYaw + step);
            }
            else if (control && LockedYaw(out var lockedYaw))
            {
                freeTurnSpeed = 0f;
                // Фиксация на цели: камера плавно уходит за спину персонажу, цель — в кадре.
                // Мышь, колесо и правый стик в это время переключают цель, камеру не крутят.
                var speed = lockOn.Config.LockOnCameraSpeed;
                // Игровое время: на паузе и в стоп-кадре камера не догоняет цель.
                yaw = Mathf.LerpAngle(yaw, lockedYaw, 1f - Mathf.Exp(-speed * Time.deltaTime));
                targetYaw = yaw;
            }
            else if (control && free)
            {
                yaw += FreeTurn() * Time.deltaTime;
                var mouse = Mouse.current;
                if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
                    yaw += mouse.delta.ReadValue().x * config.MouseRotateSpeed * SpeedScale * (input.InvertCamera ? -1f : 1f);
                targetYaw = yaw;
            }
            else if (control)
            {
                var mouse = Mouse.current;
                var invert = input.InvertCamera ? -1f : 1f;
                if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
                    yaw += mouse.delta.ReadValue().x * config.MouseRotateSpeed * invert;
                var stick = input.CameraStick.ReadValue<Vector2>();
                yaw += stick.x * config.StickRotateSpeed * Time.deltaTime * invert;
                targetYaw = yaw;
            }

            if (fixedAngles)
            {
                // Поворот ровно за FixedRotateTime (делённое на множитель скорости из настроек) с плавным разгоном и торможением (GDD: ~0.25 с).
                tweenTime = Mathf.Min(1f, tweenTime + Time.unscaledDeltaTime / Mathf.Max(0.01f, config.FixedRotateTime / SpeedScale));
                var k = tweenTime * tweenTime * (3f - 2f * tweenTime);
                yaw = tweenFrom + Mathf.DeltaAngle(tweenFrom, targetYaw) * k;
            }
            else
            {
                yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
            }

            Apply();
        }

        /// <summary>
        /// Пока игрок мёртв, камера следит за неподвижной точкой, где он погиб; после возрождения — снова за игроком.
        /// Приёмник урона ищется лениво: <see cref="PlayerController"/> добавляет его в своём Start.
        /// </summary>
        private void UpdateDeathFollow()
        {
            if (followTarget == null)
                return;
            if (playerDamage == null)
                playerDamage = followTarget.GetComponentInParent<PlayerDamageReceiver>();
            var dead = playerDamage != null && playerDamage.Dead;
            if (dead == followingDeath)
                return;
            followingDeath = dead;
            if (dead)
            {
                if (deathAnchor == null)
                    deathAnchor = new GameObject("CameraDeathAnchor").transform;
                deathAnchor.SetPositionAndRotation(followTarget.position, followTarget.rotation);
                virtualCamera.Follow = deathAnchor;
            }
            else
            {
                // Возрождение под закрытым экраном смерти: камера сразу у костра, без долгого перелёта.
                virtualCamera.Follow = followTarget;
                virtualCamera.PreviousStateIsValid = false;
            }
        }

        /// <summary>
        /// Свободная камера: скорость поворота этого кадра, °/с. «Тип 1» — пока держат бампер (Q/E на клавиатуре в свободной камере не работают);
        /// «Тип 2» с геймпада — правый стик влево-вправо пропорционально отклонению. Направление — как у шага на 90°
        /// (CameraLeft уменьшает угол), инверсия из настроек его меняет. Разгон и торможение — экспонента.
        /// </summary>
        private float FreeTurn()
        {
            // Q/E в свободной камере не крутят (её крутит мышь) — только бамперы «Тип 1».
            var axis = (input.HeldOnGamepad(GameAction.CameraRight) ? 1f : 0f) - (input.HeldOnGamepad(GameAction.CameraLeft) ? 1f : 0f);
            if (input.StickTurnsCamera && input.UsingGamepad)
            {
                // Стик как кнопка срабатывает только за порогом — аналоговое значение плавнее.
                var x = input.CameraStick.ReadValue<Vector2>().x;
                if (Mathf.Abs(x) > config.AimDeadzone)
                    axis = Mathf.Sign(x) * Mathf.InverseLerp(config.AimDeadzone, 1f, Mathf.Abs(x));
            }

            if (input.InvertCamera)
                axis = -axis;
            var wanted = Mathf.Clamp(axis, -1f, 1f) * config.FreeRotateSpeed * SpeedScale;
            var k = config.FreeRotateAcceleration > 0f ? 1f - Mathf.Exp(-config.FreeRotateAcceleration * Time.deltaTime) : 1f;
            freeTurnSpeed = Mathf.Lerp(freeTurnSpeed, wanted, k);
            if (Mathf.Abs(freeTurnSpeed) < 0.5f && wanted == 0f)
                freeTurnSpeed = 0f;
            return freeTurnSpeed;
        }

        /// <summary>Множитель скорости поворота из настроек (1 — как в Camera.json, это 40% в меню).</summary>
        private float SpeedScale => Mathf.Max(0.05f, input.CameraSpeedScale);

        private bool LockedYaw(out float value)
        {
            value = 0f;
            if (lockOn == null && followTarget != null)
                lockOn = followTarget.GetComponentInParent<PlayerLockOn>();
            if (lockOn == null || !lockOn.Active || lockOn.Config.LockOnCameraSpeed <= 0f || followTarget == null)
                return false;
            var to = lockOn.TargetPoint - followTarget.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.25f)
                return false;
            value = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>Текущий целевой угол схемы Б (для автотестов и HUD).</summary>
        public float TargetYaw => targetYaw;

        private void StartTurn(float to)
        {
            tweenFrom = yaw;
            targetYaw = to;
            tweenTime = 0f;
        }

        /// <summary>Ближайший из четырёх изометрических углов: StartYaw + k·шаг.</summary>
        private float NearestFixedAngle(float current)
        {
            var step = Mathf.Max(1f, config.FixedAngleStep);
            var k = Mathf.Round(Mathf.DeltaAngle(config.StartYaw, current) / step);
            return config.StartYaw + k * step;
        }

        private void Apply()
        {
            orbit.HorizontalAxis.Value = yaw;
            orbit.VerticalAxis.Value = config.Pitch;
            var radius = distance * (1f - Mathf.Clamp(ExtraZoom, 0f, 0.8f));
            orbit.Radius = Mathf.Lerp(orbit.Radius <= 0 ? radius : orbit.Radius, radius, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 10f));
        }
    }
}
