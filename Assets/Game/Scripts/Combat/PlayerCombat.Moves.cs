using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Особые приёмы оружия поверх серии ударов (меч, дальше — другое оружие), всё из конфига предмета:
    /// <list type="bullet">
    /// <item>закрытые апгрейдом удары серии (<see cref="AttackStepConfig.Upgrade"/>) пропускаются;</item>
    /// <item>заряд удержанием кнопки (<see cref="AttackStepConfig.Charge"/>): удар стоит на конце замаха, пока кнопка зажата;</item>
    /// <item>отложенный добивающий (<see cref="ItemConfig.Finisher"/>): пауза после серии и ещё одно нажатие;</item>
    /// <item>удар в прыжке (<see cref="ItemConfig.Plunge"/>): падение вниз и удар по площади при приземлении;</item>
    /// <item>подскок в начале удара (<see cref="AttackStepConfig.Hop"/>) и окно эффекта (FxFrom/FxTo); нажатие любой рукой
    /// во время удара с подскоком (апперкот щита) — удар в прыжке этой рукой (щитом о землю или мечом).</item>
    /// </list>
    /// </summary>
    public sealed partial class PlayerCombat
    {
        private readonly AttackCharge charge = new AttackCharge();
        private readonly ComboFinisher finisher = new ComboFinisher();
        private readonly PlungeAttack plunge = new PlungeAttack();

        // Текущий удар не из серии (добивающий, удар в прыжке): окно добивающего после него не открывается.
        private bool specialStep;
        private PlungeConfig plungeStepSource;
        private AttackStepConfig plungeStep;

        // Подскок удара ждёт начала удара (конец замаха и заряда): см. UpdateAttack.
        private bool leapPending;

        // Рука, нажавшая атаку во время удара с подскоком, пока куб ещё не взлетел: удар в прыжке этой рукой —
        // как только высота позволит (UpdateAirPlunge). Сбрасывается новым ударом, отменой и приземлением.
        private HandState airPlungeHand;

        /// <summary>Идёт заряд удара (атака стоит на конце замаха).</summary>
        public bool Charging => attacking != null && charge.Active;

        /// <summary>Текущий удар заряжен полностью.</summary>
        public bool ChargedStrike => attacking != null && charge.Full;

        /// <summary>Идёт удар в прыжке (от зависания до конца возврата).</summary>
        public bool Plunging => attacking != null && plunge.Active;

        /// <summary>Счётчики для автотестов: добивающие, удары в прыжке (приземления), полные заряды.</summary>
        public int FinisherCount { get; private set; }

        /// <summary>Сколько раз открылось окно добивающего с подсказкой (вспышка, звук, вибрация) и вспышек окна серии.</summary>
        public int FinisherCueCount { get; private set; }
        public int ComboFlashCount { get; private set; }

        /// <summary>Звук и вибрация (Rumble.json, тот же id) открытого окна добивающего удара.</summary>
        public const string FinisherReadySound = "weapon.finisher_ready";

        /// <summary>Подсказка окна добивающего уже дана в этом окне.</summary>
        private bool finisherCued;
        public int PlungeCount { get; private set; }
        public int ChargeCount { get; private set; }
        public int PerfectChargeCount { get; private set; }

        private bool HasUpgrade(ItemConfig item, int tier)
        {
            return ComboSteps.Unlocked(tier, t => item != null && session.Upgrades.Has(UpgradeId(item), t));
        }

        /// <summary>Кнопка атаки текущей руки зажата (двуручное — любая из двух).</summary>
        private bool AttackHeld => attacking != null &&
                                   (attacking.Holding || (TwoHanded(attacking.Item) && hands[(int)Hand.Left].Holding));

        /// <summary>Индекс удара серии с учётом апгрейдов: закрытые удары пропускаются, -1 — нечем бить.</summary>
        private int UnlockedComboIndex(ItemConfig item, int index)
        {
            var id = UpgradeId(item);
            return ComboSteps.NextUnlocked(item.Combo, index, t => session.Upgrades.Has(id, t));
        }

        /// <summary>Начат любой удар: сброс заряда и удара в прыжке, подскок.</summary>
        private void OnStepStarted(AttackStepConfig next)
        {
            StopChargeSounds();
            StopChargeMotes();
            charge.Reset();
            plunge.Reset();
            specialStep = false;
            slamDone = false;
            // Подскок (апперкот щита) — не сразу, а в момент удара.
            leapPending = next.Hop > 0f;
            // Апперкот: на замахе куб приседает, набирая силу для подлёта.
            if (next.Motion == AttackMotion.Uppercut)
                controller.Deformer.SetSquash(-0.28f, -1.6f);
        }

        /// <summary>
        /// Запомненное во время удара с подскоком нажатие (<see cref="airPlungeHand"/>): удар в прыжке, как только куб
        /// оторвался от земли и поднялся достаточно высоко; приземлились без него — нажатие забыто.
        /// </summary>
        private void UpdateAirPlunge(bool control)
        {
            if (airPlungeHand == null)
                return;
            // Без контроля (колесо оружия, перекат) удар не начинается; запомненное нажатие ждёт или сбрасывается ниже.
            if (!control && !controller.Grounded)
                return;
            if (Plunging || Riposting || airPlungeHand.Item?.Plunge == null)
            {
                airPlungeHand = null;
                return;
            }

            // На земле — забываем (удар не успел начаться до приземления).
            if (controller.Grounded)
            {
                if (!(attacking != null && LeapStep))
                    airPlungeHand = null;
                return;
            }

            var hand = airPlungeHand;
            if (TryStartPlunge(hand))
                airPlungeHand = null;
        }

        /// <summary>
        /// Удар с подскоком: выпад отдаётся полётом (<see cref="PlayerController.Leap"/>) в начале удара, а не рывком по кадрам.
        /// </summary>
        private bool LeapStep => step != null && step.Hop > 0f;

        // Звуки заряда меча: нарастание и луп удержания полного заряда (останавливаются отпусканием и отменой удара).
        private SoundHandle swordChargeSound;
        private SoundHandle swordChargeHoldSound;

        private void StopChargeSounds()
        {
            GameAudio.Stop(swordChargeSound);
            GameAudio.Stop(swordChargeHoldSound);
            swordChargeSound = default;
            swordChargeHoldSound = default;
        }

        /// <summary>Отмена удара (перекат, смена оружия, урон): заряд, добивающий и удар в прыжке сбрасываются.</summary>
        private void ResetMoves()
        {
            StopChargeSounds();
            StopChargeMotes();
            leapPending = false;
            charge.Reset();
            plunge.Reset();
            finisher.Reset();
        }

        /// <summary>След клинка: внутри окна эффекта удара, не во время заряда.</summary>
        private bool TrailEmitting(HandState hand)
        {
            return RiposteTrail(hand) || (StrikesWith(hand) && !charge.Active && step.FxActive(attackTime));
        }

        /// <summary>Урон с учётом заряда.</summary>
        private HitResult WithCharge(HitResult result)
        {
            return charge.Full ? result.WithDamage(result.Damage * charge.DamageMultiplier) : result;
        }

        private float ChargeKnockback => charge.Full ? charge.KnockbackMultiplier : 1f;

        // ------------------------------------------------------------------ фазы удара

        /// <summary>
        /// Вызывается каждый кадр удара до обычного хода времени. true — время удара в этом кадре ведёт приём
        /// (заряд держит удар на конце замаха, удар в прыжке — до приземления), обычный ход пропускается.
        /// </summary>
        private bool UpdateMoves(float dt)
        {
            // Конец окна комбо (фиксации позы): отсюда считается пауза до добивающего.
            var holdEnd = StrikeEnd + step.Hold;
            if (!specialStep && attackTime < holdEnd && attackTime + dt >= holdEnd)
                finisher.ComboWindowClosed(Time.time - (attackTime + dt - holdEnd));

            if (plunge.Active)
                return UpdatePlunge(dt);
            if (charge.Active)
                return UpdateCharge(dt);

            // Удар дошёл до конца замаха, а кнопка всё ещё зажата — копим заряд.
            var strikeStart = step.Windup;
            var chargeConfig = attacking.Item.ChargeFor(step);
            if (chargeConfig != null && charge.Config == null && attackTime <= strikeStart && attackTime + dt >= strikeStart &&
                AttackHeld && HasUpgrade(attacking.Item, chargeConfig.Upgrade))
            {
                attackTime = strikeStart;
                charge.Begin(chargeConfig);
                StopChargeSounds();
                swordChargeSound = GameAudio.Play("sword.charge");
                StopChargeMotes();
                chargeMotes = ParticleFx.Play(ParticleFx.ChargeMotes, ChargeMotesPoint(attacking), palette.Get(attacking.Item.Color));
                return true;
            }

            return false;
        }

        private bool UpdateCharge(float dt)
        {
            var result = charge.Tick(dt, AttackHeld, session.Stamina.TrySpend);
            var flash = charge.Config != null ? charge.Config.Flash : 0f;
            var glow = flash > 0f ? WeaponGlow.ForBlade(attacking.Visual, palette.Get(attacking.Item.Color), combatConfig.HeldWeaponGlow) : null;
            switch (result)
            {
                case ChargeEvent.Charged:
                    // Заряд готов: нарастание сменяется щелчком готовности и лупом удержания до отпускания.
                    StopChargeSounds();
                    GameAudio.Play("sword.charge_ready");
                    swordChargeHoldSound = GameAudio.Play("sword.charge_hold");
                    ChargeCount++;
                    glow?.Flash();
                    if (flash > 0f)
                        ChargeFlashFx(BladeTip(attacking), 0.6f * flash);
                    controller.Deformer.Impulse(-1.6f);
                    return true;
                case ChargeEvent.Released:
                    StopChargeSounds();
                    StopChargeMotes();
                    // Заряженный удар срывается резче: короткий толчок куба вперёд; во вспышку — ещё одна вспышка.
                    if (charge.Full)
                    {
                        controller.Deformer.Impulse(charge.Perfect ? -1.1f : -0.8f, new Vector2(0f, charge.Perfect ? 2f : 1.5f));
                        if (charge.Perfect)
                        {
                            PerfectChargeCount++;
                            glow?.Flash();
                            if (flash > 0f)
                                ChargeFlashFx(BladeTip(attacking), 0.45f * flash);
                        }
                    }

                    return false;
            }

            // Заряд копится: лезвие накаляется, куб мелко дрожит; передержанный заряд остывает вместе с бонусом.
            // Моты стягиваются к клинку (эффект идёт за ним).
            if (chargeMotes != null)
                chargeMotes.transform.position = ChargeMotesPoint(attacking);
            var level = charge.Level;
            // Вибрация удержания: чуть раньше пика и до конца окна идеального отпускания (Rumble.json holds.charge).
            Rumble.HoldCharge(charge.Time, charge.Config.Time, charge.Config.PerfectWindow);
            glow?.Hold(ChargeGlowLevel(charge));
            controller.Deformer.Impulse(Random.Range(-1f, 1f) * 0.35f * level);
            return true;
        }

        /// <summary>Накал оружия при заряде: набор — до <see cref="ChargeRiseGlow"/>, пик и вспышка — добела,
        /// на спаде кривой урона (передержка) остывает до <see cref="ChargeCooledGlow"/>.</summary>
        private static float ChargeGlowLevel(AttackCharge c) =>
            c.Full ? Mathf.Lerp(ChargeCooledGlow, 1f, c.Heat) : c.Level * ChargeRiseGlow;

        /// <summary>Накал к концу набора заряда (на пике вспышка доводит до 1 — добела).</summary>
        private const float ChargeRiseGlow = 0.75f;

        /// <summary>Накал полностью передержанного заряда: у дробовика — тёмно-красный, у меча — цвет клинка с отсветом.</summary>
        private const float ChargeCooledGlow = 0.3f;

        /// <summary>Сбор энергии на заряде (<see cref="ParticleFx.ChargeMotes"/>): гаснет отпусканием, новым ударом, отменой.</summary>
        private ParticleFx chargeMotes;

        private void StopChargeMotes()
        {
            if (chargeMotes != null)
                chargeMotes.Stop();
            chargeMotes = null;
        }

        /// <summary>Середина клинка ближе к острию — туда стягиваются моты заряда.</summary>
        private Vector3 ChargeMotesPoint(HandState hand) =>
            hand.Visual != null ? Vector3.Lerp(hand.Visual.transform.position, BladeTip(hand), 0.65f) : BladeTip(hand);

        /// <summary>Вспышка на пике заряда (Particle System): всегда белая, не в цвет оружия.</summary>
        private void ChargeFlashFx(Vector3 position, float size) =>
            ParticleFx.Play(ParticleFx.ChargeFlash, position, Color.white, size);

        /// <summary>Остриё оружия в мире (для вспышки заряда).</summary>
        private Vector3 BladeTip(HandState hand)
        {
            if (hand.Visual == null)
                return transform.position + Vector3.up * playerConfig.ColliderHeight * 0.5f + controller.Forward * 0.8f;
            var filter = hand.Visual.GetComponentInChildren<MeshFilter>();
            var length = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.max.y : 1f;
            var t = filter != null ? filter.transform : hand.Visual.transform;
            return t.TransformPoint(Vector3.up * length * 0.85f);
        }

        // ------------------------------------------------------------------ добивающий

        /// <summary>Нажатие атаки после паузы в серии: запустить добивающий удар оружия, если окно паузы открыто.</summary>
        private bool TryStartFinisher(HandState hand)
        {
            var item = hand.Item;
            var config = item?.Finisher;
            if (config == null || lastHand != hand || !HasUpgrade(item, config.Upgrade) || !finisher.Ready(config, Time.time))
                return false;
            // Кинжалы: 4-й удар — только после последнего удара серии (3 удара, пауза, 4-й).
            if (config.AfterLastStep && comboIndex != LastUnlockedStep(item))
                return false;
            if (!session.Stamina.TrySpend(config.Step.StaminaCost))
                return false;
            finisher.Reset();
            BeginStep(hand, config.Step, -1);
            specialStep = true;
            FinisherCount++;
            return true;
        }

        /// <summary>
        /// Окно добивающего открылось (пауза после серии дошла до <see cref="FinisherConfig.DelayMin"/>): у оружия со
        /// светящимся клинком (<see cref="ItemConfig.Glow"/>) — вспышка, гаснущая к концу окна, звук и вибрация.
        /// </summary>
        private void UpdateFinisherCue()
        {
            var item = lastHand?.Item;
            var config = item?.Finisher;
            var ready = config != null && item.Glow != null && !specialStep && HasUpgrade(item, config.Upgrade) &&
                        finisher.Ready(config, Time.time) && (!config.AfterLastStep || comboIndex == LastUnlockedStep(item));
            if (!ready)
            {
                finisherCued = false;
                return;
            }

            if (finisherCued)
                return;
            finisherCued = true;
            FinisherCueCount++;
            FlashBlades(true);
            GameAudio.Play(FinisherReadySound);
        }

        /// <summary>
        /// Вспышка светящихся клинков в руках: окно серии (<see cref="ItemGlowConfig.ComboFlash"/>) или окно добивающего
        /// (<see cref="ItemGlowConfig.FinisherFlash"/>, гаснет к концу окна).
        /// </summary>
        private void FlashBlades(bool finisherWindow)
        {
            var flashed = false;
            foreach (var hand in hands)
            {
                var held = hand.Hand == Hand.Right ? session.Inventory.Active?.Config : hand.Item;
                var glow = held?.Glow;
                if (glow == null || hand.Visual == null || !hand.Visual.TryGetComponent<ItemVisual>(out var visual))
                    continue;
                var window = lastHand?.Item?.Finisher;
                if (finisherWindow)
                    visual.Flash(glow.FinisherFlash, window != null ? Mathf.Max(0.1f, window.DelayMax - window.DelayMin) : 0.5f);
                else
                    visual.Flash(glow.ComboFlash, glow.ComboFlashFade);
                flashed = true;
            }

            if (flashed && !finisherWindow)
                ComboFlashCount++;
        }

        /// <summary>Индекс последнего открытого удара серии (-1 — нет).</summary>
        private int LastUnlockedStep(ItemConfig item)
        {
            for (int i = item.Combo.Count - 1; i >= 0; i--)
                if (HasUpgrade(item, item.Combo[i].Upgrade))
                    return i;
            return -1;
        }

        // ------------------------------------------------------------------ удар в прыжке

        /// <summary>
        /// Удар в прыжке рукой <paramref name="hand"/> ждёт вершины прыжка (<see cref="PlungeConfig.WaitApex"/>): куб уже
        /// в окне (не ниже MinHeight), но ещё летит вверх. Нажатие тогда запоминается (<see cref="airPlungeHand"/>).
        /// </summary>
        private bool PlungeWaits(HandState hand)
        {
            var item = hand?.Item;
            var config = item?.Plunge;
            if (config == null || controller.InJumpWindup || !HasUpgrade(item, config.Upgrade))
                return false;
            return PlungeAttack.Check(config, controller.Grounded, HeightAboveGround(), controller.VerticalVelocity) == PlungeStart.Wait;
        }

        /// <summary>Нажатие атаки в воздухе: удар в прыжке, если он есть у оружия, прыжок прошёл вершину и до земли достаточно высоко.</summary>
        private bool TryStartPlunge(HandState hand)
        {
            var item = hand.Item;
            var config = item?.Plunge;
            if (config == null || controller.Grounded || controller.InJumpWindup || !HasUpgrade(item, config.Upgrade))
                return false;
            if (PlungeAttack.Check(config, controller.Grounded, HeightAboveGround(), controller.VerticalVelocity) != PlungeStart.Now)
                return false;
            if (!session.Stamina.TrySpend(config.StaminaCost))
                return false;
            if (plungeStepSource != config)
            {
                plungeStep = config.ToStep();
                plungeStepSource = config;
            }

            BeginStep(hand, plungeStep, -1);
            specialStep = true;
            finisher.Reset();
            plunge.Start(config);
            // Полёт не прерывается: прыжок идёт своим ходом (см. MoveMultiplier), удар — при приземлении.
            return true;
        }

        /// <summary>Толщина щита под кубом: на столько визуал поднят сверх нижнего угла наклонённого куба, бл.</summary>
        private const float BodyRollShield = 0.1f;

        private bool bodyRolled;

        /// <summary>Поворот куба ударом в прыжке сейчас (поворот вокруг центра куба; без поворота — identity).</summary>
        private Quaternion bodyRollRotation = Quaternion.identity;

        /// <summary>
        /// Поворот куба в ударе в прыжке: за RollTime бок с оружием наклоняется вниз (<see cref="PlungeConfig.BodyRoll"/>)
        /// и это плечо выходит вперёд (<see cref="PlungeConfig.BodyYaw"/>); куб падает на оружие (щит плашмя под ним).
        /// После фиксации позы за возврат встаёт.
        /// </summary>
        private void UpdateBodyRoll()
        {
            var config = plunge.Active && attacking != null ? plunge.Config : null;
            if (config == null || (Mathf.Abs(config.BodyRoll) < 0.01f && Mathf.Abs(config.BodyYaw) < 0.01f))
            {
                if (bodyRolled)
                    controller.SetAttackRotation(Quaternion.identity, 0f);
                bodyRolled = false;
                bodyRollRotation = Quaternion.identity;
                return;
            }

            float k;
            if (plunge.Phase != PlungePhase.Landed)
                k = EaseInOut(Mathf.Clamp01(plunge.Time / Mathf.Max(0.0001f, config.RollTime)));
            else
                k = 1f - EaseInOut(Mathf.Clamp01((attackTime - StrikeEnd - step.Hold) / Mathf.Max(0.0001f, step.Recovery)));
            var side = attacking.Side;
            var roll = -side * config.BodyRoll * k;
            var yaw = -side * config.BodyYaw * k;
            bodyRollRotation = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(roll, Vector3.forward);
            // Нижний угол наклонённого куба опускается ниже обычного низа; под ним ещё щит.
            var r = roll * Mathf.Deg2Rad;
            var dip = 0.5f * (Mathf.Abs(Mathf.Cos(r)) + Mathf.Abs(Mathf.Sin(r))) - 0.5f;
            controller.SetAttackRotation(bodyRollRotation, dip + BodyRollShield * k);
            bodyRolled = true;
        }

        /// <summary>
        /// Поза щита в ударе в прыжке с поворотом куба: щит плашмя под кубом лицом к земле (в мире), чуть к своему боку.
        /// Поворот куба вычитается, поэтому щит лежит ровно при любом наклоне. Координаты меша, как у остальных поз.
        /// </summary>
        private Pose ShieldUnderBodyPose(HandState hand, float p)
        {
            var inv = Quaternion.Inverse(bodyRollRotation);
            var center = new Vector3(0f, 0.5f, 0f);
            var r = bodyRollRotation.eulerAngles.z * Mathf.Deg2Rad;
            var half = 0.5f * (Mathf.Abs(Mathf.Cos(r)) + Mathf.Abs(Mathf.Sin(r)));
            // В падении щит под кубом, в ударе — прижат плотнее.
            var below = Mathf.Lerp(half + 0.06f, half + 0.02f, p);
            var world = new Vector3(0.12f * hand.Side, -below, 0.08f);
            return new Pose(center + inv * world, inv * Quaternion.Euler(90f, 0f, 0f));
        }

        private float HeightAboveGround()
        {
            var mask = ~((1 << gameObject.layer) | (1 << Debris.Layer));
            var origin = transform.position + Vector3.up * 0.05f;
            return Physics.Raycast(origin, Vector3.down, out var hit, 50f, mask, QueryTriggerInteraction.Ignore)
                ? hit.distance - 0.05f
                : float.MaxValue;
        }

        /// <summary>
        /// Время удара в прыжке: замах — меч поднимается над головой и так летит до земли;
        /// приземление — удар по площади и быстрый взмах вниз, дальше обычные фиксация и возврат.
        /// </summary>
        private bool UpdatePlunge(float dt)
        {
            if (plunge.Phase == PlungePhase.Landed)
                return false;
            var landed = plunge.Tick(dt, controller.Grounded);
            if (landed)
            {
                attackTime = step.Windup + step.Strike * 0.4f;
                PlungeImpact();
                return true;
            }

            attackTime = Mathf.Min(attackTime + dt, step.Windup);
            return true;
        }

        /// <summary>Приземление удара в прыжке: урон всем вокруг точки приземления и отбрасывание от неё.</summary>
        private void PlungeImpact()
        {
            PlungeCount++;
            var config = plunge.Config;
            // Удар приходится туда, куда опускается клинок: на землю под концом оружия, а не под куб.
            var origin = PlungePoint(attacking);
            var hits = GroundImpact(origin, config.Radius, config.Knockback, step, step.Poise);

            // Удар о землю: куб сплющивается, волна по земле, толчок камеры вниз, фриз-кадры при попадании.
            controller.Deformer.SetSquash(-0.45f, -3f);
            controller.Deformer.Impulse(-1.5f);
            GameAudio.Play("player.land_heavy");
            GroundImpactFeedback(origin, config.Radius, config.Knockback, hits, 2f);
        }

        // ------------------------------------------------------------------ удар о землю (удар серии)

        // Шаг для расчёта урона по площади: свой множитель урона; цвет и заряд — как у удара.
        private readonly AttackStepConfig slamStep = new AttackStepConfig();
        private bool slamDone;

        /// <summary>Счётчик для автотестов: удары о землю ударов серии.</summary>
        public int SlamCount { get; private set; }

        /// <summary>
        /// Удар серии с ударом о землю (<see cref="AttackStepConfig.Slam"/>): кадр, в котором клинок касается земли
        /// (доля At фазы удара), — урон по площади и волна, как у удара в прыжке.
        /// </summary>
        private void UpdateSlam(float previousTime)
        {
            var config = step.Slam;
            if (config == null || slamDone)
                return;
            var strikeStart = step.Duration * step.ActiveFrom;
            var at = strikeStart + (StrikeEnd - strikeStart) * config.At;
            if (attackTime < at - 1e-4f || previousTime > at + 1e-4f)
                return;
            slamDone = true;
            SlamImpact(config);
        }

        private void SlamImpact(GroundSlamConfig config)
        {
            SlamCount++;
            slamStep.DamageMultiplier = config.DamageMultiplier;
            slamStep.Poise = config.Poise;
            var origin = PlungePoint(attacking);
            var knockback = config.Knockback * ChargeKnockback;
            var hits = GroundImpact(origin, config.Radius, knockback, slamStep, config.Poise, true);
            controller.Deformer.Impulse(-1.2f);
            GameAudio.Play("player.land_heavy");
            GroundImpactFeedback(origin, config.Radius, knockback, hits, 1.2f);
        }

        /// <summary>
        /// Удар по земле вокруг <paramref name="origin"/>: урон всем в радиусе на той же высоте (кто уже получил урон
        /// этим ударом — пропускается), отбрасывание от точки удара. Возвращает число попаданий.
        /// </summary>
        private int GroundImpact(Vector3 origin, float radius, float knockback, AttackStepConfig damageStep, float poise,
            bool charged = false)
        {
            var weapon = attacking.Item;
            var color = palette.Get(weapon.Color);
            var center = origin + Vector3.up * playerConfig.ColliderHeight * 0.5f;
            var count = Physics.OverlapSphereNonAlloc(center, radius + 0.5f, overlap, ~(1 << gameObject.layer),
                QueryTriggerInteraction.Collide);
            var hits = 0;
            for (int i = 0; i < count; i++)
            {
                var target = overlap[i].GetComponentInParent<IHittable>();
                if (target == null || hitThisSwing.Contains(target))
                    continue;
                var to = overlap[i].ClosestPoint(center) - center;
                // Только те, кто стоит рядом по высоте: удар идёт по земле.
                if (Mathf.Abs(to.y) > 1.2f)
                    continue;
                // Не сквозь стены: волна от точки удара до цели.
                if (!MeleeLine.Reaches(origin, playerConfig.ColliderHeight, overlap[i].bounds, MeleeLine.WorldMask(gameObject.layer)))
                    continue;
                to.y = 0f;
                if (to.magnitude > radius)
                    continue;

                hitThisSwing.Add(target);
                var away = target.HitPoint - origin;
                away.y = 0f;
                var direction = away.sqrMagnitude > 0.0001f ? away.normalized : controller.Forward;
                if (HitGate.Deflects(target, weapon.Id, direction, color))
                    continue;
                var raw = rules.Calculate(weapon, damageStep, target.ColorId);
                var result = StatusDamage.Scale(session.PlayerStatus, target, Upgraded(charged ? WithCharge(raw) : raw, UpgradeId(weapon)));
                target.ReceiveHit(new HitInfo
                {
                    Damage = result.Damage,
                    ColorBonus = result.ColorBonus,
                    WeaponColor = color,
                    Direction = direction,
                    Point = target.HitPoint,
                    Knockback = knockback,
                    WeaponId = weapon.Id,
                    Reaction = weapon.HitReaction,
                    Poise = Poise.HitAmount(combatConfig.Poise, weapon, poise)
                });
                if (HitGate.ShowsDamage(target))
                {
                    events.Publish(new DamageDealt(target.HitPoint, result.Damage, result.Effect, color));
                    GameAudio.Hit(weapon, result.Effect, target.HitPoint);
                }

                hits++;
            }

            return hits;
        }

        /// <summary>Волна по земле цвета оружия, толчок камеры вниз и фриз-кадры при попадании.</summary>
        private void GroundImpactFeedback(Vector3 origin, float radius, float knockback, int hits, float shake)
        {
            var color = palette.Get(attacking.Item.Color);
            ParticleFx.Play(ParticleFx.GroundSlam, origin, Quaternion.LookRotation(controller.Forward),
                Color.Lerp(color, Color.white, 0.3f), radius);
            // Пыль от удара о землю (добивающий рубящий, удар в прыжке).
            ParticleFx.Play(ParticleFx.LandDust, origin, Color.white);
            if (impulse != null && combatConfig.HitShake > 0f)
                impulse.GenerateImpulseWithVelocity((Vector3.down + controller.Forward * 0.3f) * (combatConfig.HitShake * shake));
            if (hits > 0 && combatConfig.HitStop > 0f)
                StartHitStop(combatConfig.HitStop * Mathf.Max(1f, knockback * 0.6f));
        }

        /// <summary>
        /// Точка удара в прыжке: земля под концом опущенного клинка перед кубом. Если впереди стена — у стены;
        /// если под концом клинка нет земли (край обрыва) — под кубом.
        /// </summary>
        private Vector3 PlungePoint(HandState hand)
        {
            var origin = transform.position;
            // Щит бьёт о землю под самим кубом: волна расходится во все стороны.
            if (hand.Item?.Kind == ItemKind.Shield)
                return origin;
            var forward = controller.Forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
                return origin;
            forward.Normalize();
            var reach = 0.5f;
            var filter = hand.Visual != null ? hand.Visual.GetComponentInChildren<MeshFilter>() : null;
            if (filter != null && filter.sharedMesh != null)
                reach += filter.sharedMesh.bounds.max.y * filter.transform.lossyScale.y * 0.85f;

            var mask = ~((1 << gameObject.layer) | (1 << Debris.Layer));
            var chest = origin + Vector3.up * playerConfig.ColliderHeight * 0.5f;
            if (Physics.Raycast(chest, forward, out var wall, reach, mask, QueryTriggerInteraction.Ignore))
                reach = Mathf.Max(0f, wall.distance - 0.1f);
            var above = chest + forward * reach;
            return Physics.Raycast(above, Vector3.down, out var ground, playerConfig.ColliderHeight * 0.5f + 1.5f, mask,
                QueryTriggerInteraction.Ignore)
                ? ground.point
                : origin;
        }
    }
}
