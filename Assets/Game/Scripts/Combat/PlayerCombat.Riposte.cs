using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Бэкстаб после парирования (<see cref="RiposteConfig"/>, у меча — Items.json <c>sword.riposte</c>): враг ошеломлён
    /// парированием, удар оружием рядом с ним — игрок подтягивается к врагу, замахивается, как на уколе (3-й удар меча),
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
        private Vector3 riposteMoved;
        private Vector3 riposteForward;
        private Pose riposteSwordFrom;
        private Pose riposteShieldFrom;

        /// <summary>Идёт бэкстаб.</summary>
        public bool Riposting => riposte.Active;

        /// <summary>Фаза бэкстаба (None — не идёт).</summary>
        public RipostePhase RipostePhase => riposte.Phase;

        /// <summary>Враг текущего бэкстаба (null — не идёт).</summary>
        public EnemyController RiposteTarget => Riposting ? riposteTarget : null;

        /// <summary>Бэкстабов за игру и урон последнего (для автотестов).</summary>
        public int RiposteCount { get; private set; }
        public float LastRiposteDamage { get; private set; }

        /// <summary>
        /// Нажата атака: рядом перед игроком враг, ошеломлённый парированием, — начать бэкстаб. Только на земле и оружием
        /// с <see cref="ItemConfig.Riposte"/> (с открытым апгрейдом, если он нужен).
        /// </summary>
        private bool TryStartRiposte(HandState hand)
        {
            var weapon = hand?.Item;
            var config = weapon?.Riposte;
            if (config == null || Riposting || attacking != null || Bashing || !controller.Grounded || !HasUpgrade(weapon, config.Upgrade))
                return false;
            var target = FindRiposteTarget(config);
            if (target == null || !target.BeginRiposte(config.AfterPoiseBreak))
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
            riposteMoved = Vector3.zero;
            riposteSwordFrom = hand.Current;
            var shield = ShieldHand;
            riposteShieldFrom = shield != null ? shield.Current : default;
            riposte.Start(config);
            RiposteCount++;
            Blocking = false;
            session.Stamina.Blocking = false;
            controller.Deformer.Impulse(-0.6f, new Vector2(0f, 0.8f));
            return true;
        }

        /// <summary>
        /// Ближайший враг, которого можно взять бэкстабом: в радиусе, в секторе перед игроком (вплотную — любой) и спиной к нему —
        /// игрок в секторе <see cref="RiposteConfig.BehindAngle"/> за спиной врага.
        /// </summary>
        private EnemyController FindRiposteTarget(RiposteConfig config)
        {
            EnemyController best = null;
            var bestDistance = float.MaxValue;
            foreach (var enemy in EnemyController.All)
            {
                if (enemy == null || !enemy.CanBeRiposted(config.AfterPoiseBreak))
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
                // Только удар в спину: игрок в узком секторе за спиной врага.
                var facing = enemy.Facing;
                if (!RiposteRules.IsBehind(facing.x, facing.z, -to.x, -to.z, config.BehindAngle))
                    continue;
                if (distance < bestDistance)
                {
                    best = enemy;
                    bestDistance = distance;
                }
            }

            return best;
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
            var result = StatusDamage.Scale(session.PlayerStatus, target, RiposteTimeline.Damage(rules, weapon, config, target.ColorId));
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
            controller.Deformer.Impulse(-1.2f, new Vector2(0f, 2.5f));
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
            riposteWeapon = null;
        }

        /// <summary>Подтяжка к врагу за кадр (только в фазе <see cref="RipostePhase.Align"/>), добавляется к выпаду.</summary>
        private Vector3 ConsumeRiposteMove()
        {
            if (!Riposting)
                return Vector3.zero;
            var k = riposte.Phase == RipostePhase.Align ? EaseOut(riposte.PhaseProgress) : 1f;
            var target = Flat(riposteSpot - riposteFrom) * k;
            var delta = target - riposteMoved;
            riposteMoved = target;
            return delta;
        }

        /// <summary>Поза руки на бэкстабе: меч — укол во врага и обратно, щит — наготове и толчок вперёд.</summary>
        private bool TryRipostePose(HandState hand, out Pose pose)
        {
            pose = default;
            if (!Riposting)
                return false;
            if (hand == riposteHand)
            {
                pose = RiposteSwordPose(hand);
                return true;
            }

            if (hand.Item?.Kind == ItemKind.Shield)
            {
                pose = RiposteShieldPose(hand);
                return true;
            }

            return false;
        }

        private Pose RiposteSwordPose(HandState hand)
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
                    var pose = AroundBody(riposteSwordFrom, ThrustPose(s, -0.12f, 0f), k);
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
            var back = new Pose(new Vector3(0.42f * s, 0.58f, 0.36f), Quaternion.Euler(0f, 12f * s, 0f));
            var hit = new Pose(new Vector3(0.08f * s, 0.62f, 1.1f), Quaternion.identity);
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
                    // Под конец — щит подтягивается для толчка.
                    return Blend(guard, back, EaseInOut(Mathf.Clamp01((u - 0.55f) / 0.45f)));
                case RipostePhase.Shove:
                    return Blend(back, hit, EaseOutCubic(u));
                default:
                    return AroundBody(hit, RestPose(hand), EaseInOut(u));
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
                    twist = -s * d.AttackTwist * 0.6f;
                    pitch = d.SwingPitchForward * 1.3f;
                    break;
                case RipostePhase.Shove:
                    twist = Mathf.Lerp(-s * d.AttackTwist * 0.6f, s * d.AttackTwist * 0.5f, EaseOut(u));
                    pitch = d.SwingPitchForward;
                    break;
                default:
                    twist = s * d.AttackTwist * 0.5f * (1f - EaseInOut(u));
                    pitch = d.SwingPitchForward * (1f - EaseInOut(u));
                    break;
            }

            deformer.TwistTarget = twist;
            deformer.PitchTarget = pitch;
            return true;
        }

        /// <summary>След клинка — только на выпаде бэкстаба.</summary>
        private bool RiposteTrail(HandState hand) => Riposting && hand == riposteHand && riposte.Phase == RipostePhase.Thrust;

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }
    }
}
