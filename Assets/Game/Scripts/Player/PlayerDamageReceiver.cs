using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.UI;
using GameCore.Config;
using GameCore.DI;
using GameCore.Events;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Урон по игроку: перекат уворачивает (i-frames), щит в блоке гасит удар спереди за выносливость,
    /// иначе — урон, отбрасывание, сжатие куба, толчок камеры, красная цифра и 2 секунды неуязвимости с миганием.
    /// При смерти куб раскалывается, экран заливается клетками случайного паттерна (<see cref="DeathScreenView"/>,
    /// Configs/DeathScreen.json: половина — цвет убийцы, половина — цвет, которым его надо бить), под закрытым экраном
    /// игрок появляется у последнего костра (или на старте), публикуется <see cref="PlayerRespawned"/>, клетки уходят. Упав ниже <see cref="PlayerController.KillHeight"/>, игрок погибает сразу.
    /// </summary>
    [RequireComponent(typeof(PlayerController))]
    public sealed class PlayerDamageReceiver : GameBehaviour
    {
        private GameSession session;
        private PlayerConfig config;
        private IEventBus events;
        private PlayerController controller;
        private PlayerCombat combat;
        private Renderer[] renderers;
        private float respawnTimer = -1f;
        private GameInput input;
        private float quickCooldown;
        private DeathScreenConfig deathConfig;
        private DeathTimeline deathTimeline;
        private ColorWheel colorWheel;
        private Palette palette;
        private float deathTime = -1f;
        private bool deathRespawned;
        private bool deathFroze;

        // Один на всю игру: не повторяет последние паттерны между смертями.
        private static DeathPatternPicker deathPicker;

        public bool Dead { get; private set; }

        /// <summary>Сколько раз игрок вылечился лечилкой (для автотестов).</summary>
        public int HealCount { get; private set; }

        /// <summary>Сколько раз игрок погиб (для автотестов).</summary>
        public int DeathCount { get; private set; }

        /// <summary>Паттерн экрана последней смерти (для автотестов), null — экран смерти выключен.</summary>
        public string LastDeathPattern { get; private set; }

        /// <summary>Цвета последней смерти: убийца и подсказка (null — нейтральный).</summary>
        public DeathColors LastDeathColors { get; private set; }

        /// <summary>Ход заливки в момент переноса к костру (для автотестов): 1 и больше — экран был закрыт.</summary>
        public float RespawnCoverProgress { get; private set; } = -1f;

        /// <summary>Идёт экран смерти (от раскола до конца раскрытия).</summary>
        public bool DeathScreenActive => deathTime >= 0f;

        /// <summary>Сколько прошло от гибели по часам экрана смерти, -1 — экрана нет.</summary>
        public float DeathScreenTime => deathTime;

        protected override void OnConstruct(IResolver resolver)
        {
            session = resolver.Resolve<GameSession>();
            config = resolver.Resolve<ConfigService>().Load<PlayerConfig>(ConfigKeys.Player);
            events = resolver.Resolve<IEventBus>();
            input = resolver.Resolve<GameInput>();
            var configs = resolver.Resolve<ConfigService>();
            deathConfig = configs.Load<DeathScreenConfig>(DeathScreenConfig.Key);
            deathTimeline = new DeathTimeline(deathConfig);
            colorWheel = new ColorWheel(configs.Load<CombatConfig>(ConfigKeys.Combat));
            palette = resolver.Resolve<Palette>();
        }

        /// <summary>
        /// Быстрые слоты 1–4 (геймпад — крестовина): лечилка восстанавливает долю здоровья и тратит заряд;
        /// после использования — пауза <see cref="HealConfig.Cooldown"/>.
        /// </summary>
        private void UpdateQuickItems()
        {
            if (quickCooldown > 0f)
                quickCooldown -= Time.deltaTime;
            if (input?.QuickItems == null || !session.PlayerControl.Value || !controller.HasControl)
                return;
            // Альтернативная схема геймпада: крестовина только выбирает активный слот (зелёная рамка в HUD),
            // предмет из него — по X (UseItem). Клавиши 1–4 используют предмет сразу, как раньше.
            var pressedOnPad = -1;
            if (input.AltPadScheme)
                for (int i = 0; i < input.QuickItems.Length; i++)
                    if (input.QuickItems[i] != null && input.QuickItems[i].WasPressedThisFrame()
                        && PressedOnPad(input.QuickItems[i]))
                    {
                        input.ActiveQuickSlot = i;
                        pressedOnPad = i;
                        GameAudio.Play("ui.menu_hover");
                    }

            if (quickCooldown > 0f)
                return;
            var useActive = input.AltPadScheme && input.Pressed(GameAction.UseItem);
            for (int i = 0; i < input.QuickItems.Length; i++)
            {
                var pressed = input.QuickItems[i] != null && input.QuickItems[i].WasPressedThisFrame() && i != pressedOnPad;
                if (!pressed && !(useActive && i == input.ActiveQuickSlot))
                    continue;
                var item = session.Inventory.QuickCount > i ? session.Inventory.Get(SlotRef.Quick(i)) : null;
                if (session.UseQuickItem(i) != QuickUseResult.Healed)
                    return;
                HealCount++;
                quickCooldown = item?.Config.Heal?.Cooldown ?? 0.5f;
                // Лечение: куб вытягивается вверх и пружинит, тело светится зелёным,
                // вокруг — спиральные ленты, зелёные искры-квадратики и плюсы, поднимающиеся вверх.
                controller.Deformer.SetSquash(0.2f, 2.5f);
                controller.Deformer.Impulse(0.6f);
                healGlowStart = Time.time;
                ParticleFx.Play(ParticleFx.HealBurst, transform.position, Color.white)?.Follow(transform);
                GameAudio.Play("item.heal");
                return;
            }
        }

        /// <summary>
        /// Нажатие быстрого слота пришло с геймпада. Нажали и отпустили за один кадр — <c>activeControl</c> уже пуст:
        /// тогда судим по активному устройству, иначе короткое нажатие крестовины сразу тратило бы предмет.
        /// </summary>
        private bool PressedOnPad(UnityEngine.InputSystem.InputAction action)
        {
            var control = action.activeControl;
            return control != null ? control.device is UnityEngine.InputSystem.Gamepad : input.UsingGamepad;
        }

        private void Start()
        {
            controller = GetComponent<PlayerController>();
            combat = GetComponent<PlayerCombat>();
        }

        /// <summary>
        /// Удар врага. true — урон прошёл. <paramref name="unblockable"/> — неблокируемый удар: блок его не гасит
        /// (урон целиком) и стоит выносливости больше обычного, сорвать его можно только парированием
        /// (перекат по-прежнему уворачивает). <paramref name="attackerColor"/> — цвет того, кто бьёт: если удар убил,
        /// экран смерти зальётся этим цветом и цветом, которым этого врага надо бить.
        /// </summary>
        public bool ReceiveEnemyHit(float damage, Vector3 from, float knockback, bool unblockable = false, string attackerColor = null)
        {
            if (Dead || controller == null)
                return false;
            if (controller.Invulnerable)
                return false; // увернулся перекатом
            if (combat != null && combat.Riposting)
                return false; // бэкстаб: игрок неуязвим, пока сцена не кончится
            controller.InterruptIdle(); // удар (и принятый блоком) прерывает дыхание и осмотр

            var away = transform.position - from;
            away.y = 0;
            away = away.sqrMagnitude > 0.001f ? away.normalized : -controller.Forward;

            // Блок: удар спереди гасится за выносливость (щит — целиком, дробовик — часть); не хватило — блок пробит.
            // Неблокируемый удар проходит сквозь блок целиком, а выносливости за блок уходит больше обычного.
            if (combat != null && combat.Blocking && unblockable && BlockCovers(-away))
            {
                var pierced = BlockRules.ResolveUnblockable(damage, combat.BlockAbsorb, config.Stamina.BlockStartCost,
                    combat.BlockCostMultiplier, config.Stamina.UnblockableBlockCostMultiplier);
                session.Stamina.TrySpend(pierced.StaminaCost);
                GameAudio.Play("shield.guard_break");
            }
            else if (combat != null && combat.Blocking && BlockCovers(-away))
            {
                // Апгрейд 1: блок дешевле.
                var block = BlockRules.Resolve(damage, combat.BlockAbsorb, session.Stamina.Current.Value,
                    config.Stamina.BlockStartCost, combat.BlockCostMultiplier);
                session.Stamina.TrySpend(block.StaminaCost);
                damage = block.Damage;
                GameAudio.Play(block.Held ? "shield.block" : "shield.guard_break");
                if (block.Held)
                {
                    controller.ApplyKnockback(away * 0.25f * knockback);
                    controller.Deformer.SetSquash(-0.18f, -1f);
                    combat.Shake(0.15f);
                    if (damage <= 0f)
                        return false;
                }
            }

            if (!session.Vitals.TryHit(damage, out var dealt))
                return false;

            controller.ApplyKnockback(away * config.HitKnockback * knockback);
            controller.Deformer.SetSquash(-0.3f, -2f);
            var local = Quaternion.Inverse(controller.Body.rotation) * away;
            controller.Deformer.Impulse(-0.5f, new Vector2(local.x, local.z) * 4f);
            combat?.Shake(0.45f);
            events.Publish(new DamageDealt(transform.position + Vector3.up * 1.1f, dealt, ColorsAction.Combat.ColorEffect.Neutral, Color.red, true));
            CrackSound();

            if (session.Vitals.Health.IsDead)
                Die(attackerColor);
            return true;
        }

        /// <summary>
        /// Урон от падения с высоты <paramref name="height"/> по ступеням <see cref="FallDamageConfig"/>, поднятым на высоту прыжка:
        /// ни перекат, ни щит, ни неуязвимость после удара его не гасят. true — урон прошёл.
        /// </summary>
        public bool ReceiveFallDamage(float height)
        {
            if (Dead || controller == null)
                return false;
            var fraction = config.FallDamageFraction(height);
            if (fraction <= 0f)
                return false;

            var health = session.Vitals.Health;
            var damage = fraction >= 1f ? health.Current.Value : health.Max * fraction;
            if (session.Vitals.TakeFallDamage(damage) <= 0f)
                return false;

            controller.Deformer.SetSquash(-0.4f, -3f);
            combat?.Shake(0.35f + 0.3f * fraction);
            events.Publish(new DamageDealt(transform.position + Vector3.up * 1.1f, damage, ColorsAction.Combat.ColorEffect.Neutral, Color.red, true));
            CrackSound();

            if (health.IsDead)
                Die();
            return true;
        }

        /// <summary>Трещина: чем меньше здоровья, тем глубже звук (3 варианта). Смертельный удар — без трещины, звучит раскол.</summary>
        private void CrackSound()
        {
            var health = session.Vitals.Health;
            if (health.IsDead)
                return;
            var f = health.Fraction;
            GameAudio.PlayIndex("player.damage", f > 0.66f ? 0 : f > 0.33f ? 1 : 2);
        }

        private bool BlockCovers(Vector3 towardAttacker)
        {
            // Щит может быть второй рукой меча и не лежать в инвентаре: угол блока знает бой.
            var angle = combat != null ? combat.BlockAngle : null;
            if (angle == null)
                return false;
            return Vector3.Angle(controller.Forward, towardAttacker) <= angle.Value * 0.5f;
        }

        private void Die(string killerColor = null)
        {
            Dead = true;
            controller.Frozen = true;
            // Начатый удар не доигрывается: иначе расколотый куб продолжал бы наносить урон.
            if (combat != null)
                combat.CancelAttack();
            SetVisible(false);
            // Утонул — звук утопления уже играет (Water), раскола нет.
            if (!GameAudio.Drowning)
                GameAudio.Play("player.death");
            var screen = deathConfig != null && deathConfig.Enabled && StartDeathScreen(killerColor);
            Debris.Burst(transform.position + Vector3.up * 0.5f, new Color(0.62f, 0.63f, 0.65f), 16, 0.24f, 5f,
                screen ? deathTimeline.CoverEnd : config.RespawnDelay);
            if (!screen)
                respawnTimer = config.RespawnDelay;
            DeathCount++;
        }

        /// <summary>Случайный паттерн заливки (не из последних), цвета убийцы и подсказки, точка гибели на экране.</summary>
        private bool StartDeathScreen(string killerColor)
        {
            deathPicker ??= new DeathPatternPicker(deathConfig.Patterns, deathConfig.AvoidRecent, new System.Random());
            var pattern = deathPicker.Next();
            if (pattern == null)
                return false;
            var colors = DeathColors.Resolve(colorWheel, killerColor);
            var killer = colors.Killer != null ? palette.Get(colors.Killer) : Palette.Parse(deathConfig.NeutralColor);
            var counter = colors.Counter != null ? palette.Get(colors.Counter) : Palette.Parse(deathConfig.NeutralCounterColor);
            var camera = Camera.main;
            Vector2 origin = camera != null ? (Vector2)camera.WorldToViewportPoint(transform.position + Vector3.up * 0.5f) : new Vector2(0.5f, 0.5f);
            origin = new Vector2(Mathf.Clamp01(origin.x), Mathf.Clamp01(origin.y));
            DeathScreenView.Ensure().Begin(pattern, deathConfig, killer, counter, origin, Random.Range(0, 100000),
                Random.value < 0.5f, Random.value < 0.5f);
            LastDeathPattern = pattern.Id;
            LastDeathColors = colors;
            RespawnCoverProgress = -1f;
            deathTime = 0f;
            deathRespawned = false;
            return true;
        }

        /// <summary>Игрок у костра (или на старте) с полным здоровьем, выносливостью и флягами.</summary>
        private void Respawn()
        {
            controller.Teleport(controller.SpawnPoint ?? Vector3.zero, controller.SpawnYaw);
            session.Vitals.Revive();
            session.Stamina.Restore();
            session.RefillConsumables();
            Dead = false;
            events.Publish(new PlayerRespawned());
        }

        /// <summary>
        /// Экран смерти: заливка по ходу <see cref="DeathTimeline"/>; когда экран закрыт — перенос к костру
        /// (камера там же прыгает к игроку), управление возвращается на середине раскрытия.
        /// </summary>
        private void UpdateDeathScreen()
        {
            deathTime += Time.deltaTime;
            var view = DeathScreenView.Instance;
            view?.SetProgress(deathTimeline.Progress(deathTime));
            if (!deathRespawned && deathTimeline.Covered(deathTime))
            {
                deathRespawned = true;
                RespawnCoverProgress = deathTimeline.Progress(deathTime);
                Respawn();
                deathFroze = true; // управление — позже, на раскрытии
            }

            if (deathRespawned && deathFroze && deathTime >= deathTimeline.ControlTime)
            {
                deathFroze = false;
                controller.Frozen = false;
            }

            if (deathTimeline.Done(deathTime))
            {
                view?.Hide();
                deathTime = -1f;
            }
        }

        private void Update()
        {
            if (session == null)
                return;
            if (respawnTimer >= 0f)
            {
                respawnTimer -= Time.deltaTime;
                if (respawnTimer < 0f)
                {
                    controller.Frozen = false;
                    Respawn();
                }

                return;
            }

            if (deathTime >= 0f)
            {
                UpdateDeathScreen();
                if (Dead)
                    return;
            }

            if (!Dead && controller != null && transform.position.y < controller.KillHeight)
            {
                session.Vitals.Kill();
                Die();
            }

            if (!Dead && controller != null)
                UpdateQuickItems();

            SetVisible(!Dead);
            // Мигание во время неуязвимости после урона: тело пульсирует белым свечением.
            var invulnerable = session.Vitals.Invulnerable && !Dead;
            ApplyBlink(invulnerable ? config.Health.BlinkAmount(Time.time) : 0f,
                Dead ? 0f : config.Health.HealGlowAmount(Time.time - healGlowStart));
        }

        /// <summary>Цвет свечения тела при лечении.</summary>
        private static readonly Color HealColor = new Color(0.45f, 1f, 0.3f, 1f);

        private float healGlowStart = -100f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private Renderer bodyRenderer;
        private MaterialPropertyBlock blinkBlock;
        private Color bodyColor;
        private Color bodyEmission;
        private float blinkApplied;
        private float healApplied;

        // Свечение тела в цвет подобранного предмета (сцена подбора): цвет, подкраска 0..1 и яркость emission.
        private Color pickupGlowColor;
        private float pickupTint;
        private float pickupEmission;
        private float pickupApplied;

        /// <summary>
        /// Свечение тела цветом <paramref name="color"/> (сцена подбора предмета): <paramref name="tint"/> — насколько
        /// цвет тела тянется к нему (0..1), <paramref name="emission"/> — яркость свечения. Нули — выключить.
        /// </summary>
        public void SetPickupGlow(Color color, float tint, float emission)
        {
            pickupGlowColor = color;
            pickupTint = Mathf.Clamp01(tint);
            pickupEmission = Mathf.Max(0f, emission);
        }

        /// <summary>
        /// Белое свечение тела (подматериал 0, глаза не трогаем) и оружия в руках: цвет тянется к белому,
        /// emission даёт bloom. Материалам нужен _EMISSION — берём светящиеся копии (<see cref="GlowMaterials"/>).
        /// <paramref name="heal"/> (0..1) — зелёное свечение тела после лечения, складывается с миганием.
        /// </summary>
        private void ApplyBlink(float amount, float heal)
        {
            var glow = config.Health.BlinkGlow;
            if (amount > 0f || blinkApplied > 0f)
                foreach (var visual in controller.Body.GetComponentsInChildren<ItemVisual>(true))
                    visual.SetBlink(amount, glow);

            if (bodyRenderer == null)
            {
                bodyRenderer = controller.Deformer != null ? controller.Deformer.GetComponent<Renderer>() : null;
                if (bodyRenderer == null)
                    return;
                var material = bodyRenderer.sharedMaterial;
                bodyColor = material != null && material.HasProperty(BaseColorId) ? material.GetColor(BaseColorId) : Color.gray;
                // Своё свечение материала (если включено) — вспышка добавляется к нему, а не затирает.
                bodyEmission = material != null && material.IsKeywordEnabled("_EMISSION") && material.HasProperty(EmissionColorId)
                    ? material.GetColor(EmissionColorId)
                    : Color.black;
                GlowMaterials.EnsureEmission(bodyRenderer);
                blinkBlock = new MaterialPropertyBlock();
            }

            var pickup = pickupTint + pickupEmission;
            if (Mathf.Approximately(amount, blinkApplied) && Mathf.Approximately(heal, healApplied)
                && Mathf.Approximately(pickup, pickupApplied))
                return;
            blinkApplied = amount;
            healApplied = heal;
            pickupApplied = pickup;
            var health = config.Health;
            var color = Color.Lerp(bodyColor, HealColor, heal * health.HealGlowStrength);
            color = Color.Lerp(color, pickupGlowColor, pickupTint);
            bodyRenderer.GetPropertyBlock(blinkBlock, 0);
            blinkBlock.SetColor(BaseColorId, Color.Lerp(color, Color.white, amount));
            blinkBlock.SetColor(EmissionColorId,
                bodyEmission + Color.white * (amount * glow) + HealColor * (heal * health.HealGlow)
                + pickupGlowColor * pickupEmission);
            bodyRenderer.SetPropertyBlock(blinkBlock, 0);
        }

        private bool shown = true;

        private void SetVisible(bool visible)
        {
            if (visible == shown && renderers != null)
                return;
            shown = visible;
            renderers = controller.Body.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
                r.enabled = visible;
        }
    }
}
