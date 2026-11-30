using GameCore;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/MainMenu.json — главное меню: кадр камеры у персонажа, его поза и переход в игру. Без сохранения персонаж
    /// сидит на точке старта (<see cref="Sit"/>); с сохранением — у последнего костра: днём стоит, опираясь на воткнутое
    /// в землю оружие, щит прислонён к нему (<see cref="Lean"/>), ночью (<see cref="NightFrom"/>..<see cref="NightTo"/>)
    /// спит на боку, оружие лежит рядом (<see cref="Sleep"/>). При «Продолжить» персонаж подбирает оружие, пока камера
    /// отъезжает (<see cref="Pickup"/>). Углы — градусы, расстояния — метры.
    /// </summary>
    [Preserve]
    public sealed class MainMenuConfig
    {
        public const string Key = "MainMenu";

        public MainMenuCameraConfig Camera { get; set; } = new MainMenuCameraConfig();
        public MainMenuSitConfig Sit { get; set; } = new MainMenuSitConfig();

        /// <summary>Сколько секунд камера возвращается к обычному виду и персонаж встаёт после «Начать игру».</summary>
        public float StartBlend { get; set; } = 1.4f;

        /// <summary>Сколько секунд проявляется меню при запуске (мир виден сразу).</summary>
        public float FadeIn { get; set; } = 0.6f;

        /// <summary>Скорость времени в паузе (около нуля: мир почти стоит).</summary>
        public float PauseTimeScale { get; set; } = 0.001f;

        /// <summary>
        /// У костра персонаж повёрнут от огня на столько градусов: камера смотрит ему в лицо, и костёр виден в кадре сбоку
        /// за ним (0 — спиной к огню, костёр закрыт персонажем; 180 — лицом к огню).
        /// </summary>
        public float BonfireFacing { get; set; } = 100f;

        /// <summary>
        /// Сдвиг точки взгляда у костра вместо <see cref="MainMenuCameraConfig.ScreenShift"/>: персонаж ближе к центру, справа
        /// от него место для оружия, слева — костёр.
        /// </summary>
        public float BonfireScreenShift { get; set; } = 0.85f;

        /// <summary>Ночь в меню (поза «спит»): с этого часа…</summary>
        public float NightFrom { get; set; } = 20f;

        /// <summary>…до этого часа (через полночь).</summary>
        public float NightTo { get; set; } = 6f;

        public MainMenuLeanConfig Lean { get; set; } = new MainMenuLeanConfig();
        public MainMenuSleepConfig Sleep { get; set; } = new MainMenuSleepConfig();
        public MainMenuPickupConfig Pickup { get; set; } = new MainMenuPickupConfig();

        /// <summary>Позы у костра, когда в руках дальнобойное оружие (дробовик): днём сидит, ночью спит в обнимку с ним.</summary>
        public MainMenuGunConfig Gun { get; set; } = new MainMenuGunConfig();

        /// <summary>Час <paramref name="hour"/> — ночь (с <see cref="NightFrom"/> до <see cref="NightTo"/>, через полночь).</summary>
        public bool IsNight(float hour)
        {
            hour = ((hour % 24f) + 24f) % 24f;
            return NightFrom <= NightTo ? hour >= NightFrom && hour < NightTo : hour >= NightFrom || hour < NightTo;
        }
    }

    /// <summary>
    /// Позы у костра с дальнобойным оружием в руках (дробовик). Ствол модели — ось +Z, приклад — <see cref="StockLength"/>
    /// позади хвата, дуло — <see cref="MuzzleLength"/> впереди. День: персонаж сидит (форма — <see cref="MainMenuConfig.Sit"/>),
    /// дробовик стоит сбоку прикладом на земле, дулом вверх, верхом прислонён к кубу. Ночь: спит на боку головой к костру
    /// (форма — <see cref="MainMenuConfig.Sleep"/>), дробовик лежит перед ним вдоль тела, дуло у лица.
    /// </summary>
    [Preserve]
    public sealed class MainMenuGunConfig
    {
        /// <summary>От хвата (центра сокета) до торца приклада вдоль ствола, м.</summary>
        public float StockLength { get; set; } = 0.46f;

        /// <summary>От хвата до дула вдоль ствола, м.</summary>
        public float MuzzleLength { get; set; } = 0.86f;

        /// <summary>День: сторона (1 — справа от персонажа, -1 — слева).</summary>
        public float DaySide { get; set; } = -1f;

        /// <summary>День: приклад на земле — столько от центра куба вбок, м.</summary>
        public float DayDistance { get; set; } = 0.62f;

        /// <summary>День: приклад вперёд по взгляду, м.</summary>
        public float DayForward { get; set; } = 0.08f;

        /// <summary>День: наклон ствола к персонажу от вертикали, градусы.</summary>
        public float DayTilt { get; set; } = 12f;

        /// <summary>День: поворот ружья вокруг ствола, градусы (0 — верх ружья смотрит от персонажа).</summary>
        public float DayTwist { get; set; } = 0f;

        /// <summary>Ночь: на сколько градусов персонаж повернут от направления «от костра» (голова к костру при Roll 90).</summary>
        public float NightFacing { get; set; } = -90f;

        /// <summary>Ночь: ружьё перед персонажем — расстояние от центра вперёд, м.</summary>
        public float NightForward { get; set; } = 0.55f;

        /// <summary>Ночь: дуло сдвинуто к голове от центра куба, м.</summary>
        public float NightMuzzleToHead { get; set; } = 0.32f;

        /// <summary>Ночь: высота оси ствола над землёй, м.</summary>
        public float NightHeight { get; set; } = 0.1f;

        /// <summary>Ночь: поворот вокруг ствола, градусы (0 — верх ружья к телу, лежит на боку).</summary>
        public float NightTwist { get; set; } = 0f;

        /// <summary>Ночь: ствол приподнят к лицу, градусы.</summary>
        public float NightPitch { get; set; } = 8f;
    }

    /// <summary>
    /// День у костра: персонаж стоит и опирается на воткнутое в землю оружие перед собой, щит прислонён к оружию сбоку
    /// и наклонён. Смещения — от ног персонажа: вперёд по взгляду и вправо.
    /// </summary>
    [Preserve]
    public sealed class MainMenuLeanConfig
    {
        /// <summary>Поклон к оружию, градусы.</summary>
        public float Pitch { get; set; } = 6f;

        /// <summary>Крен вбок к оружию, градусы (минус — на правый бок, плюс — на левый; оружие слева).</summary>
        public float Roll { get; set; } = 8f;

        public float Squash { get; set; } = -0.04f;
        public float EyesClosed { get; set; } = 0.3f;
        public float LookDown { get; set; } = -0.1f;

        /// <summary>Оружие: на сколько перед персонажем и вправо, высота рукояти над землёй.</summary>
        public float WeaponForward { get; set; } = 0.45f;
        public float WeaponSide { get; set; } = -0.45f;
        public float GripHeight { get; set; } = 0.72f;

        /// <summary>Наклон оружия рукоятью к персонажу, градусы.</summary>
        public float WeaponTilt { get; set; } = 10f;

        /// <summary>Поворот плоскости клинка вокруг его оси, градусы.</summary>
        public float WeaponTwist { get; set; } = 0f;

        /// <summary>
        /// Щит: насколько правее оружия (минус — левее; щит смотрит лицом наружу, в ту же сторону), вперёд, высота сокета
        /// над землёй.
        /// </summary>
        public float ShieldSide { get; set; } = -0.3f;
        public float ShieldForward { get; set; } = -0.22f;
        public float ShieldHeight { get; set; } = 0.32f;

        /// <summary>Наклон щита верхом к оружию и поворот его лица вокруг вертикали (к камере), градусы.</summary>
        public float ShieldTilt { get; set; } = 18f;
        public float ShieldYaw { get; set; } = 15f;
    }

    /// <summary>Ночь у костра: персонаж спит на боку, глаза закрыты, оружие и щит лежат на земле рядом.</summary>
    [Preserve]
    public sealed class MainMenuSleepConfig
    {
        /// <summary>Поворот на бок, градусы (плюс — ложится на левый бок).</summary>
        public float Roll { get; set; } = 90f;

        public float Squash { get; set; } = -0.06f;
        public float EyesClosed { get; set; } = 1f;

        /// <summary>Высота точки взгляда камеры над землёй (лежит — ниже, чем сидит).</summary>
        public float LookHeight { get; set; } = 0.4f;

        /// <summary>Оружие на земле: вперёд, вправо, высота над землёй (толщина), поворот вокруг вертикали.</summary>
        public float WeaponForward { get; set; } = 0.7f;
        public float WeaponSide { get; set; } = 0.55f;
        public float WeaponHeight { get; set; } = 0.05f;
        public float WeaponYaw { get; set; } = 70f;

        /// <summary>Щит на земле: вперёд, вправо, высота, поворот.</summary>
        public float ShieldForward { get; set; } = 0.75f;
        public float ShieldSide { get; set; } = -0.55f;
        public float ShieldHeight { get; set; } = 0.06f;
        public float ShieldYaw { get; set; } = 20f;

        /// <summary>Буквы Z над головой спящего.</summary>
        public MainMenuSnoreConfig Snore { get; set; } = new MainMenuSnoreConfig();
    }

    /// <summary>
    /// Буквы Z над спящим (только поза сна в меню): кубическая Z появляется над головой каждые <see cref="Period"/> секунд,
    /// поднимается, покачивается, растёт и тает за <see cref="Life"/> секунд.
    /// </summary>
    [Preserve]
    public sealed class MainMenuSnoreConfig
    {
        /// <summary>Пауза между буквами, секунды (0 — букв нет).</summary>
        public float Period { get; set; } = 1.5f;

        /// <summary>Сколько живёт одна буква, секунды.</summary>
        public float Life { get; set; } = 3.0f;

        /// <summary>Откуда вылетает: от ног вверх и от центра к голове (персонаж лежит на боку), метры.</summary>
        public float Height { get; set; } = 0.8f;
        public float ToHead { get; set; } = 0.25f;

        /// <summary>Подъём за жизнь и снос в сторону головы, метры.</summary>
        public float Rise { get; set; } = 0.9f;
        public float Drift { get; set; } = 0.25f;

        /// <summary>Покачивание: амплитуда вбок (метры) и наклон (градусы), частота, Гц.</summary>
        public float Sway { get; set; } = 0.1f;
        public float Tilt { get; set; } = 14f;
        public float SwayRate { get; set; } = 0.7f;

        /// <summary>Высота буквы в начале и в конце, метры.</summary>
        public float SizeFrom { get; set; } = 0.14f;
        public float SizeTo { get; set; } = 0.36f;

        /// <summary>Доля жизни на проявление и на таяние.</summary>
        public float FadeIn { get; set; } = 0.15f;
        public float FadeOut { get; set; } = 0.45f;

        /// <summary>Непрозрачность в пике.</summary>
        public float Alpha { get; set; } = 0.85f;
    }

    /// <summary>
    /// Подбор оружия при «Продолжить»: пока камера отъезжает (вес меню идёт от 1 к 0), предметы летят дугой с земли в руки
    /// — между весами <see cref="From"/> и <see cref="To"/>.
    /// </summary>
    [Preserve]
    public sealed class MainMenuPickupConfig
    {
        public float From { get; set; } = 0.9f;
        public float To { get; set; } = 0.35f;

        /// <summary>Высота дуги, м.</summary>
        public float Arc { get; set; } = 0.45f;
    }

    [Preserve]
    public sealed class MainMenuCameraConfig
    {
        /// <summary>Угол камеры от лица персонажа: 0 — ровно в лицо, знак — в какую сторону.</summary>
        public float Yaw { get; set; } = -28f;

        /// <summary>Наклон камеры (обычный в игре — около 35).</summary>
        public float Pitch { get; set; } = 14f;

        public float Distance { get; set; } = 5.5f;

        /// <summary>Высота точки взгляда над ногами персонажа.</summary>
        public float LookHeight { get; set; } = 0.6f;

        /// <summary>Сдвиг точки взгляда вбок по экрану, метры: плюс — персонаж уходит вправо (слева — меню).</summary>
        public float ScreenShift { get; set; } = 1.35f;

        /// <summary>Медленное покачивание камеры по горизонтали: амплитуда, градусы, и период, секунды.</summary>
        public float SwayYaw { get; set; } = 2f;
        public float SwayPeriod { get; set; } = 14f;
    }

    /// <summary>Поза «сидит у костра»: куб приседает, чуть клонится вперёд, глаза прикрыты и смотрят вниз.</summary>
    [Preserve]
    public sealed class MainMenuSitConfig
    {
        /// <summary>Сжатие по высоте (&lt;0 — ниже и шире).</summary>
        public float Squash { get; set; } = -0.22f;

        /// <summary>Поклон вперёд, градусы.</summary>
        public float Pitch { get; set; } = 7f;

        /// <summary>Насколько прикрыты глаза, 0..1.</summary>
        public float EyesClosed { get; set; } = 0.45f;

        /// <summary>Взгляд вниз (-1..1, минус — вниз).</summary>
        public float LookDown { get; set; } = -0.15f;

        /// <summary>Подскок при вставании (скорость сжатия пружины).</summary>
        public float StandImpulse { get; set; } = 2.2f;
    }
}
