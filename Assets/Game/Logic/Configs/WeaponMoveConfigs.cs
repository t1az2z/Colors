using System;
using GameCore;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Заряд атаки удержанием кнопки (общий механизм: удар серии, позже — заряженный выстрел).
    /// Пока кнопка зажата, атака стоит на конце замаха и копит заряд; пик заряда — вспышка оружия
    /// и дополнительная выносливость. Отпустили во вспышку (<see cref="PerfectWindow"/>) — полный бонус
    /// <see cref="DamageMultiplier"/>; держат дольше — множитель за <see cref="Falloff"/> спадает до
    /// <see cref="HeldMultiplier"/>. Отпустили до пика — обычный удар без бонуса.
    /// </summary>
    [Preserve]
    public sealed class ChargeConfig
    {
        /// <summary>Заряд доступен только с этим апгрейдом оружия (1..3); 0 — всегда.</summary>
        public int Upgrade { get; set; }

        /// <summary>Сколько секунд держать кнопку после замаха до полного заряда (на столько удлиняется замах).</summary>
        public float Time { get; set; } = 0.4f;

        /// <summary>Сколько полный заряд можно держать, секунды; потом удар срывается сам. 0 — сразу после заряда.</summary>
        public float MaxHold { get; set; } = 0.5f;

        /// <summary>Окно вспышки после пика заряда, секунды: отпустили в нём — полный множитель <see cref="DamageMultiplier"/>.</summary>
        public float PerfectWindow { get; set; } = 0.12f;

        /// <summary>За сколько секунд после окна вспышки множитель спадает до <see cref="HeldMultiplier"/>.</summary>
        public float Falloff { get; set; } = 0.25f;

        /// <summary>Множитель урона во вспышку (поверх множителя удара).</summary>
        public float DamageMultiplier { get; set; } = 2f;

        /// <summary>Множитель урона, если заряд передержали (после спада).</summary>
        public float HeldMultiplier { get; set; } = 1.3f;

        /// <summary>Множитель отбрасывания во вспышку; при спаде уменьшается вместе с уроном.</summary>
        public float KnockbackMultiplier { get; set; } = 1.5f;

        /// <summary>Дополнительная выносливость за полный заряд (списывается в момент заряда; не хватило — без бонуса).</summary>
        public float StaminaCost { get; set; } = 10f;

        /// <summary>Вспышка и свечение оружия при заряде, сила (0 — без вспышки).</summary>
        public float Flash { get; set; } = 1f;

        public void Validate(string id)
        {
            if (Time < 0f || MaxHold < 0f || PerfectWindow < 0f || Falloff < 0f || StaminaCost < 0f || DamageMultiplier < 0f ||
                HeldMultiplier < 0f || KnockbackMultiplier < 0f || Flash < 0f)
                throw new InvalidOperationException($"weapon '{id}': charge values must not be negative");
        }
    }

    /// <summary>
    /// Отложенный добивающий удар (общий механизм для оружия): после <see cref="MinHits"/> ударов серии подряд
    /// пауза и ещё одно нажатие. Пауза отсчитывается от конца окна комбо (конец фиксации позы последнего удара):
    /// нажатие через <see cref="DelayMin"/>..<see cref="DelayMax"/> секунд запускает <see cref="Step"/>.
    /// </summary>
    [Preserve]
    public sealed class FinisherConfig
    {
        /// <summary>Добивающий доступен только с этим апгрейдом оружия (1..3); 0 — всегда.</summary>
        public int Upgrade { get; set; }

        /// <summary>Сколько ударов серии подряд нужно перед паузой.</summary>
        public int MinHits { get; set; } = 2;

        /// <summary>Окно паузы, секунды от конца фиксации позы последнего удара.</summary>
        public float DelayMin { get; set; } = 0.05f;
        public float DelayMax { get; set; } = 0.6f;

        /// <summary>
        /// Только после последнего удара серии (кинжалы: 3 удара, пауза, 4-й). Выключено — после любых
        /// <see cref="MinHits"/> ударов подряд.
        /// </summary>
        public bool AfterLastStep { get; set; }

        /// <summary>Сам добивающий удар (те же поля, что у удара серии; отскок — hop + отрицательный lunge).</summary>
        public AttackStepConfig Step { get; set; }

        public void Validate(string id)
        {
            if (Step == null)
                throw new InvalidOperationException($"weapon '{id}': finisher.step is required");
            if (MinHits < 1 || DelayMin < 0f || DelayMax < DelayMin)
                throw new InvalidOperationException($"weapon '{id}': finisher needs minHits >= 1 and 0 <= delayMin <= delayMax");
            Step.Normalize();
            Step.Charge?.Validate(id);
        }
    }

    /// <summary>
    /// Удар в прыжке: атака в воздухе не прерывает полёт — меч поднимается над головой, куб долетает
    /// по той же дуге, что и без удара, и при приземлении бьёт сверху вниз по площади вокруг себя с отбрасыванием.
    /// </summary>
    [Preserve]
    public sealed class PlungeConfig
    {
        /// <summary>Доступен только с этим апгрейдом оружия (1..3); 0 — всегда.</summary>
        public int Upgrade { get; set; }

        /// <summary>Движение удара (позы руки): меч — рубящий сверху (Chop), щит — удар вниз о землю (DownSmash).</summary>
        public AttackMotion Motion { get; set; } = AttackMotion.Chop;

        /// <summary>Наименьшая высота над землёй, с которой начинается удар (ниже — обычный удар), блоки.</summary>
        public float MinHeight { get; set; } = 0.35f;

        /// <summary>
        /// Удар начинается только после вершины прыжка: нажатие на подъёме не ниже <see cref="MinHeight"/> (и во время
        /// удара с подскоком) запоминается, удар — когда скорость вверх упадёт до <see cref="ApexSpeed"/>. Нажатие ниже
        /// не запоминается.
        /// </summary>
        public bool WaitApex { get; set; } = true;

        /// <summary>Скорость вверх (бл/с), ниже которой прыжок считается пройденным вершину: 0 — ровно вершина, меньше нуля — уже падает.</summary>
        public float ApexSpeed { get; set; } = 0.5f;

        /// <summary>
        /// Наклон куба в полёте вокруг его оси «вперёд», градусы: бок с оружием (щитом) уходит вниз, куб падает на щит
        /// (щит плашмя под кубом). 0 — без наклона. После приземления и фиксации позы куб встаёт за время возврата.
        /// </summary>
        public float BodyRoll { get; set; }

        /// <summary>Разворот куба в полёте вокруг вертикали, градусы: плечо с оружием выходит вперёд.</summary>
        public float BodyYaw { get; set; }

        /// <summary>За сколько секунд от начала удара куб поворачивается на <see cref="BodyRoll"/>.</summary>
        public float RollTime { get; set; } = 0.15f;

        /// <summary>Замах в воздухе (меч поднимается над головой), секунды.</summary>
        public float Hang { get; set; } = 0.1f;

        /// <summary>Радиус удара вокруг точки приземления, блоки.</summary>
        public float Radius { get; set; } = 1.8f;

        /// <summary>Множитель урона (от базового урона оружия).</summary>
        public float DamageMultiplier { get; set; } = 1.5f;

        /// <summary>Отбрасывание врагов от точки приземления.</summary>
        public float Knockback { get; set; } = 2.5f;

        /// <summary>Множитель заполнения шкалы выносливости врага ударом в прыжке (поверх множителя оружия).</summary>
        public float Poise { get; set; } = 1.5f;

        public float StaminaCost { get; set; } = 18f;

        /// <summary>Поза удара после приземления (акцент), секунды.</summary>
        public float LandHold { get; set; } = 0.25f;

        /// <summary>Возврат в стойку после приземления, секунды.</summary>
        public float Recovery { get; set; } = 0.2f;

        /// <summary>Окно эффекта (след клинка), доли всего удара; меньше нуля — автоматически.</summary>
        public float FxFrom { get; set; } = -1f;
        public float FxTo { get; set; } = -1f;

        public void Validate(string id)
        {
            if (Radius <= 0f)
                throw new InvalidOperationException($"weapon '{id}': plunge radius must be positive");
            if (Hang < 0f || MinHeight < 0f || RollTime < 0f || LandHold < 0f || Recovery < 0f || StaminaCost < 0f || DamageMultiplier < 0f || Knockback < 0f)
                throw new InvalidOperationException($"weapon '{id}': plunge values must not be negative");
        }

        /// <summary>
        /// Удар в прыжке как шаг атаки (для поз и таймингов): замах — подъём меча, удар — от конца замаха до земли
        /// (время удара стоит на середине, пока куб не коснётся земли), фиксация — поза после приземления.
        /// </summary>
        public AttackStepConfig ToStep()
        {
            var step = new AttackStepConfig
            {
                Motion = Motion,
                Windup = Hang,
                Strike = 0.1f,
                Hold = LandHold,
                Recovery = Recovery,
                DamageMultiplier = DamageMultiplier,
                Poise = Poise,
                Lunge = 0f,
                Range = Radius,
                Arc = 360f,
                Knockback = Knockback,
                StaminaCost = StaminaCost,
                RollLockFrom = 0f,
                RollLockTo = -1f,
                FxFrom = FxFrom,
                FxTo = FxTo
            };
            step.Normalize();
            return step;
        }
    }

    /// <summary>
    /// Удар о землю у удара серии (меч: 4-й, рубящий): когда клинок доходит до земли, кроме обычного попадания
    /// по дуге — урон по площади вокруг точки удара и волна по земле, как у удара в прыжке (<see cref="PlungeConfig"/>).
    /// Кто уже получил урон этим ударом по дуге, второй раз не получает. Заряд удара усиливает и удар о землю.
    /// </summary>
    [Preserve]
    public sealed class GroundSlamConfig
    {
        /// <summary>Радиус удара вокруг точки удара о землю, блоки.</summary>
        public float Radius { get; set; } = 1.6f;

        /// <summary>Множитель урона по площади (от базового урона оружия).</summary>
        public float DamageMultiplier { get; set; } = 1f;

        /// <summary>Отбрасывание врагов от точки удара.</summary>
        public float Knockback { get; set; } = 1.5f;

        /// <summary>Множитель заполнения шкалы выносливости врага ударом о землю (поверх множителя оружия).</summary>
        public float Poise { get; set; } = 1f;

        /// <summary>Доля фазы удара (0..1), в которой клинок касается земли; по умолчанию — конец удара.</summary>
        public float At { get; set; } = 1f;

        public void Validate(string id)
        {
            if (Radius <= 0f)
                throw new InvalidOperationException($"weapon '{id}': slam radius must be positive");
            if (DamageMultiplier < 0f || Knockback < 0f || Poise < 0f)
                throw new InvalidOperationException($"weapon '{id}': slam values must not be negative");
            if (At < 0f || At > 1f)
                throw new InvalidOperationException($"weapon '{id}': slam 'at' must be within 0..1");
        }
    }
    /// <summary>
    /// Бэкстаб (в духе Dark Souls): удар оружием за спиной врага — игрок в секторе <see cref="BehindAngle"/> за его
    /// спиной — запускает добивающую сцену. По любому врагу, кроме боссов: спокойному или в бою — урон
    /// × <see cref="UnstunnedDamageMultiplier"/>, ошеломлённому парированием (или сломанной шкалой) — × <see cref="DamageMultiplier"/>;
    /// ошеломлённого можно взять и спереди (рипост, <see cref="FrontAngle"/>). Игрок подтягивается к врагу, замахивается,
    /// как на 3-м ударе меча (укол), клинок проваливается во врага (урон в этот момент), держит его на мече, сталкивает
    /// щитом и отбрасывает.
    /// Пока идёт бэкстаб, враги не атакуют, игрок неуязвим; убитый враг раскалывается только после отброса.
    /// Фазы по порядку: <see cref="Align"/>, <see cref="Windup"/>, <see cref="Thrust"/>, <see cref="Impale"/>,
    /// <see cref="Shove"/>, <see cref="Recovery"/>.
    /// </summary>
    [Preserve]
    public sealed class RiposteConfig
    {
        /// <summary>Доступен только с этим апгрейдом оружия (1..3); 0 — всегда.</summary>
        public int Upgrade { get; set; }

        /// <summary>Множитель урона бэкстаба к урону удара серии <see cref="BaseStep"/> (цвет и статусы — сверху).</summary>
        public float DamageMultiplier { get; set; } = 8f;

        /// <summary>Номер удара серии (с 0), чей урон — основа бэкстаба (меч: 2 — третий удар, укол).</summary>
        public int BaseStep { get; set; } = 2;

        /// <summary>Бэкстаб и по врагу, чью шкалу стойкости сломали ударами (не только парированием).</summary>
        public bool AfterPoiseBreak { get; set; }

        /// <summary>Дальше этого от центра врага (по горизонтали) бэкстаб не начинается, м.</summary>
        public float Range { get; set; } = 2.4f;

        /// <summary>Сектор перед игроком, в котором должен стоять враг, градусы.</summary>
        public float Angle { get; set; } = 140f;

        /// <summary>
        /// Удар в спину: игрок должен стоять в этом секторе за спиной врага (весь сектор, градусы; 30 — по 15° от оси спины).
        /// 360 — откуда угодно.
        /// </summary>
        public float BehindAngle { get; set; } = 30f;

        /// <summary>
        /// Рипост спереди: тот же приём по ошеломлённому врагу, но игрок стоит в этом секторе перед лицом врага (весь сектор,
        /// градусы; 30 — по 15° от оси взгляда). 0 — рипоста спереди нет. Где сектор пересекается с <see cref="BehindAngle"/>,
        /// это бэкстаб.
        /// </summary>
        public float FrontAngle { get; set; } = 30f;

        /// <summary>Множитель урона рипоста спереди к урону удара серии <see cref="BaseStep"/> (цвет и статусы — сверху).</summary>
        public float FrontDamageMultiplier { get; set; } = 5f;

        /// <summary>
        /// Бэкстаб по неошеломлённому врагу (спокойному или в бою, в том числе элитному): игрок в секторе
        /// <see cref="BehindAngle"/> за его спиной — множитель урона к удару серии <see cref="BaseStep"/>. По ошеломлённому —
        /// <see cref="DamageMultiplier"/>. 0 и меньше — по неошеломлённому бэкстаба нет. Спереди неошеломлённого не взять.
        /// </summary>
        public float UnstunnedDamageMultiplier { get; set; } = 3f;

        /// <summary>Бэкстаб возможен и по неошеломлённому врагу (<see cref="UnstunnedDamageMultiplier"/> больше 0).</summary>
        public bool AllowsUnstunned => UnstunnedDamageMultiplier > 0f;

        /// <summary>
        /// Рипост сам после удачного парирования блоком второй руки (кинжалы, как выстрел дробовика после парирования):
        /// враг ошеломлён — через <see cref="AutoDelay"/> игрок берёт его без нажатия.
        /// </summary>
        public bool Auto { get; set; }

        /// <summary>Пауза перед автоматическим рипостом после парирования, секунды.</summary>
        public float AutoDelay { get; set; } = 0.12f;

        /// <summary>
        /// На каком расстоянии от центра врага размера 1 встаёт игрок (у врага крупнее — дальше на половину разницы), м.
        /// Ближе — клинок уходит во врага глубже.
        /// </summary>
        public float StandOff { get; set; } = 1.2f;

        /// <summary>Подтянуться к врагу и развернуться к нему, секунды.</summary>
        public float Align { get; set; } = 0.12f;

        /// <summary>Замах (клинок уходит назад к боку, как у укола), секунды.</summary>
        public float Windup { get; set; } = 0.35f;

        /// <summary>Выпад: клинок входит во врага, в конце — урон, секунды.</summary>
        public float Thrust { get; set; } = 0.1f;

        /// <summary>Враг висит на мече, секунды.</summary>
        public float Impale { get; set; } = 0.75f;

        /// <summary>Удар щитом до контакта (меч выходит), в конце — отброс врага, секунды. Короче — резче.</summary>
        public float Shove { get; set; } = 0.1f;

        /// <summary>
        /// Замах щитом перед толчком — конец фазы <see cref="Impale"/>: куб отклоняется назад и закручивается,
        /// щит отводится к телу, секунды.
        /// </summary>
        public float ShoveWindup { get; set; } = 0.3f;

        /// <summary>Шаг вперёд всем телом на толчке щитом, м.</summary>
        public float ShoveLunge { get; set; } = 0.3f;

        /// <summary>Доводка после контакта: щит ещё уходит вперёд, пока враг летит (начало возврата), секунды.</summary>
        public float ShoveFollow { get; set; } = 0.14f;

        /// <summary>Возврат в стойку, секунды.</summary>
        public float Recovery { get; set; } = 0.5f;

        /// <summary>Насколько дальше обычного укола уходит рука вперёд — клинок проваливается во врага, м.</summary>
        public float SinkDepth { get; set; } = 0.3f;

        /// <summary>Подъём врага на мече за время <see cref="Impale"/>, м (0 — не поднимается).</summary>
        public float Lift { get; set; } = 0.12f;

        /// <summary>Как далеко щит отбрасывает врага по земле, м.</summary>
        public float ThrowDistance { get; set; } = 3.5f;

        /// <summary>Подскок отброшенного врага, м/с вверх.</summary>
        public float ThrowHop { get; set; } = 6f;

        /// <summary>Сколько секунд после толчка враг ещё летит, прежде чем встать или расколоться (ждёт и приземления).</summary>
        public float ThrowTime { get; set; } = 0.45f;

        /// <summary>Фриз-кадры в момент удара клинком и в момент толчка щитом, секунды.</summary>
        public float HitStop { get; set; } = 0.14f;
        public float ShoveHitStop { get; set; } = 0.1f;

        /// <summary>Толчок камеры при ударе клинком и при толчке щитом.</summary>
        public float Shake { get; set; } = 0.35f;
        public float ShoveShake { get; set; } = 0.45f;

        /// <summary>Насколько камера подъезжает к игроку на время бэкстаба (доля расстояния, 0 — не подъезжает).</summary>
        public float CameraZoom { get; set; } = 0.22f;

        /// <summary>Длина бэкстаба целиком, секунды.</summary>
        public float Duration => Align + Windup + Thrust + Impale + Shove + Recovery;

        public void Validate(string id)
        {
            if (DamageMultiplier < 0f || FrontDamageMultiplier < 0f || Range <= 0f || Angle <= 0f || StandOff < 0f)
                throw new InvalidOperationException($"weapon '{id}': riposte needs damageMultiplier >= 0, frontDamageMultiplier >= 0, range > 0, angle > 0, standOff >= 0");
            if (Align < 0f || Windup < 0f || Thrust < 0f || Impale < 0f || Shove < 0f || Recovery < 0f || ThrowTime < 0f)
                throw new InvalidOperationException($"weapon '{id}': riposte phase times must be >= 0");
            if (BaseStep < 0)
                BaseStep = 0;
            CameraZoom = Math.Max(0f, Math.Min(0.8f, CameraZoom));
            BehindAngle = Math.Max(1f, Math.Min(360f, BehindAngle));
            FrontAngle = Math.Max(0f, Math.Min(360f, FrontAngle));
            ShoveWindup = Math.Max(0f, Math.Min(Impale, ShoveWindup));
            ShoveFollow = Math.Max(0f, Math.Min(Recovery, ShoveFollow));
            AutoDelay = Math.Max(0f, AutoDelay);
        }
    }
}

namespace ColorsAction.Configs
{
    /// <summary>Что делает нажатие атаки на возврате в стойку (после фиксации позы удара серии).</summary>
    public enum ComboRecoveryPress
    {
        /// <summary>Запоминается: следующий удар серии начнётся, когда удар закончится.</summary>
        Continue,

        /// <summary>Возврат обрывается: следующий удар серии начинается сразу, как в фиксации позы.</summary>
        ContinueNow,

        /// <summary>Запоминается: серия начнётся заново с первого удара, когда удар закончится.</summary>
        Restart,

        /// <summary>Нажатие пропадает.</summary>
        Ignore
    }

    /// <summary>
    /// Окна ввода продолжения серии (комбо). У оружия — общие (Items.json <c>comboInput</c>), у удара серии — свои поверх
    /// общих (<c>combo[i].comboInput</c>, пустое поле — как у оружия). Фазы удара: замах → удар → фиксация позы (Hold) →
    /// возврат → окно после удара (<see cref="After"/>).
    /// <list type="bullet">
    /// <item>замах и удар: нажатие не раньше <see cref="Buffer"/> секунд до фиксации запоминается и срабатывает на доле
    /// <see cref="BufferedAt"/> фиксации; раньше — пропадает;</item>
    /// <item>фиксация позы: нажатие сразу запускает следующий удар;</item>
    /// <item>возврат: <see cref="Recovery"/>;</item>
    /// <item>после удара: нажатие в течение <see cref="After"/> секунд продолжает серию, позже — серия заново.</item>
    /// </list>
    /// </summary>
    [Preserve]
    public sealed class ComboInputConfig
    {
        /// <summary>Самое раннее запоминаемое нажатие, секунды до начала фиксации позы; меньше нуля — весь удар с начала замаха.</summary>
        public float? Buffer { get; set; }

        /// <summary>На какой доле фиксации позы срабатывает запомненное нажатие (0..1): даёт позе прочитаться.</summary>
        public float? BufferedAt { get; set; }

        /// <summary>Нажатие на возврате; не задано — продолжает серию, если окно после удара больше нуля, иначе серия заново.</summary>
        public ComboRecoveryPress? Recovery { get; set; }

        /// <summary>Окно после удара, секунды: нажатие в нём продолжает серию. Не задано у оружия — устаревшее <c>comboWindow</c>.</summary>
        public float? After { get; set; }

        public void Validate(string id)
        {
            if (BufferedAt is < 0f or > 1f)
                throw new InvalidOperationException($"item '{id}': comboInput.bufferedAt must be within 0..1");
            if (After is < 0f)
                throw new InvalidOperationException($"item '{id}': comboInput.after must not be negative");
        }
    }
}
