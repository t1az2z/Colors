using System;
using ColorsAction.Configs;

namespace ColorsAction.Combat
{
    /// <summary>Состояние босса (<see cref="BossBrain"/>).</summary>
    public enum BossState
    {
        /// <summary>Лежит грудой камней, ждёт игрока.</summary>
        Dormant,

        /// <summary>Медленно поднимается: начинается тема босса, появляется полоса здоровья. Урон получает, но в стан не уходит.</summary>
        Waking,

        /// <summary>Пауза после атаки: окно для удара или лечения. Босс стоит и к игроку не поворачивается.</summary>
        Rest,

        /// <summary>Идёт к игроку, чтобы ударить кулаками.</summary>
        Approach,

        /// <summary>Комбо 1: удары руками сверху по очереди, не блокируются.</summary>
        Slam,

        /// <summary>Комбо 2: удары кулаками, блокируются и парируются.</summary>
        Punch,

        /// <summary>Прыжок: сжатие, полёт, приземление с ударом по области.</summary>
        JumpCrouch,
        JumpAir,
        JumpLand,

        /// <summary>Шкала выносливости стадии 1 заполнилась: босс осел, получает увеличенный урон.</summary>
        Stunned,

        /// <summary>Рука развалилась: босс вздрогнул.</summary>
        HandBreak,

        /// <summary>Обе руки сломаны: каменная оболочка разваливается, внутри — зелёный ромб. Неуязвим.</summary>
        Transform,

        /// <summary>Стадия 2: ромб поднимается в воздух.</summary>
        CrystalRise,

        /// <summary>Медленно крутится — окно для атаки.</summary>
        CrystalWindow,

        /// <summary>Раскручивается, вокруг появляются осколки.</summary>
        CrystalSpinUp,

        /// <summary>Стреляет лучами.</summary>
        CrystalVolley,

        /// <summary>Замедляется после залпа.</summary>
        CrystalSpinDown,

        /// <summary>Атака «спираль»: опускается низко над землёй и ложится на бок.</summary>
        CrystalSpiralDown,

        /// <summary>Лежит на боку, медленно вращается и стреляет зелёными снарядами с концов (крестом). Меч достаёт.</summary>
        CrystalSpiral,

        /// <summary>Встаёт и поднимается обратно в воздух.</summary>
        CrystalSpiralUp,

        /// <summary>Шкала заполнилась: падает на землю…</summary>
        CrystalFall,

        /// <summary>…и лежит на боку: можно бить и мечом, урон увеличен.</summary>
        CrystalFallen,

        /// <summary>Поднимается обратно в воздух.</summary>
        CrystalRecover,

        /// <summary>Игрок убежал: босс возвращается на место (ведёт адаптер), потом ложится с полным здоровьем.</summary>
        Returning,

        /// <summary>Ромб разбит: трясётся перед взрывом.</summary>
        Dying,

        Dead
    }

    /// <summary>Фаза удара серии.</summary>
    public enum BossStepPhase
    {
        None,
        Windup,
        Strike,
        Hold,

        /// <summary>Удар кулаком поглощён парированием: босс собирается перед следующим ударом.</summary>
        Deflected
    }

    /// <summary>Атака босса.</summary>
    public enum BossAttack
    {
        None,
        Slam,
        Punch,
        Jump,

        /// <summary>Стадия 2: залп лучей с раскруткой.</summary>
        Volley,

        /// <summary>Стадия 2: ромб лежит на боку и выпускает спираль снарядов.</summary>
        Spiral
    }

    /// <summary>Что босс хочет сделать в этом кадре: адаптер двигает и поворачивает тело.</summary>
    public readonly struct BossIntent
    {
        /// <summary>Скорость к игроку, м/с.</summary>
        public readonly float MoveSpeed;

        /// <summary>Поворачиваться к игроку.</summary>
        public readonly bool FacePlayer;

        public BossIntent(float moveSpeed, bool facePlayer)
        {
            MoveSpeed = moveSpeed;
            FacePlayer = facePlayer;
        }
    }

    /// <summary>
    /// Поведение босса без движка (GDD, раздел 11, «Chroma A»). Стадия 1: серое тело почти не ранится, у каждой руки
    /// своё здоровье (по <see cref="BossConfig.HandShare"/> от общего); три атаки — серия ударов сверху (не блокируется),
    /// серия ударов кулаками (блокируется и парируется) и прыжок, если игрок дальше <see cref="BossJumpConfig.MinDistance"/>;
    /// после каждой атаки пауза. Шкала выносливости заполнилась — стан с увеличенным уроном. Обе руки сломаны — стадия 2:
    /// ромб в воздухе по циклу «окно → раскрутка → залп лучей → замедление»; отражённые лучи бьют и копят шкалу,
    /// полная — ромб падает на бок. Общая полоса здоровья — тело + руки (<see cref="Health"/>).
    /// Позиции, попадания и вид — у адаптера (BossController); здесь только время, решения и здоровье.
    /// </summary>
    public sealed class BossBrain
    {
        private readonly Random random;
        private readonly PoiseConfig poiseConfig;
        private readonly float[] hands = new float[2];
        private float body;
        private float stateDuration;
        private BossAttack lastAttack;
        private int handCursor;
        private int volleyFired;
        private float volleyClock;
        private BossAttack lastCrystalAttack;
        private int spiralFired;

        public BossConfig Config { get; }

        /// <summary>Игрок ближе — спящий босс поднимается. По умолчанию <see cref="BossConfig.WakeRadius"/>; карта задаёт свой.</summary>
        public float WakeRadius { get; set; }

        public BossState State { get; private set; } = BossState.Dormant;

        /// <summary>Время в текущем состоянии.</summary>
        public float StateTime { get; private set; }

        /// <summary>Длина текущего состояния (0 — без срока: ждёт события или игрока).</summary>
        public float StateDuration => stateDuration;

        /// <summary>Прогресс состояния 0..1 (у состояний без срока — 0).</summary>
        public float StateProgress => stateDuration > 0f ? Math.Min(1f, StateTime / stateDuration) : 0f;

        /// <summary>Стадия боя: 1 — камень и руки, 2 — ромб.</summary>
        public int Phase { get; private set; } = 1;

        /// <summary>Шкала выносливости текущей стадии.</summary>
        public Poise Poise { get; private set; }

        // ------------------------------------------------------------------ здоровье

        /// <summary>Здоровье на весь бой (тело + живые руки) и его максимум — для полосы внизу экрана.</summary>
        public float Health => body + Math.Max(0f, hands[0]) + Math.Max(0f, hands[1]);
        public float MaxHealth => Config.BodyHealth + 2f * Config.HandHealth;
        public float HealthFraction => MaxHealth > 0f ? Health / MaxHealth : 0f;

        /// <summary>Здоровье тела (оно же ромба во второй стадии).</summary>
        public float BodyHealth => body;

        /// <summary>Здоровье руки 0 — левая, 1 — правая.</summary>
        public float HandHealth(int hand) => Math.Max(0f, hands[hand]);
        public float HandFraction(int hand) => Config.HandHealth > 0f ? HandHealth(hand) / Config.HandHealth : 0f;
        public bool HandAlive(int hand) => hands[hand] > 0f;
        public int HandsAlive => (HandAlive(0) ? 1 : 0) + (HandAlive(1) ? 1 : 0);

        // ------------------------------------------------------------------ атака

        /// <summary>Текущая атака (None — не атакует) и её удар: номер, рука (0 — левая, 1 — правая), фаза, время в фазе.</summary>
        public BossAttack Attack { get; private set; }
        public int StepIndex { get; private set; }
        public int StepHand { get; private set; }
        public BossStepPhase StepPhase { get; private set; }
        public float StepTime { get; private set; }

        /// <summary>Длина текущей фазы удара.</summary>
        public float StepDuration
        {
            get
            {
                switch (StepPhase)
                {
                    case BossStepPhase.Windup: return Windup(Attack);
                    case BossStepPhase.Strike: return Attack == BossAttack.Punch ? Config.Punch.Strike : Config.Slam.Strike;
                    case BossStepPhase.Hold: return Attack == BossAttack.Punch ? Config.Punch.Hold : Config.Slam.Hold;
                    case BossStepPhase.Deflected: return Config.DeflectDuration;
                    default: return 0f;
                }
            }
        }

        public float StepProgress => StepDuration > 0f ? Math.Min(1f, StepTime / StepDuration) : 0f;

        /// <summary>Над боссом горит знак неблокируемой атаки: всё комбо ударов сверху и прыжок до приземления.</summary>
        public bool UnblockableTelegraph => State == BossState.Slam || State == BossState.JumpCrouch || State == BossState.JumpAir ||
                                            (State == BossState.JumpLand && JumpsLeft > 0);

        /// <summary>Сколько прыжков серии ещё впереди после текущего.</summary>
        public int JumpsLeft => Attack == BossAttack.Jump ? Math.Max(0, Math.Max(1, Config.Jump.Count) - 1 - StepIndex) : 0;

        /// <summary>Босс в стане: стадия 1 — шкала заполнена, стадия 2 — ромб лежит на земле.</summary>
        public bool Stunned => State == BossState.Stunned || State == BossState.CrystalFallen;

        /// <summary>Бой идёт (босс проснулся и ещё жив): полоса здоровья видна, звучит тема босса.</summary>
        public bool Fighting => State != BossState.Dormant && State != BossState.Dead && State != BossState.Returning;

        /// <summary>Ромб в воздухе: мечом с земли его не достать.</summary>
        public bool CrystalAirborne => Phase == 2 && State != BossState.Transform && State != BossState.CrystalFallen &&
                                      !(State == BossState.CrystalFall && StateProgress >= 1f) && State != BossState.Dying &&
                                      State != BossState.Dead && State != BossState.CrystalSpiral;

        /// <summary>Ромб в атаке «спираль» (спуск, сама спираль, подъём).</summary>
        public bool InSpiral => State == BossState.CrystalSpiralDown || State == BossState.CrystalSpiral || State == BossState.CrystalSpiralUp;

        /// <summary>Скорость вращения ромба сейчас, градусы в секунду.</summary>
        public float SpinSpeed
        {
            get
            {
                var c = Config.Crystal;
                switch (State)
                {
                    case BossState.CrystalSpinUp: return Lerp(c.SlowSpin, c.FastSpin, StateProgress);
                    case BossState.CrystalVolley: return c.FastSpin;
                    case BossState.CrystalSpinDown: return Lerp(c.FastSpin, c.SlowSpin, StateProgress);
                    case BossState.CrystalSpiralDown: return Lerp(c.SlowSpin, c.Spiral.Spin, StateProgress);
                    case BossState.CrystalSpiral: return SpiralSpin(StateTime);
                    case BossState.CrystalSpiralUp: return Lerp(SpiralSpin(c.Spiral.Duration), c.SlowSpin, StateProgress);
                    case BossState.CrystalWindow:
                    case BossState.CrystalRise:
                    case BossState.CrystalRecover: return c.SlowSpin;
                    case BossState.Dying: return c.FastSpin * 0.5f;
                    default: return 0f;
                }
            }
        }

        /// <summary>Сколько лучей уже выпущено в текущем залпе.</summary>
        public int VolleyFired => volleyFired;

        /// <summary>Сколько залпов (все концы разом) уже выпущено в текущей спирали.</summary>
        public int SpiralFired => spiralFired;

        /// <summary>
        /// Скорость вращения лежащего ромба через <paramref name="time"/> секунд спирали, градусы в секунду (со знаком):
        /// на доле <see cref="BossSpiralConfig.ReverseAt"/> направление меняется, вокруг смены — плавное замедление до нуля.
        /// </summary>
        public float SpiralSpin(float time)
        {
            var s = Config.Crystal.Spiral;
            if (s.ReverseAt <= 0f || s.ReverseAt >= 1f)
                return s.Spin;
            var at = s.ReverseAt * s.Duration;
            var blend = s.ReverseBlend > 0f ? Clamp01(Math.Abs(time - at) / s.ReverseBlend) : 1f;
            return s.Spin * blend * (time < at ? 1f : -1f);
        }

        // ------------------------------------------------------------------ урон: множители для цифр урона

        /// <summary>Множитель урона по руке (стан — увеличенный).</summary>
        public float HandDamageMultiplier => State == BossState.Stunned ? Config.StunDamageMultiplier : 1f;

        /// <summary>Множитель урона по телу: в стадии 1 броня (в стане слабее и с увеличенным уроном), в стадии 2 — по упавшему ромбу больше.</summary>
        public float BodyDamageMultiplier
        {
            get
            {
                if (Phase == 1 && Config.Phase1BodyDamage > 0f)
                    return 1f; // урон фиксированный (Phase1BodyDamage), адаптер подменяет цифру — множитель не нужен
                if (Phase == 1)
                    return State == BossState.Stunned ? Config.StunnedBodyArmor * Config.StunDamageMultiplier : Config.BodyArmor;
                return State == BossState.CrystalFallen ? Config.StunDamageMultiplier : 1f;
            }
        }

        /// <summary>Урон проходит: босс не спит (подъём — уже можно бить) и не превращается/не умирает.</summary>
        public bool Vulnerable => State != BossState.Dormant && State != BossState.Transform &&
                                  State != BossState.Returning && State != BossState.Dying && State != BossState.Dead;

        // ------------------------------------------------------------------ события

        public event Action<BossState> StateChanged;

        /// <summary>Начался замах удара серии (атака, рука, номер удара).</summary>
        public event Action<BossAttack, int, int> StepStarted;

        /// <summary>Удар дошёл: рука врезалась в землю, кулак в цель, босс приземлился (атака, рука, номер удара).</summary>
        public event Action<BossAttack, int, int> Impact;

        /// <summary>Босс оттолкнулся от земли в прыжке.</summary>
        public event Action JumpTakeoff;

        /// <summary>Рука развалилась (0 — левая, 1 — правая).</summary>
        public event Action<int> HandBroken;

        /// <summary>Выпущен луч (номер в залпе).</summary>
        public event Action<int> BeamFired;

        /// <summary>Спираль: все стреляющие концы ромба (<see cref="BossSpiralConfig.ShotEnds"/>) выпустили по снаряду (номер залпа).</summary>
        public event Action<int> SpiralShot;

        /// <summary>Шкала выносливости заполнилась.</summary>
        public event Action PoiseBroken;

        /// <summary>Сменилась стадия (2 — ромб).</summary>
        public event Action<int> PhaseChanged;

        /// <summary>Босс побеждён (ромб взорвался).</summary>
        public event Action Died;

        /// <param name="poiseConfig">Правила шкалы (Combat.json <c>poise</c>: спад, вклад парирования); null — встроенные.</param>
        public BossBrain(BossConfig config, int seed = 1, PoiseConfig poiseConfig = null)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            this.poiseConfig = poiseConfig ?? new PoiseConfig();
            random = new Random(seed);
            WakeRadius = config.WakeRadius;
            Reset();
        }

        /// <summary>Босс лежит грудой камней с полным здоровьем, обе руки целы, стадия 1 (смерть игрока, возврат на место).</summary>
        public void Reset()
        {
            Phase = 1;
            body = Config.BodyHealth;
            hands[0] = hands[1] = Config.HandHealth;
            Poise = new Poise(Config.Poise, poiseConfig);
            Attack = BossAttack.None;
            StepPhase = BossStepPhase.None;
            handCursor = 0;
            lastAttack = BossAttack.None;
            lastCrystalAttack = BossAttack.None;
            SetState(BossState.Dormant, 0f);
        }

        /// <summary>Игрок убежал дальше <see cref="BossConfig.LeashRadius"/>: босс возвращается (адаптер ведёт его на место и зовёт <see cref="Reset"/>).</summary>
        public void BeginReturn()
        {
            if (State == BossState.Dormant || State == BossState.Dying || State == BossState.Dead || State == BossState.Returning)
                return;
            Attack = BossAttack.None;
            StepPhase = BossStepPhase.None;
            SetState(BossState.Returning, 0f);
        }

        /// <param name="distance">Расстояние от центра босса до игрока по горизонтали, м.</param>
        /// <param name="playerAvailable">false — игрок мёртв или недоступен: спящий не просыпается, атаки не начинаются.</param>
        public BossIntent Tick(float deltaTime, float distance, bool playerAvailable = true)
        {
            StateTime += deltaTime;
            if (!Stunned && State != BossState.CrystalFall && State != BossState.CrystalRecover)
                Poise.Tick(deltaTime);

            switch (State)
            {
                case BossState.Dormant:
                    if (playerAvailable && distance <= WakeRadius)
                        Wake();
                    return new BossIntent(0f, false);

                case BossState.Waking:
                    if (StateTime >= stateDuration)
                        Rest(Config.RestMin * 0.5f);
                    return new BossIntent(0f, StateProgress > 0.5f);

                case BossState.Rest:
                    // Пауза между атаками: босс стоит как стоял и к игроку не поворачивается (зайти сбоку — честное окно).
                    if (StateTime >= stateDuration && playerAvailable)
                        ChooseAttack(distance);
                    return new BossIntent(0f, false);

                case BossState.Approach:
                    if (!playerAvailable)
                    {
                        Rest(Config.RestMin);
                        return new BossIntent(0f, false);
                    }

                    if (distance > Config.Jump.MinDistance)
                        StartJump();
                    else if (distance <= Config.Punch.Range * 0.8f)
                        StartCombo(BossAttack.Punch);
                    else if (StateTime >= Config.Punch.ApproachTimeout)
                        StartCombo(BossAttack.Slam);
                    return new BossIntent(State == BossState.Approach ? Config.MoveSpeed : 0f, true);

                case BossState.Slam:
                case BossState.Punch:
                    return TickCombo(deltaTime, distance);

                case BossState.JumpCrouch:
                    if (StateTime >= stateDuration)
                    {
                        SetState(BossState.JumpAir, Config.Jump.Air);
                        JumpTakeoff?.Invoke();
                    }

                    return new BossIntent(0f, State == BossState.JumpCrouch && StateProgress < 0.8f);

                case BossState.JumpAir:
                    if (StateTime >= stateDuration)
                    {
                        SetState(BossState.JumpLand, JumpsLeft > 0 ? Config.Jump.ChainRecover : Config.Jump.Recover);
                        Impact?.Invoke(BossAttack.Jump, -1, StepIndex);
                    }

                    return new BossIntent(0f, false);

                case BossState.JumpLand:
                    if (StateTime >= stateDuration)
                    {
                        // Серия: следующий прыжок сразу, с коротким приседом; игрок недоступен — серия обрывается.
                        if (JumpsLeft > 0 && playerAvailable)
                        {
                            StepIndex++;
                            SetState(BossState.JumpCrouch, Config.Jump.ChainCrouch);
                        }
                        else
                            Rest(RandomRest());
                    }

                    return new BossIntent(0f, false);

                case BossState.Stunned:
                    if (StateTime >= stateDuration)
                    {
                        Poise.Reset();
                        Rest(1f);
                    }

                    return new BossIntent(0f, false);

                case BossState.HandBreak:
                    if (StateTime >= stateDuration)
                    {
                        if (HandsAlive == 0)
                            BeginTransform();
                        else
                            Rest(RandomRest());
                    }

                    return new BossIntent(0f, false);

                case BossState.Transform:
                    if (StateTime >= stateDuration)
                        SetState(BossState.CrystalRise, Config.Crystal.Rise);
                    return new BossIntent(0f, false);

                case BossState.CrystalRise:
                case BossState.CrystalRecover:
                    if (StateTime >= stateDuration)
                    {
                        if (State == BossState.CrystalRecover)
                            Poise.Reset();
                        SetState(BossState.CrystalWindow, Config.Crystal.Window);
                    }

                    return new BossIntent(0f, false);

                case BossState.CrystalWindow:
                    if (StateTime >= stateDuration && playerAvailable)
                        ChooseCrystalAttack();
                    return new BossIntent(0f, false);

                case BossState.CrystalSpinUp:
                    if (StateTime >= stateDuration)
                    {
                        volleyFired = 0;
                        volleyClock = 0f;
                        SetState(BossState.CrystalVolley, Math.Max(1, Config.Crystal.Volley) * Math.Max(0.01f, Config.Crystal.Interval));
                    }

                    return new BossIntent(0f, false);

                case BossState.CrystalVolley:
                    TickVolley(deltaTime, playerAvailable);
                    return new BossIntent(0f, false);

                case BossState.CrystalSpinDown:
                    if (StateTime >= stateDuration)
                        SetState(BossState.CrystalWindow, Config.Crystal.Window);
                    return new BossIntent(0f, false);

                case BossState.CrystalSpiralDown:
                    if (StateTime >= stateDuration)
                    {
                        spiralFired = 0;
                        SetState(BossState.CrystalSpiral, Math.Max(0.01f, Config.Crystal.Spiral.Duration));
                        TickSpiral(playerAvailable); // первая пара — сразу, как ромб лёг
                    }

                    return new BossIntent(0f, false);

                case BossState.CrystalSpiral:
                    TickSpiral(playerAvailable);
                    return new BossIntent(0f, false);

                case BossState.CrystalSpiralUp:
                    if (StateTime >= stateDuration)
                        SetState(BossState.CrystalWindow, Config.Crystal.Window);
                    return new BossIntent(0f, false);

                case BossState.CrystalFall:
                    if (StateTime >= stateDuration)
                        SetState(BossState.CrystalFallen, Config.Crystal.Fallen);
                    return new BossIntent(0f, false);

                case BossState.CrystalFallen:
                    if (StateTime >= stateDuration)
                        SetState(BossState.CrystalRecover, Config.Crystal.Recover);
                    return new BossIntent(0f, false);

                case BossState.Dying:
                    if (StateTime >= stateDuration)
                    {
                        SetState(BossState.Dead, 0f);
                        Died?.Invoke();
                    }

                    return new BossIntent(0f, false);
            }

            return new BossIntent(0f, false);
        }

        // ------------------------------------------------------------------ урон

        /// <summary>
        /// Удар по руке (урон уже с <see cref="HandDamageMultiplier"/> и цветом). Возвращает, сколько здоровья снято.
        /// Здоровье руки кончилось — рука разваливается. Удар по спящему боссу будит его без урона.
        /// </summary>
        public float HitHand(int hand, float damage, float poise)
        {
            if (TryWakeByHit() || !Vulnerable || Phase != 1 || hand < 0 || hand > 1 || !HandAlive(hand) || damage <= 0f)
                return 0f;
            var dealt = Math.Min(damage, hands[hand]);
            hands[hand] -= dealt;
            if (hands[hand] <= 0f)
            {
                hands[hand] = 0f;
                if (ReachedPhase2())
                {
                    HandBroken?.Invoke(hand);
                    EnterPhase2();
                    return dealt;
                }

                BreakHand(hand);
                return dealt;
            }

            if (ReachedPhase2())
            {
                EnterPhase2();
                return dealt;
            }

            if (State != BossState.Waking) // подъём не сбивается станом
                AddPoise(poise * Config.HitPoiseMultiplier);
            return dealt;
        }

        /// <summary>
        /// Удар по телу (урон уже с <see cref="BodyDamageMultiplier"/>): в стадии 1 запас тела не опускается ниже
        /// <see cref="BossConfig.Phase1BodyFloor"/>, в стадии 2 здоровье ромба кончилось — он разбит.
        /// </summary>
        public float HitBody(float damage, float poise)
        {
            if (TryWakeByHit() || !Vulnerable || damage <= 0f)
                return 0f;
            float dealt;
            if (Phase == 1)
            {
                var floor = Config.BodyHealth * Clamp01(Config.Phase1BodyFloor);
                var amount = Config.Phase1BodyDamage > 0f ? Config.Phase1BodyDamage : damage;
                dealt = Math.Max(0f, Math.Min(amount, body - floor));
                body -= dealt;
                if (ReachedPhase2())
                {
                    EnterPhase2();
                    return dealt;
                }

                if (State != BossState.Waking)
                    AddPoise(poise * Config.HitPoiseMultiplier);
                return dealt;
            }

            dealt = Math.Min(damage, body);
            body -= dealt;
            if (body <= 0f)
            {
                body = 0f;
                BeginDying();
                return dealt;
            }

            if (State != BossState.CrystalFallen)
                AddPoise(poise * Config.Crystal.HitPoiseMultiplier);
            return dealt;
        }

        /// <summary>Отражённый парированием луч долетел до ромба: урон и вклад в шкалу стана. Возвращает снятое здоровье.</summary>
        public float ReflectHit()
        {
            if (Phase != 2 || !Vulnerable)
                return 0f;
            var multiplier = State == BossState.CrystalFallen ? Config.StunDamageMultiplier : 1f;
            var dealt = Math.Min(Config.Crystal.ReflectDamage * multiplier, body);
            body -= dealt;
            if (body <= 0f)
            {
                body = 0f;
                BeginDying();
                return dealt;
            }

            if (State != BossState.CrystalFallen)
                AddPoise(Config.Crystal.ReflectPoise);
            return dealt;
        }

        // ------------------------------------------------------------------ парирование

        /// <summary>
        /// Сейчас окно парирования удара кулаком (время от начала удара в [<see cref="BossPunchConfig.ParryFrom"/>,
        /// <see cref="BossPunchConfig.ParryTo"/>]), расширенное на долю <paramref name="widen"/> своей длины в обе стороны.
        /// </summary>
        public bool InParryWindow(float widen = 0f)
        {
            if (State != BossState.Punch)
                return false;
            float t;
            if (StepPhase == BossStepPhase.Windup)
                t = StepTime - Windup(BossAttack.Punch);
            else if (StepPhase == BossStepPhase.Strike)
                t = StepTime;
            else
                return false;
            var from = Config.Punch.ParryFrom;
            var to = Config.Punch.ParryTo;
            var pad = Math.Max(0f, widen) * (to - from) * 0.5f;
            return t >= from - pad && t <= to + pad;
        }

        /// <summary>
        /// Удар кулаком парирован: урона нет, шкала копится на парирование (Combat.json <c>poise.parry</c>). Заполнилась —
        /// стан; нет — босс собирается <see cref="BossConfig.DeflectDuration"/> и продолжает серию. false — парировать нечего.
        /// </summary>
        public bool Parry()
        {
            if (State != BossState.Punch || (StepPhase != BossStepPhase.Windup && StepPhase != BossStepPhase.Strike))
                return false;
            if (AddPoise(poiseConfig.Parry))
                return true;
            SetStep(BossStepPhase.Deflected);
            return true;
        }

        // ------------------------------------------------------------------ внутреннее

        private bool TryWakeByHit()
        {
            if (State != BossState.Dormant)
                return false;
            Wake();
            return true;
        }

        private void Wake() => SetState(BossState.Waking, Config.WakeDuration);

        private void Rest(float duration)
        {
            Attack = BossAttack.None;
            StepPhase = BossStepPhase.None;
            SetState(BossState.Rest, Math.Max(0f, duration));
        }

        private float RandomRest()
        {
            var min = Math.Max(0f, Config.RestMin);
            var max = Math.Max(min, Config.RestMax);
            return min + (float)random.NextDouble() * (max - min);
        }

        private void ChooseAttack(float distance)
        {
            if (distance > Config.Jump.MinDistance)
            {
                StartJump();
                return;
            }

            var slam = Math.Max(0f, Config.SlamWeight) * (lastAttack == BossAttack.Slam ? 0.5f : 1f);
            var punch = Math.Max(0f, Config.PunchWeight) * (lastAttack == BossAttack.Punch ? 0.5f : 1f);
            var pick = slam + punch <= 0f ? BossAttack.Slam
                : random.NextDouble() * (slam + punch) < slam ? BossAttack.Slam : BossAttack.Punch;
            if (pick == BossAttack.Punch && distance > Config.Punch.Range * 0.8f)
            {
                Attack = BossAttack.None;
                SetState(BossState.Approach, 0f);
                return;
            }

            StartCombo(pick);
        }

        private void StartCombo(BossAttack attack)
        {
            lastAttack = attack;
            Attack = attack;
            StepIndex = 0;
            handCursor = 0;
            StepHand = NextHand();
            SetState(attack == BossAttack.Slam ? BossState.Slam : BossState.Punch, 0f);
            SetStep(BossStepPhase.Windup);
            StepStarted?.Invoke(Attack, StepHand, StepIndex);
        }

        private void StartJump()
        {
            lastAttack = BossAttack.Jump;
            Attack = BossAttack.Jump;
            StepPhase = BossStepPhase.None;
            StepIndex = 0;
            SetState(BossState.JumpCrouch, Config.Jump.Crouch);
        }

        /// <summary>Рука следующего удара: левая, правая по очереди; одна рука — всегда она.</summary>
        private int NextHand()
        {
            for (int i = 0; i < 2; i++)
            {
                var hand = (handCursor + i) % 2;
                if (HandAlive(hand))
                {
                    handCursor = (hand + 1) % 2;
                    return hand;
                }
            }

            return 0;
        }

        private int Steps(BossAttack attack) => Math.Max(1, attack == BossAttack.Punch ? Config.Punch.Steps : Config.Slam.Steps);

        private float Windup(BossAttack attack)
        {
            var windup = attack == BossAttack.Punch ? Config.Punch.Windup : Config.Slam.Windup;
            return HandsAlive == 1 ? windup * Math.Max(0.1f, Config.OneHandTempo) : windup;
        }

        private BossIntent TickCombo(float deltaTime, float distance)
        {
            StepTime += deltaTime;
            var attack = Attack;
            switch (StepPhase)
            {
                case BossStepPhase.Windup:
                    if (StepTime >= Windup(attack))
                        SetStep(BossStepPhase.Strike);
                    break;
                case BossStepPhase.Strike:
                    if (StepTime >= (attack == BossAttack.Punch ? Config.Punch.Strike : Config.Slam.Strike))
                    {
                        SetStep(BossStepPhase.Hold);
                        Impact?.Invoke(attack, StepHand, StepIndex);
                    }

                    break;
                case BossStepPhase.Hold:
                    if (StepTime >= (attack == BossAttack.Punch ? Config.Punch.Hold : Config.Slam.Hold))
                        NextStep();
                    break;
                case BossStepPhase.Deflected:
                    if (StepTime >= Config.DeflectDuration)
                        NextStep();
                    break;
            }

            if (State != BossState.Slam && State != BossState.Punch)
                return new BossIntent(0f, false);
            // Замах: следит за игроком почти весь замах, в конце фиксирует направление. В серии ударов сверху ещё и идёт на игрока.
            var windup = StepPhase == BossStepPhase.Windup;
            var face = windup && StepProgress < 0.75f;
            var move = windup && attack == BossAttack.Slam && distance > Config.Slam.Reach * 0.5f
                ? Config.MoveSpeed * Math.Max(0f, Config.Slam.Advance)
                : 0f;
            return new BossIntent(move, face);
        }

        private void NextStep()
        {
            if (StepIndex + 1 >= Steps(Attack) || HandsAlive == 0)
            {
                Rest(RandomRest());
                return;
            }

            StepIndex++;
            StepHand = NextHand();
            SetStep(BossStepPhase.Windup);
            StepStarted?.Invoke(Attack, StepHand, StepIndex);
        }

        private void SetStep(BossStepPhase phase)
        {
            StepPhase = phase;
            StepTime = 0f;
        }

        private void TickVolley(float deltaTime, bool playerAvailable)
        {
            var count = Math.Max(1, Config.Crystal.Volley);
            var interval = Math.Max(0.01f, Config.Crystal.Interval);
            volleyClock += deltaTime;
            // Первый луч — сразу, дальше через интервал; недоступному игроку лучи не летят, но залп идёт до конца.
            while (volleyFired < count && volleyClock >= volleyFired * interval)
            {
                var index = volleyFired++;
                if (playerAvailable)
                    BeamFired?.Invoke(index);
            }

            if (volleyFired >= count && volleyClock >= count * interval)
                SetState(BossState.CrystalSpinDown, Config.Crystal.SpinDown);
        }

        /// <summary>Окно кончилось: залп или спираль по весам; та же атака второй раз подряд — с половинным весом.</summary>
        private void ChooseCrystalAttack()
        {
            var c = Config.Crystal;
            var volley = Math.Max(0f, c.VolleyWeight) * (lastCrystalAttack == BossAttack.Volley ? 0.5f : 1f);
            var spiral = Math.Max(0f, c.Spiral.Weight) * (lastCrystalAttack == BossAttack.Spiral ? 0.5f : 1f);
            var pick = spiral <= 0f ? BossAttack.Volley
                : volley <= 0f ? BossAttack.Spiral
                : random.NextDouble() * (volley + spiral) < volley ? BossAttack.Volley : BossAttack.Spiral;
            lastCrystalAttack = pick;
            if (pick == BossAttack.Spiral)
                SetState(BossState.CrystalSpiralDown, Math.Max(0f, c.Spiral.Lower) + Math.Max(0f, c.Spiral.Tilt));
            else
                SetState(BossState.CrystalSpinUp, c.SpinUp);
        }

        private void TickSpiral(bool playerAvailable)
        {
            var s = Config.Crystal.Spiral;
            var interval = Math.Max(0.01f, s.Interval);
            var count = s.Shots;
            // Пара — оба конца сразу; недоступному игроку снаряды не летят, но спираль идёт до конца.
            while (spiralFired < count && StateTime >= spiralFired * interval)
            {
                var index = spiralFired++;
                if (playerAvailable)
                    SpiralShot?.Invoke(index);
            }

            if (StateTime >= stateDuration)
                SetState(BossState.CrystalSpiralUp, Math.Max(0f, s.Tilt) + Math.Max(0f, s.Rise));
        }

        /// <summary>Добавить в шкалу; заполнилась — стан (стадия 1) или падение ромба (стадия 2). true — шкала лопнула.</summary>
        private bool AddPoise(float amount)
        {
            if (Stunned || State == BossState.CrystalFall || State == BossState.CrystalRecover || !Poise.Add(amount))
                return false;
            Attack = BossAttack.None;
            StepPhase = BossStepPhase.None;
            if (Phase == 1)
                SetState(BossState.Stunned, Config.StunDuration);
            else
                SetState(BossState.CrystalFall, Config.Crystal.Fall);
            PoiseBroken?.Invoke();
            return true;
        }

        private void BreakHand(int hand)
        {
            Attack = BossAttack.None;
            StepPhase = BossStepPhase.None;
            HandBroken?.Invoke(hand);
            // Стан сбивается: рука развалилась, босс вздрагивает.
            Poise.Reset();
            SetState(BossState.HandBreak, Config.HandBreakPause);
        }

        /// <summary>Общее здоровье опустилось до <see cref="BossConfig.Phase2At"/> (стадия 1).</summary>
        private bool ReachedPhase2() => Phase == 1 && Config.Phase2At > 0f && HealthFraction <= Config.Phase2At + 1e-4f;

        /// <summary>
        /// Стадия 2 по порогу здоровья: оставшиеся руки разваливаются вместе с оболочкой, их остаток здоровья переходит
        /// в ромб — полоса здоровья не прыгает.
        /// </summary>
        private void EnterPhase2()
        {
            for (int hand = 0; hand < 2; hand++)
            {
                if (!HandAlive(hand))
                    continue;
                body += hands[hand];
                hands[hand] = 0f;
                HandBroken?.Invoke(hand);
            }

            Attack = BossAttack.None;
            StepPhase = BossStepPhase.None;
            BeginTransform();
        }

        private void BeginTransform()
        {
            Phase = 2;
            lastCrystalAttack = BossAttack.None;
            Poise = new Poise(Config.Crystal.Poise, poiseConfig);
            SetState(BossState.Transform, Config.TransformDuration);
            PhaseChanged?.Invoke(2);
        }

        private void BeginDying()
        {
            Attack = BossAttack.None;
            StepPhase = BossStepPhase.None;
            SetState(BossState.Dying, Config.DyingDuration);
        }

        private void SetState(BossState state, float duration)
        {
            State = state;
            StateTime = 0f;
            stateDuration = Math.Max(0f, duration);
            StateChanged?.Invoke(state);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }
}
