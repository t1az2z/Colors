using System.Collections;
using System.Collections.Generic;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using GameCore.Config;
using GameCore.DI;
using GameCore.Events;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>Нанесён урон: HUD показывает всплывающую цифру.</summary>
    public readonly struct DamageDealt
    {
        public readonly Vector3 Position;
        public readonly float Amount;

        /// <summary>Как цвет оружия лёг на цвет цели (слабый удар — мелкая серая цифра, антипод — крупная с «!»).</summary>
        public readonly ColorEffect Effect;
        public readonly Color Color;

        /// <summary>Урон получил игрок (цифра красная).</summary>
        public readonly bool ToPlayer;

        public DamageDealt(Vector3 position, float amount, ColorEffect effect, Color color, bool toPlayer = false)
        {
            Position = position;
            Amount = amount;
            Effect = effect;
            Color = color;
            ToPlayer = toPlayer;
        }

        public bool ColorBonus => Effect == ColorEffect.Strong || Effect == ColorEffect.Antipode;
    }

    /// <summary>Успешное парирование щитом: сюда цепляются звук и VFX.</summary>
    public readonly struct ParrySucceeded
    {
        public readonly Vector3 Position;
        public readonly int Count;

        public ParrySucceeded(Vector3 position, int count)
        {
            Position = position;
            Count = count;
        }
    }

    /// <summary>
    /// Активное оружие (колесо) — в правой руке на ЛКМ/RT, его вторая рука (щит меча) — в левой на ПКМ/LT:
    /// оружие атакует серией ударов из конфига, щит ставит блок. Оружие без второй руки отвечает на обе кнопки.
    /// Позы рук считаются процедурно и проходят через ту же деформацию, что и куб.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed partial class PlayerCombat : GameBehaviour
    {
        [SerializeField] private Transform leftSocket;
        [SerializeField] private Transform rightSocket;
        [SerializeField] private global::Unity.Cinemachine.CinemachineImpulseSource impulse;

        private GameSession session;
        private GameInput input;
        private ItemDatabase items;
        private DamageRules rules;
        private CombatConfig combatConfig;
        private PlayerConfig playerConfig;
        private Palette palette;
        private IEventBus events;
        private PlayerController controller;

        private readonly HandState[] hands = new HandState[2];
        private readonly HashSet<IHittable> hitThisSwing = new HashSet<IHittable>();
        private readonly Collider[] overlap = new Collider[32];

        private HandState attacking;
        private AttackStepConfig step;
        private int comboIndex;
        private float attackTime;
        private bool queued;
        private bool queuedRestart;
        private bool holdAccented;
        private float comboTimer;
        private float lungeDone;
        private float hitStopTimer;

        // Стрелковое оружие (дробовик): выстрел, пули и заряд — PlayerCombat.Shotgun.cs
        private Vector3 recoilVector;
        private float recoilDuration;
        private float recoilElapsed;
        private float recoilDone;

        /// <summary>Сколько выстрелов сделано за игру (для автотестов).</summary>
        public int ShotCount { get; private set; }

        /// <summary>Сколько пуль попало в цели за игру (для автотестов).</summary>
        public int PelletHitCount { get; private set; }

        public bool IsBusy => attacking != null || Riposting;

        /// <summary>
        /// Руки ничего не делают: нет удара, блока, заряда и выстрела дробовика (и его отдачи) —
        /// персонаж может стоять в покое (дыхание, осмотр).
        /// </summary>
        public bool Calm => attacking == null && !Riposting && !Blocking && !GunCharging && !GunParryShotPending &&
                            !(hands[0]?.ShotTime < 0.6f) && !(hands[1]?.ShotTime < 0.6f);

        public bool Blocking { get; private set; }
        public bool LockFacing => Riposting || (attacking != null && attackTime > step.Duration * step.ActiveFrom * 0.5f) || hands[0]?.ShotTime < 0.25f || hands[1]?.ShotTime < 0.25f;
        public Vector3? FacingOverride => null;

        /// <summary>Перекат разрешён: нет удара или удар вне своего окна запрета переката (RollLockFrom..RollLockTo).</summary>
        public bool CanInterruptForRoll => !Riposting && (attacking == null || Charging || !step.RollLocked(attackTime));

        public float MoveMultiplier
        {
            get
            {
                // Бэкстаб: куб двигает только подтяжка к врагу.
                if (Riposting)
                    return 0f;
                // Удар в прыжке и удар с подскоком не гасят инерцию полёта.
                if (attacking != null && (Plunging || (LeapStep && !leapPending)))
                    return 1f;
                if (attacking != null)
                    return playerConfig.AttackMoveMultiplier;
                if (Blocking || GunCharging)
                    return playerConfig.BlockMoveMultiplier;
                return 1f;
            }
        }

        protected override void OnConstruct(IResolver resolver)
        {
            session = resolver.Resolve<GameSession>();
            input = resolver.Resolve<GameInput>();
            items = resolver.Resolve<ItemDatabase>();
            rules = resolver.Resolve<DamageRules>();
            palette = resolver.Resolve<Palette>();
            events = resolver.Resolve<IEventBus>();
            var configs = resolver.Resolve<ConfigService>();
            combatConfig = configs.Load<CombatConfig>(ConfigKeys.Combat);
            playerConfig = configs.Load<PlayerConfig>(ConfigKeys.Player);
            director = resolver.Resolve<CombatDirector>();
        }

        private void Start()
        {
            controller = GetComponent<PlayerController>();
            hands[(int)Hand.Left] = new HandState(Hand.Left, leftSocket, -1f);
            hands[(int)Hand.Right] = new HandState(Hand.Right, rightSocket, 1f);
            session.Inventory.Changed += RebuildVisuals;
            RebuildVisuals();
            // Тряска камеры идёт и во время фриз-кадров (time scale = 0).
            if (global::Unity.Cinemachine.CinemachineImpulseManager.Instance != null)
                global::Unity.Cinemachine.CinemachineImpulseManager.Instance.IgnoreTimeScale = true;
        }

        private void OnDestroy()
        {
            if (session != null)
                session.Inventory.Changed -= RebuildVisuals;
        }

        // ------------------------------------------------------------------ предметы в руках

        /// <summary>
        /// Предмет в руке: активное оружие — в правой, его вторая рука (<see cref="ItemConfig.Offhand"/>, щит меча) — в левой.
        /// </summary>
        private ItemConfig ItemFor(Hand hand)
        {
            var active = session.Inventory.Active?.Config;
            if (hand == Hand.Left)
                return items.OffhandOf(active);
            if (active != null)
                return active;
            // Без предмета рука не атакует (UnarmedItem пустой; кулаков в Items.json нет).
            return string.IsNullOrEmpty(combatConfig.UnarmedItem) || !items.Exists(combatConfig.UnarmedItem)
                ? null
                : items.Get(combatConfig.UnarmedItem);
        }

        /// <summary>Оружие без второй руки держится обеими: на него работают обе кнопки атаки (дробовик).</summary>
        private bool TwoHanded(ItemConfig item) => item != null && item.Kind == ItemKind.Weapon && items.OffhandOf(item) == null;

        private void RebuildVisuals()
        {
            if (attacking != null)
                CancelAttack();
            var active = session.Inventory.Active;
            foreach (var hand in hands)
            {
                if (hand.Visual != null)
                    Destroy(hand.Visual);
                hand.Visual = null;

                hand.Item = ItemFor(hand.Hand);
                // Апгрейды щита — апгрейды оружия, чья это вторая рука.
                hand.UpgradeOwner = active?.Id;
                var held = hand.Hand == Hand.Right ? active?.Config : hand.Item;

                // Пустая рука ничего не держит и без UnarmedItem не бьёт; если он задан, удар идёт самим кубом, без модели.
                hand.Visual = held != null ? SpawnItem(held, hand.Socket) : null;
                if (hand.Visual != null && heldHidden)
                    hand.Visual.SetActive(false);
                hand.Trail = null;
                if (hand.Visual != null && !held.IsRanged && held.Kind == ItemKind.Weapon)
                    hand.Trail = WeaponTrail.Attach(hand.Visual, hand.Socket.parent != null ? hand.Socket.parent.parent : transform,
                        palette.ItemColor(held));
            }
        }

        /// <summary>
        /// Спрятать оружие в руках (лазание на кинжалах: в руках кинжалы лазания, <see cref="PlayerClimb"/>) или вернуть.
        /// </summary>
        public void SetHeldHidden(bool hidden)
        {
            heldHidden = hidden;
            foreach (var hand in hands)
            {
                if (hand?.Visual != null)
                    hand.Visual.SetActive(!hidden);
            }
        }

        private bool heldHidden;

        private GameObject SpawnItem(ItemConfig config, Transform socket)
        {
            var prefab = string.IsNullOrEmpty(config.Prefab) ? null : Resources.Load<GameObject>(config.Prefab);
            if (prefab == null && config.Placeholder)
            {
                // Оружие-заглушка: брусок цвета оружия из кода.
                var stub = PlaceholderWeaponModel.Build(socket, palette.Get(config.Color));
                foreach (var t in stub.GetComponentsInChildren<Transform>(true))
                    t.gameObject.layer = gameObject.layer;
                return stub;
            }

            if (prefab == null)
            {
                Debug.LogWarning($"No prefab '{config.Prefab}' for item '{config.Id}'");
                return null;
            }

            var go = Instantiate(prefab, socket, false);
            // Оружие на слое игрока: его тоже видно силуэтом за блоками.
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = gameObject.layer;
            // Хват: поворот модели вокруг оси клинка (например, рубящей кромкой вниз).
            go.transform.localRotation = Quaternion.Euler(0f, config.GripRoll, 0f);
            if (go.TryGetComponent<ItemVisual>(out var visual))
            {
                if (config.Glow != null)
                    visual.SetGlow(palette.ItemColor(config), config.Glow);
                else
                    visual.SetColor(palette.Get(config.Color), combatConfig.HeldWeaponGlow);
                visual.StripColliders();
            }

            return go;
        }

        // ------------------------------------------------------------------ ввод

        private void Update()
        {
            if (playerConfig == null)
                return;
            UpdateHitStop();
            var dt = Time.deltaTime;
            comboTimer -= dt;
            UpdatePoisonTicks();
            UpdateFinisherCue();
            // Пока открыто колесо оружия, атаки и блок не начинаются.
            var control = controller.HasControl && !controller.Rolling && !WeaponWheel.IsOpen;

            var right = hands[(int)Hand.Right];
            var left = hands[(int)Hand.Left];
            // Бэкстаб ведёт сам себя: ввод атак и блока ждёт его конца.
            if (Riposting)
            {
                right.Holding = left.Holding = false;
                Blocking = false;
                session.Stamina.Blocking = false;
                // Нажатие щита, начатое до бэкстаба, — уже не короткое: его отпускание после бэкстаба удара не даст.
                UpdateShieldTap(false, dt);
                UpdateRiposte(dt);
                UpdateBodyTwist();
                return;
            }

            UpdateHand(right, control, input.Pressed(GameAction.Primary), input.Held(GameAction.Primary));
            UpdateHand(left, control, input.Pressed(GameAction.Secondary), input.Held(GameAction.Secondary));
            UpdateGun(control, dt);
            // Кинжалы: рипост сам после парирования — с этого кадра его ведёт ветка бэкстаба выше.
            if (UpdateAutoRiposte(dt, control))
            {
                UpdateBodyTwist();
                return;
            }

            UpdateShieldTap(control, dt);
            UpdateAirPlunge(control);

            var wasBlocking = Blocking;
            // Блок: щит (кнопкой своей руки), кинжалы (кнопкой второй руки) или стрелковое оружие с блоком
            // (доп. атака, пока не копится заряд).
            Blocking = control && attacking == null && !AirShieldAttack &&
                       ((right.Item?.Kind == ItemKind.Shield && right.Holding) || (left.Item?.Kind == ItemKind.Shield && left.Holding) ||
                        (GuardHand != null && GuardHand.Holding) || (GunBlockHand != null && left.Holding && !GunCharging));
            session.Stamina.Blocking = Blocking;
            var staminaBefore = session.Stamina.Current.Value;
            if (Blocking && !wasBlocking && !session.Stamina.TrySpend(playerConfig.Stamina.BlockStartCost * BlockCostMultiplier))
                Blocking = false;
            // Цену подъёма вернёт короткое нажатие щита, если станет ударом (см. UpdateShieldTap).
            if (Blocking && !wasBlocking)
                blockStartSpent = staminaBefore - session.Stamina.Current.Value;
            else if (!Blocking)
                blockStartSpent = 0f;
            // Парирование: блок поставлен ровно в окно парирования вражеской атаки (удачное — выносливость вернётся).
            if (Blocking && !wasBlocking)
                TryParry(staminaBefore - session.Stamina.Current.Value);

            if (attacking != null)
                UpdateAttack(dt);
            UpdateBodyTwist();
            UpdateBodyRoll();
        }

        private void UpdateHand(HandState hand, bool control, bool pressed, bool held)
        {
            hand.Holding = control && held;
            // Щит бьёт коротким нажатием (UpdateShieldTap), а не нажатием: удержание — блок.
            if (!control || !pressed || hand.Item == null || hand.Item.Kind == ItemKind.Shield || hand.Item.IsRanged ||
                hand.Item.Combo.Count == 0)
                return;

            // Двуручное: обе кнопки управляют правой рукой.
            var actor = hand;
            if (hand.Hand == Hand.Left && TwoHanded(hands[(int)Hand.Right].Item))
                actor = hands[(int)Hand.Right];
            PressAttack(actor);
        }

        /// <summary>
        /// Нажатие атаки рукой <paramref name="actor"/> (оружие — нажатием кнопки, щит — коротким нажатием).
        /// true — нажатие что-то запустило или запомнилось (удар, продолжение серии, удар в прыжке после подскока).
        /// </summary>
        private bool PressAttack(HandState actor)
        {
            if (attacking != null)
            {
                // Удар с подскоком (апперкот щита): нажатие любой рукой — удар в прыжке (щитом о землю или мечом),
                // как только куб достаточно высоко; до отрыва от земли нажатие запоминается (UpdateAirPlunge).
                if (LeapStep && actor.Item?.Plunge != null && HasUpgrade(actor.Item, actor.Item.Plunge.Upgrade))
                {
                    // Окно — с MinHeight: раньше нажатие пропадает; в окне на подъёме — ждёт вершины.
                    if (TryStartPlunge(actor))
                        return true;
                    if (!PlungeWaits(actor))
                        return false;
                    airPlungeHand = actor;
                    return true;
                }

                if (attacking != actor)
                    return false;
                // Окна ввода (Items.json comboInput, у удара — свои поверх): замах и удар — буфер, фиксация позы —
                // следующий удар сразу, возврат — как задано у оружия.
                var press = Windows.Classify(attackTime, StrikeEnd, step.Hold);
                if (press == ComboPress.Now)
                    return StartAttack(actor, comboIndex + 1);

                // После фиксации, на возврате: пауза в серии — добивающий удар (если он есть у оружия).
                if (attackTime >= StrikeEnd + step.Hold && TryStartFinisher(actor))
                    return true;

                if (press == ComboPress.Ignore)
                    return false;
                queued = press == ComboPress.Queue;
                queuedRestart = press == ComboPress.Restart;
                return true;
            }

            // Враг ошеломлён парированием рядом — бэкстаб; в воздухе — удар в прыжке; после паузы в серии — добивающий.
            if (TryStartRiposte(actor) || TryStartPlunge(actor) || TryStartFinisher(actor))
                return true;
            // Прыжок ещё идёт вверх: удар в прыжке начнётся на вершине (UpdateAirPlunge).
            if (PlungeWaits(actor))
            {
                airPlungeHand = actor;
                return true;
            }
            return StartAttack(actor, comboTimer > 0f && lastHand == actor ? comboIndex + 1 : 0);
        }

        private HandState lastHand;

        private bool StartAttack(HandState hand, int index)
        {
            var combo = hand.Item.Combo;
            var continuing = index > 0;
            // Удары за апгрейдами серия пропускает (меч: четвёртый удар открывает апгрейд 1).
            index = UnlockedComboIndex(hand.Item, index);
            if (index < 0)
                return false;
            var next = combo[index];
            if (!session.Stamina.TrySpend(next.StaminaCost))
                return false;
            BeginStep(hand, next, index);
            finisher.ComboAttack(continuing);
            return true;
        }

        /// <summary>Запустить удар <paramref name="next"/> (из серии или особый: index = -1, следующее нажатие начнёт серию).</summary>
        private void BeginStep(HandState hand, AttackStepConfig next, int index)
        {
            attacking = hand;
            lastHand = hand;
            comboIndex = index;
            step = next;
            attackTime = 0f;
            queued = false;
            queuedRestart = false;
            holdAccented = false;
            lungeDone = 0f;
            hitThisSwing.Clear();
            swingSounded = false;
            crossFlashed = false;
            airPlungeHand = null;
            // Замах начинается оттуда, где рука сейчас (например, из финальной позы прошлого удара серии),
            // а не из стойки — иначе следующий удар делал лишний взмах через стойку. Вторая рука — тоже: её ведут
            // удары кинжалами (OffStab, DoubleStab).
            foreach (var h in hands)
                h.WindupFrom = h.Current;
            controller.Deformer.Impulse(-0.6f, new Vector2(0f, 0.6f));
            OnStepStarted(next);
        }

        public void CancelAttack()
        {
            ResetMoves();
            attacking = null;
            airPlungeHand = null;
            queued = false;
            queuedRestart = false;
            foreach (var hand in hands)
                hand.ResetPose = true;
        }

        private void UpdateAttack(float dt)
        {
            // Заряд и удар в прыжке сами ведут время удара (пауза на замахе, падение до земли).
            if (UpdateMoves(dt))
            {
                SwingSound();
                return;
            }

            var previousTime = attackTime;
            attackTime += dt;
            SwingSound();
            // Подскок удара — в момент начала удара (после замаха и заряда), а не на замахе.
            if (leapPending && attackTime >= step.Windup)
            {
                leapPending = false;
                // Подскок — только с земли: апперкот, начатый в воздухе (удар в прыжке не начался — низко или
                // не хватило выносливости), не даёт второго прыжка.
                if (controller.Grounded)
                    controller.Leap(step.Hop, controller.Forward * step.Lunge);
            }

            // Окно урона внутри удара (HitFrom..HitTo от длительности Strike), в секундах от начала удара.
            // Проверяем, задел ли кадр (previousTime..attackTime] это окно, а не попал ли конец кадра внутрь:
            // иначе при длинном кадре короткое окно «проскакивало» и удар не наносил урон.
            var strikeStart = step.Duration * step.ActiveFrom;
            var strikeLength = StrikeEnd - strikeStart;
            var hitStart = strikeStart + strikeLength * step.HitFrom;
            var hitEnd = strikeStart + strikeLength * step.HitTo;
            if (!Plunging && attackTime >= hitStart - 1e-4f && previousTime <= hitEnd + 1e-4f)
                DetectHits();
            // Удар о землю — после попаданий по дуге: кто уже получил урон, по площади не получает.
            if (!Plunging)
                UpdateSlam(previousTime);

            if (InHold)
            {
                // Акцент на финальной позе: короткое сжатие куба в момент фиксации.
                if (!holdAccented)
                {
                    holdAccented = true;
                    controller.Deformer.Impulse(-1.4f);
                    // Светящиеся клинки вспыхивают: окно продолжения серии открыто (у последнего удара — нет).
                    if (!specialStep && comboIndex >= 0 && comboIndex < LastUnlockedStep(attacking.Item))
                        FlashBlades(false);
                }

                // Буферизованное нажатие срабатывает, дав акценту прочитаться (доля фиксации — comboInput.bufferedAt).
                if (queued && Windows.QueuedFires(attackTime, StrikeEnd, step.Hold))
                {
                    StartAttack(attacking, comboIndex + 1);
                    return;
                }
            }

            if (attackTime >= step.Duration + step.Hold)
            {
                var hand = attacking;
                attacking = null;
                // Удар с подскоком кончился ещё в воздухе: запомненное нажатие ждёт высоты (UpdateAirPlunge),
                // уже на земле — забывается.
                if (controller.Grounded)
                    airPlungeHand = null;
                comboTimer = ComboWindows.For(hand.Item, step).After;
                if (queued)
                    StartAttack(hand, comboIndex + 1);
                else if (queuedRestart)
                    StartAttack(hand, 0);
            }
        }

        /// <summary>Взмах звучит один раз, когда удар выходит из замаха; номер удара серии — свой вариант (1–3).</summary>
        private void SwingSound()
        {
            if (attacking == null || step == null || swingSounded || attackTime < step.Duration * step.ActiveFrom)
                return;
            swingSounded = true;
            if (attacking.Item != null && !attacking.Item.IsRanged)
                GameAudio.PlayIndex("sword.swing", comboIndex < 0 ? 2 : comboIndex);
        }

        private bool swingSounded;

        /// <summary>Вспышка «X» двойного удара уже была в этом ударе.</summary>
        private bool crossFlashed;

        /// <summary>Окна ввода продолжения серии для идущего удара.</summary>
        private ComboWindows Windows => ComboWindows.For(attacking?.Item, step);

        /// <summary>Конец удара (начало фиксации финальной позы), секунды от начала атаки.</summary>
        private float StrikeEnd => step.Duration * step.ActiveTo;

        /// <summary>Идёт фиксация финальной позы — окно для следующего удара серии.</summary>
        public bool InHold => attacking != null && attackTime >= StrikeEnd && attackTime < StrikeEnd + step.Hold;

        /// <summary>
        /// Нормированное время удара для поз и попаданий: замах и удар как есть, на фиксации стоит на конце удара,
        /// возврат — после фиксации.
        /// </summary>
        private float StepT
        {
            get
            {
                if (attackTime < StrikeEnd)
                    return attackTime / step.Duration;
                if (attackTime < StrikeEnd + step.Hold)
                    return step.ActiveTo;
                return Mathf.Clamp01((attackTime - step.Hold) / step.Duration);
            }
        }

        /// <summary>
        /// Куб скручивается вслед за взмахом: на замахе закручивается против взмаха, в ударе — по взмаху
        /// (пружина даёт перехлёст), потом раскручивается. Рубящий удар — наклон назад на замахе и вперёд в ударе.
        /// </summary>
        private void UpdateBodyTwist()
        {
            var deformer = controller.Deformer;
            if (deformer == null || RiposteBodyTwist(deformer))
                return;
            if (attacking == null || step == null)
            {
                deformer.TwistTarget = 0f;
                deformer.PitchTarget = 0f;
                return;
            }

            var d = playerConfig.Deformation;
            var t = StepT;
            var a = Mathf.Max(0.01f, step.ActiveFrom);
            var b = Mathf.Max(a, step.ActiveTo);
            // 0..1 замах, 1 удар, затем возврат к 0.
            float wind, strike;
            if (Charging)
            {
                // Заряд: куб замер на пике замаха, скручивание в удар — только после отпускания.
                wind = 1f;
                strike = 0f;
            }
            else if (t < a)
            {
                wind = EaseOut(t / a);
                strike = 0f;
            }
            else if (t <= b)
            {
                wind = 0f;
                strike = 1f;
            }
            else
            {
                wind = 0f;
                strike = 1f - EaseInOut((t - b) / Mathf.Max(0.01f, 1f - b));
            }

            switch (step.Motion)
            {
                case AttackMotion.SlashLeft:   // слева направо: замах — верх влево, удар — вправо
                case AttackMotion.SlashRight:  // справа налево: наоборот
                {
                    var sign = step.Motion == AttackMotion.SlashLeft ? 1f : -1f;
                    deformer.TwistTarget = sign * d.AttackTwist * (strike - wind * 0.7f);
                    // Замах — верх отклоняется назад, удар — подаётся вперёд.
                    deformer.PitchTarget = d.SwingPitchForward * strike - d.SwingPitchBack * wind;
                    break;
                }
                case AttackMotion.Chop:
                    deformer.TwistTarget = 0f;
                    // Рубящий: на замахе отклон назад, в ударе — поклон вперёд-вниз (верх загибается над передней гранью).
                    deformer.PitchTarget = d.ChopPitch * strike - d.ChopPitchBack * wind;
                    break;
                case AttackMotion.Thrust:
                {
                    // Укол: на замахе бок с оружием уходит назад, в уколе — подаётся вперёд, куб тянется за клинком.
                    var side = attacking != null ? attacking.Side : 1f;
                    deformer.TwistTarget = side * d.AttackTwist * 0.6f * (wind - strike);
                    deformer.PitchTarget = d.SwingPitchForward * 1.2f * strike - d.SwingPitchBack * wind;
                    break;
                }
                case AttackMotion.Stab:
                case AttackMotion.OffStab:
                {
                    // Укол кинжалом: на замахе бок с клинком уходит назад (куб закручен), в уколе — резко вперёд за клинком.
                    var side = attacking != null ? attacking.Side : 1f;
                    if (step.Motion == AttackMotion.OffStab)
                        side = -side;
                    deformer.TwistTarget = side * d.AttackTwist * 0.85f * (wind - strike);
                    deformer.PitchTarget = d.SwingPitchForward * 1.3f * strike - d.SwingPitchBack * 0.8f * wind;
                    break;
                }
                case AttackMotion.DownStab:
                {
                    // Удар с подскока: на замахе куб отклоняется назад (кинжалы над головой), на падении — поклон вперёд.
                    deformer.TwistTarget = 0f;
                    deformer.PitchTarget = d.ChopPitch * 0.6f * strike - d.ChopPitchBack * wind;
                    break;
                }
                case AttackMotion.DoubleStab:
                    // Двойной удар: на замахе куб отклоняется назад (оба клинка за спиной), в ударе — бросок вперёд.
                    deformer.TwistTarget = 0f;
                    deformer.PitchTarget = d.SwingPitchForward * 1.5f * strike - d.SwingPitchBack * 1.3f * wind;
                    break;
                case AttackMotion.Uppercut:
                    // Апперкот: в приседе куб подаётся вперёд, в ударе вверх — запрокидывается назад за щитом.
                    deformer.TwistTarget = 0f;
                    deformer.PitchTarget = d.SwingPitchForward * 0.6f * wind - d.SwingPitchBack * 1.3f * strike;
                    break;
                default:
                    deformer.TwistTarget = 0f;
                    deformer.PitchTarget = d.SwingPitchForward * strike - d.SwingPitchBack * 0.5f * wind;
                    break;
            }
        }

        /// <summary>Урон с прибавкой за уровень прокачки оружия <paramref name="weaponId"/> у костра.</summary>
        private HitResult Upgraded(HitResult hit, string weaponId) => rules.Upgraded(hit, session.Upgrades.Level(weaponId));

        /// <summary>
        /// Чьи апгрейды у предмета: вторая рука оружия (щит меча) прокачивается вместе с ним (<see cref="HandState.UpgradeOwner"/>),
        /// остальное — по своему id.
        /// </summary>
        private string UpgradeId(ItemConfig item)
        {
            if (item == null)
                return null;
            foreach (var hand in hands)
                if (hand != null && hand.Item == item && !string.IsNullOrEmpty(hand.UpgradeOwner))
                    return hand.UpgradeOwner;
            return item.Id;
        }

        // Стрельба — PlayerCombat.Shotgun.cs; блок, парирование и короткое нажатие щита — PlayerCombat.Shield.cs.

        /// <summary>Толчок камеры (попадание по игроку, блок).</summary>
        public void Shake(float strength)
        {
            if (impulse != null && strength > 0f)
                impulse.GenerateImpulseWithVelocity((Random.onUnitSphere + Vector3.down) * strength);
        }

        /// <summary>
        /// Рывок при ударе: отдаётся контроллеру движения по кадрам только в фазе удара (от конца замаха до
        /// финальной позы) — на замахе и во время заряда куб стоит на месте.
        /// Положительный <see cref="AttackStepConfig.Lunge"/> — вперёд, отрицательный — шаг назад.
        /// </summary>
        public Vector3 ConsumeLunge(Vector3 forward)
        {
            var recoil = ConsumeRecoil() + ConsumeRiposteMove();
            // Отрицательный выпад — шаг назад. У удара с подскоком выпад отдаётся полётом.
            if (attacking == null || LeapStep || Charging || Mathf.Abs(step.Lunge) < 1e-4f)
                return recoil;
            var strikeStart = step.Windup;
            var t = Mathf.Clamp01((attackTime - strikeStart) / Mathf.Max(0.0001f, StrikeEnd - strikeStart));
            var target = step.Lunge * (1f - (1f - t) * (1f - t));
            var delta = target - lungeDone;
            lungeDone = target;
            return forward * delta + recoil;
        }

        /// <summary>Сдвиг отдачи выстрела за кадр: быстрый толчок назад с замедлением, всего Recoil метров.</summary>
        private Vector3 ConsumeRecoil()
        {
            if (recoilElapsed >= recoilDuration || recoilVector == Vector3.zero)
                return Vector3.zero;
            recoilElapsed += Time.deltaTime;
            var k = EaseOut(Mathf.Clamp01(recoilElapsed / recoilDuration));
            var delta = recoilVector * (k - recoilDone);
            recoilDone = k;
            return delta;
        }

        // ------------------------------------------------------------------ попадания

        private void DetectHits()
        {
            var center = transform.position + Vector3.up * playerConfig.ColliderHeight * 0.5f;
            var forward = controller.Forward;
            var count = Physics.OverlapSphereNonAlloc(center, step.Range + 0.5f, overlap, ~(1 << gameObject.layer),
                QueryTriggerInteraction.Collide);
            var worldMask = MeleeLine.WorldMask(gameObject.layer);
            for (int i = 0; i < count; i++)
            {
                var target = overlap[i].GetComponentInParent<IHittable>();
                if (target == null || hitThisSwing.Contains(target))
                    continue;
                var to = overlap[i].ClosestPoint(center) - center;
                to.y = 0;
                if (to.magnitude > step.Range)
                    continue;
                // Угол — на центр цели: у узкого сектора (рубящий удар) угол на ближайшую точку вплотную
                // к цели "уезжает" вбок, и удар промахивался. Цель почти вплотную задевается всегда.
                var toCenter = overlap[i].bounds.center - center;
                toCenter.y = 0;
                var veryClose = to.magnitude < 0.6f;
                if (!veryClose && toCenter.sqrMagnitude > 0.0001f && Vector3.Angle(forward, toCenter) > step.Arc * 0.5f)
                    continue;
                // Не сквозь стены и не по цели на 2+ блока выше или ниже.
                if (!MeleeLine.Reaches(transform.position, playerConfig.ColliderHeight, overlap[i].bounds, worldMask))
                    continue;

                hitThisSwing.Add(target);
                var weapon = attacking.Item;
                var color = palette.Get(weapon.Color);
                var direction = to.sqrMagnitude > 0.0001f ? to.normalized : forward;
                // Не тем оружием (ящики — только мечом): цель лишь вздрагивает, без урона и фриз-кадров.
                if (HitGate.Deflects(target, weapon.Id, direction, color))
                {
                    controller.Deformer.Impulse(-0.6f);
                    continue;
                }

                var result = StatusDamage.Scale(session.PlayerStatus, target, Upgraded(WithCharge(rules.Calculate(weapon, step, target.ColorId)), UpgradeId(weapon)));
                target.ReceiveHit(new HitInfo
                {
                    Damage = result.Damage,
                    ColorBonus = result.ColorBonus,
                    WeaponColor = color,
                    Direction = direction,
                    Point = target.HitPoint,
                    Knockback = step.Knockback * ChargeKnockback,
                    WeaponId = weapon.Id,
                    Reaction = weapon.HitReaction,
                    Poise = Poise.HitAmount(combatConfig.Poise, weapon, step.Poise)
                });
                if (HitGate.ShowsDamage(target))
                {
                    events.Publish(new DamageDealt(target.HitPoint, result.Damage, result.Effect, color));
                    // Звук — в момент контакта (вместе с фриз-кадрами), с учётом цвета цели.
                    GameAudio.Hit(weapon, result.Effect, target.HitPoint);
                }

                // Оглушение удара и яд оружия (кинжалы).
                ApplyHitEffects(target, weapon, step);

                // Двойной удар кинжалами: клинки сошлись крестом — вспышка «X» на цели (одна на удар).
                if (step.Motion == AttackMotion.DoubleStab && !crossFlashed)
                {
                    crossFlashed = true;
                    CrossFlash.Spawn(Vector3.Lerp(center, target.HitPoint, 0.6f) + Vector3.up * 0.2f, color);
                }

                // Импакт: толчок камеры по направлению удара и фриз-кадры, у финального удара сильнее.
                var weight = Mathf.Max(1f, step.Knockback);
                if (impulse != null && combatConfig.HitShake > 0f)
                    impulse.GenerateImpulseWithVelocity((controller.Forward + Vector3.down * 0.5f) * (combatConfig.HitShake * weight));
                controller.Deformer.Impulse(-1.2f * weight);
                if (combatConfig.HitStop > 0f)
                    StartHitStop(combatConfig.HitStop * weight);
            }
        }

        /// <summary>Фриз-кадры: время стоит, пока не истечёт таймер по реальному времени кадров.</summary>
        private void StartHitStop(float duration)
        {
            hitStopTimer = Mathf.Max(hitStopTimer, duration);
            GameTimeScale.SetFrozen(true);
        }

        private void UpdateHitStop()
        {
            if (hitStopTimer <= 0f)
                return;
            hitStopTimer -= Time.unscaledDeltaTime;
            if (hitStopTimer <= 0f)
                GameTimeScale.SetFrozen(false);
        }

        private void OnDisable()
        {
            if (hitStopTimer > 0f)
            {
                hitStopTimer = 0f;
                GameTimeScale.SetFrozen(false);
            }

            EndRiposte();
        }

        // ------------------------------------------------------------------ позы рук

        /// <summary>Позы рук идут по реальному времени: сцена подбора предмета, пока мир стоит.</summary>
        public bool UnscaledTime { get; set; }

        /// <summary>
        /// Радость в сцене подбора 0..1: оружие поднимается над головой (вторая рука — чуть вверх), 0 — обычные позы.
        /// </summary>
        public float Cheer { get; set; }

        private readonly Pose?[] groundPoses = new Pose?[2];

        /// <summary>
        /// Оружие не в руках, а в мире (главное меню: меч воткнут в землю, щит прислонён, ночью лежат рядом) — 1;
        /// 0 — в руках. Между ними предмет летит дугой (<see cref="GroundArc"/>): персонаж подбирает его.
        /// </summary>
        public float GroundWeight { get; set; }

        /// <summary>Высота дуги подбора с земли, м.</summary>
        public float GroundArc { get; set; } = 0.4f;

        /// <summary>
        /// Где лежит предмет руки <paramref name="hand"/> при <see cref="GroundWeight"/> = 1: мировая поза сокета (ось +Y — вдоль
        /// клинка от рукояти). null — предмет остаётся в руке.
        /// </summary>
        public void SetGroundPose(Hand hand, Pose? pose) => groundPoses[(int)hand] = pose;

        /// <summary>Что сейчас в руке: id предмета (оружие справа, вторая рука — слева), null — пусто.</summary>
        public string HeldId(Hand hand)
        {
            var h = hands[(int)hand];
            return h?.Visual != null ? (hand == Hand.Right ? session.Inventory.Active?.Id : h.Item?.Id) : null;
        }

        /// <summary>Тип предмета в руке (меню выбирает позу: щит прислоняется, оружие втыкается).</summary>
        public ItemConfig HeldConfig(Hand hand)
        {
            var h = hands[(int)hand];
            return h?.Visual != null ? (hand == Hand.Right ? session.Inventory.Active?.Config : h.Item) : null;
        }

        /// <summary>Положить предмет на землю / поднять (<see cref="GroundWeight"/>): поверх позы руки, в мировых координатах.</summary>
        private void ApplyGroundPose(HandState hand)
        {
            var ground = groundPoses[(int)hand.Hand];
            var w = Mathf.Clamp01(GroundWeight);
            if (w <= 0f || !ground.HasValue || hand.Visual == null)
                return;
            var g = ground.Value;
            var inHand = hand.Socket.position;
            var arc = 4f * w * (1f - w) * GroundArc;
            hand.Socket.position = Vector3.Lerp(inHand, g.position, w) + Vector3.up * arc;
            hand.Socket.rotation = Quaternion.Slerp(hand.Socket.rotation, g.rotation, w);
            if (hand.Trail != null)
                hand.Trail.Emitting = false;
        }

        private void LateUpdate()
        {
            if (playerConfig == null || controller == null)
                return;
            if (!charge.Active)
                StopChargeMotes();
            var deformer = controller.Deformer;
            var dt = UnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
            // Изгиб куба на цель ствола задаёт поза стрелкового оружия (GunPose); без неё — ноль.
            AimBodyPitch = 0f;
            AimEyeLift = 0f;
            foreach (var hand in hands)
            {
                if (hand.Socket == null)
                    continue;
                Pose pose;
                var gunHand = attacking != hand && hand.Item != null && hand.Item.IsRanged && hand.Visual != null;
                var riposting = TryRipostePose(hand, out var ripostePose);
                if (riposting)
                    pose = ripostePose;
                else if (InStep(hand))
                    pose = AttackPose(hand, StepT);
                else if (gunHand)
                    pose = GunPose(hand);
                else if (ShieldAttacking && hand.Item != null && hand.Item.Kind == ItemKind.Weapon)
                    pose = WeaponAsidePose(hand);
                else if (Blocking && hand.Item?.Kind == ItemKind.Shield && hand.Holding)
                    pose = BlockPose(hand);
                else if (GuardBlocking && hand.Visual != null)
                    pose = GuardPose(hand);
                else
                    pose = RestPose(hand);
                if (Cheer > 0f && attacking != hand)
                    pose = Blend(pose, CheerPose(hand), Cheer);

                // Плавный возврат после отмены удара и при смене позы.
                var k = InStep(hand) || gunHand || riposting ? 1f : 1f - Mathf.Exp(-dt * 25f);
                if (hand.ResetPose)
                {
                    k = 1f;
                    hand.ResetPose = false;
                }

                hand.Current = k >= 1f ? pose : AroundBody(hand.Current, pose, k);
                hand.Socket.localPosition = deformer.DeformPoint(hand.Current.position);
                hand.Socket.localRotation = deformer.DeformRotation(hand.Current.position) * hand.Current.rotation;
                if (gunHand)
                    UpdateGunModel(hand);
                if (hand.Trail != null)
                {
                    hand.Trail.Emitting = TrailEmitting(hand);
                    // Заряженный удар после отпускания: широкая дуга с двойной кромкой и шлейфом мотов.
                    hand.Trail.Boost = attacking == hand && charge.Full && !charge.Active ? Mathf.Max(0.6f, charge.Bonus) : 0f;
                    if (step != null && hand.Item != null)
                        hand.Trail.MaxRadius = hand.Item.TrailRange > 0f ? hand.Item.TrailRange : step.Range;
                }

                ApplyGroundPose(hand);
            }
        }

        private Pose RestPose(HandState hand)
        {
            var s = hand.Side;
            if (hand.Item == null)
                return new Pose(new Vector3(0.64f * s, 0.38f, 0.12f), Quaternion.identity);
            if (hand.Item.Kind == ItemKind.Shield)
                return new Pose(new Vector3(0.68f * s, 0.58f, 0.12f), Quaternion.Euler(0f, 55f * s, 0f));
            // Кинжалы — раньше двуручного: у левого кинжала нет своей второй руки, но он не двуручный.
            if (DaggerHand(hand) && hand.Visual != null)
                return DaggerRestPose(hand);
            if (hand.Item.Kind == ItemKind.Weapon && TwoHanded(hand.Item))
                return new Pose(new Vector3(0.5f * s, 0.45f, 0.35f), Quaternion.Euler(40f, 0f, 30f * -s));
            if (hand.Item.Kind == ItemKind.Weapon && hand.Visual != null)
                return new Pose(new Vector3(0.7f * s, 0.42f, 0.12f), Quaternion.Euler(18f, 0f, -24f * s));
            return new Pose(new Vector3(0.64f * s, 0.38f, 0.12f), Quaternion.identity);
        }

        /// <summary>Кинжал в руке: левый — предмет с блоком второй рукой, правый — оружие, чья вторая рука такая.</summary>
        private bool DaggerHand(HandState hand)
        {
            var item = hand?.Item;
            if (item == null || item.Kind != ItemKind.Weapon)
                return false;
            return item.Guard != null || items.OffhandOf(item)?.Guard != null;
        }

        /// <summary>
        /// Покой с кинжалами: по бокам куба, клинки вперёд с наклоном ~20° вверх. При ходьбе кинжалы по очереди
        /// покачиваются вперёд-назад в такт шагам (<see cref="PlayerController.Steps"/>), руки — в противофазе.
        /// </summary>
        private Pose DaggerRestPose(HandState hand)
        {
            var s = hand.Side;
            var steps = controller != null ? controller.Steps : null;
            var swing = steps != null ? Mathf.Sin(steps.Phase) * steps.Weight * s : 0f;
            var pos = new Vector3(0.72f * s, 0.44f, 0.12f + 0.12f * swing);
            var tilt = (20f + 8f * swing) * Mathf.Deg2Rad;
            var dir = new Vector3(0.06f * s, Mathf.Sin(tilt), Mathf.Cos(tilt)).normalized;
            return new Pose(pos, Quaternion.FromToRotation(Vector3.up, dir));
        }

        /// <summary>Радость: оружие в правой руке поднято над головой (клинок остриём вверх), щит чуть приподнят сбоку.</summary>
        private Pose CheerPose(HandState hand)
        {
            var s = hand.Side;
            if (hand.Item != null && hand.Item.Kind == ItemKind.Shield)
                return new Pose(new Vector3(0.7f * s, 0.78f, 0.18f), Quaternion.Euler(-10f, 50f * s, 12f * s));
            if (hand.Visual == null)
                return new Pose(new Vector3(0.66f * s, 0.62f, 0.12f), Quaternion.identity);
            // Ружьё — над головой стволом вперёд-вверх.
            if (hand.Item != null && hand.Item.IsRanged)
                return new Pose(new Vector3(0.12f * s, 1.22f, 0.05f), Quaternion.Euler(-30f, 0f, 0f));
            return new Pose(new Vector3(0.62f * s, 0.92f, 0.08f), Quaternion.Euler(-12f, 0f, -12f * s));
        }

        private static Pose Blend(Pose from, Pose to, float k) =>
            new Pose(Vector3.Lerp(from.position, to.position, k), Quaternion.Slerp(from.rotation, to.rotation, k));

        private static Pose BlockPose(HandState hand)
        {
            return new Pose(new Vector3(0.12f * hand.Side, 0.56f, 0.72f), Quaternion.identity);
        }

        /// <summary>Блок кинжалами: рукояти перед кубом по бокам, клинки вверх и внутрь — скрещены буквой «X».</summary>
        private static Pose GuardPose(HandState hand)
        {
            var s = hand.Side;
            var dir = new Vector3(-0.62f * s, 0.78f, 0.08f).normalized;
            return new Pose(new Vector3(0.36f * s, 0.5f, 0.78f + 0.04f * s), Quaternion.FromToRotation(Vector3.up, dir));
        }

        /// <summary>
        /// Рука участвует в идущем ударе: рука серии — всегда, вторая рука — в ударах кинжалами, где она бьёт или
        /// отводится (<see cref="AttackMotion.OffStab"/>, <see cref="AttackMotion.DoubleStab"/>).
        /// </summary>
        private bool InStep(HandState hand)
        {
            if (attacking == null || step == null || hand == null)
                return false;
            if (hand == attacking)
                return true;
            return hand.Visual != null && (step.Motion == AttackMotion.OffStab || step.Motion == AttackMotion.DoubleStab ||
                                           step.Motion == AttackMotion.DownStab);
        }

        /// <summary>Рука бьёт в идущем ударе (след клинка): в уколе левым рука серии только отведена.</summary>
        private bool StrikesWith(HandState hand)
        {
            if (!InStep(hand))
                return false;
            return step.Motion != AttackMotion.OffStab || hand != attacking;
        }

        private Pose AttackPose(HandState hand, float t)
        {
            var rest = RestPose(hand);
            var a = step.ActiveFrom;
            var b = step.ActiveTo;
            // Заряд: оружие стоит на пике замаха (начало траектории удара).
            if (Charging)
                return ArcPose(hand, 0f);
            if (t < a)
            {
                var start = ArcPose(hand, 0f);
                var u = EaseOut(t / Mathf.Max(0.0001f, a));
                return AroundBody(hand.WindupFrom, start, u);
            }

            // Удар резкий: быстро набирает ход и жёстко встаёт в финальную позу (её держит Hold).
            if (t <= b)
            {
                var u = (t - a) / Mathf.Max(0.0001f, b - a);
                // Удар с подскока сверху (DownStab): руки падают вместе с кубом — ход ускоряется к приземлению.
                return ArcPose(hand, step.Motion == AttackMotion.DownStab ? u * u : EaseOutCubic(u));
            }

            var end = ArcPose(hand, 1f);
            var r = EaseInOut((t - b) / Mathf.Max(0.0001f, 1f - b));
            return AroundBody(end, rest, r);
        }

        /// <summary>
        /// Для автотестов: насколько глубоко клинок в руке заходит внутрь куба (метры, 0 — не заходит).
        /// Проверяются точки вдоль клинка в координатах меша куба (без учёта деформации).
        /// </summary>
        public float BladePenetration(Hand which)
        {
            var hand = hands[(int)which];
            if (hand?.Visual == null || hand.Socket == null || hand.Socket.parent == null)
                return 0f;
            var mesh = hand.Socket.parent;
            var filter = hand.Visual.GetComponentInChildren<MeshFilter>();
            var length = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.max.y : 1f;
            var worst = 0f;
            for (int i = 0; i <= 10; i++)
            {
                var world = hand.Socket.TransformPoint(Vector3.up * (length * i / 10f));
                var p = mesh.InverseTransformPoint(world);
                // Куб уже меша 1×1 по ширине тела (CubeDeformer.Width).
                var half = 0.5f * (controller.Deformer != null ? controller.Deformer.Width : 1f);
                var depth = Mathf.Min(half - Mathf.Abs(p.x), half - Mathf.Abs(p.z), p.y, 1f - p.y);
                worst = Mathf.Max(worst, depth);
            }

            return worst;
        }

        /// <summary>Радиус вокруг оси куба, ближе которого рука не подходит (куб 1×1, угол — 0.71 от центра).</summary>
        public const float BodyClearance = 0.74f;

        /// <summary>
        /// Переход между позами руки по дуге вокруг куба, а не напрямую: угол вокруг вертикальной оси
        /// интерполируется линейно (путь идёт через перед куба), радиус не меньше <see cref="BodyClearance"/>,
        /// поэтому меч не проходит сквозь тело на замахе и возврате.
        /// </summary>
        public static Pose AroundBody(Pose from, Pose to, float k)
        {
            var a0 = Mathf.Atan2(from.position.x, from.position.z) * Mathf.Rad2Deg;
            var a1 = Mathf.Atan2(to.position.x, to.position.z) * Mathf.Rad2Deg;
            var r0 = new Vector2(from.position.x, from.position.z).magnitude;
            var r1 = new Vector2(to.position.x, to.position.z).magnitude;
            var angle = Mathf.Lerp(a0, a1, k) * Mathf.Deg2Rad;
            var radius = Mathf.Lerp(r0, r1, k);
            // Посередине пути держим руку снаружи тела, у концов — как задано позами.
            var bulge = Mathf.Sin(k * Mathf.PI);
            radius = Mathf.Max(radius, Mathf.Lerp(Mathf.Min(r0, r1), BodyClearance, bulge));
            var y = Mathf.Lerp(from.position.y, to.position.y, k);
            var pos = new Vector3(Mathf.Sin(angle) * radius, y, Mathf.Cos(angle) * radius);
            return new Pose(pos, Quaternion.Slerp(from.rotation, to.rotation, k));
        }

        /// <summary>Траектория удара, p = 0..1 — от начала замаха до конца удара. Координаты меша: +Z вперёд, +X вправо.</summary>
        private Pose ArcPose(HandState hand, float p)
        {
            if (hand.Item != null && hand.Item.Kind == ItemKind.Shield)
                return ShieldArcPose(hand, p);
            var s = hand.Side;
            switch (step.Motion)
            {
                case AttackMotion.SlashRight:
                case AttackMotion.SlashLeft:
                {
                    // Горизонтальный взмах широкой дугой перед кубом. SlashLeft — слева направо, SlashRight — справа налево.
                    // Tilt наклоняет плоскость: взмах начинается выше и заканчивается ниже.
                    var leftToRight = step.Motion == AttackMotion.SlashLeft;
                    var from = leftToRight ? -115f : 115f;
                    var to = leftToRight ? 100f : -100f;
                    var yaw = Mathf.Lerp(from, to, p) * Mathf.Deg2Rad;
                    var tilt = Mathf.Sin(step.Tilt * Mathf.Deg2Rad) * (1f - 2f * p);
                    var dir = new Vector3(Mathf.Sin(yaw), -0.04f + tilt * 0.8f, Mathf.Cos(yaw)).normalized;
                    // Радиус дуги больше полудиагонали куба (0.71): рукоять проходит снаружи углов.
                    var pos = new Vector3(0f, 0.5f + tilt * 0.25f, 0f) + new Vector3(dir.x, 0f, dir.z) * 0.78f;
                    return new Pose(pos, Quaternion.FromToRotation(Vector3.up, dir));
                }
                case AttackMotion.Chop:
                {
                    // Высоко над головой и вниз перед кубом: ось дуги над передним верхним ребром,
                    // поэтому рукоять всё время снаружи тела.
                    // Рукоять идёт по дуге вокруг точки перед верхом куба: от высоко над головой до ~0.25 над полом
                    // впереди. Клинок поворачивается быстрее рукояти и в конце смотрит вперёд, чуть вниз.
                    var gripAngle = Mathf.Lerp(-30f, 135f, p) * Mathf.Deg2Rad;
                    var pos = new Vector3(0.18f * s, 0.8f, 0.45f) + new Vector3(0f, Mathf.Cos(gripAngle), Mathf.Sin(gripAngle)) * 0.75f;
                    var bladeAngle = Mathf.Lerp(-10f, 100f, p) * Mathf.Deg2Rad;
                    var dir = new Vector3(0f, Mathf.Cos(bladeAngle), Mathf.Sin(bladeAngle));
                    return new Pose(pos, Quaternion.FromToRotation(Vector3.up, dir));
                }
                case AttackMotion.Thrust:
                {
                    // Укол: клинок отведён назад у бока куба, затем прямой выпад вперёд. Пока рука у бока,
                    // она снаружи грани (|x| ≥ 0.64), к оси куба сходится только перед ним — клинок не входит в тело.
                    var z = Mathf.Lerp(-0.3f, 1.05f, p);
                    var inward = Mathf.Clamp01((z - 0.55f) / 0.5f);
                    var pos = new Vector3(Mathf.Lerp(0.64f, 0.3f, inward) * s, Mathf.Lerp(0.5f, 0.46f, p), z);
                    // Клинок смотрит вперёд и чуть к оси куба, на отводе — немного вверх.
                    var dir = new Vector3(-0.1f * s, Mathf.Lerp(0.12f, 0f, p), 1f).normalized;
                    return new Pose(pos, Quaternion.FromToRotation(Vector3.up, dir));
                }
                case AttackMotion.Stab:
                    return StabPose(s, p);
                case AttackMotion.OffStab:
                {
                    // Бьёт вторая рука; рука серии отходит к груди сбоку, клинком вперёд-вверх.
                    if (hand != attacking)
                        return StabPose(s, p);
                    var pos = new Vector3(0.72f * s, Mathf.Lerp(0.5f, 0.6f, p), Mathf.Lerp(0.1f, -0.15f, p));
                    var dir = new Vector3(-0.1f * s, 0.55f, 0.8f).normalized;
                    return new Pose(pos, Quaternion.FromToRotation(Vector3.up, dir));
                }
                case AttackMotion.DoubleStab:
                {
                    // Оба клинка отведены назад у боков → рывок вперёд, клинки входят в цель с двух сторон под небольшим
                    // углом к оси (до p = 0.55) → дожим: руки чуть глубже, клинки остаются в цели (позу держит Hold) и
                    // не расходятся. Пока рука у бока, она снаружи грани.
                    const float meet = 0.55f;
                    var q = EaseOut(Mathf.Clamp01(p / meet));
                    var z = Mathf.Lerp(-0.3f, 1.1f, q);
                    var inward = Mathf.Clamp01((z - 0.55f) / 0.55f);
                    var cross = new Vector3(Mathf.Lerp(0.76f, 0.24f, inward) * s, Mathf.Lerp(0.62f, 0.52f, q), z);
                    var dir = Vector3.Slerp(new Vector3(0.05f * s, 0.35f, 1f).normalized, new Vector3(-0.32f * s, 0.02f, 1f).normalized, q);
                    var r = EaseOut(Mathf.Clamp01((p - meet) / (1f - meet)));
                    var pos = cross + new Vector3(-0.03f * s, -0.02f, 0.1f) * r;
                    return new Pose(pos, Quaternion.FromToRotation(Vector3.up, dir));
                }
                case AttackMotion.DownStab:
                {
                    // Удар с подскока обеими руками: кинжалы обратным хватом подняты над головой остриём вниз; на подъёме
                    // прыжка руки уходят вперёд над целью (до p = 0.4), на падении клинки почти отвесно втыкаются в
                    // врага сверху перед кубом. Ход руки ускоряется к земле (u² в AttackPose).
                    const float apex = 0.4f;
                    // Над головой рука впереди передней грани и высоко: клинок вниз не проходит сквозь куб.
                    var high = new Vector3(0.36f * s, 1.72f, 0.45f);
                    var over = new Vector3(0.3f * s, 1.78f, 0.82f);
                    var low = new Vector3(0.26f * s, 0.85f, 1.1f);
                    var near = new Vector3(0.1f * s, -1f, 0.45f).normalized;
                    var down = new Vector3(-0.04f * s, -1f, 0.1f).normalized;
                    if (p < apex)
                    {
                        var q = EaseOut(p / apex);
                        return new Pose(Vector3.Lerp(high, over, q), Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(near, down, q * 0.5f)));
                    }

                    var k = (p - apex) / (1f - apex);
                    var drop = Vector3.Lerp(over, low, k);
                    return new Pose(drop, Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(near, down, 0.5f + 0.5f * k)));
                }
                default: // Punch
                {
                    var back = new Vector3(0.62f * s, 0.4f, -0.12f);
                    var hit = new Vector3(0.22f * s, 0.48f, 0.95f);
                    return new Pose(Vector3.Lerp(back, hit, p), Quaternion.identity);
                }
            }
        }

        /// <summary>
        /// Укол кинжалом (<see cref="AttackMotion.Stab"/>): клинок глубоко отведён назад у бока, затем прямой выпад
        /// дальше и ниже, чем у меча. Рука снаружи грани, пока у бока (|x| ≥ 0.64), к оси сходится только перед кубом.
        /// </summary>
        private static Pose StabPose(float s, float p)
        {
            var z = Mathf.Lerp(-0.42f, 1.15f, p);
            var inward = Mathf.Clamp01((z - 0.55f) / 0.5f);
            var pos = new Vector3(Mathf.Lerp(0.7f, 0.28f, inward) * s, Mathf.Lerp(0.56f, 0.48f, p), z);
            var dir = new Vector3(-0.12f * s, Mathf.Lerp(0.25f, -0.02f, p), 1f).normalized;
            return new Pose(pos, Quaternion.FromToRotation(Vector3.up, dir));
        }

        private static float EaseOut(float x) => 1f - (1f - x) * (1f - x);
        private static float EaseOutCubic(float x) => 1f - (1f - x) * (1f - x) * (1f - x);
        private static float EaseInOut(float x) => x * x * (3f - 2f * x);

        private sealed class HandState
        {
            public readonly Hand Hand;
            public readonly Transform Socket;
            public readonly float Side;
            public ItemConfig Item;

            /// <summary>Чьи апгрейды у предмета в руке: свой id или id оружия, чья это вторая рука (щит меча).</summary>
            public string UpgradeOwner;
            public GameObject Visual;

            /// <summary>Доля прицела стрелкового оружия 0..1 (0 — поза покоя).</summary>
            public float GunAim;

            /// <summary>Доля позы блока стрелкового оружия 0..1 (0 — не поднято).</summary>
            public float GunBlock;

            /// <summary>Наклон ствола к цели по вертикали, градусы (+ — вверх), и наклон последнего выстрела.</summary>
            public float GunPitch;
            public float ShotPitch;
            public WeaponTrail Trail;
            public Pose WindupFrom;
            public bool Holding;
            public bool ResetPose = true;
            public Pose Current = new Pose(Vector3.zero, Quaternion.identity);

            /// <summary>Курок стрелкового оружия в этой руке и время с её последнего выстрела.</summary>
            public readonly GunTrigger Gun = new GunTrigger();
            public float ShotTime = 10f;

            public HandState(Hand hand, Transform socket, float side)
            {
                Hand = hand;
                Socket = socket;
                Side = side;
            }
        }
    }
}
