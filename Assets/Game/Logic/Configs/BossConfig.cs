using System;
using GameCore;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Босс (Configs/Bosses.json, таблица по id типа; ключ <see cref="Key"/>). Первый — каменный голем «Chroma A»
    /// (GDD, раздел 11): тело-куб и два кулака, стадия 1 — серое тело и оранжевые руки, стадия 2 — летающий зелёный ромб.
    /// Все времена — секунды, расстояния — метры (кубы).
    /// </summary>
    [Preserve]
    public sealed class BossConfig
    {
        /// <summary>Ключ таблицы в Configs.</summary>
        public const string Key = "Bosses";

        /// <summary>Ключ строки имени на полосе здоровья (Localization/ru.json).</summary>
        public string Name { get; set; } = "boss.golem.name";

        /// <summary>Здоровье на весь бой: тело + обе руки. Полоса внизу экрана показывает эту сумму.</summary>
        public float MaxHealth { get; set; } = 640f;

        /// <summary>Доля здоровья каждой руки от <see cref="MaxHealth"/> (по дизайну — четверть).</summary>
        public float HandShare { get; set; } = 0.25f;

        /// <summary>
        /// Сколько здоровья тела (доля от его запаса) стадия 1 снять не может: тело в первой стадии почти не ранится,
        /// а вторая стадия должна остаться полноценной.
        /// </summary>
        public float Phase1BodyFloor { get; set; } = 0.7f;

        /// <summary>
        /// Урон по телу в стадии 1 за удар любым оружием (стан и цвет не влияют): тело почти не ранится, бить надо руки.
        /// 0 и меньше — по-старому, множителями <see cref="BodyArmor"/> / <see cref="StunnedBodyArmor"/>.
        /// </summary>
        public float Phase1BodyDamage { get; set; } = 1f;

        /// <summary>
        /// Доля общего здоровья, на которой начинается стадия 2 (ромб), даже если руки ещё целы: оставшиеся руки
        /// разваливаются вместе с оболочкой. Обе руки сломаны — стадия 2 начинается в любом случае.
        /// </summary>
        public float Phase2At { get; set; } = 0.5f;

        /// <summary>Множитель урона по телу в стадии 1 («почти не получает урон»), если <see cref="Phase1BodyDamage"/> ≤ 0.</summary>
        public float BodyArmor { get; set; } = 0.1f;

        /// <summary>Множитель урона по телу в стадии 1, пока босс в стане (броня ослабла).</summary>
        public float StunnedBodyArmor { get; set; } = 0.6f;

        /// <summary>Увеличенный урон в стане (стадия 1) и по упавшему ромбу (стадия 2): умножает урон по всем частям.</summary>
        public float StunDamageMultiplier { get; set; } = 1.5f;

        /// <summary>Ребро куба тела и кулака.</summary>
        public float BodySize { get; set; } = 2.2f;
        public float HandSize { get; set; } = 1.3f;

        /// <summary>Цвета: тело (не на круге — урон без множителя), руки, ромб второй стадии.</summary>
        public string BodyColor { get; set; } = "none";
        public string HandColor { get; set; } = "orange";
        public string CrystalColor { get; set; } = "green";

        /// <summary>Игрок подошёл ближе — груда камней поднимается (<see cref="WakeDuration"/>), начинается бой.</summary>
        public float WakeRadius { get; set; } = 7f;
        public float WakeDuration { get; set; } = 3f;

        /// <summary>Игрок убежал дальше этого от места босса — босс возвращается и ложится с полным здоровьем.</summary>
        public float LeashRadius { get; set; } = 20f;

        /// <summary>Пауза после каждой атаки — окно для удара или лечения: случайно от Min до Max.</summary>
        public float RestMin { get; set; } = 3f;
        public float RestMax { get; set; } = 4f;

        /// <summary>Шаг тела к игроку (подход, серия ударов сверху), м/с; поворот, градусы в секунду.</summary>
        public float MoveSpeed { get; set; } = 2.2f;
        public float TurnSpeed { get; set; } = 120f;

        /// <summary>Шкала выносливости стадии 1 и стан при её заполнении.</summary>
        public float Poise { get; set; } = 400f;
        public float StunDuration { get; set; } = 4f;

        /// <summary>Множитель вклада ударов игрока в шкалу (стадия 1).</summary>
        public float HitPoiseMultiplier { get; set; } = 1f;

        /// <summary>Удар поглощён парированием, шкала не заполнилась: столько босс собирается перед следующим ударом серии.</summary>
        public float DeflectDuration { get; set; } = 0.45f;

        /// <summary>Рука сломана: босс вздрагивает и стоит столько, потом отдыхает как после атаки.</summary>
        public float HandBreakPause { get; set; } = 1.2f;

        /// <summary>Кулак в атаке повёрнут к центру (к линии перед боссом), градусы.</summary>
        public float HandInwardYaw { get; set; } = 18f;

        /// <summary>Темп атак одной рукой: множитель времён замаха (больше 1 — медленнее).</summary>
        public float OneHandTempo { get; set; } = 1f;

        /// <summary>Вес выбора атаки: серия ударов сверху и серия ударов кулаками.</summary>
        public float SlamWeight { get; set; } = 1f;
        public float PunchWeight { get; set; } = 1f;

        public BossSlamConfig Slam { get; set; } = new BossSlamConfig();
        public BossPunchConfig Punch { get; set; } = new BossPunchConfig();
        public BossJumpConfig Jump { get; set; } = new BossJumpConfig();

        /// <summary>Превращение в ромб после второй сломанной руки (неуязвим).</summary>
        public float TransformDuration { get; set; } = 3.5f;

        public BossCrystalConfig Crystal { get; set; } = new BossCrystalConfig();

        /// <summary>Ромб разбит: сколько он трясётся перед взрывом.</summary>
        public float DyingDuration { get; set; } = 1.2f;

        /// <summary>Опыт за победу и сколько осколков-опыта летит к игроку.</summary>
        public int Experience { get; set; } = 300;
        public int ExperiencePieces { get; set; } = 30;

        /// <summary>Что остаётся на земле после победы (id из Items.json), пусто — ничего.</summary>
        public string Drop { get; set; } = "green_shard";

        /// <summary>Запас здоровья одной руки.</summary>
        public float HandHealth => MaxHealth * Clamp01(HandShare);

        /// <summary>Запас здоровья тела: всё, что не руки.</summary>
        public float BodyHealth => Math.Max(1f, MaxHealth - 2f * HandHealth);

        private static float Clamp01(float v) => v < 0f ? 0f : v > 0.5f ? 0.5f : v;
    }

    /// <summary>
    /// Комбо 1: удары руками сверху по очереди (левая, правая…), босс идёт на игрока. Удар — по области размером с руку,
    /// не блокируется и не парируется: спасает перекат. Знак неблокируемой атаки горит всё комбо.
    /// </summary>
    [Preserve]
    public sealed class BossSlamConfig
    {
        public int Steps { get; set; } = 6;
        public float Windup { get; set; } = 0.75f;
        public float Strike { get; set; } = 0.14f;
        public float Hold { get; set; } = 0.3f;

        /// <summary>Радиус круга удара вокруг точки, куда опустилась рука.</summary>
        public float AreaRadius { get; set; } = 1.0f;

        /// <summary>Как далеко от центра тела рука может ударить (точку удара тянет к игроку не дальше).</summary>
        public float Reach { get; set; } = 3.2f;

        public float Damage { get; set; } = 25f;

        /// <summary>Отброс игрока из-под удара (множитель отброса игрока).</summary>
        public float Knockback { get; set; } = 3f;

        /// <summary>Скорость шага к игроку на замахе (доля <see cref="BossConfig.MoveSpeed"/>).</summary>
        public float Advance { get; set; } = 1f;

        /// <summary>Высота руки над землёй в верхней точке замаха.</summary>
        public float LiftHeight { get; set; } = 3f;

        /// <summary>
        /// Удар не по центру перед боссом, а со смещением вбок к своей стороне (левая — левее, правая — правее), м.
        /// Меньше радиуса удара — игрок на линии перед боссом всё равно попадает под удар.
        /// </summary>
        public float SideOffset { get; set; } = 0.9f;
    }

    /// <summary>Комбо 2: удары кулаками левой, правой, левой, как боксёр. Блокируются и парируются, отбрасывают меньше.</summary>
    [Preserve]
    public sealed class BossPunchConfig
    {
        public int Steps { get; set; } = 3;
        public float Windup { get; set; } = 0.6f;
        public float Strike { get; set; } = 0.12f;
        public float Hold { get; set; } = 0.3f;

        /// <summary>Дальность удара от центра тела; дальше — босс сначала подходит.</summary>
        public float Range { get; set; } = 3.3f;

        /// <summary>Ширина сектора удара, градусы.</summary>
        public float Arc { get; set; } = 70f;

        /// <summary>Куда приходит кулак: смещение от центра к своей стороне (левая — левее, правая — правее), м.</summary>
        public float SideOffset { get; set; } = 0.95f;

        public float Damage { get; set; } = 18f;
        public float Knockback { get; set; } = 1.2f;

        /// <summary>Окно парирования относительно начала удара (как у врагов).</summary>
        public float ParryFrom { get; set; } = -0.08f;
        public float ParryTo { get; set; } = 0.1f;

        /// <summary>Подход к игроку перед серией: не дольше этого, потом босс выбирает удары сверху.</summary>
        public float ApproachTimeout { get; set; } = 2.5f;
    }

    /// <summary>Атака с прыжка: игрок дальше <see cref="MinDistance"/> — босс сжимается и прыгает на него. Не блокируется.</summary>
    [Preserve]
    public sealed class BossJumpConfig
    {
        public float MinDistance { get; set; } = 6f;
        public float Crouch { get; set; } = 0.7f;
        public float Air { get; set; } = 0.9f;

        /// <summary>После приземления: стоит, потом пауза отдыха.</summary>
        public float Recover { get; set; } = 0.6f;

        /// <summary>Прыжков в серии подряд: каждый целится в игрока заново (с упреждением).</summary>
        public int Count { get; set; } = 3;

        /// <summary>Между прыжками серии: стоит после приземления (<see cref="ChainRecover"/>) и приседает короче (<see cref="ChainCrouch"/>).</summary>
        public float ChainRecover { get; set; } = 0.3f;
        public float ChainCrouch { get; set; } = 0.45f;

        /// <summary>Высота дуги прыжка над точкой старта.</summary>
        public float Height { get; set; } = 3.5f;

        /// <summary>Дальше этого не прыгает: точка приземления тянется к игроку не дальше.</summary>
        public float MaxDistance { get; set; } = 14f;

        public float AreaRadius { get; set; } = 2.4f;
        public float Damage { get; set; } = 30f;
        public float Knockback { get; set; } = 3.5f;

        /// <summary>
        /// Упреждение: босс целится туда, где игрок окажется к приземлению (скорость игрока × время полёта × Lead).
        /// 0 — в текущую позицию, 1 — полное упреждение.
        /// </summary>
        public float Lead { get; set; } = 1f;
    }

    /// <summary>
    /// Стадия 2: зелёный ромб в воздухе. Цикл: медленное вращение (окно для атаки) → раскрутка → залп лучей → замедление.
    /// Лучи блокируются и парируются; парированный луч летит обратно в ромб, наносит урон и копит шкалу стана.
    /// Шкала полная — ромб падает и лежит на боку, тогда его бьют и мечом.
    /// </summary>
    [Preserve]
    public sealed class BossCrystalConfig
    {
        /// <summary>Центр ромба над землёй в полёте.</summary>
        public float HoverHeight { get; set; } = 3.4f;

        /// <summary>Высота и ширина ромба.</summary>
        public float Height { get; set; } = 2.2f;
        public float Width { get; set; } = 1.5f;

        public float Rise { get; set; } = 2f;
        public float Window { get; set; } = 4f;
        public float SpinUp { get; set; } = 1f;
        public float SpinDown { get; set; } = 1f;

        /// <summary>Скорость вращения: медленная (окно) и быстрая (залп), градусы в секунду.</summary>
        public float SlowSpin { get; set; } = 40f;
        public float FastSpin { get; set; } = 540f;

        /// <summary>Лучей в залпе и пауза между ними.</summary>
        public int Volley { get; set; } = 10;
        public float Interval { get; set; } = 0.45f;

        public float BeamSpeed { get; set; } = 11f;

        /// <summary>
        /// Упреждение залпа: каждый луч летит туда, где игрок окажется к его прилёту (скорость игрока × время полёта × Lead).
        /// 0 — в текущую позицию, 1 — полное упреждение.
        /// </summary>
        public float VolleyLead { get; set; } = 1f;
        public float BeamDamage { get; set; } = 14f;
        public float BeamKnockback { get; set; } = 0.8f;

        /// <summary>Сколько луч летит, если ни во что не попал.</summary>
        public float BeamRange { get; set; } = 30f;

        /// <summary>Окно парирования луча относительно момента попадания в игрока (минус — до попадания).</summary>
        public float ParryFrom { get; set; } = -0.16f;
        public float ParryTo { get; set; } = 0.05f;

        /// <summary>Отражённый луч: скорость обратно, урон и вклад в шкалу стана.</summary>
        public float ReflectSpeed { get; set; } = 18f;
        public float ReflectDamage { get; set; } = 30f;
        public float ReflectPoise { get; set; } = 100f;

        /// <summary>Шкала стана ромба и вклад обычных ударов в неё (главное — отражённые лучи).</summary>
        public float Poise { get; set; } = 300f;
        public float HitPoiseMultiplier { get; set; } = 0.25f;

        /// <summary>Падение на землю, лежит на боку (можно бить мечом, урон × <see cref="BossConfig.StunDamageMultiplier"/>), подъём.</summary>
        public float Fall { get; set; } = 0.6f;
        public float Fallen { get; set; } = 5f;
        public float Recover { get; set; } = 1.5f;

        /// <summary>
        /// Свечение второй стадии (HDR-множители, выше 1 — ловит bloom): тело ромба (свет = чистый тон его цвета × <see cref="Glow"/>),
        /// светящиеся грани и трещины ромба (× <see cref="EdgeGlow"/>), янтарные осколки кольца и залпа (× <see cref="ShardGlow"/>).
        /// </summary>
        public float Glow { get; set; } = 0.9f;
        public float EdgeGlow { get; set; } = 1.2f;
        public float ShardGlow { get; set; } = 1.2f;

        /// <summary>Вес выбора залпа после окна (вторая атака — <see cref="Spiral"/>, её вес — <see cref="BossSpiralConfig.Weight"/>).</summary>
        public float VolleyWeight { get; set; } = 1f;

        public BossSpiralConfig Spiral { get; set; } = new BossSpiralConfig();
    }

    /// <summary>
    /// Стадия 2, вторая атака ромба — «спираль»: опускается низко над землёй (<see cref="Lower"/>), ложится на бок
    /// (<see cref="Tilt"/>), <see cref="Duration"/> медленно вращается вокруг вертикали и выпускает медленные зелёные снаряды
    /// из концов (<see cref="Ends"/>: два длинных конца и два боковых угла) — на полу закручиваются четыре руки спирали. Потом встаёт (<see cref="Tilt"/>) и поднимается (<see cref="Rise"/>).
    /// Снаряды блокируются щитом, перекат проходит сквозь них, перепрыгнуть можно; не парируются. Пока ромб лежит низко,
    /// его достаёт и меч.
    /// </summary>
    [Preserve]
    public sealed class BossSpiralConfig
    {
        /// <summary>Вес выбора после окна (против <see cref="BossCrystalConfig.VolleyWeight"/>); 0 — атаки нет.</summary>
        public float Weight { get; set; } = 1f;

        /// <summary>Центр ромба над землёй, пока он лежит на боку (нижний край — на половину ширины ниже).</summary>
        public float Height { get; set; } = 1.4f;

        /// <summary>Спуск, поворот на бок (и обратно), сама спираль, подъём — секунды.</summary>
        public float Lower { get; set; } = 1.2f;
        public float Tilt { get; set; } = 0.8f;
        public float Duration { get; set; } = 15f;
        public float Rise { get; set; } = 1.2f;

        /// <summary>Скорость вращения лежащего ромба, градусы в секунду.</summary>
        public float Spin { get; set; } = 45f;

        /// <summary>Доля <see cref="Duration"/>, на которой вращение меняет направление (0 или ≥ 1 — не меняет).</summary>
        public float ReverseAt { get; set; } = 0.5f;

        /// <summary>За столько секунд до смены направления ромб замедляется до нуля и столько же разгоняется обратно.</summary>
        public float ReverseBlend { get; set; } = 0.6f;

        /// <summary>Пауза между выстрелами: каждый раз стреляют все концы сразу.</summary>
        public float Interval { get; set; } = 0.3f;

        /// <summary>
        /// Сколько концов стреляет: 2 — только длинные концы ромба, 4 — ещё и два боковых угла (крест, четыре руки спирали).
        /// </summary>
        public int Ends { get; set; } = 4;

        /// <summary>Снаряд: скорость, урон, отброс, дальность, высота полёта над землёй, радиус попадания, размер.</summary>
        public float ShotSpeed { get; set; } = 4f;
        public float ShotDamage { get; set; } = 15f;
        public float ShotKnockback { get; set; } = 0.6f;
        public float ShotRange { get; set; } = 18f;
        public float ShotHeight { get; set; } = 0.6f;
        public float ShotRadius { get; set; } = 0.45f;
        public float ShotSize { get; set; } = 0.55f;

        /// <summary>Свечение снаряда: свет = чистый зелёный ромба × множитель (выше 1 — ловит bloom).</summary>
        public float ShotGlow { get; set; } = 1.8f;

        /// <summary>Концы, которые стреляют (<see cref="Ends"/>: 2 или 4).</summary>
        public int ShotEnds => Ends >= 4 ? 4 : 2;

        /// <summary>Выстрелов с каждого конца за всю спираль.</summary>
        public int Shots => Math.Max(1, (int)Math.Floor(Math.Max(0f, Duration) / Math.Max(0.01f, Interval) + 1e-3));
    }
}
