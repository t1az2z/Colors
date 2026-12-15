using System;
using System.Collections.Generic;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>Ключи конфигов: StreamingAssets/Configs/{key}.json.</summary>
    public static class ConfigKeys
    {
        public const string Game = "Game";
        public const string Player = "Player";
        public const string Camera = "Camera";
        public const string Colors = "Colors";
        public const string Items = "Items";
        public const string Combat = "Combat";
        public const string Dummy = "Dummy";
        public const string Inventory = "Inventory";
        public const string Enemies = "Enemies";
        public const string Upgrades = "Upgrades";
        public const string Crates = "Crates";
        public const string Chests = "Chests";
        public const string Bridges = "Bridges";

        /// <summary>Каталог поверхностей раскраски (<see cref="SurfaceConfig"/>), таблица.</summary>
        public const string Surfaces = "Surfaces";

        /// <summary>Каталог типов реквизита (<see cref="PropConfig"/>), таблица.</summary>
        public const string Props = "Props";

        /// <summary>Правила раскладки россыпи (<see cref="ScatterConfig"/>): расчистка у объектов, отступы.</summary>
        public const string Scatter = "Scatter";
    }

    /// <summary>Configs/Game.json — что загружать при старте.</summary>
    [Preserve]
    public sealed class GameConfig : IConfigPostLoad
    {
        public string Title { get; set; }

        /// <summary>Ключ уровня, например "Levels/Test".</summary>
        public string Level { get; set; }

        /// <summary>
        /// Уровень собранной игры (Windows-билд), например "VoxelLevels/VerticalSlice3". Пусто — <see cref="Level"/>.
        /// В редакторе не действует: там уровень задают <see cref="Level"/> и окно «Параметры запуска».
        /// </summary>
        public string BuildLevel { get; set; }

        /// <summary>
        /// Отладка прокачки: уровни апгрейдов оружия на старте, например { "sword": 3 } (0..3).
        /// Позволяет проверять способности апгрейдов без костра.
        /// </summary>
        public Dictionary<string, int> DebugWeaponUpgrades { get; set; } = new Dictionary<string, int>();

        /// <summary>
        /// Смерть игрока возрождает всех врагов уровня, как отдых у костра (Dark Souls).
        /// false — враги остаются как были, игрок просто появляется у последнего костра.
        /// </summary>
        public bool RespawnEnemiesOnDeath { get; set; } = true;

        public void OnConfigLoaded()
        {
            if (string.IsNullOrEmpty(Level))
                throw new InvalidOperationException("level is required");
        }
    }

    /// <summary>
    /// Лазание по дорожке выступов (Player.json <c>climb</c>): куб сам и быстро пролезает по дорожке, втыкая кинжалы
    /// поочерёдно, и выходит на другом конце.
    /// </summary>
    [Preserve]
    public sealed class ClimbConfig
    {
        /// <summary>Скорость по дорожке, клеток в секунду (один выступ — один рывок с ударом кинжала).</summary>
        public float Speed { get; set; } = 7f;

        /// <summary>Скорость подхода к стене и выхода со стены (шаг на землю, на уступ, на платформу), м/с.</summary>
        public float StepSpeed { get; set; } = 5f;

        /// <summary>Подскок над уступом при подтягивании, м: куб выпрыгивает над краем и встаёт на верх стены.</summary>
        public float MantleHop { get; set; } = 0.35f;

        /// <summary>Зазор между кубом и стеной, м (центр куба — на половине ширины тела плюс зазор от грани).</summary>
        public float WallGap { get; set; } = 0.08f;

        /// <summary>Сжатие куба на каждом рывке (отрицательное — сплющивание), как у прыжка.</summary>
        public float StepSquash { get; set; } = -0.18f;

        /// <summary>Отскок от стены при падении с конца без опоры, м/с.</summary>
        public float DropPush { get; set; } = 1.5f;

        public void Validate()
        {
            if (Speed <= 0f || StepSpeed <= 0f)
                throw new InvalidOperationException("climb.speed and climb.stepSpeed must be positive");
        }
    }

    /// <summary>Configs/Player.json — движение, прыжок, отскоки и деформация куба игрока.</summary>
    [Preserve]
    public sealed class PlayerConfig : IConfigPostLoad
    {
        // Движение
        public float WalkSpeed { get; set; } = 3.2f;
        public float RunMultiplier { get; set; } = 1.6f;

        /// <summary>Кнопка бега переключает бег (сбрасывается при остановке); false — бег, пока кнопка зажата.</summary>
        public bool RunToggle { get; set; } = true;

        /// <summary>
        /// Медленный шаг (Ctrl на удержании): доля скорости ходьбы. Тише и реже шаги, враги его не слышат
        /// (Combat.json <c>hearing.walkFraction</c>). Важнее бега: с зажатым Ctrl персонаж идёт медленно.
        /// </summary>
        public float SlowWalkMultiplier { get; set; } = 0.5f;

        /// <summary>
        /// Громкость шага (доля громкости <c>player.step</c>) на скорости медленного шага (<see cref="SlowWalkMultiplier"/>) и
        /// ниже; к скорости ходьбы растёт линейно до полной. 1 — шаги всегда одинаково громкие.
        /// </summary>
        public float SlowStepVolume { get; set; } = 0.35f;

        /// <summary>
        /// Громкость шага при скорости <paramref name="speedFraction"/> (доля скорости ходьбы): до медленного шага —
        /// <see cref="SlowStepVolume"/>, на ходьбе и быстрее — 1, между ними — линейно.
        /// </summary>
        public float StepVolume(float speedFraction)
        {
            var slow = Math.Max(0f, Math.Min(0.99f, SlowWalkMultiplier));
            var quiet = Math.Max(0f, Math.Min(1f, SlowStepVolume));
            var t = (speedFraction - slow) / (1f - slow);
            t = Math.Max(0f, Math.Min(1f, t));
            return quiet + (1f - quiet) * t;
        }
        public float Acceleration { get; set; } = 30f;
        public float Deceleration { get; set; } = 40f;
        public float AirControl { get; set; } = 0.6f;
        public float TurnSpeed { get; set; } = 900f;
        public float BlockMoveMultiplier { get; set; } = 0.45f;
        public float AttackMoveMultiplier { get; set; } = 0.25f;

        // Коллизия: куб 0.8×0.8 и высотой 1, шаг на ступень без прыжка
        public float ColliderWidth { get; set; } = 0.8f;

        /// <summary>Ширина и глубина видимого куба (меш 1×1 сжимается по X/Z, высота остаётся 1).</summary>
        public float BodyWidth { get; set; } = 0.8f;
        public float ColliderHeight { get; set; } = 1f;
        public float StepHeight { get; set; } = 0.3f;

        // Прыжок
        public float JumpHeight { get; set; } = 0.7f;
        public float JumpWindup { get; set; } = 0.05f;
        public float Gravity { get; set; } = 30f;
        public float FallGravityMultiplier { get; set; } = 1.4f;
        public float MaxFallSpeed { get; set; } = 25f;
        public float CoyoteTime { get; set; } = 0.1f;
        public float JumpBuffer { get; set; } = 0.12f;

        /// <summary>Отскоки: серия-комбо (короткие прыжки и перекат через верх), у каждого шага свои параметры.</summary>
        public DodgeConfig Dodge { get; set; } = new DodgeConfig();

        public StaminaConfig Stamina { get; set; } = new StaminaConfig();

        // Взаимодействие
        public float InteractRadius { get; set; } = 1.4f;

        /// <summary>Здоровье: максимум, прирост за уровень, неуязвимость и мигание после урона.</summary>
        public PlayerHealthConfig Health { get; set; } = new PlayerHealthConfig();

        /// <summary>
        /// Урон от падения с высоты: ступени высоты и доли здоровья. Высоты ступеней — уступ, прыжок с которого
        /// ранит: к ним прибавляется <see cref="JumpHeight"/> (см. <see cref="FallDamageFraction"/>).
        /// </summary>
        public FallDamageConfig FallDamage { get; set; } = new FallDamageConfig();

        /// <summary>Отбрасывание игрока при получении урона, метры.</summary>
        public float HitKnockback { get; set; } = 0.8f;

        /// <summary>После смерти: через сколько секунд игрок появляется снова на точке старта.</summary>
        public float RespawnDelay { get; set; } = 2.5f;

        public DeformationConfig Deformation { get; set; } = new DeformationConfig();

        /// <summary>Лазание на кинжалах по дорожке выступов (<see cref="ColorsAction.Level.ClimbRoute"/>).</summary>
        public ClimbConfig Climb { get; set; } = new ClimbConfig();

        public void OnConfigLoaded()
        {
            if (WalkSpeed <= 0 || JumpHeight < 0 || Gravity <= 0)
                throw new InvalidOperationException("walkSpeed and gravity must be positive, jumpHeight not negative");
            if (StepHeight >= ColliderHeight)
                throw new InvalidOperationException("stepHeight must be less than colliderHeight");
            if (ColliderWidth <= 0 || BodyWidth <= 0)
                throw new InvalidOperationException("colliderWidth and bodyWidth must be positive");
            Deformation ??= new DeformationConfig();
            Stamina ??= new StaminaConfig();
            Health ??= new PlayerHealthConfig();
            Health.Validate();
            FallDamage ??= new FallDamageConfig();
            FallDamage.Validate();
            Dodge ??= new DodgeConfig();
            Dodge.Validate();
            Climb ??= new ClimbConfig();
            Climb.Validate();
        }

        /// <summary>Начальная скорость прыжка для высоты JumpHeight: v = sqrt(2gh).</summary>
        public float JumpVelocity => (float)Math.Sqrt(2.0 * Gravity * JumpHeight);

        /// <summary>
        /// Доля здоровья, которую снимает падение с высоты <paramref name="fallHeight"/> (от верхней точки полёта):
        /// ступени <see cref="FallDamage"/> подняты на высоту прыжка, поэтому сойти с уступа в 4 блока безопасно,
        /// а прыгнуть с него — уже больно.
        /// </summary>
        public float FallDamageFraction(float fallHeight) => FallDamage.DamageFraction(fallHeight - JumpHeight);
    }

    /// <summary>Здоровье игрока (Player.json → health).</summary>
    [Preserve]
    public sealed class PlayerHealthConfig
    {
        /// <summary>Максимум здоровья на старте (до прокачки).</summary>
        public float Max { get; set; } = 100f;

        /// <summary>Прирост максимума за каждый уровень, вложенный в здоровье при прокачке.</summary>
        public float MaxPerLevel { get; set; } = 10f;

        /// <summary>Неуязвимость после получения урона, секунды (игрок мигает).</summary>
        public float HitInvulnerability { get; set; } = 2f;

        /// <summary>Частота мигания во время неуязвимости, раз в секунду.</summary>
        public float BlinkRate { get; set; } = 12f;

        /// <summary>Сила мигания: насколько куб высветляется на пике вспышки (0 — не мигает, 1 — полностью белый).</summary>
        public float BlinkStrength { get; set; } = 0.6f;

        /// <summary>Яркость свечения (emission) на пике вспышки при силе 1; больше 1 — заметнее bloom.</summary>
        public float BlinkGlow { get; set; } = 2f;

        /// <summary>Сколько секунд тело светится зелёным после лечения.</summary>
        public float HealGlowDuration { get; set; } = 0.9f;

        /// <summary>Сила зелёной подсветки тела на пике лечения (0..1: насколько цвет тянется к зелёному).</summary>
        public float HealGlowStrength { get; set; } = 0.12f;

        /// <summary>Яркость зелёного свечения (emission) на пике лечения; больше 1 — заметнее bloom.</summary>
        public float HealGlow { get; set; } = 0.35f;

        /// <summary>
        /// Сила зелёной подсветки через <paramref name="elapsed"/> секунд после лечения: 0..1.
        /// Быстрый подъём за первые 15% времени, затем плавное угасание до нуля к <see cref="HealGlowDuration"/>.
        /// </summary>
        public float HealGlowAmount(float elapsed)
        {
            if (HealGlowDuration <= 0f || elapsed < 0f || elapsed >= HealGlowDuration)
                return 0f;
            var t = elapsed / HealGlowDuration;
            if (t < 0.15f)
                return t / 0.15f;
            var k = 1f - (t - 0.15f) / 0.85f;
            return k * k * (3f - 2f * k);
        }

        /// <summary>Максимум здоровья после <paramref name="levels"/> уровней прокачки здоровья.</summary>
        public float MaxAt(int levels) => Max + MaxPerLevel * Math.Max(0, levels);

        /// <summary>
        /// Насколько куб высветлен в момент <paramref name="time"/> (секунды) во время неуязвимости: 0..BlinkStrength.
        /// Плавная пульсация с частотой BlinkRate; при BlinkRate = 0 — ровная подсветка силой BlinkStrength.
        /// </summary>
        public float BlinkAmount(float time)
        {
            if (BlinkStrength <= 0f)
                return 0f;
            if (BlinkRate <= 0f)
                return BlinkStrength;
            var wave = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * time * BlinkRate);
            return BlinkStrength * (float)wave;
        }

        public void Validate()
        {
            if (Max <= 0f)
                throw new InvalidOperationException("health.max must be positive");
            if (MaxPerLevel < 0f || HitInvulnerability < 0f || BlinkRate < 0f || BlinkGlow < 0f)
                throw new InvalidOperationException("health.maxPerLevel, hitInvulnerability and blinkRate, blinkGlow must not be negative");
            if (BlinkStrength < 0f || BlinkStrength > 1f)
                throw new InvalidOperationException("health.blinkStrength must be within 0..1");
            if (HealGlowDuration < 0f || HealGlow < 0f || HealGlowStrength < 0f || HealGlowStrength > 1f)
                throw new InvalidOperationException("health.healGlowDuration and healGlow must not be negative, healGlowStrength within 0..1");
        }
    }

    /// <summary>
    /// Урон от падения: высота считается от верхней точки полёта до места приземления, в блоках.
    /// Опорные точки: с <see cref="LightHeight"/> — <see cref="LightDamage"/> доли здоровья, с <see cref="HeavyHeight"/> —
    /// <see cref="HeavyDamage"/>, с <see cref="LethalHeight"/> — смерть; между ними урон растёт плавно (линейно).
    /// Ниже первой точки урона нет.
    /// </summary>
    [Preserve]
    public sealed class FallDamageConfig
    {
        /// <summary>Допуск на погрешность коллизий: падение с ровно 4 блоков считается за 4.</summary>
        public const float HeightTolerance = 0.05f;

        public bool Enabled { get; set; } = true;
        public float LightHeight { get; set; } = 4f;
        public float LightDamage { get; set; } = 0.2f;
        public float HeavyHeight { get; set; } = 5f;
        public float HeavyDamage { get; set; } = 0.7f;
        public float LethalHeight { get; set; } = 6f;

        /// <summary>Доля максимального здоровья, которую снимает падение с высоты <paramref name="height"/> (1 — смерть).</summary>
        public float DamageFraction(float height)
        {
            if (!Enabled)
                return 0f;
            var h = height + HeightTolerance;
            if (h >= LethalHeight)
                return 1f;
            if (h >= HeavyHeight)
                return Lerp(HeavyDamage, 1f, HeavyHeight, LethalHeight, h);
            return h >= LightHeight ? Lerp(LightDamage, HeavyDamage, LightHeight, HeavyHeight, h) : 0f;
        }

        private static float Lerp(float from, float to, float h0, float h1, float h)
        {
            var t = h1 > h0 ? Math.Min(1f, (h - h0) / (h1 - h0)) : 1f;
            return from + (to - from) * t;
        }

        public void Validate()
        {
            if (LightHeight <= 0f || HeavyHeight < LightHeight || LethalHeight < HeavyHeight)
                throw new InvalidOperationException("fallDamage heights must be positive and go lightHeight <= heavyHeight <= lethalHeight");
            if (LightDamage < 0f || LightDamage > 1f || HeavyDamage < 0f || HeavyDamage > 1f)
                throw new InvalidOperationException("fallDamage.lightDamage and heavyDamage must be within 0..1");
        }
    }

    /// <summary>Выносливость: тратится сразу, восстанавливается медленно.</summary>
    [Preserve]
    public sealed class StaminaConfig
    {
        public float Max { get; set; } = 100f;
        public float RegenPerSecond { get; set; } = 22f;
        public float RegenDelay { get; set; } = 0.9f;
        public float BlockStartCost { get; set; } = 6f;

        /// <summary>
        /// Во сколько раз дороже обычного блок неблокируемого удара врага: урон проходит целиком, а выносливость
        /// тратится как за блок этого удара × множитель.
        /// </summary>
        public float UnblockableBlockCostMultiplier { get; set; } = 2f;
        public float BlockRegenMultiplier { get; set; } = 0.3f;
        public float JumpCost { get; set; } = 0f;
    }

    /// <summary>Параметры пружин деформации (сжатие, изгиб) и анимаций куба.</summary>
    [Preserve]
    public sealed class DeformationConfig
    {
        public float Stiffness { get; set; } = 220f;
        public float Damping { get; set; } = 9f;

        // Ходьба и бег (покачивание, сжатие на шагах, наклон), дыхание и прочие анимации покоя — Configs/Animations.json.

        public float JumpWindupSquash { get; set; } = -0.3f;
        public float JumpTakeoffStretch { get; set; } = 0.25f;
        public float LandSquashPerSpeed { get; set; } = -0.035f;
        public float MaxLandSquash { get; set; } = -0.4f;

        public float HitSquash { get; set; } = -0.15f;

        /// <summary>Скручивание куба при взмахе, градусы у верха: замах — против взмаха, удар — по взмаху.</summary>
        public float AttackTwist { get; set; } = 24f;

        /// <summary>Поклон куба вперёд-вниз при рубящем ударе, градусы у верха.</summary>
        public float ChopPitch { get; set; } = 30f;

        /// <summary>Отклонение назад на замахе рубящего удара, градусы.</summary>
        public float ChopPitchBack { get; set; } = 14f;

        /// <summary>Отклонение назад на замахе горизонтальных взмахов, градусы.</summary>
        public float SwingPitchBack { get; set; } = 8f;

        /// <summary>Поклон вперёд в момент горизонтального взмаха, градусы.</summary>
        public float SwingPitchForward { get; set; } = 10f;
    }

    /// <summary>Схема управления камерой и направлением взгляда.</summary>
    public enum CameraScheme
    {
        /// <summary>Камера свободно вращается мышью / правым стиком, персонаж смотрит туда, куда идёт.</summary>
        FreeOrbit,

        /// <summary>
        /// Четыре фиксированных угла камеры (LB/RB, Q/E), правый стик / мышь задают направление взгляда и атаки
        /// независимо от движения.
        /// </summary>
        FixedAngles
    }

    /// <summary>Configs/Camera.json — изометрическая орбитальная камера.</summary>
    [Preserve]
    public sealed class CameraConfig
    {
        public CameraScheme Scheme { get; set; } = CameraScheme.FreeOrbit;

        /// <summary>FixedAngles: шаг поворота (90° — четыре угла) и длительность плавного поворота, секунды.</summary>
        public float FixedAngleStep { get; set; } = 90f;
        public float FixedRotateTime { get; set; } = 0.25f;

        /// <summary>
        /// Свободная камера (настройка «Свободное вращение камеры»): скорость поворота, градусы в секунду, пока держат
        /// поворот (стик — пропорционально отклонению), и резкость разгона/торможения, 1/с.
        /// </summary>
        public float FreeRotateSpeed { get; set; } = 120f;
        public float FreeRotateAcceleration { get; set; } = 10f;

        /// <summary>FixedAngles: расстояние маркера прицела от игрока при прицеливании стиком.</summary>
        public float StickAimMarkerDistance { get; set; } = 2.5f;

        /// <summary>FixedAngles: мёртвая зона правого стика для направления взгляда.</summary>
        public float AimDeadzone { get; set; } = 0.3f;

        public float Pitch { get; set; } = 35f;
        public float StartYaw { get; set; } = 45f;
        public float FieldOfView { get; set; } = 25f;
        public float Distance { get; set; } = 26f;
        /// <summary>Градусов поворота на пиксель движения мыши (камера вращается мышью без зажатых кнопок).</summary>
        public float MouseRotateSpeed { get; set; } = 0.15f;

        /// <summary>Прятать и запирать курсор во время игры (в инвентаре он свободен).</summary>
        public bool LockCursor { get; set; } = true;
        public float StickRotateSpeed { get; set; } = 140f;
        public float SnapStep { get; set; } = 45f;
        public float FollowDamping { get; set; } = 0.15f;

        /// <summary>Искривление мира к горизонту (картинка; физика и логика плоские).</summary>
        public CurvedWorldConfig CurvedWorld { get; set; } = new CurvedWorldConfig();
    }

    /// <summary>
    /// Camera.json → curvedWorld. Вершины опускаются на curvature × (расстояние до игрока по горизонтали − flatRadius)²:
    /// мир «заваливается» за горизонт, в кадр попадает больше дали. Изгиб радиальный — одинаковый при любом повороте камеры.
    /// </summary>
    [Preserve]
    public sealed class CurvedWorldConfig
    {
        /// <summary>Кривизна, 1/м. 0 — мир плоский.</summary>
        public float Curvature { get; set; } = 0.01f;

        /// <summary>Радиус вокруг игрока, где мир не изгибается (зона боя: картинка совпадает с физикой), м.</summary>
        public float FlatRadius { get; set; } = 6f;

        /// <summary>
        /// Насколько градусов расширить отсечение камеры вверх: изогнутые дальние куски опускаются в кадр,
        /// а Unity отсекает объекты по их плоским границам. Мало — у верхнего края кадра выскакивают куски.
        /// </summary>
        public float CullingExtraAngle { get; set; } = 25f;
    }

    /// <summary>Configs/Colors.json — палитра: id цвета → HEX.</summary>
    [Preserve]
    public sealed class ColorConfig : IIdentified
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Hex { get; set; }
    }

    /// <summary>
    /// Вид предмета (GDD v0.3: рук и двуручности нет). Оружие занимает один сектор колеса по своему цвету,
    /// атакует на ЛКМ / RT и парирует по-своему на ПКМ / LT.
    /// </summary>
    public enum ItemKind
    {
        /// <summary>Оружие (ближнего боя — серия ударов, дальнего — <see cref="ItemConfig.Ranged"/>): встаёт на колесо.</summary>
        Weapon,

        /// <summary>Щит: вторая рука оружия (<see cref="ItemConfig.Offhand"/>), отдельно не подбирается.</summary>
        Shield,

        /// <summary>Расходник (лечилка): ставится в слоты 1–4 крестовины.</summary>
        Consumable,

        /// <summary>Ресурс для прокачки оружия (металл, шестерёнки): складывается в стопки, лежит только в сетке.</summary>
        Resource,

        /// <summary>
        /// Ключ от одной двери на ключ (какой — <c>Item.KeyFor</c>): выпадает из врага, лежит только в сетке, не складывается,
        /// тратится, когда открывает дверь.
        /// </summary>
        Key
    }

    public enum AttackMotion
    {
        /// <summary>Горизонтальный взмах справа налево.</summary>
        SlashRight,

        /// <summary>Горизонтальный взмах слева направо.</summary>
        SlashLeft,
        Chop,
        Thrust,
        Punch,

        /// <summary>Апперкот снизу вверх (щит: присед, удар вверх, в конце щит над головой лицом в небо).</summary>
        Uppercut,

        /// <summary>Удар сверху вниз о землю (щит в ударе в прыжке: летит вниз лицом к земле).</summary>
        DownSmash,

        /// <summary>Укол кинжалом руки серии: клинок отведён назад к боку, куб закручивается, прямой выпад вперёд.</summary>
        Stab,

        /// <summary>Укол второй рукой (левый кинжал), рука серии в это время отведена к груди.</summary>
        OffStab,

        /// <summary>
        /// Двойной удар обеими руками: оба клинка отведены назад, рывок вперёд, клинки входят в цель с двух сторон под
        /// небольшим углом (вспышка «X» в цвет оружия при попадании) и остаются в ней до возврата, не расходясь.
        /// </summary>
        DoubleStab,

        /// <summary>
        /// Удар с небольшого подскока обеими руками (рука серии — правая): кинжалы остриём вниз подняты над головой и
        /// почти отвесно падают на врага перед кубом. Подскок — <see cref="AttackStepConfig.Hop"/> удара.
        /// </summary>
        DownStab
    }

    /// <summary>Один удар серии (комбо).</summary>
    [Preserve]
    public sealed class AttackStepConfig
    {
        public AttackMotion Motion { get; set; } = AttackMotion.SlashRight;

        /// <summary>Замах, секунды: рука уходит из стойки в начало дуги, куб отклоняется назад.</summary>
        public float Windup { get; set; } = -1f;

        /// <summary>Удар, секунды: клинок идёт по дуге, в это время засчитываются попадания.</summary>
        public float Strike { get; set; } = -1f;

        /// <summary>Возврат в стойку после фиксации (Hold), секунды.</summary>
        public float Recovery { get; set; } = -1f;

        /// <summary>
        /// Окно урона внутри фазы удара, доли Strike (0..1). Например 0.6–1 — урон только в конце спуска клинка.
        /// </summary>
        public float HitFrom { get; set; }
        public float HitTo { get; set; } = 1f;

        /// <summary>
        /// Устаревшее описание тайминга (вся длительность и окно попадания долями). Используется, только если
        /// фазы Windup/Strike/Recovery не заданы; после загрузки всегда пересчитано из фаз.
        /// </summary>
        public float Duration { get; set; } = 0.38f;
        public float ActiveFrom { get; set; } = 0.3f;
        public float ActiveTo { get; set; } = 0.65f;
        public float DamageMultiplier { get; set; } = 1f;

        /// <summary>Множитель заполнения шкалы выносливости врага этим ударом (поверх множителя оружия).</summary>
        public float Poise { get; set; } = 1f;
        /// <summary>Рывок куба при ударе, блоки: больше нуля — вперёд, меньше нуля — шаг назад.</summary>
        public float Lunge { get; set; } = 0.25f;
        public float Range { get; set; } = 1.3f;
        public float Arc { get; set; } = 150f;
        public float Knockback { get; set; } = 1f;

        /// <summary>
        /// Сколько стаков яда даёт попадание (у оружия с <see cref="ItemConfig.Poison"/>, после его апгрейда).
        /// Меньше 0 — <see cref="PoisonConfig.Stacks"/> оружия.
        /// </summary>
        public int PoisonStacks { get; set; } = -1;

        /// <summary>Оглушение врага при попадании, секунды (0 — нет). Боссов не оглушает.</summary>
        public float Stun { get; set; }

        /// <summary>Оглушение элитного врага, секунды (меньше, чем <see cref="Stun"/>; 0 — элитных не оглушает).</summary>
        public float EliteStun { get; set; }

        /// <summary>
        /// Наклон плоскости горизонтального взмаха, градусы: 0 — строго горизонтально,
        /// плюс — взмах начинается выше и заканчивается ниже (диагональ).
        /// </summary>
        public float Tilt { get; set; }
        public float StaminaCost { get; set; } = 12f;

        /// <summary>
        /// Фиксация финальной позы удара, секунды: акцент на позе и окно комбо —
        /// нажатие в это время сразу запускает следующий удар серии.
        /// </summary>
        public float Hold { get; set; } = 0.22f;

        /// <summary>
        /// Окно, в котором перекат запрещён, секунды от начала удара (замах + удар + фиксация + возврат).
        /// <see cref="RollLockTo"/> &lt; 0 — до конца удара. Нажатие переката в окне запоминается на короткое время.
        /// </summary>
        public float RollLockFrom { get; set; }
        public float RollLockTo { get; set; } = -1f;

        /// <summary>
        /// Окно эффекта удара (след клинка), доли всего удара (замах + удар + фиксация + возврат, 0..1).
        /// Меньше нуля — автоматически: чуть до удара и до конца фиксации позы.
        /// </summary>
        public float FxFrom { get; set; } = -1f;
        public float FxTo { get; set; } = -1f;

        /// <summary>Удар доступен только с этим апгрейдом оружия (1..3); 0 — всегда. Закрытые удары серия пропускает.</summary>
        public int Upgrade { get; set; }

        /// <summary>Подскок в начале удара, блоки высоты (0 — без подскока). Вместе с отрицательным выпадом — отскок назад.</summary>
        public float Hop { get; set; }

        /// <summary>
        /// Удар заряжается удержанием кнопки атаки с общими параметрами заряда оружия (<see cref="ItemConfig.Charge"/>).
        /// </summary>
        public bool Chargeable { get; set; }

        /// <summary>Собственные параметры заряда этого удара (поверх <see cref="ItemConfig.Charge"/>; null — общие).</summary>
        public ChargeConfig Charge { get; set; }

        /// <summary>Удар о землю: урон по площади и волна в момент касания клинком земли (null — нет).</summary>
        public GroundSlamConfig Slam { get; set; }

        /// <summary>Свои окна ввода продолжения серии поверх окон оружия (<see cref="ItemConfig.ComboInput"/>); null — как у оружия.</summary>
        public ComboInputConfig ComboInput { get; set; }
    }

    /// <summary>
    /// Лечилка: <see cref="Charges"/> использований, каждое восстанавливает <see cref="HealFraction"/> максимального
    /// здоровья. Заряды восполняются отдыхом у костра (и возрождением у него).
    /// </summary>
    [Preserve]
    public sealed class HealConfig
    {
        /// <summary>Сколько использований между отдыхами у костра.</summary>
        public int Charges { get; set; } = 2;

        /// <summary>Доля максимального здоровья за одно использование (0.25 — четверть).</summary>
        public float HealFraction { get; set; } = 0.25f;

        /// <summary>Пауза после использования, секунды: повторное нажатие раньше не сработает.</summary>
        public float Cooldown { get; set; } = 0.6f;

        public void Validate(string id)
        {
            if (Charges < 1 || HealFraction <= 0f || Cooldown < 0f)
                throw new InvalidOperationException($"item '{id}': heal needs charges >= 1, healFraction > 0, cooldown >= 0");
        }
    }

    public static class AttackStepTiming
    {
        /// <summary>Полная длительность удара с фиксацией позы, секунды.</summary>
        public static float TotalTime(this AttackStepConfig step) => step.Duration + step.Hold;

        /// <summary>
        /// Перекат запрещён в момент <paramref name="time"/> (секунды от начала удара):
        /// внутри окна <see cref="AttackStepConfig.RollLockFrom"/>..<see cref="AttackStepConfig.RollLockTo"/>.
        /// </summary>
        public static bool RollLocked(this AttackStepConfig step, float time)
        {
            var end = step.RollLockTo < 0f ? step.TotalTime() : step.RollLockTo;
            return time >= step.RollLockFrom && time <= end;
        }

        /// <summary>
        /// Приводит тайминг удара к одному виду: фазы в секундах (Windup, Strike, Recovery) и согласованные с ними
        /// Duration/ActiveFrom/ActiveTo. Если фазы не заданы, они считаются из старых полей (перепутанные границы
        /// окна попадания меняются местами).
        /// </summary>
        public static void Normalize(this AttackStepConfig step)
        {
            step.Stun = Math.Max(0f, step.Stun);
            step.EliteStun = Math.Max(0f, step.EliteStun);
            if (step.Windup < 0f || step.Strike < 0f || step.Recovery < 0f)
            {
                var from = Math.Max(0f, Math.Min(1f, step.ActiveFrom));
                var to = Math.Max(0f, Math.Min(1f, step.ActiveTo));
                if (from > to)
                {
                    var t = from;
                    from = to;
                    to = t;
                }

                var duration = Math.Max(0.01f, step.Duration);
                if (step.Windup < 0f) step.Windup = duration * from;
                if (step.Strike < 0f) step.Strike = duration * (to - from);
                if (step.Recovery < 0f) step.Recovery = duration * (1f - to);
            }

            step.Windup = Math.Max(0f, step.Windup);
            step.Strike = Math.Max(0.01f, step.Strike);
            step.Recovery = Math.Max(0f, step.Recovery);
            step.Hold = Math.Max(0f, step.Hold);
            step.HitFrom = Math.Max(0f, Math.Min(1f, step.HitFrom));
            step.HitTo = Math.Max(step.HitFrom, Math.Min(1f, step.HitTo));
            step.Duration = step.Windup + step.Strike + step.Recovery;
            step.ActiveFrom = step.Windup / step.Duration;
            step.ActiveTo = (step.Windup + step.Strike) / step.Duration;
            if (step.FxFrom >= 0f && step.FxTo >= 0f)
            {
                step.FxFrom = Math.Min(1f, step.FxFrom);
                step.FxTo = Math.Max(step.FxFrom, Math.Min(1f, step.FxTo));
            }
        }

        /// <summary>
        /// Окно эффекта (след клинка) в секундах от начала удара. Без FxFrom/FxTo — как раньше:
        /// с 0.1 длительности до удара и до 0.12 длительности после фиксации позы.
        /// </summary>
        public static void FxWindow(this AttackStepConfig step, out float from, out float to)
        {
            var total = step.TotalTime();
            if (step.FxFrom < 0f || step.FxTo < 0f)
            {
                from = Math.Max(0f, step.Windup - 0.1f * step.Duration);
                to = Math.Min(total, step.Windup + step.Strike + step.Hold + 0.12f * step.Duration);
                return;
            }

            from = step.FxFrom * total;
            to = step.FxTo * total;
        }

        /// <summary>Эффект удара включён в момент <paramref name="time"/> (секунды от начала удара).</summary>
        public static bool FxActive(this AttackStepConfig step, float time)
        {
            step.FxWindow(out var from, out var to);
            return time >= from && time <= to;
        }
    }

    /// <summary>Configs/Items.json — предметы и оружие.</summary>
    [Preserve]
    /// <summary>
    /// Светящийся клинок (<see cref="ItemConfig.Glow"/>): материал как у снарядов босса — основа приглушена, свет
    /// чистым цветом ловит bloom. Вспышки подсказывают окна ввода: продолжение серии и добивающий удар.
    /// </summary>
    public sealed class ItemGlowConfig
    {
        /// <summary>Цвет клинка (#RRGGBB) вместо цвета палитры; пусто — цвет предмета.</summary>
        public string Tint { get; set; }

        /// <summary>Яркость основы, доля цвета: тёмная основа — клинок светится сам, а не белеет от света сцены (у снарядов босса 0.35).</summary>
        public float Base { get; set; } = 0.35f;

        /// <summary>Свечение чистым цветом, HDR (у снарядов босса 1.8).</summary>
        public float Emission { get; set; } = 1.8f;

        /// <summary>Вспышка, когда открылось окно продолжения серии: доля добавки к свечению на пике (0 — без вспышки).</summary>
        public float ComboFlash { get; set; } = 1.5f;

        /// <summary>За сколько секунд гаснет вспышка окна серии.</summary>
        public float ComboFlashFade { get; set; } = 0.3f;

        /// <summary>
        /// Вспышка, когда открылось окно добивающего удара (4-й удар кинжалов): ярче, гаснет ровно к концу окна.
        /// Вместе с ней — звук и вибрация «weapon.finisher_ready».
        /// </summary>
        public float FinisherFlash { get; set; } = 3f;
    }

    public sealed class ItemConfig : IIdentified, IConfigPostLoad
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Color { get; set; }
        public ItemKind Kind { get; set; }

        /// <summary>
        /// Заглушка оружия (грейбокс): атак нет, в руках и на земле — цветной брусок из кода. Нужна, чтобы подобрать
        /// оружие и проходить им преграды (барьер его цвета, кольца, плот), пока настоящего оружия нет.
        /// </summary>
        public bool Placeholder { get; set; }

        public float Damage { get; set; }

        /// <summary>
        /// Множитель заполнения шкалы выносливости врага ударами этим оружием (<see cref="PoiseConfig.Hit"/> × это).
        /// 1 — обычно, больше — оружие быстрее ошеломляет.
        /// </summary>
        public float Poise { get; set; } = 1f;

        /// <summary>Путь к префабу в Resources, например "Items/Sword".</summary>
        public string Prefab { get; set; }

        /// <summary>
        /// Устарело (теперь <see cref="ComboInputConfig.After"/> в <see cref="ComboInput"/>): время после возврата в стойку,
        /// в которое нажатие ещё продолжает серию. Читается, только если окно после удара не задано.
        /// </summary>
        public float ComboWindow { get; set; } = 0f;

        /// <summary>Окна ввода продолжения серии (буфер, фиксация, возврат, окно после удара); у удара серии — свои поверх.</summary>
        public ComboInputConfig ComboInput { get; set; }

        /// <summary>Поворот модели в руке вокруг оси клинка, градусы (меч — рубящей кромкой вниз).</summary>
        public float GripRoll { get; set; }

        /// <summary>
        /// Дальность эффекта атаки (след клинка) от центра куба, метры. 0 — как дальность поражения удара (range),
        /// чтобы след не был длиннее зоны, где засчитывается урон.
        /// </summary>
        public float TrailRange { get; set; }

        public List<AttackStepConfig> Combo { get; set; } = new List<AttackStepConfig>();

        /// <summary>Добивающий удар после паузы в серии (null — нет).</summary>
        public FinisherConfig Finisher { get; set; }

        /// <summary>Удар в прыжке: падение вниз и удар по площади при приземлении (null — в воздухе обычная серия).</summary>
        public PlungeConfig Plunge { get; set; }

        /// <summary>
        /// Рипост по ошеломлённому врагу и бэкстаб (null — нет). Бэкстаб по неошеломлённому врагу —
        /// только у оружия с <see cref="RiposteConfig.UnstunnedDamageMultiplier"/> больше 0 (кинжалы); у меча — только рипост.
        /// </summary>
        public RiposteConfig Riposte { get; set; }

        /// <summary>Тихое оружие: пока оно в руках, враги хуже слышат игрока (null — обычный слух; кинжалы).</summary>
        public StealthConfig Stealth { get; set; }

        /// <summary>
        /// Своё свечение клинка, как у снарядов босса: тёмная основа и яркий свет чистым цветом, вспышки в окнах серии
        /// (null — обычный цвет палитры; кинжалы).
        /// </summary>
        public ItemGlowConfig Glow { get; set; }

        /// <summary>Яд: попадания копят стаки на враге, на пределе — взрыв, после апгрейда — урон за тик (null — нет; кинжалы).</summary>
        public PoisonConfig Poison { get; set; }

        /// <summary>Общие параметры заряда ударов ближнего боя, отмеченных <see cref="AttackStepConfig.Chargeable"/>.</summary>
        public ChargeConfig Charge { get; set; }

        /// <summary>Заряд удара: собственный у удара, иначе общий оружия, если удар отмечен заряжаемым; null — не заряжается.</summary>
        public ChargeConfig ChargeFor(AttackStepConfig step)
        {
            if (step == null)
                return null;
            return step.Charge ?? (step.Chargeable ? Charge : null);
        }

        /// <summary>
        /// Стрелковое оружие (дробовик): если задано, кнопка атаки стреляет вместо серии ударов,
        /// урон одной пули — <see cref="Damage"/>.
        /// </summary>
        public RangedConfig Ranged { get; set; }

        /// <summary>
        /// Как враг отзывается на удары ближнего боя этим оружием (серия, удар в прыжке, удар о землю): отшатывание,
        /// шанс сорвать замах (<see cref="HitReactionConfig.InterruptChance"/>), деформация, толчок. null — полный отзыв.
        /// У стрелкового оружия — <see cref="RangedConfig.HitReaction"/>.
        /// </summary>
        public HitReactionConfig HitReaction { get; set; }

        /// <summary>Щит: угол перед игроком, в котором блок гасит удар.</summary>
        public float BlockAngle { get; set; } = 120f;

        /// <summary>Щит: блок, апгрейды блока и короткое нажатие — удар щитом (серия щита — <see cref="Combo"/>).</summary>
        public ShieldConfig Shield { get; set; }

        /// <summary>
        /// Блок второй рукой без щита (кинжал): удержание её кнопки — блок оружием, гасит часть урона; парирование —
        /// как у щита. Такой предмет сам не бьёт (серия может быть пустой). null — нет.
        /// </summary>
        public GuardConfig Guard { get; set; }

        /// <summary>
        /// Id предмета, который оружие держит во второй руке, пока она пуста (меч — щит: одно синее оружие «меч и щит»).
        /// Такой предмет не лежит в инвентаре и не подбирается отдельно; его апгрейды — апгрейды этого оружия.
        /// </summary>
        public string Offhand { get; set; }

        /// <summary>Лечилка (расходуемый предмет в быстром слоте 1–4): заряды и сила лечения. null — не лечит.</summary>
        public HealConfig Heal { get; set; }

        /// <summary>
        /// Сколько штук помещается в одну клетку инвентаря. 1 — не складывается. Не задано (0): ресурс — 99, остальное — 1.
        /// </summary>
        public int MaxStack { get; set; }

        /// <summary>
        /// Подбирать со сценой подбора (<see cref="PickupSequenceConfig.Plays"/>), как новое оружие и лечилку: особые
        /// предметы — награда за босса (зелёный осколок).
        /// </summary>
        public bool PickupScene { get; set; }

        public bool IsWeapon => Kind == ItemKind.Weapon || Kind == ItemKind.Shield;
        public bool IsRanged => Ranged != null;
        public bool IsResource => Kind == ItemKind.Resource;
        public bool IsKey => Kind == ItemKind.Key;
        public bool IsStackable => MaxStack > 1;

        public void OnConfigLoaded()
        {
            if (MaxStack <= 0)
                MaxStack = Kind == ItemKind.Resource ? 99 : 1;
            // Каждый ключ — от своей двери: в одну клетку не складываются.
            if (Kind == ItemKind.Key)
                MaxStack = 1;
            Combo ??= new List<AttackStepConfig>();
            // Окно попадания должно идти вперёд по времени: перепутанные границы меняем местами,
            // иначе удар молча перестаёт наносить урон.
            foreach (var step in Combo)
            {
                step?.Normalize();
                step?.Charge?.Validate(Id);
                step?.Slam?.Validate(Id);
                step?.ComboInput?.Validate(Id);
            }

            ComboInput?.Validate(Id);

            Charge?.Validate(Id);
            Finisher?.Validate(Id);
            Plunge?.Validate(Id);
            Riposte?.Validate(Id);
            Stealth?.Validate(Id);
            Poison?.Validate(Id);
            Ranged?.Validate(Id);
            HitReaction?.Validate(Id);
            if (Kind == ItemKind.Shield)
                Shield ??= new ShieldConfig();
            Shield?.Validate(Id);
            Guard?.Validate(Id);
            Heal?.Validate(Id);
            if (IsWeapon && !Placeholder && Kind != ItemKind.Shield && Ranged == null && Guard == null && Combo.Count == 0)
                throw new InvalidOperationException($"weapon '{Id}' needs at least one combo step");
        }
    }

    /// <summary>
    /// Выстрел стрелкового оружия: залп пуль веером. Цель — из фиксации (СКМ/R3), без неё — направление
    /// взгляда (правый стик/мышь в схеме Б, иначе куда смотрит персонаж).
    /// </summary>
    [Preserve]
    public sealed class RangedConfig
    {
        /// <summary>Пуль за выстрел.</summary>
        public int Pellets { get; set; } = 8;

        /// <summary>Разброс: ширина веера пуль, градусы (пули распределены по вееру равномерно со случайным сдвигом).</summary>
        public float Spread { get; set; } = 30f;

        /// <summary>Дальность пули, метры.</summary>
        public float Range { get; set; } = 7f;

        /// <summary>Пауза между выстрелами, секунды.</summary>
        public float Cooldown { get; set; } = 0.3f;

        /// <summary>Выносливость за выстрел.</summary>
        public float StaminaCost { get; set; } = 20f;

        /// <summary>Отбрасывание врага залпом: один раз на цель, по первой попавшей пуле (× <see cref="HitReactionConfig.Push"/>).</summary>
        public float Knockback { get; set; } = 1.2f;

        /// <summary>Отдача: на сколько метров выстрел сдвигает персонажа назад.</summary>
        public float Recoil { get; set; } = 0.35f;

        /// <summary>За сколько секунд проходит сдвиг отдачи.</summary>
        public float RecoilTime { get; set; } = 0.12f;

        /// <summary>Нажатие раньше конца паузы запоминается на столько секунд и стреляет, как только можно.</summary>
        public float InputBuffer { get; set; } = 0.12f;

        // Пули — настоящие снаряды: летят со скоростью, попадают при касании, останавливаются о стены.

        /// <summary>Скорость пули, м/с.</summary>
        public float PelletSpeed { get; set; } = 45f;

        /// <summary>Разброс скорости пуль, доля: 0.15 — каждая пуля от 85% до 115% скорости.</summary>
        public float SpeedJitter { get; set; } = 0.15f;

        /// <summary>Случайный сдвиг угла каждой пули поверх веера, ± градусы: залп не выглядит ровным веером.</summary>
        public float AngleJitter { get; set; } = 3f;

        /// <summary>Случайный наклон пули вверх-вниз, ± градусы.</summary>
        public float VerticalJitter { get; set; } = 1f;

        /// <summary>Диаметр шарика пули (визуал), метры.</summary>
        public float PelletSize { get; set; } = 0.1f;

        /// <summary>Радиус попадания пули (толщина проверки касания), метры.</summary>
        public float HitRadius { get; set; } = 0.08f;

        /// <summary>Яркость свечения пули (HDR-множитель цвета оружия).</summary>
        public float PelletGlow { get; set; } = 2.2f;

        /// <summary>Поза в руках: в покое — перед кубом стволом чуть вниз; после выстрела — на прицеле.</summary>
        public GunHoldConfig IdleHold { get; set; } = new GunHoldConfig();
        public GunHoldConfig AimHold { get; set; } = new GunHoldConfig { Height = 0.5f, Forward = 0.62f, Pitch = 0f };

        /// <summary>Апгрейды на костре.</summary>
        public RangedUpgradesConfig Upgrades { get; set; } = new RangedUpgradesConfig();

        /// <summary>Блок и парирование на кнопке доп. атаки (null — блока нет).</summary>
        public GunBlockConfig Block { get; set; }

        /// <summary>
        /// Заряд выстрела удержанием кнопки (общий механизм заряда, апгрейд <see cref="ChargeConfig.Upgrade"/>):
        /// время, выносливость за полный заряд, множители урона и отбрасывания. null — выстрел не заряжается.
        /// С зарядом выстрел уходит при отпускании кнопки (короткое нажатие — обычный выстрел).
        /// </summary>
        public ChargeConfig Charge { get; set; }

        /// <summary>Каким становится залп при полном заряде (пуль больше, веер шире, дальше, ярче).</summary>
        public ChargedShotConfig ChargedShot { get; set; } = new ChargedShotConfig();

        /// <summary>
        /// Как враг отзывается на залп: отшатывание, срыв замаха, деформация, толчок. Отзыв — один раз на цель за залп
        /// (по первой попавшей пуле), остальные пули только наносят урон и копят шкалу. null — полный отзыв, как от удара.
        /// </summary>
        public HitReactionConfig HitReaction { get; set; }

        public void Validate(string id)
        {
            HitReaction?.Validate(id);
            IdleHold ??= new GunHoldConfig();
            AimHold ??= new GunHoldConfig { Height = 0.5f, Forward = 0.62f, Pitch = 0f };
            Upgrades ??= new RangedUpgradesConfig();
            ChargedShot ??= new ChargedShotConfig();
            Charge?.Validate(id);
            Block?.Validate(id);
            ChargedShot.Validate(id);
            if (PelletSpeed <= 0f || SpeedJitter < 0f || SpeedJitter >= 1f || AngleJitter < 0f || VerticalJitter < 0f)
                throw new InvalidOperationException($"ranged weapon '{id}': pelletSpeed > 0, speedJitter in 0..1, jitters not negative");
            if (PelletSize <= 0f || HitRadius < 0f)
                throw new InvalidOperationException($"ranged weapon '{id}': pelletSize > 0, hitRadius >= 0");
            if (Upgrades.StaminaCostMultiplier < 0f)
                throw new InvalidOperationException($"ranged weapon '{id}': upgrades staminaCostMultiplier >= 0");
            if (Pellets < 1)
                throw new InvalidOperationException($"ranged weapon '{id}': pellets must be at least 1");
            if (Range <= 0f || Cooldown < 0f || Spread < 0f || Spread > 180f)
                throw new InvalidOperationException($"ranged weapon '{id}': range > 0, cooldown >= 0, spread in 0..180");
            if (Recoil < 0f || RecoilTime <= 0f)
                throw new InvalidOperationException($"ranged weapon '{id}': recoil >= 0, recoilTime > 0");
            if (StaminaCost < 0f || Knockback < 0f || InputBuffer < 0f)
                throw new InvalidOperationException($"ranged weapon '{id}': staminaCost, knockback and inputBuffer must not be negative");
        }
    }

    /// <summary>
    /// Отзыв врага на удар оружием (доли от полного отзыва: 1 — как от обычного удара, 0 — нет).
    /// Ошеломление при заполненной шкале (Poise) от этих чисел не зависит.
    /// </summary>
    [Preserve]
    public sealed class HitReactionConfig
    {
        /// <summary>Полный отзыв, как от удара мечом.</summary>
        public static readonly HitReactionConfig Full = new HitReactionConfig();

        /// <summary>Без отзыва: только урон и шкала.</summary>
        public static readonly HitReactionConfig None = new HitReactionConfig { Stagger = 0f, InterruptWindup = false, InterruptChance = 0f, Deform = 0f, Push = 0f };

        /// <summary>Доля отшатывания врага (Enemies.json staggerDuration), пока он стоит на месте. 0 — не останавливается.</summary>
        public float Stagger { get; set; } = 1f;

        /// <summary>Попадание срывает замах врага (без заполненной шкалы).</summary>
        public bool InterruptWindup { get; set; } = true;

        /// <summary>
        /// Шанс (0..1), что попадание сорвёт замах врага (без заполненной шкалы). Умножается на
        /// <see cref="EnemyConfig.WindupInterrupt"/> типа врага. Не сорвало — враг доводит удар.
        /// </summary>
        public float InterruptChance { get; set; } = 1f;

        /// <summary>Итоговый шанс сорвать замах этим оружием: 0, если <see cref="InterruptWindup"/> выключен.</summary>
        public float WindupInterruptChance => InterruptWindup ? InterruptChance : 0f;

        /// <summary>Доля деформации от удара (Animations.json → hit).</summary>
        public float Deform { get; set; } = 1f;

        /// <summary>Доля толчка от удара (Enemies.json hitPushback × knockback).</summary>
        public float Push { get; set; } = 1f;

        public void Validate(string id)
        {
            if (Stagger < 0f || Deform < 0f || Push < 0f)
                throw new InvalidOperationException($"weapon '{id}': hitReaction stagger, deform and push must not be negative");
            if (InterruptChance < 0f || InterruptChance > 1f)
                throw new InvalidOperationException($"weapon '{id}': hitReaction interruptChance must be in 0..1");
        }
    }

    /// <summary>Поза стрелкового оружия в руке (координаты меша куба: +X вправо, +Y вверх, +Z вперёд).</summary>
    [Preserve]
    public sealed class GunHoldConfig
    {
        /// <summary>Сдвиг вбок от центра куба (для правой руки вправо), метры.</summary>
        public float Side { get; set; } = 0.22f;

        /// <summary>Высота хвата над низом куба, метры.</summary>
        public float Height { get; set; } = 0.42f;

        /// <summary>Вынос вперёд от центра куба (передняя грань — 0.5), метры.</summary>
        public float Forward { get; set; } = 0.58f;

        /// <summary>Наклон ствола вниз, градусы.</summary>
        public float Pitch { get; set; } = 16f;

        /// <summary>
        /// Положение модели оружия относительно руки [x, y, z] (например, в покое — вдоль тела).
        /// null — модель в руке без сдвига.
        /// </summary>
        public float[] ModelPosition { get; set; }

        /// <summary>Поворот модели оружия относительно руки [x, y, z], градусы (Euler). null — без поворота (только хват).</summary>
        public float[] ModelRotation { get; set; }
    }

    /// <summary>
    /// Заряженный выстрел: изменения залпа относительно обычного. Урон и отбрасывание задаёт заряд
    /// (<see cref="ChargeConfig.DamageMultiplier"/>, <see cref="ChargeConfig.KnockbackMultiplier"/>).
    /// </summary>
    [Preserve]
    public sealed class ChargedShotConfig
    {
        /// <summary>Пуль в заряженном залпе.</summary>
        public int Pellets { get; set; } = 12;

        /// <summary>Множитель ширины веера (1.15 — на 15% шире).</summary>
        public float SpreadMultiplier { get; set; } = 1.15f;

        /// <summary>Множители дальности и скорости пуль.</summary>
        public float RangeMultiplier { get; set; } = 1.5f;
        public float SpeedMultiplier { get; set; } = 1.15f;

        /// <summary>Множитель размера шарика пули и яркости её свечения.</summary>
        public float PelletSizeMultiplier { get; set; } = 1.4f;
        public float GlowMultiplier { get; set; } = 2f;

        /// <summary>Множитель отдачи.</summary>
        public float RecoilMultiplier { get; set; } = 1.6f;

        public void Validate(string id)
        {
            if (Pellets < 1 || SpreadMultiplier <= 0f || RangeMultiplier <= 0f || SpeedMultiplier <= 0f ||
                PelletSizeMultiplier <= 0f || GlowMultiplier < 0f || RecoilMultiplier < 0f)
                throw new InvalidOperationException($"ranged weapon '{id}': chargedShot pellets >= 1, multipliers positive");
        }
    }

    /// <summary>
    /// Апгрейды стрелкового оружия (id предмета в WeaponUpgrades). 1 — дешевле выстрел и блок
    /// (<see cref="StaminaCostMultiplier"/>); 2 — заряженный выстрел (<see cref="RangedConfig.Charge"/>);
    /// 3 — после удачного парирования блоком дробовик сразу стреляет полностью заряженным залпом
    /// (<see cref="GunBlockConfig.ParryShotUpgrade"/>, <see cref="GunBlockConfig.ChargedParryUpgrade"/>).
    /// </summary>
    [Preserve]
    public sealed class RangedUpgradesConfig
    {
        /// <summary>Апгрейд 1: множитель выносливости за выстрел и за блок.</summary>
        public float StaminaCostMultiplier { get; set; } = 0.6f;
    }

    /// <summary>
    /// Блок стрелковым оружием (кнопка доп. атаки — ПКМ / LT): оружие поднимается перед собой и гасит часть урона
    /// удара спереди за выносливость. Блок, поставленный в окно парирования (тайминг как у щита), парирует атаку;
    /// с апгрейдом <see cref="ParryShotUpgrade"/> оружие после парирования сразу стреляет, с апгрейдом
    /// <see cref="ChargedParryUpgrade"/> — полностью заряженным залпом.
    /// </summary>
    [Preserve]
    public sealed class GunBlockConfig
    {
        /// <summary>Угол блока перед персонажем, градусы.</summary>
        public float Angle { get; set; } = 120f;

        /// <summary>Доля урона, которую гасит блок (щит гасит весь удар — 1).</summary>
        public float Absorb { get; set; } = 0.5f;

        /// <summary>Выносливость за выстрел после парирования (0 — бесплатно).</summary>
        public float ParryShotStaminaCost { get; set; }

        /// <summary>Ступень прокачки, с которой после парирования оружие стреляет (контрвыстрел; 0 — всегда).</summary>
        public int ParryShotUpgrade { get; set; } = 3;

        /// <summary>Ступень прокачки, с которой выстрел после парирования — полностью заряженный (0 — всегда).</summary>
        public int ChargedParryUpgrade { get; set; } = 3;

        /// <summary>
        /// Пауза между парированием и выстрелом, секунды игрового времени: враг успевает отшатнуться,
        /// персонаж — вскинуть дробовик на прицел. 0 — выстрел в момент парирования.
        /// </summary>
        public float ParryShotDelay { get; set; } = 0.35f;

        /// <summary>Поза в руках при блоке: поднято перед собой.</summary>
        public GunHoldConfig Hold { get; set; } = new GunHoldConfig
        {
            Side = 0f, Height = 0.72f, Forward = 0.7f, Pitch = 0f,
            ModelPosition = new[] { 0.24f, 0f, 0f }, ModelRotation = new[] { 0f, -90f, 0f }
        };

        public void Validate(string id)
        {
            Hold ??= new GunHoldConfig();
            if (Angle <= 0f || Angle > 360f || Absorb < 0f || Absorb > 1f || ParryShotStaminaCost < 0f || ParryShotUpgrade < 0 || ChargedParryUpgrade < 0 || ParryShotDelay < 0f)
                throw new InvalidOperationException(
                    $"ranged weapon '{id}': block angle in 0..360, absorb in 0..1, parryShotStaminaCost >= 0, parryShotUpgrade and chargedParryUpgrade >= 0");
        }
    }

    /// <summary>
    /// Блок оружием без щита (кинжалы, кнопка второй руки — ПКМ / LT): оружие скрещено перед собой и гасит часть урона
    /// удара спереди за выносливость. Блок, поставленный в окно парирования, парирует атаку — как щит.
    /// </summary>
    [Preserve]
    public sealed class GuardConfig
    {
        /// <summary>Угол блока перед персонажем, градусы.</summary>
        public float Angle { get; set; } = 120f;

        /// <summary>Доля урона, которую гасит блок (0.2 — игрок получает 80%).</summary>
        public float Absorb { get; set; } = 0.2f;

        /// <summary>Множитель выносливости на подъём блока и принятый удар.</summary>
        public float BlockCostMultiplier { get; set; } = 1f;

        public void Validate(string id)
        {
            if (Angle <= 0f || Angle > 360f || Absorb < 0f || Absorb > 1f || BlockCostMultiplier < 0f)
                throw new InvalidOperationException($"item '{id}': guard angle in 0..360, absorb in 0..1, blockCostMultiplier >= 0");
        }
    }

    /// <summary>
    /// Щит и его апгрейды (ступени — у оружия-владельца щита, меча). Кнопка щита: удержание — блок, короткое нажатие
    /// (не дольше <see cref="TapTime"/>) — удар щитом: серия щита (<see cref="ItemConfig.Combo"/>) и удар в прыжке
    /// (<see cref="ItemConfig.Plunge"/>), открываются своими ступенями (Upgrade ударов). Блок поднимается сразу при
    /// нажатии (парирование не опаздывает); короткое нажатие, ставшее ударом, цену подъёма блока возвращает.
    /// </summary>
    [Preserve]
    public sealed class ShieldConfig
    {
        /// <summary>Множитель выносливости на блок (поднять щит и принять удар) после апгрейда <see cref="BlockCostUpgrade"/>.</summary>
        public float BlockCostMultiplier { get; set; } = 0.6f;

        /// <summary>
        /// Окно парирования шире на эту долю своей длины, поровну в обе стороны (0.5 — окно в 1.5 раза длиннее:
        /// по 25% длины раньше и позже), после апгрейда <see cref="ParryWidenUpgrade"/>.
        /// </summary>
        public float ParryWindowBonus { get; set; } = 0.5f;

        /// <summary>
        /// На какой ступени прокачки (1..3) открываются дешёвый блок и широкое окно парирования; 0 — никогда.
        /// Ступень берётся у оружия-владельца щита (<see cref="ItemConfig.Offhand"/>), иначе у самого щита.
        /// </summary>
        public int BlockCostUpgrade { get; set; } = 1;
        public int ParryWidenUpgrade { get; set; } = 2;

        /// <summary>Короткое нажатие: кнопку щита отпустили не позже чем через столько секунд — удар щитом, а не блок.</summary>
        public float TapTime { get; set; } = 0.2f;

        /// <summary>Наклон щита во всех ударах щитом, градусы: поворот вокруг лица щита, чтобы он стоял не строго вертикально.</summary>
        public float AttackTilt { get; set; } = 22f;

        public void Validate(string id)
        {
            if (BlockCostMultiplier < 0f || ParryWindowBonus < 0f)
                throw new InvalidOperationException($"shield '{id}': blockCostMultiplier and parryWindowBonus must not be negative");
            if (TapTime <= 0f)
                throw new InvalidOperationException($"shield '{id}': tapTime must be positive");
        }
    }

    /// <summary>Configs/Combat.json — общие правила боя.</summary>
    [Preserve]
    public sealed class CombatConfig
    {
        /// <summary>
        /// Круг цветов (id из Colors.json) по часовой стрелке: 6 цветов круга Иттена через сектор, от жёлтого.
        /// Расстояние между цветами — число шагов по кругу (0..3), по нему берётся множитель урона.
        /// </summary>
        public List<string> ColorWheel { get; set; } = new List<string> { "yellow", "orange", "red", "lilac", "blue", "green" };

        /// <summary>
        /// Множитель урона по расстоянию на круге между цветом оружия и цветом цели: [0] — свой цвет, [1] — сосед,
        /// [2] — через один, [3] — напротив. Цвет не на круге (или без цвета) — ×1.
        /// </summary>
        public List<float> ColorDistanceMultipliers { get; set; } = new List<float> { 0.2f, 0.9f, 1.2f, 1.6f };

        /// <summary>Прибавка к урону оружия за каждый купленный уровень прокачки у костра: 0.1 — +10% за уровень.</summary>
        public float UpgradeDamagePerLevel { get; set; } = 0.1f;

        /// <summary>Колесо выбора оружия (TAB / Y).</summary>
        public WeaponWheelConfig WeaponWheel { get; set; } = new WeaponWheelConfig();

        /// <summary>Предмет для пустой руки (id из Items.json). Пусто (по умолчанию) — без оружия рука не атакует.</summary>
        public string UnarmedItem { get; set; } = "";

        /// <summary>Фриз-кадры при попадании, секунды (0 — выключено). Умножается на отбрасывание удара.</summary>
        public float HitStop { get; set; } = 0.07f;

        /// <summary>Сила толчка камеры при попадании (0 — выключено).</summary>
        public float HitShake { get; set; } = 0.3f;

        /// <summary>Свечение цвета оружия в руках (доля эмиссии), чтобы оружие читалось издалека.</summary>
        public float HeldWeaponGlow { get; set; } = 0.25f;

        /// <summary>
        /// Сколько врагов одновременно в атаке (замах/удар). Удары при этом не совпадают никогда: следующий в очереди
        /// замахивается заранее и бьёт сразу после текущего.
        /// </summary>
        public int MaxAttackers { get; set; } = 3;

        /// <summary>Пауза между концом удара одного врага и ударом следующего, секунды.</summary>
        public float AttackerGap { get; set; } = 0.25f;

        /// <summary>Фиксация на цели: в каком радиусе ищется цель, метры.</summary>
        public float LockOnRange { get; set; } = 12f;

        /// <summary>Фиксация снимается, если цель дальше этого, метры.</summary>
        public float LockOnBreakRange { get; set; } = 16f;

        /// <summary>Цель умерла: фиксация переходит только на врага в этом радиусе от игрока, метры (кубы); иначе снимается.</summary>
        public float LockOnRetargetRange { get; set; } = 5f;

        /// <summary>Скорость поворота персонажа к цели, градусов в секунду.</summary>
        public float LockOnTurnSpeed { get; set; } = 900f;

        /// <summary>Свободная камера (схема А) доворачивается за спину персонажу, чтобы цель была в кадре; 0 — не доворачивать.</summary>
        public float LockOnCameraSpeed { get; set; } = 4f;

        /// <summary>Порог отклонения правого стика для переключения цели (0..1), в любую сторону.</summary>
        public float LockOnSwitchStick { get; set; } = 0.7f;

        /// <summary>Рывок мышью для переключения цели, пикселей (свободная камера), в любую сторону.</summary>
        public float LockOnSwitchMouse { get; set; } = 120f;

        /// <summary>
        /// Смена цели по направлению ввода: берётся ближайшая к текущей цель в конусе ±градусов от направления
        /// (никого — конус ±90°).
        /// </summary>
        public float LockOnSwitchCone { get; set; } = 60f;

        /// <summary>Цель вне кадра дольше стольких секунд — фиксация снимается (короткий выход за край на повороте камеры не считается).</summary>
        public float LockOnOffScreenTime { get; set; } = 3f;

        /// <summary>Успешное парирование: фриз-кадры, секунды.</summary>
        public float ParryHitStop { get; set; } = 0.12f;

        /// <summary>Успешное парирование: толчок камеры.</summary>
        public float ParryShake { get; set; } = 0.35f;

        /// <summary>Шкала выносливости врагов (poise): сколько её заполняют удары и парирование, как она спадает.</summary>
        public PoiseConfig Poise { get; set; } = new PoiseConfig();

        /// <summary>Слух врагов: с какой скорости слышны шаги игрока и с какого расстояния враг замечает его вплотную.</summary>
        public HearingConfig Hearing { get; set; } = new HearingConfig();
    }

    /// <summary>
    /// Слух спокойных врагов (Combat.json <c>hearing</c>) — общие правила для всех врагов. Враг слышит игрока в своём
    /// радиусе агро вне поля зрения, если тот бежит или идёт быстрее доли <see cref="WalkFraction"/> скорости ходьбы;
    /// вплотную (<see cref="TouchRadius"/>) замечает в любом случае. Стены, высота и путь проверяются как у зрения.
    /// </summary>
    [Preserve]
    public sealed class HearingConfig
    {
        /// <summary>
        /// Шаги слышны, если фактическая скорость игрока по земле больше этой доли скорости ходьбы (Player.json
        /// <c>walkSpeed</c>): 0.51 — медленный шаг (Ctrl, неполный наклон стика) не слышен, обычный — слышен. Бег слышен всегда.
        /// </summary>
        public float WalkFraction { get; set; } = 0.51f;

        /// <summary>
        /// Вплотную: ближе этого (по горизонтали между центрами, у врага крупнее 1 — дальше на половину разницы) враг
        /// замечает игрока в любом случае — сзади, на медленном шаге, стоящего. Не сквозь стены. 0 — выключено.
        /// </summary>
        public float TouchRadius { get; set; } = 1.2f;

        /// <summary>
        /// Слышны ли шаги: игрок бежит (<paramref name="running"/>) или его скорость — доля <paramref name="speedFraction"/>
        /// скорости ходьбы — больше <see cref="WalkFraction"/> (с тихим оружием — <see cref="StealthConfig.WalkFraction"/>).
        /// </summary>
        public bool Audible(bool running, float speedFraction, StealthConfig stealth = null) =>
            running || speedFraction > (stealth != null && stealth.WalkFraction > 0f ? stealth.WalkFraction : WalkFraction);

        /// <summary>
        /// Дальше этого враг не слышит шаги: радиус агро <paramref name="aggroRadius"/>, с тихим оружием — его доля
        /// <see cref="StealthConfig.HearingRadius"/>, м.
        /// </summary>
        public float HearingRadius(float aggroRadius, StealthConfig stealth = null) =>
            stealth == null ? aggroRadius : aggroRadius * stealth.HearingRadius;

        /// <summary>Радиус «вплотную» для врага размера <paramref name="enemySize"/>, м.</summary>
        public float TouchRadiusFor(float enemySize) =>
            TouchRadius <= 0f ? 0f : TouchRadius + Math.Max(0f, enemySize - 1f) * 0.5f;
    }

    /// <summary>
    /// Яд оружия (Items.json <c>poison</c>, кинжалы). Попадание после апгрейда <see cref="Upgrade"/> даёт врагу стаки
    /// статус-эффекта <see cref="Effect"/> (StatusEffects.json: длительность, складывание, подсветка). На
    /// <see cref="BurstStacks"/> стаках яд взрывается: урон носителю = <see cref="BurstDamagePerStack"/> × стаки × цвет,
    /// эффект снимается. С апгрейда <see cref="TickUpgrade"/> яд, пока висит, тикает:
    /// <see cref="TickDamagePerStack"/> × стаки × цвет раз в <see cref="TickInterval"/> секунд.
    /// </summary>
    [Preserve]
    public sealed class PoisonConfig
    {
        /// <summary>Id статус-эффекта яда в StatusEffects.json (вид Poison).</summary>
        public string Effect { get; set; } = "poison";

        /// <summary>Яд накладывается только с этим апгрейдом оружия (1..3); 0 — всегда.</summary>
        public int Upgrade { get; set; } = 1;

        /// <summary>Стаков за попадание, если у удара не задано своё <see cref="AttackStepConfig.PoisonStacks"/>.</summary>
        public int Stacks { get; set; } = 1;

        /// <summary>На стольких стаках яд взрывается (0 — не взрывается).</summary>
        public int BurstStacks { get; set; } = 6;

        /// <summary>Урон взрыва за каждый стак (× множитель цвета оружия по цвету врага).</summary>
        public float BurstDamagePerStack { get; set; } = 2f;

        /// <summary>С этого апгрейда яд тикает (0 — всегда; больше 3 — никогда).</summary>
        public int TickUpgrade { get; set; } = 2;

        /// <summary>Урон тика за каждый стак (× множитель цвета).</summary>
        public float TickDamagePerStack { get; set; } = 1f;

        /// <summary>Тики раз в столько секунд.</summary>
        public float TickInterval { get; set; } = 1f;

        public void Validate(string id)
        {
            if (string.IsNullOrEmpty(Effect))
                throw new InvalidOperationException($"item '{id}': poison.effect is required");
            if (Stacks < 0 || BurstStacks < 0 || BurstDamagePerStack < 0f || TickDamagePerStack < 0f)
                throw new InvalidOperationException($"item '{id}': poison stacks and damage must be >= 0");
            if (TickInterval <= 0f)
                throw new InvalidOperationException($"item '{id}': poison.tickInterval must be > 0");
        }
    }

    /// <summary>
    /// Тихое оружие (Items.json <c>stealth</c>, кинжалы): пока оно в руках, враги хуже слышат игрока — обычный шаг
    /// не слышен, бег слышен только ближе. Правила слуха — <see cref="HearingConfig"/>; «вплотную» и зрение не меняются.
    /// </summary>
    [Preserve]
    public sealed class StealthConfig
    {
        /// <summary>
        /// Шаги слышны быстрее этой доли скорости ходьбы (вместо <see cref="HearingConfig.WalkFraction"/>): больше 1 —
        /// обычный шаг не слышен, слышен только бег. 0 — как без тихого оружия.
        /// </summary>
        public float WalkFraction { get; set; } = 1.05f;

        /// <summary>Доля радиуса агро, в которой враг слышит шаги и бег (1 — весь радиус), 0..1.</summary>
        public float HearingRadius { get; set; } = 0.5f;

        public void Validate(string id)
        {
            if (WalkFraction < 0f)
                throw new InvalidOperationException($"item '{id}': stealth.walkFraction must be >= 0");
            HearingRadius = Math.Max(0f, Math.Min(1f, HearingRadius));
        }
    }

    /// <summary>
    /// Шкала выносливости врагов (poise) — общие правила для всех врагов. Скорость заполнения одна на всех,
    /// объём шкалы — у каждого типа (<see cref="EnemyConfig.Poise"/>). Заполнилась — враг ошеломлён.
    /// </summary>
    [Preserve]
    public sealed class PoiseConfig
    {
        /// <summary>
        /// Сколько шкалы заполняет один удар оружием. Умножается на множители оружия (<see cref="ItemConfig.Poise"/>)
        /// и удара (<see cref="AttackStepConfig.Poise"/>, <see cref="PlungeConfig.Poise"/>).
        /// </summary>
        public float Hit { get; set; } = 25f;

        /// <summary>Сколько шкалы заполняет парирование атаки врага.</summary>
        public float Parry { get; set; } = 100f;

        /// <summary>Через сколько секунд без ударов и парирований шкала начинает спадать.</summary>
        public float DecayDelay { get; set; } = 3f;

        /// <summary>Скорость спада шкалы, единиц в секунду (0 — не спадает).</summary>
        public float DecayRate { get; set; } = 10f;
    }

    /// <summary>Колесо выбора оружия: замедление времени, пока оно открыто, и кулдаун смены оружия.</summary>
    [Preserve]
    public sealed class WeaponWheelConfig
    {
        /// <summary>Скорость времени, пока колесо открыто (0.1 — в 10 раз медленнее; 1 — без замедления).</summary>
        public float TimeScale { get; set; } = 0.15f;

        /// <summary>Кулдаун смены оружия через колесо, секунды реального времени.</summary>
        public float SwitchCooldown { get; set; } = 0.6f;

        /// <summary>Мёртвая зона выбора сектора: доля радиуса колеса (мышь) или отклонения стика.</summary>
        public float DeadZone { get; set; } = 0.25f;

        /// <summary>Как быстро колесо раскрывается и закрывается, секунды реального времени.</summary>
        public float OpenTime { get; set; } = 0.08f;

        /// <summary>Сколько держать кнопку колеса до открытия, секунды реального времени; отпущена раньше — в руки предыдущее оружие.</summary>
        public float HoldTime { get; set; } = 0.2f;
    }

    /// <summary>Configs/Dummy.json — тренировочный манекен.</summary>
    [Preserve]
    public sealed class DummyConfig
    {
        public string Color { get; set; } = "red";
        public float TiltPerHit { get; set; } = 9f;
        public float MaxTilt { get; set; } = 20f;
        public float Stiffness { get; set; } = 120f;
        public float Damping { get; set; } = 7f;
        public float FlashDuration { get; set; } = 0.18f;
        public string FlashColor { get; set; } = "#FF2A1F";
        public float FlashIntensity { get; set; } = 2.5f;
    }

    /// <summary>Configs/Inventory.json.</summary>
    [Preserve]
    public sealed class InventoryConfig
    {
        public int Columns { get; set; } = 5;
        public int Rows { get; set; } = 5;
        public int QuickSlots { get; set; } = 4;

        /// <summary>
        /// Подобранное оружие сразу берётся в руки, если в руках ничего нет. Всё оружие в любом случае встаёт на колесо,
        /// в сетку не ложится.
        /// </summary>
        public bool AutoEquipOnPickup { get; set; } = true;
    }
}
