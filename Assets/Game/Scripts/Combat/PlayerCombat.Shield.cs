using System.Collections.Generic;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Щит: блок, парирование, апгрейды блока (<see cref="ShieldConfig"/>; ступени — BlockCostUpgrade / ParryWidenUpgrade,
    /// 0 — нет) и короткое нажатие — удар щитом. Щит меча — его вторая рука (<see cref="ItemConfig.Offhand"/>), ступени
    /// берутся у меча:
    /// <list type="bullet">
    /// <item>блок дешевле по выносливости (<see cref="BlockCostMultiplier"/>);</item>
    /// <item>окно парирования шире поровну в обе стороны (<see cref="ShieldConfig.ParryWindowBonus"/>);</item>
    /// <item>кнопка щита: удержание — блок, короткое нажатие (<see cref="ShieldConfig.TapTime"/>) — удар серии щита
    /// (<see cref="ItemConfig.Combo"/>: слева направо, наотмашь, апперкот с подлётом), в воздухе — удар щитом о землю
    /// (<see cref="ItemConfig.Plunge"/>). Удары открываются своими ступенями (у меча — 2).</item>
    /// </list>
    /// Парирование подаётся так: враг ещё начинает удар и встречает щит на полпути (<see cref="EnemyController.TryParry"/>);
    /// фриз-кадры, толчок камеры и <see cref="ParrySucceeded"/> — в момент столкновения (<see cref="OnParryContact"/>).
    /// </summary>
    public sealed partial class PlayerCombat
    {
        private readonly ShieldTap shieldTap = new ShieldTap();

        /// <summary>Цена подъёма блока, ещё не возвращённая: короткое нажатие, ставшее ударом щитом, её возвращает.</summary>
        private float blockStartSpent;

        /// <summary>Сколько атак парировано за игру (щит, блок дробовика; для автотестов).</summary>
        public int ParryCount { get; private set; }

        /// <summary>Коротких нажатий щита, запустивших удар, за игру (для автотестов).</summary>
        public int ShieldTapCount { get; private set; }

        /// <summary>Рука со щитом (null — щита нет).</summary>
        private HandState ShieldHand
        {
            get
            {
                var left = hands[(int)Hand.Left];
                var right = hands[(int)Hand.Right];
                return left?.Item?.Kind == ItemKind.Shield ? left : right?.Item?.Kind == ItemKind.Shield ? right : null;
            }
        }

        /// <summary>Рука, которая блокирует оружием без щита (левый кинжал, <see cref="ItemConfig.Guard"/>); null — нет.</summary>
        private HandState GuardHand
        {
            get
            {
                var left = hands[(int)Hand.Left];
                return left?.Item?.Guard != null && left.Visual != null ? left : null;
            }
        }

        /// <summary>Блок оружием без щита (кинжалы скрещены перед собой).</summary>
        public bool GuardBlocking => Blocking && ShieldHand == null && GuardHand != null;

        /// <summary>Угол блока: щит в руках, блок кинжалами или стрелковое оружие с блоком (null — блокировать нечем).</summary>
        public float? BlockAngle => ShieldHand?.Item.BlockAngle ?? GuardHand?.Item.Guard.Angle ?? GunBlockHand?.Item.Ranged.Block.Angle;

        /// <summary>
        /// Доля урона, которую гасит блок: щит — весь удар, кинжалы — <see cref="GuardConfig.Absorb"/>, стрелковое оружие —
        /// <see cref="GunBlockConfig.Absorb"/>.
        /// </summary>
        public float BlockAbsorb
        {
            get
            {
                if (ShieldHand != null)
                    return 1f;
                if (GuardHand != null)
                    return GuardHand.Item.Guard.Absorb;
                return GunBlockHand != null ? GunBlockHand.Item.Ranged.Block.Absorb : 1f;
            }
        }

        /// <summary>Открыта ли ступень прокачки щита (0 — никогда); ступень — у владельца щита (меча).</summary>
        private bool HasShieldUpgrade(HandState hand, int tier)
        {
            return hand?.Item?.Shield != null && tier > 0 && !string.IsNullOrEmpty(hand.UpgradeOwner) &&
                   session.Upgrades.Has(hand.UpgradeOwner, tier);
        }

        /// <summary>Множитель выносливости на блок: подъём и принятый удар (апгрейд щита или стрелкового оружия).</summary>
        public float BlockCostMultiplier
        {
            get
            {
                var hand = ShieldHand;
                if (hand == null && GuardHand != null)
                    return GuardHand.Item.Guard.BlockCostMultiplier;
                if (hand == null && GunBlockHand != null)
                    return GunCostMultiplier(GunBlockHand.Item);
                return HasShieldUpgrade(hand, hand?.Item?.Shield?.BlockCostUpgrade ?? 0) ? hand.Item.Shield.BlockCostMultiplier : 1f;
            }
        }

        /// <summary>Расширение окна парирования щитом в руках сейчас (0 — без апгрейда или без щита).</summary>
        public float ParryWidenNow => ParryWiden(ShieldHand);

        /// <summary>Расширение окна парирования щитом (доля длины окна, апгрейд щита).</summary>
        private float ParryWiden(HandState hand)
        {
            return HasShieldUpgrade(hand, hand?.Item?.Shield?.ParryWidenUpgrade ?? 0) ? hand.Item.Shield.ParryWindowBonus : 0f;
        }

        // ------------------------------------------------------------------ парирование

        /// <summary>
        /// Блок поставлен: враги в окне парирования (с учётом апгрейда щита) перед блоком — парированы.
        /// Блок стрелковым оружием с апгрейдом <see cref="GunBlockConfig.ParryShotUpgrade"/> в момент столкновения
        /// сразу стреляет (<see cref="GunParryShot"/>, один выстрел на блок).
        /// Удачное парирование выносливость не тратит: цена подъёма блока <paramref name="spent"/> возвращается.
        /// </summary>
        private void TryParry(float spent)
        {
            var shieldHand = ShieldHand;
            var gunHand = shieldHand == null ? GunBlockHand : null;
            // Контрвыстрел после парирования открывается прокачкой (GunBlockConfig.ParryShotUpgrade); до неё блок только парирует.
            var gunShoots = gunHand != null && HasUpgrade(gunHand.Item, gunHand.Item.Ranged.Block.ParryShotUpgrade);
            // Кинжалы: парирование блоком второй руки — сразу рипост (RiposteConfig.Auto), как выстрел дробовика.
            var autoRiposte = shieldHand == null && gunHand == null && GuardHand != null && hands[(int)Hand.Right].Item?.Riposte?.Auto == true;
            var autoQueued = false;
            var angle = BlockAngle;
            if (angle == null)
                return;
            var widen = ParryWiden(shieldHand);
            var count = 0;
            var shotDone = false;
            foreach (var enemy in EnemyController.All)
            {
                if (enemy == null || enemy.Dead || !enemy.Brain.IsInParryWindow(widen))
                    continue;
                var to = enemy.transform.position - transform.position;
                to.y = 0f;
                var reach = (enemy.Brain.Attack?.Range ?? 2f) + 0.8f;
                if (to.magnitude > reach || Vector3.Angle(controller.Forward, to) > angle.Value * 0.5f)
                    continue;
                var parried = enemy;
                System.Action<Vector3> contact = OnParryContact;
                if (autoRiposte)
                    contact = point =>
                    {
                        OnParryContact(point);
                        if (autoQueued)
                            return;
                        autoQueued = true;
                        QueueAutoRiposte(parried);
                    };
                else if (gunShoots)
                    contact = point =>
                    {
                        OnParryContact(point);
                        if (shotDone)
                            return;
                        shotDone = true;
                        GunParryShot(gunHand, parried);
                    };
                if (enemy.TryParry(transform.position, widen, contact))
                    count++;
            }

            // Удары босса и лучи: свои окна парирования (IParryTarget). Дробовик после парирования стреляет вперёд.
            var others = ParryTargets.All;
            for (int i = others.Count - 1; i >= 0; i--)
            {
                var target = others[i];
                if (target == null || !target.InParryWindow(widen))
                    continue;
                var to = target.ParryPoint - transform.position;
                to.y = 0f;
                if (to.magnitude > target.ParryReach || (to.sqrMagnitude > 0.0001f && Vector3.Angle(controller.Forward, to) > angle.Value * 0.5f))
                    continue;
                System.Action<Vector3> contact = OnParryContact;
                if (gunShoots)
                    contact = point =>
                    {
                        OnParryContact(point);
                        if (shotDone)
                            return;
                        shotDone = true;
                        GunParryShot(gunHand, null);
                    };
                if (target.TryParry(transform.position, widen, contact))
                    count++;
            }

            if (count == 0)
                return;
            ParryCount += count;
            session.Stamina.Refund(spent);
            blockStartSpent = 0f;
            // Щит рывком навстречу удару; отдача — в момент столкновения.
            controller.Deformer.Impulse(-0.3f, new Vector2(0f, 1.2f));
        }

        /// <summary>
        /// Оружие парированного врага встретило щит (выстрел, удар щитом): отдача в куб, фриз-кадры, толчок камеры,
        /// событие для звука и VFX.
        /// </summary>
        private void OnParryContact(Vector3 point)
        {
            if (this == null || controller == null)
                return;
            controller.Deformer.SetSquash(-0.2f, -1.2f);
            controller.Deformer.Impulse(-0.5f, new Vector2(0f, -1.8f));
            Shake(combatConfig.ParryShake);
            if (combatConfig.ParryHitStop > 0f)
                StartHitStop(combatConfig.ParryHitStop);
            events.Publish(new ParrySucceeded(point, 1));
            GameAudio.Play("shield.parry");
        }

        // ------------------------------------------------------------------ удар щитом (короткое нажатие)

        /// <summary>
        /// Кнопка щита: удержание — блок (его ставит Update), короткое нажатие — удар щитом: серия щита, в воздухе —
        /// удар о землю (<see cref="PressAttack"/>). Удар начался — цена подъёма блока возвращается.
        /// </summary>
        private void UpdateShieldTap(bool control, float dt)
        {
            var hand = ShieldHand;
            var config = hand?.Item?.Shield;
            // Физически зажата ли кнопка руки щита (без контроля Holding сброшен, а кнопка может быть зажата).
            var held = hand != null && input.Held(hand.Hand == Hand.Left ? GameAction.Secondary : GameAction.Primary);
            if (config == null || !control)
            {
                shieldTap.Reset(held);
                return;
            }

            // В воздухе с открытым ударом щитом блока нет: любое нажатие — сразу удар (о землю или серия).
            if (AirShieldAttack)
            {
                shieldTap.Reset(held);
                if (input.Pressed(hand.Hand == Hand.Left ? GameAction.Secondary : GameAction.Primary) && PressAttack(hand))
                    ShieldTapCount++;
                return;
            }

            if (!shieldTap.Tick(dt, hand.Holding, config.TapTime))
                return;
            if (!PressAttack(hand))
                return;
            ShieldTapCount++;
            if (blockStartSpent > 0f)
            {
                session.Stamina.Refund(blockStartSpent);
                blockStartSpent = 0f;
            }
        }

        // ------------------------------------------------------------------ позы ударов щитом

        /// <summary>
        /// В воздухе, и удар щитом о землю уже открыт прокачкой: кнопка щита не ставит блок, а сразу бьёт.
        /// </summary>
        private bool AirShieldAttack
        {
            get
            {
                var hand = ShieldHand;
                var plungeConfig = hand?.Item?.Plunge;
                return plungeConfig != null && !controller.Grounded && HasUpgrade(hand.Item, plungeConfig.Upgrade);
            }
        }

        /// <summary>Наклон щита в ударах (<see cref="ShieldConfig.AttackTilt"/>): поворот вокруг лица щита, к внешней стороне.</summary>
        private Pose TiltShield(HandState hand, Pose pose)
        {
            var tilt = hand.Item?.Shield?.AttackTilt ?? 0f;
            return Mathf.Abs(tilt) < 0.01f ? pose : new Pose(pose.position, pose.rotation * Quaternion.Euler(0f, 0f, tilt * hand.Side));
        }

        /// <summary>Идёт удар щитом (серия щита или удар щитом о землю).</summary>
        public bool ShieldAttacking => attacking != null && attacking.Item?.Kind == ItemKind.Shield;

        /// <summary>Для автотестов: движение текущего удара и его номер в серии (-1 — особый удар; null — удара нет).</summary>
        public AttackMotion? CurrentMotion => attacking != null ? step?.Motion : null;
        public int CurrentComboIndex => attacking != null ? comboIndex : -1;

        /// <summary>Радиус дуги горизонтального удара щитом: щит проходит снаружи углов куба (полудиагональ 0.71).</summary>
        private const float ShieldSwingRadius = 0.84f;

        /// <summary>
        /// Траектория удара щитом, p = 0..1 — от начала замаха до конца удара. Координаты меша: +Z вперёд, +X вправо;
        /// лицо щита — его +Z (как в позе блока).
        /// </summary>
        private Pose ShieldArcPose(HandState hand, float p) => TiltShield(hand, ShieldArcPoseFlat(hand, p));

        private Pose ShieldArcPoseFlat(HandState hand, float p)
        {
            var s = hand.Side;
            switch (step.Motion)
            {
                case AttackMotion.SlashLeft:
                case AttackMotion.SlashRight:
                {
                    // Горизонтальный удар по дуге перед кубом: щит стоит вертикально лицом наружу и чуть по ходу удара.
                    // SlashLeft — слева направо (щит выходит из-за левого бока), SlashRight — наотмашь справа налево
                    // (на замахе щит заводится через перед к правому боку).
                    var leftToRight = step.Motion == AttackMotion.SlashLeft;
                    var from = leftToRight ? -110f : 105f;
                    var to = leftToRight ? 60f : -95f;
                    var yaw = Mathf.Lerp(from, to, p);
                    var lead = leftToRight ? 30f : -30f;
                    var tilt = Mathf.Sin(step.Tilt * Mathf.Deg2Rad) * (1f - 2f * p);
                    var rad = yaw * Mathf.Deg2Rad;
                    var pos = new Vector3(Mathf.Sin(rad) * ShieldSwingRadius, 0.58f + tilt * 0.25f, Mathf.Cos(rad) * ShieldSwingRadius);
                    return new Pose(pos, Quaternion.Euler(0f, yaw + lead, leftToRight ? -8f : 8f));
                }
                case AttackMotion.Uppercut:
                {
                    // Присед: щит низко перед кубом лицом вперёд; удар — дугой вверх перед кубом, в конце щит лежит
                    // над передом макушки лицом в небо (поза апекса подлёта).
                    var phi = Mathf.Lerp(-55f, 80f, p) * Mathf.Deg2Rad;
                    var pos = new Vector3(0.1f * s, 0.72f + Mathf.Sin(phi) * 0.62f, 0.28f + Mathf.Cos(phi) * 0.62f);
                    return new Pose(pos, Quaternion.Euler(Mathf.Lerp(-5f, -90f, EaseOut(p)), 0f, 0f));
                }
                case AttackMotion.DownSmash when plunge.Active && bodyRolled:
                    // Куб в полёте наклонён на бок со щитом и развёрнут плечом вперёд (UpdateBodyRoll): щит плашмя под ним.
                    return ShieldUnderBodyPose(hand, p);
                case AttackMotion.DownSmash:
                {
                    // Удар щитом о землю: в падении щит под передом куба лицом к земле, в ударе — прижат к земле.
                    var pos = Vector3.Lerp(new Vector3(0.06f * s, 0.22f, 0.62f), new Vector3(0.04f * s, 0.1f, 0.72f), p);
                    return new Pose(pos, Quaternion.Euler(Mathf.Lerp(70f, 88f, p), 0f, 0f));
                }
                default:
                {
                    // Толчок щитом вперёд (из позы блока).
                    var back = new Vector3(0.16f * s, 0.54f, 0.6f);
                    var hit = new Vector3(0.06f * s, 0.6f, 1.05f);
                    return new Pose(Vector3.Lerp(back, hit, p), Quaternion.identity);
                }
            }
        }

        /// <summary>
        /// Оружие во второй руке, пока бьёт щит: поднято и отведено назад у своего бока (клинок вверх), чтобы щит
        /// на дуге не проходил сквозь него.
        /// </summary>
        private static Pose WeaponAsidePose(HandState hand)
        {
            var s = hand.Side;
            return new Pose(new Vector3(0.7f * s, 0.9f, -0.14f), Quaternion.Euler(-15f, 0f, -8f * s));
        }
    }
}
