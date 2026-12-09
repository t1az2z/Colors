using GameCore;

namespace ColorsAction.Configs
{
    /// <summary>Вариант среза перекрытий над игроком (<see cref="FloorCutConfig.Mode"/>).</summary>
    public enum FloorCutMode
    {
        /// <summary>Среза нет: перекрытия видны всегда.</summary>
        Off,

        /// <summary>(а) Круг вокруг игрока: всё выше высоты среза внутри радиуса растворяется, пока над игроком есть перекрытие.</summary>
        Circle,

        /// <summary>(б) Скрывается вся связная крыша над игроком: столбцы с перекрытием, связанные со столбцом игрока.</summary>
        Roof
    }

    /// <summary>
    /// Configs/FloorCut.json — срез перекрытий над игроком (Docs/Floors.html, прототип этажности). Меняет только вид:
    /// коллизия, карта пути и логика остаются как есть; тени скрытые перекрытия
    /// отбрасывают по-прежнему (под мостом темно). Логика — <see cref="Level.FloorCut"/>, вид — FloorCutView
    /// и шейдеры (FloorCut.hlsl).
    /// </summary>
    [Preserve]
    public sealed class FloorCutConfig
    {
        public const string Key = "FloorCut";

        /// <summary>Вариант по умолчанию (окно «Параметры запуска» может подменить).</summary>
        public FloorCutMode Mode { get; set; } = FloorCutMode.Circle;

        /// <summary>
        /// Высота среза над полом под игроком, блоков: всё, что выше «пол + это», может скрыться. Зона среза может задать
        /// свою (<see cref="Level.CutZone.HeightAbove"/>).
        /// </summary>
        public int HeightAbove { get; set; } = 1;

        /// <summary>
        /// Срез только в зонах среза уровня (<see cref="Level.CutZone"/>, раздел <c>cutZones</c>): вне зон перекрытия видны
        /// всегда. false — срез везде, где над игроком перекрытие (сравнение вариантов, отладка).
        /// </summary>
        public bool ZonesOnly { get; set; } = true;

        /// <summary>(а) Радиус выреза, м: цилиндр вдоль линии игрок→камера — на экране круг этого радиуса вокруг игрока.</summary>
        public float Radius { get; set; } = 5f;

        /// <summary>(а) Мягкость края круга (дизеринг), м. 0 — чёткий край с линией разреза, круг растёт от игрока.</summary>
        public float Softness { get; set; } = 1.5f;

        /// <summary>Время проявления/растворения, с.</summary>
        public float FadeTime { get; set; } = 0.25f;

        /// <summary>(б) На сколько столбцов вокруг крыши срезать ещё (стены вокруг комнаты), 0 — только крыша.</summary>
        public int RoofDilate { get; set; } = 1;

        /// <summary>
        /// (б) На сколько столбцов от крыши срезать ещё в сторону камеры: стены оврага и холма перед игроком,
        /// которые иначе закрывают его снизу. 0 — нет.
        /// </summary>
        public int RoofCameraReach { get; set; } = 4;

        /// <summary>Устарело: круг стал цилиндром вдоль линии взгляда, сдвиг к камере не нужен (не используется).</summary>
        public float CircleCameraShift { get; set; } = 2f;

        /// <summary>(б) Предел столбцов одной крыши: больше — считаем, что это не крыша, а свод уровня, и режем только круг.</summary>
        public int RoofMaxColumns { get; set; } = 1500;

        /// <summary>Радиус тела игрока для проверки «над игроком есть перекрытие», м (столбцы, в которые заходит тело).</summary>
        public float BodyRadius { get; set; } = 0.35f;

        /// <summary>Оттенок разреза (обратные грани под срезом и крышка толщи — «сечение» стен), hex.</summary>
        public string CapColor { get; set; } = "#3A3A44";

        /// <summary>Яркость сечения: материал тела блока × это (без света), 0..1.</summary>
        public float CapShade { get; set; } = 0.45f;

        /// <summary>Размытие текстуры сечения: уровень мипа (0 — резко, 4–6 — остаются цвет и крупные пятна).</summary>
        public float SectionBlur { get; set; } = 6.5f;

        /// <summary>Сила пятен на сечении (± доля яркости), 0 — ровно.</summary>
        public float SectionNoise { get; set; } = 0.25f;

        /// <summary>Размер пятен на сечении, м.</summary>
        public float SectionNoiseScale { get; set; } = 1.2f;

        /// <summary>Затемнение сечения к глубине под срезом, доля за метр (не темнее половины).</summary>
        public float SectionDepthFade { get; set; } = 0.25f;

        /// <summary>Цвет линии разреза (верх срезанных стен, край круга), hex.</summary>
        public string LineColor { get; set; } = "#ECEAE2";

        /// <summary>Толщина линии разреза, м; 0 — без линии.</summary>
        public float LineWidth { get; set; } = 0.05f;
    }
}
