using System;
using System.Collections.Generic;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/DeathScreen.json — экран смерти игрока (<see cref="UI.DeathTimeline"/>, <see cref="UI.DeathPatternPicker"/>):
    /// куб раскалывается, экран заливается клетками по случайному паттерну, под закрытым экраном игрок переносится
    /// к костру, затем клетки уходят тем же порядком. Половина клеток — цветом убийцы, половина — цветом, которым его
    /// надо бить (напротив на круге): подсказка, какое оружие взять. Рисует шейдер ColorsAction/UI/DeathWipe.
    /// </summary>
    [Preserve]
    public sealed class DeathScreenConfig : IConfigPostLoad
    {
        public const string Key = "DeathScreen";

        /// <summary>false — старое поведение: пауза <see cref="PlayerConfig.RespawnDelay"/> и перенос без заливки.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Сколько осколки куба летят до начала заливки, с.</summary>
        public float ShatterSeconds { get; set; } = 0.5f;

        /// <summary>Заливка экрана, с.</summary>
        public float CoverSeconds { get; set; } = 0.45f;

        /// <summary>Экран целиком закрыт (здесь игрок переносится к костру), с.</summary>
        public float HoldSeconds { get; set; } = 0.1f;

        /// <summary>Раскрытие экрана, с.</summary>
        public float UncoverSeconds { get; set; } = 0.45f;

        /// <summary>Доля раскрытия (0..1), после которой игроку возвращается управление.</summary>
        public float ControlAt { get; set; } = 0.5f;

        /// <summary>Клеток по ширине экрана (паттерн может задать своё).</summary>
        public int CellsAcross { get; set; } = 16;

        /// <summary>Разброс старта клеток (0..0.95): 0 — все клетки разом, ближе к 1 — строго по очереди.</summary>
        public float Spread { get; set; } = 0.6f;

        /// <summary>Объём клеток: светлее верхний край и темнее нижний (у изо-кубов — грани), 0 — плоско.</summary>
        public float Bevel { get; set; } = 0.14f;

        /// <summary>Разброс яркости клеток (± доля).</summary>
        public float Jitter { get; set; } = 0.05f;

        /// <summary>Сколько последних паттернов не повторять (обрезается до числа паттернов − 1).</summary>
        public int AvoidRecent { get; set; } = 30;

        /// <summary>Цвета, когда убийцы нет (падение, утопление) или его цвет не на круге: основной и вторая половина.</summary>
        public string NeutralColor { get; set; } = "#9EA0A6";

        public string NeutralCounterColor { get; set; } = "#5E6066";

        public List<DeathPatternConfig> Patterns { get; set; } = new List<DeathPatternConfig>();

        public void OnConfigLoaded()
        {
            ShatterSeconds = Math.Max(0f, ShatterSeconds);
            CoverSeconds = Math.Max(0.01f, CoverSeconds);
            HoldSeconds = Math.Max(0f, HoldSeconds);
            UncoverSeconds = Math.Max(0.01f, UncoverSeconds);
            ControlAt = Math.Max(0f, Math.Min(1f, ControlAt));
            CellsAcross = Math.Max(2, CellsAcross);
            Spread = Math.Max(0f, Math.Min(0.95f, Spread));
            AvoidRecent = Math.Max(0, AvoidRecent);
            Patterns ??= new List<DeathPatternConfig>();
            foreach (var p in Patterns)
            {
                p.Weight = Math.Max(0f, p.Weight);
                p.Spread = Math.Max(0f, Math.Min(0.95f, p.Spread));
                p.CellsAcross = Math.Max(0, p.CellsAcross);
            }
        }

        /// <summary>Разброс старта клеток для паттерна: свой или общий.</summary>
        public float SpreadOf(DeathPatternConfig pattern) => pattern != null && pattern.Spread > 0f ? pattern.Spread : Spread;

        /// <summary>Клеток по ширине для паттерна: своё или общее.</summary>
        public int CellsOf(DeathPatternConfig pattern) => pattern != null && pattern.CellsAcross > 1 ? pattern.CellsAcross : CellsAcross;
    }

    /// <summary>Один паттерн экрана смерти: порядок клеток × форма клетки × как делятся два цвета × сетка.</summary>
    [Preserve]
    public sealed class DeathPatternConfig
    {
        public string Id { get; set; }

        public DeathOrder Order { get; set; } = DeathOrder.Diagonal;

        public DeathShape Shape { get; set; } = DeathShape.Square;

        public DeathSplit Split { get; set; } = DeathSplit.Checker;

        public DeathGrid Grid { get; set; } = DeathGrid.Square;

        /// <summary>Свой разброс старта клеток, 0 — общий <see cref="DeathScreenConfig.Spread"/>.</summary>
        public float Spread { get; set; }

        /// <summary>Клетка докручивается на столько градусов, пока растёт.</summary>
        public float Spin { get; set; }

        /// <summary>Рост с перелётом (пружинит).</summary>
        public bool Pop { get; set; }

        /// <summary>Наоборот: клетка заполняется от краёв к середине.</summary>
        public bool Invert { get; set; }

        /// <summary>Своё число клеток по ширине, 0 — общее.</summary>
        public int CellsAcross { get; set; }

        /// <summary>Вес при случайном выборе, 0 — не выпадает.</summary>
        public float Weight { get; set; } = 1f;

        public bool Enabled { get; set; } = true;
    }

    /// <summary>В каком порядке клетки появляются. Угол и направление каждый раз случайно отражаются.</summary>
    public enum DeathOrder
    {
        /// <summary>Диагональными рядами из угла.</summary>
        Diagonal,

        /// <summary>Рядами снизу вверх с лёгким наклоном.</summary>
        Rows,

        /// <summary>Столбцами слева направо с лёгким наклоном.</summary>
        Columns,

        /// <summary>Змейкой по рядам: ряд туда, следующий обратно.</summary>
        SnakeRows,

        /// <summary>Змейкой по столбцам.</summary>
        SnakeColumns,

        /// <summary>Диагональ из угла с рваной лесенкой: каждый ряд со своим сдвигом.</summary>
        Staircase,

        /// <summary>Из двух противоположных углов навстречу.</summary>
        TwoCorners,

        /// <summary>Волной от точки на экране, где погиб игрок.</summary>
        FromDeath,

        /// <summary>Квадратной спиралью от краёв к центру.</summary>
        Spiral,

        /// <summary>По часовой стрелке вокруг центра.</summary>
        Clock,

        /// <summary>Шахматка в два прохода.</summary>
        Checker,

        /// <summary>Столбцы в случайном порядке копятся снизу.</summary>
        Stacks,

        /// <summary>Вразброс, чуть раньше снизу.</summary>
        Noise,

        /// <summary>Квадратами от центра к краям.</summary>
        CenterOut,

        /// <summary>Уголками-«Г» из угла.</summary>
        CornerSquares,

        /// <summary>Гребёнка: чётные ряды слева, нечётные справа.</summary>
        Comb,

        /// <summary>Диагональ волной.</summary>
        Wave,

        /// <summary>Квадратами от краёв к центру.</summary>
        EdgesIn,

        /// <summary>Дождь: столбцы сверху вниз, каждый со своим стартом.</summary>
        Rain,

        /// <summary>Чётные столбцы снизу, нечётные сверху.</summary>
        Interleave
    }

    /// <summary>Форма, которой клетка растёт, пока не закроет свой квадрат.</summary>
    public enum DeathShape
    {
        Square,
        Diamond,
        Circle,

        /// <summary>Вогнутая четырёхлучевая звезда.</summary>
        Star,

        Plus,

        /// <summary>Косой крест.</summary>
        Cross,

        /// <summary>Заливка клетки по диагонали из угла (как опрокинутый куб).</summary>
        Wipe,

        /// <summary>Заливка снизу вверх.</summary>
        Blinds,

        /// <summary>Заливка слева направо.</summary>
        Bars,

        Triangle,

        /// <summary>Изометрический куб с тремя гранями, только для сетки <see cref="DeathGrid.Hex"/>.</summary>
        Cube
    }

    /// <summary>Как клетки делятся на цвет убийцы и цвет-подсказку (примерно пополам).</summary>
    public enum DeathSplit
    {
        Checker,
        Rows,
        Columns,

        /// <summary>Диагональные полосы в две клетки.</summary>
        Diagonals,

        Random,

        /// <summary>Первая половина по порядку — цвет убийцы, вторая — подсказка.</summary>
        Halves,

        /// <summary>По диагонали экрана.</summary>
        Sides,

        /// <summary>Квадратные кольца в две клетки вокруг центра.</summary>
        Rings
    }

    public enum DeathGrid
    {
        Square,

        /// <summary>Кирпичная кладка: нечётные ряды сдвинуты на полклетки.</summary>
        Brick,

        /// <summary>Шестиугольники — изометрические кубы.</summary>
        Hex
    }
}
