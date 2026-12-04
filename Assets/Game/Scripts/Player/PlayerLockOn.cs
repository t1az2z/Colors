using System.Collections.Generic;
using ColorsAction.Combat;
using ColorsAction.Configs;
using GameCore.Config;
using GameCore.DI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Фиксация на цели (СКМ / R3): персонаж всегда смотрит на цель, перекаты идут относительно неё (вбок — через бок
    /// персонажа), свободная камера доворачивается за спину. Повторное нажатие снимает фиксацию; она снимается и сама,
    /// если цель ушла дальше <see cref="CombatConfig.LockOnBreakRange"/> или вне кадра дольше
    /// <see cref="CombatConfig.LockOnOffScreenTime"/>. Нажатие берёт врага, ближайшего к игроку (направление
    /// взгляда не важно). Если цель-враг умерла, фиксация переходит на живого врага, ближайшего к игроку (в радиусе
    /// <see cref="CombatConfig.LockOnRetargetRange"/>), а если такого нет — снимается; на мост она сама не переходит.
    /// Цель обведена белым контуром силуэта (<see cref="LockOnOutline"/>).
    /// Цели — враги (и части босса), манекены и цепи разводных мостов (<see cref="BridgeChain"/>). Цепь моста берётся нажатием,
    /// только когда рядом нет врагов, или переключением цели. Переключение цели — рывок правым стиком в любую сторону (ближайшая
    /// к текущей цель в этом направлении от неё), колесо мыши (вниз — правее, вверх — левее; зума колесом в игре нет) или рывок
    /// мышью в любую сторону в свободной камере. Числа — Configs/Combat.json.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [RequireComponent(typeof(PlayerController))]
    public sealed class PlayerLockOn : GameBehaviour
    {

        private readonly List<Component> targets = new List<Component>();
        private readonly List<LockOnCandidate> candidates = new List<LockOnCandidate>();

        private CombatConfig config;
        private GameInput input;
        private GameSession session;
        private PlayerController player;

        private Component target;
        private bool targetIsEnemy;
        private bool switchArmed = true;
        private Vector2 mouseSwipe;
        private float mouseSwipeTimer;
        private float wheelCooldown;

        /// <summary>Пауза между переключениями колесом: тачпад шлёт прокрутку много кадров подряд.</summary>
        private const float WheelCooldown = 0.12f;


        /// <summary>Текущая цель (враг или манекен), null — фиксации нет.</summary>
        public Component Target => target;

        public bool Active => target != null;

        public CombatConfig Config => config;

        /// <summary>Точка на цели, на которую смотрит персонаж.</summary>
        public Vector3 TargetPoint => target is IHittable h ? h.HitPoint : target != null ? target.transform.position : Vector3.zero;

        protected override void OnConstruct(IResolver resolver)
        {
            config = resolver.Resolve<ConfigService>().Load<CombatConfig>(ConfigKeys.Combat);
            input = resolver.Resolve<GameInput>();
            session = resolver.Resolve<GameSession>();
        }

        private void Start()
        {
            player = GetComponent<PlayerController>();
        }

        /// <summary>Включить/выключить фиксацию (как нажатие кнопки).</summary>
        public void Toggle()
        {
            if (target != null)
                Release();
            else
                Acquire();
        }

        public void Release()
        {
            target = null;
            targetIsEnemy = false;
        }

        private void Update()
        {
            if (config == null || player == null)
                return;

            var control = player.HasControl;
            if (control && input.Pressed(GameAction.LockOn))
                Toggle();

            // Цель-враг погибла (или уже уничтожена): фиксация переходит на живого врага, ближайшего к игроку.
            if (targetIsEnemy && (target == null || ((EnemyController)target).Dead))
                RetargetNear();
            else if (target != null && !IsValid(target, config.LockOnBreakRange))
                Release();
            else if (target != null && control && OffScreenTooLong())
                Release();

            if (target != null && control)
                UpdateSwitch();
        }

        private float offScreenTime;

        /// <summary>Сколько секунд цель уже вне кадра (для автотестов).</summary>
        public float OffScreenSeconds => offScreenTime;

        /// <summary>
        /// Цель вне кадра дольше Combat.json <c>lockOnOffScreenTime</c> — фиксацию снять. Короткая пауза — чтобы не
        /// сбрасывать на повороте камеры, когда цель на миг уходит за край. Точка — с изгибом мира, как её видно на экране.
        /// </summary>
        private bool OffScreenTooLong()
        {
            var cam = Camera.main;
            if (cam == null)
                return false;
            var v = cam.WorldToViewportPoint(CurvedWorld.Bend(TargetPoint));
            var visible = v.z > 0f && v.x >= 0f && v.x <= 1f && v.y >= 0f && v.y <= 1f;
            offScreenTime = visible ? 0f : offScreenTime + Time.deltaTime;
            return offScreenTime > config.LockOnOffScreenTime;
        }

        // ------------------------------------------------------------------ выбор цели

        private void Acquire()
        {
            // Сначала враги (манекены, части босса): ближайший к игроку, куда бы он ни смотрел.
            // Цепи мостов — только если врагов в радиусе нет.
            var p = transform.position;
            Gather(enemies: true, bridges: false);
            var index = LockOnRules.Pick(p.x, p.z, candidates, config.LockOnRange);
            if (index < 0)
            {
                Gather(enemies: false, bridges: true);
                index = LockOnRules.Pick(p.x, p.z, candidates, config.LockOnRange);
            }

            if (index >= 0)
                SetTarget(targets[index]);
        }

        private void UpdateSwitch()
        {
            // Направление на экране: x — вправо, y — вверх (от камеры). Ноль — не переключать.
            var direction = Vector2.zero;
            var stick = input.AimStick;
            if (stick.magnitude >= config.LockOnSwitchStick)
            {
                if (switchArmed)
                    direction = stick;
                switchArmed = false;
            }
            else if (stick.magnitude < config.LockOnSwitchStick * 0.5f)
            {
                switchArmed = true;
            }

            // Колесо мыши — в любой схеме камеры: вниз — цель правее, вверх — левее.
            var mouse = Mouse.current;
            wheelCooldown -= Time.unscaledDeltaTime;
            if (direction == Vector2.zero && mouse != null && !input.UsingGamepad)
            {
                var wheel = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f && wheelCooldown <= 0f)
                {
                    direction = new Vector2(wheel < 0f ? 1f : -1f, 0f);
                    wheelCooldown = WheelCooldown;
                }
            }

            // Рывок мышью в любую сторону — только в свободной камере (FreeOrbit или настройка «Свободное вращение»):
            // в схеме Б мышь задаёт взгляд курсором.
            if (direction == Vector2.zero && mouse != null && !input.UsingGamepad && (!player.FixedAnglesScheme || input.FreeCamera)
                && Cursor.lockState == CursorLockMode.Locked)
            {
                mouseSwipe += mouse.delta.ReadValue();
                mouseSwipeTimer += Time.unscaledDeltaTime;
                if (mouseSwipe.magnitude >= config.LockOnSwitchMouse)
                {
                    direction = mouseSwipe;
                    mouseSwipe = Vector2.zero;
                    mouseSwipeTimer = 0f;
                }
                else if (mouseSwipeTimer > 0.25f)
                {
                    mouseSwipe = Vector2.zero;
                    mouseSwipeTimer = 0f;
                }
            }

            if (direction != Vector2.zero)
                SwitchTarget(direction);
        }

        /// <summary>Перевести фиксацию на соседнюю цель: +1 — правее на экране, -1 — левее.</summary>
        public bool SwitchTarget(int direction) => direction != 0 && SwitchTarget(new Vector2(Mathf.Sign(direction), 0f));

        /// <summary>
        /// Перевести фиксацию по направлению на экране (x — вправо, y — вверх): ближайшая к текущей цель в этом
        /// направлении от неё (<see cref="LockOnRules.SwitchToward"/>). Экран переводится на землю по повороту камеры.
        /// </summary>
        public bool SwitchTarget(Vector2 screenDirection)
        {
            Gather();
            var current = targets.IndexOf(target);
            var world = ScreenToGround(screenDirection);
            var p = transform.position;
            var index = LockOnRules.SwitchToward(p.x, p.z, current, candidates, world.x, world.z, config.LockOnRange, config.LockOnSwitchCone);
            if (index < 0)
                return false;
            SetTarget(targets[index]);
            return true;
        }

        /// <summary>Направление на экране → на землю: вверх — куда смотрит камера, вправо — её правая сторона.</summary>
        private static Vector3 ScreenToGround(Vector2 screen)
        {
            var cam = Camera.main;
            var yaw = cam != null ? cam.transform.eulerAngles.y : 0f;
            return Quaternion.Euler(0f, yaw, 0f) * new Vector3(screen.x, 0f, screen.y);
        }

        private void SetTarget(Component value)
        {
            offScreenTime = 0f;
            target = value;
            targetIsEnemy = value is EnemyController;
        }

        /// <summary>Цель умерла: перевести фиксацию на живого врага, ближайшего к игроку (в радиусе LockOnRetargetRange); нет такого — снять. Мосты не берутся.</summary>
        private void RetargetNear()
        {
            Release();
            targets.Clear();
            candidates.Clear();
            foreach (var enemy in EnemyController.All)
                Add(enemy);
            var p = transform.position;
            var index = LockOnRules.Nearest(p.x, p.z, p.x, p.z, candidates, config.LockOnRetargetRange);
            if (index >= 0)
                SetTarget(targets[index]);
        }

        private void Gather(bool enemies = true, bool bridges = true)
        {
            targets.Clear();
            candidates.Clear();
            if (enemies)
            {
                foreach (var enemy in EnemyController.All)
                    Add(enemy);
                foreach (var dummy in FindObjectsByType<TrainingDummy>(FindObjectsSortMode.None))
                    Add(dummy);
                // Остальные цели (части босса).
                foreach (var other in LockTargets.All)
                    Add(other);
            }

            // Цепи разводных мостов: взять в фиксацию и прицелиться дробовиком.
            if (bridges)
                foreach (var chain in BridgeChain.All)
                    Add(chain);
        }

        private void Add(Component c)
        {
            if (!IsValid(c, float.MaxValue))
                return;
            targets.Add(c);
            var position = c.transform.position;
            candidates.Add(new LockOnCandidate(position.x, position.z));
        }

        private bool IsValid(Component c, float range)
        {
            if (c == null || !c.gameObject.activeInHierarchy)
                return false;
            if (c is EnemyController enemy && enemy.Dead)
                return false;
            if (c is BridgeChain chain && !chain.Lockable)
                return false;
            if (c is ILockable lockable && !lockable.Lockable)
                return false;
            var d = c.transform.position - transform.position;
            d.y = 0f;
            return d.sqrMagnitude <= range * range;
        }
    }
}
