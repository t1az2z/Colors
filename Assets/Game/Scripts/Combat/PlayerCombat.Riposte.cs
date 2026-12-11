using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Бэкстаб и рипост (<see cref="RiposteConfig"/>, Items.json <c>daggers.riposte</c>, <c>sword.riposte</c>): удар оружием
    /// из-за спины врага (сектор <see cref="RiposteConfig.BehindAngle"/>) — по любому врагу, спокойному или в бою, только
    /// у оружия с <see cref="RiposteConfig.UnstunnedDamageMultiplier"/> больше 0 (кинжалы; урон × него), а по ошеломлённому
    /// парированием (или ударами) — у кинжалов и меча, × <see cref="RiposteConfig.DamageMultiplier"/>; ошеломлённого можно взять
    /// и спереди — рипост (та же сцена лицом к лицу, урон × <see cref="RiposteConfig.FrontDamageMultiplier"/>). Боссы
    /// (<see cref="BossController"/>) — не <see cref="EnemyController"/>, их не взять. Игрок подтягивается к врагу, замахивается, как на уколе (3-й удар меча),
    /// клинок проваливается во врага (урон × <see cref="RiposteConfig.DamageMultiplier"/>), враг висит на мече, щит
    /// сталкивает его с клинка и отбрасывает. Пока идёт бэкстаб, атаки врагов на паузе (<see cref="CombatDirector.Suspended"/>),
    /// игрок неуязвим и не управляется; убитый враг раскалывается только после приземления (<see cref="EnemyBrain.EndRiposte"/>).
    /// </summary>
    public sealed partial class PlayerCombat
    {
        private readonly RiposteTimeline riposte = new RiposteTimeline();
        private CombatDirector director;
        private CameraRig cameraRig;
        private EnemyController riposteTarget;
        private HandState riposteHand;
        private ItemConfig riposteWeapon;
        private Vector3 riposteFrom;
        private Vector3 riposteSpot;
        private float riposteShoveMoved;
        private bool riposteCoiled;
        private Vector3 riposteForward;
        private Pose riposteSwordFrom;
        private Pose riposteShieldFrom;

        /// <summary>Вторая рука с клинком (левый кинжал): колет вместе с основной; null — щит или пусто.</summary>
        private HandState riposteOffHand;
        private Pose riposteOffFrom;
        private RiposteSide riposteSide;
        private bool riposteStunned;

        /// <summary>Идёт бэкстаб.</summary>
        public bool Riposting => riposte.Active;

        /// <summary>Фаза бэкстаба (None — не идёт).</summary>
        public RipostePhase RipostePhase => riposte.Phase;

        /// <summary>Враг текущего бэкстаба (null — не идёт).</summary>
        public EnemyController RiposteTarget => Riposting ? riposteTarget : null;

        /// <summary>Бэкстабов и рипостов за игру, рипостов спереди из них, урон и сторона последнего (для автотестов).</summary>
        public int RiposteCount { get; private set; }
        public int FrontRiposteCount { get; private set; }
        public float LastRiposteDamage { get; private set; }
        public RiposteSide LastRiposteSide { get; private set; }

        /// <summary>Последний бэкстаб был по ошеломлённому врагу (false — по спокойному или в бою).</summary>
        public bool LastRiposteStunned { get; private set; }

        /// <summary>Тихое оружие в руках (кинжалы, <see cref="ItemConfig.Stealth"/>): враги хуже слышат игрока; null — обычный слух.</summary>
        public StealthConfig Stealth => session?.Inventory.Active?.Config?.Stealth;

        /// <summary>
        /// Нажата атака: рядом перед игроком враг — начать бэкстаб (игрок за спиной врага; любого, кроме боссов) или рипост
        /// (перед ошеломлённым врагом). Только на земле и оружием с <see cref="ItemConfig.Riposte"/> (с открытым апгрейдом, если он нужен).
        /// </summary>
        private bool TryStartRiposte(HandState hand, EnemyController forced = null)
        {
            var weapon = hand?.Item;
            var config = weapon?.Riposte;
            if (config == null || Riposting || attacking != null || !controller.Grounded || !HasUpgrade(weapon, config.Upgrade))
                return false;
            RiposteSide side;
            bool stunned;
            var target = forced != null ? AutoRiposteTarget(config, forced, out side, out stunned) : FindRiposteTarget(config, out side, out stunned);
            if (target == null || !target.BeginRiposte(config.AfterPoiseBreak, side == RiposteSide.Front, !stunned))
                return false;

            if (director != null)
                director.Suspended = true;
            cameraRig = cameraRig != null ? cameraRig : FindAnyObjectByType<CameraRig>();
            if (cameraRig != null)
                cameraRig.ExtraZoom = config.CameraZoom;

            riposteTarget = target;
            riposteHand = hand;
            riposteWeapon = weapon;
            riposteFrom = transform.position;
            var to = Flat(target.transform.position - transform.position);
            riposteForward = to.sqrMagnitude > 0.0001f ? to.normalized : controller.Forward;
            var standOff = config.StandOff + Mathf.Max(0f, target.Size - 1f) * 0.5f;
            riposteSpot = target.transform.position - riposteForward * standOff;
            riposteSpot.y = transform.position.y;
            ClearRiposteSpace(target, config);
            riposteShoveMoved = 0f;
            riposteCoiled = false;
            riposteSwordFrom = hand.Current;
            var shield = ShieldHand;
            riposteShieldFrom = shield != null ? shield.Current : default;
            riposteOffHand = null;
            foreach (var other in hands)
                if (other != hand && other.Item != null && other.Item.Kind == ItemKind.Weapon && other.Visual != null)
                    riposteOffHand = other;
            riposteOffFrom = riposteOffHand != null ? riposteOffHand.Current : default;
            riposteSide = side;
            riposteStunned = stunned;
            riposte.Start(config);
            GameAudio.Play("riposte.start", target.HitPoint);
            RiposteCount++;
            if (side == RiposteSide.Front)
                FrontRiposteCount++;
            LastRiposteSide = side;
            LastRiposteStunned = stunned;
            Blocking = false;
            session.Stamina.Blocking = false;
            controller.Deformer.Impulse(-0.6f, new Vector2(0f, 0.8f));
            return true;
        }

        /// <summary>
        /// Ближайший враг, которого можно взять бэкстабом или рипостом: в радиусе, в секторе перед игроком (вплотную — любой),
        /// игрок в секторе <see cref="RiposteConfig.BehindAngle"/> за спиной врага (<paramref name="side"/> — Back) или — у
        /// ошеломлённого (<paramref name="stunned"/>) — в секторе <see cref="RiposteConfig.FrontAngle"/> перед его лицом (Front).
        /// Неошеломлённого — только со спины (<see cref="RiposteRules.SideOf"/>).
        /// </summary>
        private EnemyController FindRiposteTarget(RiposteConfig config, out RiposteSide side, out bool stunned)
        {
            EnemyController best = null;
            side = RiposteSide.Back;
            stunned = false;
            var bestDistance = float.MaxValue;
            foreach (var enemy in EnemyController.All)
            {
                if (enemy == null)
                    continue;
                var isStunned = enemy.CanBeRiposted(config.AfterPoiseBreak);
                if (!isStunned && !(config.AllowsUnstunned && enemy.CanBeBackstabbed))
                    continue;
                var offset = enemy.transform.position - transform.position;
                if (Mathf.Abs(offset.y) > 1f)
                    continue;
                var to = Flat(offset);
                var distance = to.magnitude;
                if (distance > config.Range + Mathf.Max(0f, enemy.Size - 1f) * 0.5f)
                    continue;
                if (distance > 0.9f && Vector3.Angle(controller.Forward, to) > config.Angle * 0.5f)
                    continue;
                // Не сквозь стену.
                if (!MeleeLine.Reaches(transform.position, playerConfig.ColliderHeight, enemy.BodyBounds,
                        MeleeLine.WorldMask(gameObject.layer)))
                    continue;
                // Удар в спину или в лицо: игрок в узком секторе за спиной врага или перед ним.
                var facing = enemy.Facing;
                var at = RiposteRules.SideOf(config, facing.x, facing.z, -to.x, -to.z, isStunned);
                if (at == null)
                    continue;
                if (distance < bestDistance)
                {
                    best = enemy;
                    bestDistance = distance;
                    side = at.Value;
                    stunned = isStunned;
                }
            }

            return best;
        }

        /// <summary>
        /// Цель автоматического рипоста (<see cref="RiposteConfig.Auto"/>): парированный враг ошеломлён, рядом и не за стеной.
        /// Сектор перед игроком не нужен (персонаж сам развернётся к врагу); сторона — по <see cref="RiposteRules.SideOf"/>,
        /// вне секторов — рипост спереди.
        /// </summary>
        private EnemyController AutoRiposteTarget(RiposteConfig config, EnemyController enemy, out RiposteSide side, out bool stunned)
        {
            side = RiposteSide.Front;
            stunned = true;
            if (enemy == null || enemy.Dead || !enemy.CanBeRiposted(config.AfterPoiseBreak))
                return null;
            var offset = enemy.transform.position - transform.position;
            var to = Flat(offset);
            if (Mathf.Abs(offset.y) > 1f || to.magnitude > config.Range + Mathf.Max(0f, enemy.Size - 1f) * 0.5f + 0.6f)
                return null;
            if (!MeleeLine.Reaches(transform.position, playerConfig.ColliderHeight, enemy.BodyBounds, MeleeLine.WorldMask(gameObject.layer)))
                return null;
            var facing = enemy.Facing;
            side = RiposteRules.SideOf(config, facing.x, facing.z, -to.x, -to.z) ?? RiposteSide.Front;
            return enemy;
        }

        private EnemyController autoRiposteTarget;
        private float autoRiposteTimer;

        /// <summary>Автоматических рипостов за игру (для автотестов).</summary>
        public int AutoRiposteCount { get; private set; }

        /// <summary>Ждёт автоматический рипост после парирования.</summary>
        public bool AutoRipostePending => autoRiposteTarget != null;

        /// <summary>
        /// Парирование блоком второй руки удалось: у оружия рипост сам (<see cref="RiposteConfig.Auto"/>, кинжалы) — через
        /// <see cref="RiposteConfig.AutoDelay"/> игрок берёт парированного врага, если тот ошеломлён.
        /// </summary>
        private void QueueAutoRiposte(EnemyController enemy)
        {
            var hand = hands[(int)Hand.Right];
            var config = hand.Item?.Riposte;
            if (enemy == null || config == null || !config.Auto || !HasUpgrade(hand.Item, config.Upgrade))
                return;
            autoRiposteTarget = enemy;
            autoRiposteTimer = config.AutoDelay;
        }

        /// <summary>
        /// Пауза авто-рипоста вышла — начать его. true — рипост начался. Без управления (оглушён, перекат, колесо оружия,
        /// сцена) рипост ждёт его возвращения; враг к тому времени может выйти из ошеломления — тогда рипоста не будет.
        /// </summary>
        private bool UpdateAutoRiposte(float dt, bool control)
        {
            if (autoRiposteTarget == null)
                return false;
            autoRiposteTimer -= dt;
            if (autoRiposteTimer > 0f || !control)
                return false;
            var target = autoRiposteTarget;
            autoRiposteTarget = null;
            // Враг ошеломляется в момент столкновения оружия с клинком — к концу паузы он уже в Parried.
            if (session.Vitals.Health.IsDead || target == null || target.Dead || !TryStartRiposte(hands[(int)Hand.Right], target))
                return false;
            AutoRiposteCount++;
            Blocking = false;
            session.Stamina.Blocking = false;
            return true;
        }

        /// <summary>Ход бэкстаба за кадр: подтяжка, удар клинком, подъём на мече, толчок щитом, конец.</summary>
        private void UpdateRiposte(float dt)
        {
            var config = riposte.Config;
            if (riposteTarget == null || config == null)
            {
                EndRiposte();
                return;
            }

            riposte.Tick(dt);
            if (riposte.Phase != RipostePhase.Recovery && !riposteTarget.Dead)
            {
                var to = Flat(riposteTarget.transform.position - transform.position);
                if (to.sqrMagnitude > 0.0001f)
                {
                    riposteForward = to.normalized;
                    controller.FaceNow(riposteForward);
                }
            }

            if (riposte.Stabbed)
                RiposteStab(config);
            if (riposte.Phase == RipostePhase.Impale)
                riposteTarget.RiposteLift = config.Lift * EaseInOut(riposte.PhaseProgress);
            // Замах щитом: куб приседает и отклоняется назад перед толчком.
            if (!riposteCoiled && riposte.Time >= ShoveWindupStart(config))
            {
                riposteCoiled = true;
                controller.Deformer.SetSquash(-0.2f, -1.2f);
            }
            if (riposte.Shoved)
                RiposteShove(config);
            if (riposte.Finished)
                EndRiposte();
        }

        /// <summary>Клинок вошёл во врага: урон бэкстаба, цифра, звук, фриз-кадры и толчок камеры.</summary>
        private void RiposteStab(RiposteConfig config)
        {
            var target = riposteTarget;
            var weapon = riposteWeapon;
            var color = palette.Get(weapon.Color);
            var result = StatusDamage.Scale(session.PlayerStatus, target, Upgraded(RiposteTimeline.Damage(rules, weapon, config, target.ColorId, riposteSide, riposteStunned), UpgradeId(weapon)));
            LastRiposteDamage = result.Damage;
            target.ReceiveHit(new HitInfo
            {
                Damage = result.Damage,
                ColorBonus = result.ColorBonus,
                WeaponColor = color,
                Direction = riposteForward,
                Point = target.HitPoint,
                Knockback = 0f,
                WeaponId = weapon.Id,
                Poise = 0f
            });
            target.RiposteStab(riposteForward);
            ApplyPoison(target, weapon, null);
            events.Publish(new DamageDealt(target.HitPoint, result.Damage, result.Effect, color));
            GameAudio.Play("riposte.stab", target.HitPoint);
            ParticleFx.Flash(target.HitPoint - riposteForward * (0.45f * target.Size), 0.8f);
            controller.Deformer.Impulse(-1.6f, new Vector2(0f, 1.5f));
            if (impulse != null && config.Shake > 0f)
                impulse.GenerateImpulseWithVelocity((riposteForward + Vector3.down * 0.5f) * config.Shake);
            if (config.HitStop > 0f)
                StartHitStop(config.HitStop);
        }

        /// <summary>Щит толкнул врага: он слетает с меча и летит назад.</summary>
        private void RiposteShove(RiposteConfig config)
        {
            riposteTarget.ThrowOff(riposteForward, config.ThrowDistance, config.ThrowHop, config.ThrowTime);
            GameAudio.Play("riposte.shove", riposteTarget.HitPoint);
            // Удар всем телом: куб выстреливает вперёд, вытягивается и с отдачей сжимается.
            controller.Deformer.SetSquash(0.22f, 4f);
            controller.Deformer.Impulse(-2.4f, new Vector2(0f, 6f));
            if (impulse != null && config.ShoveShake > 0f)
                impulse.GenerateImpulseWithVelocity(riposteForward * config.ShoveShake);
            if (config.ShoveHitStop > 0f)
                StartHitStop(config.ShoveHitStop);
        }

        /// <summary>Бэкстаб кончился или прерван: атаки врагов снова идут, камера на месте.</summary>
        private void EndRiposte()
        {
            if (riposte.Active)
                riposte.Stop();
            if (director != null)
                director.Suspended = false;
            if (cameraRig != null)
                cameraRig.ExtraZoom = 0f;
            if (riposteTarget != null && riposteTarget.Riposted && riposteTarget.RiposteLift > 0f)
                riposteTarget.RiposteLift = 0f;
            riposteTarget = null;
            riposteHand = null;
            riposteOffHand = null;
            riposteWeapon = null;
        }

        /// <summary>
        /// Соседи, стоящие на пути игрока к месту бэкстаба или вплотную к нему, отодвигаются вбок — подтяжка и шаг на
        /// толчке щитом не упираются в чужое тело.
        /// </summary>
        private void ClearRiposteSpace(EnemyController target, RiposteConfig config)
        {
            const float clearance = 1.3f;
            var from = Flat(riposteFrom);
            var to = Flat(riposteSpot) + riposteForward * config.ShoveLunge;
            var path = to - from;
            var length = path.magnitude;
            foreach (var enemy in EnemyController.All)
            {
                if (enemy == null || enemy == target || enemy.Dead)
                    continue;
                var p = Flat(enemy.transform.position);
                var t = length > 0.0001f ? Mathf.Clamp01(Vector3.Dot(p - from, path) / (length * length)) : 0f;
                var closest = from + path * t;
                var away = p - closest;
                var gap = away.magnitude;
                if (gap >= clearance)
                    continue;
                if (gap < 0.05f)
                    away = Vector3.Cross(Vector3.up, riposteForward);
                enemy.Nudge(away, clearance - gap + 0.15f);
            }
        }

        /// <summary>Подтяжка к врагу за кадр (только в фазе <see cref="RipostePhase.Align"/>), добавляется к выпаду.</summary>
        private Vector3 ConsumeRiposteMove()
        {
            if (!Riposting)
                return Vector3.zero;
            // Подтяжка: цель — точка на пути к месту бэкстаба по времени подтяжки; двигаемся от фактической позиции,
            // так что если сосед на миг загородил путь (его как раз отодвигает ClearRiposteSpace), куб догоняет до удара.
            var delta = Vector3.zero;
            if (riposte.Phase == RipostePhase.Align || riposte.Phase == RipostePhase.Windup || riposte.Phase == RipostePhase.Thrust)
            {
                var k = riposte.Phase == RipostePhase.Align ? EaseOut(riposte.PhaseProgress) : 1f;
                var target = riposteFrom + Flat(riposteSpot - riposteFrom) * k;
                delta = Vector3.ClampMagnitude(Flat(target - transform.position), RiposteAlignMaxSpeed * Mathf.Max(Time.deltaTime, 0.001f));
            }

            // Толчок щитом — шаг вперёд всем телом: до контакта — до щита во враге, остальное — доводкой, когда враг
            // уже слетел с клинка и место впереди свободно.
            var c = riposte.Config;
            var shove = 0f;
            if (riposte.Phase == RipostePhase.Shove)
                shove = RiposteShoveContactShare * EaseOutCubic(riposte.PhaseProgress);
            else if (riposte.Time >= riposte.ShoveTime)
            {
                var follow = c.ShoveFollow > 0f ? Mathf.Clamp01((riposte.Time - riposte.ShoveTime) / c.ShoveFollow) : 1f;
                shove = Mathf.Lerp(RiposteShoveContactShare, 1f, EaseOut(follow));
            }

            var lunge = c.ShoveLunge * shove;
            delta += riposteForward * (lunge - riposteShoveMoved);
            riposteShoveMoved = lunge;
            return delta;
        }

        /// <summary>Доля шага на толчке щитом, пройденная до контакта (остальное — доводкой после отброса врага).</summary>
        private const float RiposteShoveContactShare = 0.4f;

        /// <summary>Наибольшая скорость подтяжки к месту бэкстаба, м/с (догоняет, если путь был загорожен).</summary>
        private const float RiposteAlignMaxSpeed = 12f;

        /// <summary>Начало замаха щитом (конец фазы на мече), секунды от начала бэкстаба.</summary>
        private float ShoveWindupStart(RiposteConfig config) => riposte.ShoveTime - config.Shove - config.ShoveWindup;

        /// <summary>Доля замаха щитом 0..1 (0 — ещё не начался).</summary>
        private float ShoveCoil
        {
            get
            {
                var c = riposte.Config;
                if (c == null || c.ShoveWindup <= 0f)
                    return riposte.Phase == RipostePhase.Impale ? 0f : 1f;
                return Mathf.Clamp01((riposte.Time - ShoveWindupStart(c)) / c.ShoveWindup);
            }
        }

        /// <summary>
        /// Поза руки на бэкстабе: меч — укол во врага и обратно, щит — наготове и толчок вперёд; кинжалы колют оба
        /// (без щита толкает корпус).
        /// </summary>
        private bool TryRipostePose(HandState hand, out Pose pose)
        {
            pose = default;
            if (!Riposting)
                return false;
            if (hand == riposteHand)
            {
                pose = RiposteSwordPose(hand, riposteSwordFrom);
                return true;
            }

            if (hand == riposteOffHand)
            {
                pose = RiposteSwordPose(hand, riposteOffFrom);
                return true;
            }

            if (hand.Item?.Kind == ItemKind.Shield)
            {
                pose = RiposteShieldPose(hand);
                return true;
            }

            return false;
        }

        private Pose RiposteSwordPose(HandState hand, Pose from)
        {
            var c = riposte.Config;
            var s = hand.Side;
            var u = riposte.PhaseProgress;
            switch (riposte.Phase)
            {
                case RipostePhase.Align:
                case RipostePhase.Windup:
                {
                    // Замах, как у укола, но глубже: клинок отведён назад к боку и дрожит в конце.
                    var total = Mathf.Max(0.001f, c.Align + c.Windup);
                    var k = EaseOut(Mathf.Clamp01(riposte.Time / total));
                    var pose = AroundBody(from, ThrustPose(s, -0.12f, 0f), k);
                    if (k > 0.85f)
                        pose.position += Random.insideUnitSphere * 0.008f;
                    return pose;
                }
                case RipostePhase.Thrust:
                    return ThrustPose(s, EaseOutCubic(u), c.SinkDepth);
                case RipostePhase.Impale:
                {
                    // Клинок во враге: рука чуть поднимается вместе с ним и подрагивает.
                    var pose = ThrustPose(s, 1f, c.SinkDepth);
                    pose.position += new Vector3(0f, c.Lift * EaseInOut(u), 0f) +
                                     new Vector3(Mathf.Sin(riposte.Time * 53f), Mathf.Sin(riposte.Time * 41f), 0f) * 0.006f;
                    return pose;
                }
                case RipostePhase.Shove:
                {
                    // Щит толкает — клинок выходит из врага назад.
                    var held = ThrustPose(s, 1f, c.SinkDepth);
                    held.position.y += c.Lift;
                    return Blend(held, ThrustPose(s, 0.35f, 0f), EaseInOut(u));
                }
                default:
                    return AroundBody(ThrustPose(s, 0.35f, 0f), RestPose(hand), EaseInOut(u));
            }
        }

        private Pose RiposteShieldPose(HandState hand)
        {
            var s = hand.Side;
            var u = riposte.PhaseProgress;
            var guard = new Pose(new Vector3(0.64f * s, 0.6f, 0.38f), Quaternion.Euler(0f, 30f * s, 0f));
            // Замах: щит прижат к телу и отведён назад, плечом вперёд.
            var back = new Pose(new Vector3(0.62f * s, 0.56f, 0.02f), Quaternion.Euler(0f, 40f * s, 0f));
            var hit = new Pose(new Vector3(0.06f * s, 0.62f, 0.9f), Quaternion.identity);
            var follow = new Pose(new Vector3(0.04f * s, 0.64f, 1.15f), Quaternion.Euler(-6f, 0f, 0f));
            switch (riposte.Phase)
            {
                case RipostePhase.Align:
                case RipostePhase.Windup:
                case RipostePhase.Thrust:
                {
                    var total = Mathf.Max(0.001f, riposte.StabTime);
                    return AroundBody(riposteShieldFrom, guard, EaseOut(Mathf.Clamp01(riposte.Time / total)));
                }
                case RipostePhase.Impale:
                {
                    // Под конец — замах щитом: отводится к телу, в конце дрожит от напряжения.
                    var coil = ShoveCoil;
                    var pose = AroundBody(guard, back, EaseOut(coil));
                    if (coil > 0.8f)
                        pose.position += Random.insideUnitSphere * 0.01f;
                    return pose;
                }
                case RipostePhase.Shove:
                    // Резкий толчок: щит выстреливает вперёд почти сразу.
                    return Blend(back, hit, EaseOutCubic(EaseOutCubic(u)));
                default:
                {
                    // Доводка после контакта, потом возврат в стойку.
                    var c = riposte.Config;
                    var since = riposte.Time - riposte.ShoveTime;
                    if (c.ShoveFollow > 0f && since < c.ShoveFollow)
                        return Blend(hit, follow, EaseOut(since / c.ShoveFollow));
                    var rest = Mathf.Max(0.001f, c.Recovery - c.ShoveFollow);
                    return AroundBody(follow, RestPose(hand), EaseInOut(Mathf.Clamp01((since - c.ShoveFollow) / rest)));
                }
            }
        }

        /// <summary>
        /// Поза укола (как <see cref="AttackMotion.Thrust"/> в <see cref="ArcPose"/>): p = 0 — клинок отведён к боку,
        /// 1 — выпад; <paramref name="sink"/> — насколько дальше обычного рука уходит вперёд.
        /// </summary>
        private static Pose ThrustPose(float s, float p, float sink)
        {
            var z = Mathf.LerpUnclamped(-0.3f, 1.05f + sink, p);
            var inward = Mathf.Clamp01((z - 0.55f) / 0.5f);
            var pos = new Vector3(Mathf.Lerp(0.64f, 0.3f, inward) * s, Mathf.Lerp(0.5f, 0.46f, Mathf.Clamp01(p)), z);
            var dir = new Vector3(-0.1f * s, Mathf.Lerp(0.12f, 0f, Mathf.Clamp01(p)), 1f).normalized;
            return new Pose(pos, Quaternion.FromToRotation(Vector3.up, dir));
        }

        /// <summary>Скручивание куба на бэкстабе: замах — бок с мечом назад, укол — вперёд, толчок — плечом щита.</summary>
        private bool RiposteBodyTwist(CubeDeformer deformer)
        {
            if (!Riposting)
                return false;
            var d = playerConfig.Deformation;
            var s = riposteHand != null ? riposteHand.Side : 1f;
            var u = riposte.PhaseProgress;
            float twist, pitch;
            switch (riposte.Phase)
            {
                case RipostePhase.Align:
                case RipostePhase.Windup:
                {
                    var total = Mathf.Max(0.001f, riposte.Config.Align + riposte.Config.Windup);
                    var wind = EaseOut(Mathf.Clamp01(riposte.Time / total));
                    twist = s * d.AttackTwist * 0.8f * wind;
                    pitch = -d.SwingPitchBack * wind;
                    break;
                }
                case RipostePhase.Thrust:
                case RipostePhase.Impale:
                {
                    // На мече — подан вперёд; в замахе щитом закручивается сильнее и отклоняется назад.
                    var coil = riposte.Phase == RipostePhase.Impale ? EaseOut(ShoveCoil) : 0f;
                    twist = Mathf.Lerp(-s * d.AttackTwist * 0.6f, -s * d.AttackTwist * 1.1f, coil);
                    pitch = Mathf.Lerp(d.SwingPitchForward * 1.3f, -d.SwingPitchBack * 1.2f, coil);
                    break;
                }
                case RipostePhase.Shove:
                {
                    // Толчок: резко раскручивается плечом щита вперёд и бросается вперёд.
                    var k = EaseOutCubic(u);
                    twist = Mathf.Lerp(-s * d.AttackTwist * 1.1f, s * d.AttackTwist * 0.9f, k);
                    pitch = Mathf.Lerp(-d.SwingPitchBack * 1.2f, d.SwingPitchForward * 1.8f, k);
                    break;
                }
                default:
                    twist = s * d.AttackTwist * 0.9f * (1f - EaseInOut(u));
                    pitch = d.SwingPitchForward * 1.8f * (1f - EaseInOut(u));
                    break;
            }

            deformer.TwistTarget = twist;
            deformer.PitchTarget = pitch;
            return true;
        }

        /// <summary>След клинка — только на выпаде бэкстаба.</summary>
        private bool RiposteTrail(HandState hand) =>
            Riposting && (hand == riposteHand || hand == riposteOffHand) && riposte.Phase == RipostePhase.Thrust;

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }
    }
}
