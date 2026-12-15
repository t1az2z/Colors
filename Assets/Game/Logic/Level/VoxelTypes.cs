using System;
using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>Форма блока. Все блоки занимают одну клетку 1×1×1, но верх у них разный.</summary>
    public enum BlockShape
    {
        /// <summary>Полный куб, верх 1.</summary>
        Full,

        /// <summary>Полублок, верх 0.5.</summary>
        Half,

        /// <summary>Ступенька, верх 0.25 (по метрике шага уровня; персонаж заходит без прыжка).</summary>
        Step,

        /// <summary>Пологий слоп: от 0 до 0.5 по направлению поворота. Проходим пешком.</summary>
        Slope,

        /// <summary>Верхняя половина пологого слопа: от 0.5 до 1. Вместе со <see cref="Slope"/> даёт подъём на куб за 2 клетки.</summary>
        SlopeTop,

        /// <summary>Крутой слоп: от 0 до 1 за одну клетку. Пешком не проходим, по нему съезжают на щите.</summary>
        SteepSlope,

        /// <summary>Декоративный блок: рисуется, но не мешает ходьбе и не держит персонажа.</summary>
        Decor,

        /// <summary>Блок в три четверти, верх 0.75 (шаг высоты столбца 0.25). Код в файле — Q, добавлен в конец, чтобы не сдвигать старые коды.</summary>
        ThreeQuarter
    }

    /// <summary>
    /// Плотность россыпи на верху блока (трава, камешки). Что именно рассыпается и сколько штук на клетку — правило
    /// поверхности в Configs/Surfaces.json (<see cref="ColorsAction.Configs.SurfaceConfig.Scatter"/>); на карте только эта
    /// отметка. По умолчанию — <see cref="Normal"/>: покрашенная поверхность сразу получает свою россыпь.
    /// </summary>
    public enum ScatterDensity
    {
        /// <summary>Обычно: столько, сколько задано в правиле поверхности. В файле не пишется.</summary>
        Normal,

        /// <summary>Нет россыпи на этой клетке (дорожка, площадка у костра).</summary>
        None,

        /// <summary>Густо: плотность «густо» из правила поверхности.</summary>
        Dense
    }

    /// <summary>
    /// Блок в клетке: форма, поворот (0..3, куда поднимается слоп: +Z, +X, −Z, −X), цвет из палитры,
    /// поверхность (раскраска арт-слоя), материал тела и плотность россыпи.
    /// <para>Цвет и поверхность — разные вещи: цвет — игровая метка (цветной блок, сабмеш в <c>VoxelMesher</c>), поверхность —
    /// только вид верха и боков из каталога Configs/Surfaces.json, на игру не влияет.</para>
    /// </summary>
    public readonly struct Block : IEquatable<Block>
    {
        public readonly BlockShape Shape;
        public readonly byte Rotation;

        /// <summary>Id цвета из Colors.json; null — цвет мира по умолчанию (белый с серым оттенком).</summary>
        public readonly string Color;

        /// <summary>
        /// Id поверхности верха (крышки) из Surfaces.json; null — верх без своей поверхности: показывает тело, а без тела —
        /// грейбокс. Без <see cref="Body"/> бока берутся из этой же поверхности (<see cref="ColorsAction.Configs.SurfaceConfig.Side"/>).
        /// </summary>
        public readonly string Surface;

        /// <summary>
        /// Материал тела блока — id поверхности из Surfaces.json, чьи бока (<c>side</c>) рисуются на боках блока: трава поверх
        /// камня — <c>Surface = grass</c>, <c>Body = stone</c>. null — бока как у <see cref="Surface"/>.
        /// </summary>
        public readonly string Body;

        /// <summary>Плотность россыпи поверхности на верху этого блока.</summary>
        public readonly ScatterDensity Scatter;

        public Block(BlockShape shape, int rotation = 0, string color = null, string surface = null,
            ScatterDensity scatter = ScatterDensity.Normal, string body = null)
        {
            Shape = shape;
            Rotation = (byte)(((rotation % 4) + 4) % 4);
            Color = string.IsNullOrEmpty(color) ? null : color;
            Surface = string.IsNullOrEmpty(surface) ? null : surface;
            Scatter = scatter;
            Body = string.IsNullOrEmpty(body) ? null : body;
        }

        public static Block Cube(string color = null) => new Block(BlockShape.Full, 0, color);

        /// <summary>Тот же блок с другим цветом; поверхность, тело и россыпь остаются.</summary>
        public Block WithColor(string color) => new Block(Shape, Rotation, color, Surface, Scatter, Body);

        /// <summary>Тот же блок с другой поверхностью верха (null — снять); цвет, тело и россыпь остаются.</summary>
        public Block WithSurface(string surface) => new Block(Shape, Rotation, Color, surface, Scatter, Body);

        /// <summary>Тот же блок с другим материалом тела (null — бока как у поверхности верха).</summary>
        public Block WithBody(string body) => new Block(Shape, Rotation, Color, Surface, Scatter, body);

        public Block WithScatter(ScatterDensity scatter) => new Block(Shape, Rotation, Color, Surface, scatter, Body);

        /// <summary>Та же форма, цвет, поверхность, тело и россыпь с другим поворотом.</summary>
        public Block WithRotation(int rotation) => new Block(Shape, rotation, Color, Surface, Scatter, Body);

        public bool Equals(Block other) => Shape == other.Shape && Rotation == other.Rotation && Color == other.Color
            && Surface == other.Surface && Scatter == other.Scatter && Body == other.Body;

        public override bool Equals(object obj) => obj is Block other && Equals(other);

        public override int GetHashCode() => ((int)Shape * 397) ^ (Rotation * 31) ^ (Color?.GetHashCode() ?? 0)
            ^ ((Surface?.GetHashCode() ?? 0) * 7) ^ ((int)Scatter << 20) ^ ((Body?.GetHashCode() ?? 0) * 13);

        public override string ToString() => $"{Shape}/{Rotation}/{Color ?? "-"}/{Surface ?? "-"}/{Scatter}/{Body ?? "-"}";
    }

    /// <summary>Геометрия форм: высоты верхней грани относительно низа клетки.</summary>
    public static class BlockShapes
    {
        public const float StepTop = 0.25f;

        /// <summary>Направление подъёма для поворота 0..3.</summary>
        public static (int dx, int dz) RiseDirection(int rotation)
        {
            switch (rotation & 3)
            {
                case 0: return (0, 1);
                case 1: return (1, 0);
                case 2: return (0, -1);
                default: return (-1, 0);
            }
        }

        /// <summary>Держит ли блок персонажа (есть ли у него верх, на который можно встать).</summary>
        public static bool IsSolid(BlockShape shape) => shape != BlockShape.Decor;

        /// <summary>Закрывает ли блок клетку целиком (для отсечения граней и проверки свободного места).</summary>
        public static bool FillsCell(BlockShape shape) => shape == BlockShape.Full;

        /// <summary>Низ и верх слопа вдоль направления подъёма.</summary>
        private static (float low, float high) SlopeRange(BlockShape shape)
        {
            switch (shape)
            {
                case BlockShape.Slope: return (0f, 0.5f);
                case BlockShape.SlopeTop: return (0.5f, 1f);
                case BlockShape.SteepSlope: return (0f, 1f);
                default: return (0f, 0f);
            }
        }

        public static bool IsSlope(BlockShape shape) =>
            shape == BlockShape.Slope || shape == BlockShape.SlopeTop || shape == BlockShape.SteepSlope;

        /// <summary>Высота верха в центре клетки.</summary>
        public static float CenterTop(BlockShape shape)
        {
            switch (shape)
            {
                case BlockShape.Full: return 1f;
                case BlockShape.ThreeQuarter: return 0.75f;
                case BlockShape.Half: return 0.5f;
                case BlockShape.Step: return StepTop;
                case BlockShape.Decor: return 0f;
                default:
                    var (low, high) = SlopeRange(shape);
                    return (low + high) * 0.5f;
            }
        }

        /// <summary>Наибольшая высота верха (для проверки свободного места над блоком).</summary>
        public static float MaxTop(BlockShape shape) => IsSlope(shape) ? SlopeRange(shape).high : CenterTop(shape);

        /// <summary>Высота верха на краю клетки в сторону (dx, dz) — по ней считается перепад при шаге к соседу.</summary>
        public static float EdgeTop(BlockShape shape, int rotation, int dx, int dz)
        {
            if (!IsSlope(shape))
                return CenterTop(shape);
            var (low, high) = SlopeRange(shape);
            var (rx, rz) = RiseDirection(rotation);
            var along = dx * rx + dz * rz;
            if (along > 0)
                return high;
            if (along < 0)
                return low;
            return (low + high) * 0.5f;
        }

        /// <summary>Высота верха в точке (u, v) внутри клетки, u,v ∈ [0,1] по X и Z.</summary>
        public static float TopAt(BlockShape shape, int rotation, float u, float v)
        {
            if (!IsSlope(shape))
                return CenterTop(shape);
            var (low, high) = SlopeRange(shape);
            float t;
            switch (rotation & 3)
            {
                case 0: t = v; break;
                case 1: t = u; break;
                case 2: t = 1 - v; break;
                default: t = 1 - u; break;
            }

            return low + (high - low) * t;
        }
    }

    /// <summary>Этаж: горизонтальный пласт уровня. Высота H в редакторе считается от <see cref="BaseY"/>.</summary>
    public sealed class Floor
    {
        public string Id { get; set; }
        public string Name { get; set; }

        /// <summary>Нижняя клетка этажа (абсолютная Y).</summary>
        public int BaseY { get; set; }

        public Floor Clone() => (Floor)MemberwiseClone();
    }

    public enum LevelObjectKind
    {
        PlayerSpawn,
        Barrier,
        WeaponPedestal,
        Bonfire,
        EnemySpawn,
        Npc,
        Hint,

        /// <summary>
        /// Односторонняя дверь-срезка: <see cref="LevelObject.Yaw"/> смотрит в сторону, с которой её открывают,
        /// <see cref="LevelObject.Height"/> — высота в клетках. Закрытая блокирует проход, как барьер.
        /// </summary>
        ShortcutDoor,

        /// <summary>
        /// Стопка ломаемых ящиков (<see cref="CrateStackShape"/>): 2 клетки в ширину (от <see cref="LevelObject.Cell"/>
        /// в сторону <see cref="LevelObject.Yaw"/>), 1 в глубину, <see cref="LevelObject.Height"/> ящиков в высоту.
        /// Закрывает проход, пока не разбита; чем ломается и сколько выдерживает — Configs/Crates.json.
        /// </summary>
        CrateStack,

        /// <summary>
        /// Сундук в одной клетке: открывается на E / X, из него вылетает ресурс <see cref="LevelObject.Item"/>
        /// (id из Items.json, kind Resource) в количестве <see cref="LevelObject.Count"/>. Вид — Configs/Chests.json.
        /// </summary>
        Chest,

        /// <summary>
        /// Разводной мост (<see cref="DrawBridgeShape"/>): <see cref="LevelObject.Cell"/> — якорь на берегу сразу за дальним
        /// краем (по его опоре — высота настила), мост 8 клеток в длину тянется от якоря против <see cref="LevelObject.Yaw"/>
        /// (yaw — направление от ближнего края к дальнему), 3 в ширину, поднятая створка — 4 в высоту. Ближняя створка опущена,
        /// дальняя поднята у дальнего края и держится на красных цепях; выстрел из дробовика рвёт цепи, створка падает
        /// и открывает проход.
        /// Параметры — Configs/Bridges.json.
        /// </summary>
        DrawBridge,

        /// <summary>
        /// Дверь на ключ (<see cref="KeyDoorRules"/>): плита поперёк клетки (<see cref="LevelObject.Yaw"/> 0 — плита вдоль X,
        /// проход по Z; 90 — вдоль Z), <see cref="LevelObject.Height"/> клеток в высоту. Открывается с любой стороны ключом,
        /// который выпадает из врага с <see cref="LevelObject.Key"/> = id этой двери, и дальше остаётся открытой.
        /// </summary>
        KeyDoor,

        /// <summary>
        /// Предмет на земле (не оружие): <see cref="LevelObject.Item"/> — id расходника из Items.json (kind Consumable),
        /// например фляга-лечилка "flask". В игре — то же, что оружие на постаменте (<see cref="WeaponPedestal"/>): подбирается на F / X.
        /// </summary>
        Item,

        /// <summary>
        /// Босс: <see cref="LevelObject.Item"/> — id типа из Configs/Bosses.json (первый — "golem", «Chroma A»),
        /// <see cref="LevelObject.Yaw"/> — куда смотрит. Побеждённый не возрождается.
        /// </summary>
        Boss
    }

    /// <summary>Тип цветного барьера (раздел 8 GDD).</summary>
    public enum BarrierKind
    {
        Wall,
        Crate,
        Membrane,
        Grate
    }

    /// <summary>
    /// Объект поверх сетки. <see cref="Cell"/> — клетка, в которой объект стоит (над блоком-опорой).
    /// Значение <see cref="Item"/> зависит от вида: оружие на постаменте, тип врага, id NPC, действие подсказки, ресурс в сундуке.
    /// </summary>
    public sealed class LevelObject
    {
        public string Id { get; set; }
        public LevelObjectKind Kind { get; set; }
        public Int3 Cell { get; set; }
        public float Yaw { get; set; }
        public string Color { get; set; }
        public BarrierKind Barrier { get; set; }

        /// <summary>Высота барьера или двери в клетках (сколько клеток вверх он закрывает).</summary>
        public int Height { get; set; } = 2;

        public string Item { get; set; }

        /// <summary>Сколько штук <see cref="Item"/> (сундук: количество ресурса).</summary>
        public int Count { get; set; } = 1;

        /// <summary>Враг: радиус агро в метрах (свой у каждого размещённого врага).</summary>
        public float AggroRadius { get; set; } = ColorsAction.Configs.LevelEnemy.DefaultAggroRadius;

        /// <summary>Враг: радиус тревоги в метрах (поднимает соседей, заметив игрока); null — равен радиусу агро.</summary>
        public float? AlertRadius { get; set; }

        /// <summary>Враг: поле зрения в градусах (сектор перед врагом).</summary>
        public float ViewAngle { get; set; } = ColorsAction.Configs.LevelEnemy.DefaultViewAngle;

        /// <summary>Враг: id двери на ключ (<see cref="LevelObjectKind.KeyDoor"/>), ключ от которой выпадает из него. null — без ключа.</summary>
        public string Key { get; set; }

        /// <summary>Костёр: костёр перед боссом (рядом нет музыки, только эмбиент).</summary>
        public bool BeforeBoss { get; set; }

        public bool IsBarrier => Kind == LevelObjectKind.Barrier;

        public bool IsChest => Kind == LevelObjectKind.Chest;

        public bool IsDoor => Kind == LevelObjectKind.ShortcutDoor;

        public bool IsKeyDoor => Kind == LevelObjectKind.KeyDoor;

        public bool IsCrate => Kind == LevelObjectKind.CrateStack;

        public bool IsBridge => Kind == LevelObjectKind.DrawBridge;

        /// <summary>Перекрывает ли проход, пока не открыт (барьер, дверь-срезка, дверь на ключ, неразбитые ящики, поднятый мост).</summary>
        public bool BlocksPath => IsBarrier || IsDoor || IsKeyDoor || IsCrate || IsBridge;

        public LevelObject Clone() => (LevelObject)MemberwiseClone();

        /// <summary>Закрывает ли барьер, дверь, стопка ящиков или поднятая створка моста клетку.</summary>
        public bool Covers(Int3 cell)
        {
            if (IsBridge)
                return DrawBridgeShape.RaisedLeafCovers(Cell, Yaw, cell);
            if (!BlocksPath || cell.Y < Cell.Y || cell.Y >= Cell.Y + Math.Max(1, Height))
                return false;
            if (cell.X == Cell.X && cell.Z == Cell.Z)
                return true;
            return IsCrate && CrateStackShape.CoversColumn(Cell, Yaw, cell.X, cell.Z);
        }
    }

    /// <summary>Действие точки взаимодействия.</summary>
    public enum InteractionAction
    {
        /// <summary>Спуск на щите по крутому слопу: связь A → B, нужен щит.</summary>
        ShieldSlide,

        /// <summary>Лифт между A и B (в обе стороны).</summary>
        Lift,

        /// <summary>Якорь крюка-кошки: притягивает из A в B.</summary>
        GrappleAnchor,

        /// <summary>Кольцо кистеня: раскачка над пропастью из A в B.</summary>
        FlailRing,

        /// <summary>Рычаг: открывает объект-цель (барьер, дверь). Связи пути не создаёт.</summary>
        Lever,

        /// <summary>
        /// Связь через дверь-срезку для карты пути (A — лицевая сторона). Сама дверь — объект
        /// <see cref="LevelObjectKind.ShortcutDoor"/>; эта точка нужна, только чтобы описать проход явно.
        /// </summary>
        ShortcutDoor,

        /// <summary>Переход между этажами (лестница, люк): связь A ↔ B.</summary>
        FloorTransition,

        /// <summary>Плот: перевоз от причала A к берегу B, нужна палка.</summary>
        Raft
    }

    /// <summary>Условие точки или связи: нужный предмет и/или открытый барьер.</summary>
    public sealed class NavCondition
    {
        /// <summary>Id предмета из Items.json, который нужно иметь (например "shield").</summary>
        public string RequiredItem { get; set; }

        /// <summary>Id объекта-барьера, который должен быть открыт.</summary>
        public string RequiredOpen { get; set; }

        public bool IsEmpty => string.IsNullOrEmpty(RequiredItem) && string.IsNullOrEmpty(RequiredOpen);

        public NavCondition Clone() => (NavCondition)MemberwiseClone();

        public override string ToString()
        {
            if (IsEmpty)
                return "—";
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(RequiredItem))
                parts.Add("нужен " + RequiredItem);
            if (!string.IsNullOrEmpty(RequiredOpen))
                parts.Add("открыт " + RequiredOpen);
            return string.Join(", ", parts);
        }
    }

    /// <summary>Точка взаимодействия на клетке с привязанным действием, условием и целью.</summary>
    public sealed class InteractionPoint
    {
        public string Id { get; set; }
        public InteractionAction Action { get; set; }

        /// <summary>Клетка, в которой стоит персонаж, чтобы воспользоваться точкой.</summary>
        public Int3 Cell { get; set; }

        public NavCondition Condition { get; set; } = new NavCondition();

        /// <summary>Точка B для связей (спуск, лифт, крюк, переход).</summary>
        public string TargetPoint { get; set; }

        /// <summary>Объект-цель (рычаг → барьер или дверь).</summary>
        public string TargetObject { get; set; }

        /// <summary>Этаж-цель (для перехода между этажами; для подсказки редактору).</summary>
        public string TargetFloor { get; set; }

        /// <summary>Можно ли пройти связь в обратную сторону, B → A.</summary>
        public bool TwoWay { get; set; }

        public InteractionPoint Clone()
        {
            var c = (InteractionPoint)MemberwiseClone();
            c.Condition = Condition?.Clone() ?? new NavCondition();
            return c;
        }

        /// <summary>Создаёт ли действие связь на карте пути (при заданной точке B).</summary>
        public static bool CreatesLink(InteractionAction action) => action != InteractionAction.Lever;

        /// <summary>Предмет, без которого действие не работает, если в точке условие не задано (кольца — шуангоу, плот — палка).</summary>
        public static string DefaultRequiredItem(InteractionAction action)
        {
            switch (action)
            {
                case InteractionAction.GrappleAnchor:
                    return "shuanggou";
                case InteractionAction.Raft:
                    return "stick";
                case InteractionAction.FlailRing:
                    return "flail";
                case InteractionAction.ShieldSlide:
                    return "sword";
                default:
                    return null;
            }
        }

        /// <summary>Значения по умолчанию для нового действия: условие и двусторонность.</summary>
        public static InteractionPoint Create(string id, InteractionAction action, Int3 cell)
        {
            var p = new InteractionPoint { Id = id, Action = action, Cell = cell };
            switch (action)
            {
                case InteractionAction.ShieldSlide:
                    p.Condition.RequiredItem = "sword"; // синий «меч и щит»
                    break;
                case InteractionAction.GrappleAnchor:
                case InteractionAction.Raft:
                    p.Condition.RequiredItem = DefaultRequiredItem(action);
                    p.TwoWay = true;
                    break;
                case InteractionAction.FlailRing:
                    p.Condition.RequiredItem = "flail";
                    break;
                case InteractionAction.Lift:
                case InteractionAction.FloorTransition:
                case InteractionAction.ShortcutDoor:
                    p.TwoWay = true;
                    break;
            }

            return p;
        }
    }
}
