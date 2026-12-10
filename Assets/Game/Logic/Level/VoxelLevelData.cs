using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ColorsAction.Configs;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Level
{
    /// <summary>
    /// Файл воксельного уровня: Configs/VoxelLevels/{name}.json. Читается <c>ConfigService</c>, как остальные конфиги.
    /// <para>Блок — строка <c>"x,y,z,форма,поворот[,цвет[,поверхность[,россыпь[,тело]]]]"</c>, форма — буква:
    /// F полный, H полублок, S ступенька, L слоп, T верх слопа, X крутой слоп, D декор, Q три четверти.
    /// Хвостовые пустые поля не пишутся; пустое поле в середине — «нет» (блок без цвета, но с поверхностью: <c>"1,0,2,F,0,,grass"</c>).
    /// Россыпь: <c>0</c> нет, <c>1</c> или пусто — обычно, <c>2</c> густо (<see cref="ScatterDensity"/>). Тело — материал боков
    /// (<see cref="Block.Body"/>): трава на камне — <c>"1,0,2,F,0,,grass,,stone"</c>.</para>
    /// Клетки объектов, точек и реквизита — строки <c>"x,y,z"</c>. Полное описание формата — Docs/LevelFormat.md.
    /// </summary>
    [Preserve]
    public sealed class VoxelLevelData : IConfigPostLoad
    {
        /// <summary>
        /// Версия формата. 1 — клетка разводного моста была ближним краем опущенной створки; с 2 — якорь на берегу
        /// за дальним краем (<see cref="DrawBridgeShape"/>). Файлы версии 1 переводятся при чтении (<see cref="Apply"/>).
        /// 3 — у блока поверхность и плотность россыпи (поля 7 и 8 строки блока), раздел <see cref="Props"/>; файлы 1 и 2
        /// читаются как есть (поверхностей и реквизита в них нет). 4 — раздел <see cref="Zones"/> (зоны раскрытия мира);
        /// файлы 1–3 читаются как есть (зон нет — весь мир серый). 5 — у блока материал тела (поле 9, <see cref="Block.Body"/>);
        /// в файлах 3–4 бока задавала поверхность верха, поэтому при чтении блок, под которым лежит блок другой поверхности,
        /// получает её телом (<see cref="InheritBodies"/>): трава на камне — бока каменные. 6 — раздел <see cref="CutZones"/>
        /// (зоны среза перекрытий); в файлах 1–5 его нет — срез перекрытий не работает нигде. 7 — раздел <see cref="Climbs"/>
        /// (дорожки лазания на кинжалах); в файлах 1–6 их нет. Нет поля в файле — 1.
        /// </summary>
        public int Format { get; set; } = 1;

        /// <summary>Версия, которую пишет <see cref="From"/>.</summary>
        public const int CurrentFormat = 7;
        public string Name { get; set; }
        public List<FloorData> Floors { get; set; } = new List<FloorData>();
        public List<string> Blocks { get; set; } = new List<string>();
        public List<ObjectData> Objects { get; set; } = new List<ObjectData>();
        public List<PointData> Points { get; set; } = new List<PointData>();

        /// <summary>Реквизит арт-слоя (с формата 3). Пустой раздел не пишется.</summary>
        public List<PropData> Props { get; set; } = new List<PropData>();

        /// <summary>Зоны раскрытия мира (с формата 4). Пустой раздел не пишется.</summary>
        public List<ZoneData> Zones { get; set; } = new List<ZoneData>();

        /// <summary>Зоны среза перекрытий (с формата 6). Пустой раздел не пишется.</summary>
        public List<CutZoneData> CutZones { get; set; } = new List<CutZoneData>();

        /// <summary>Дорожки лазания на кинжалах (с формата 7). Пустой раздел не пишется.</summary>
        public List<ClimbData> Climbs { get; set; } = new List<ClimbData>();

        public void OnConfigLoaded()
        {
            Floors ??= new List<FloorData>();
            Blocks ??= new List<string>();
            Objects ??= new List<ObjectData>();
            Points ??= new List<PointData>();
            Props ??= new List<PropData>();
            Zones ??= new List<ZoneData>();
            CutZones ??= new List<CutZoneData>();
            Climbs ??= new List<ClimbData>();
            foreach (var b in Blocks)
                ParseBlock(b);
        }

        [Preserve]
        public sealed class FloorData
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public int BaseY { get; set; }
        }

        [Preserve]
        public sealed class ObjectData
        {
            public string Id { get; set; }
            public LevelObjectKind Kind { get; set; }
            public string Cell { get; set; }
            public float Yaw { get; set; }
            public string Color { get; set; }
            public BarrierKind Barrier { get; set; }
            public int Height { get; set; } = 2;
            public string Item { get; set; }

            /// <summary>Количество (сундук: сколько ресурса). Не задано — 1.</summary>
            public int Count { get; set; } = 1;

            /// <summary>Радиус агро врага, м (не задан — <see cref="LevelEnemy.DefaultAggroRadius"/>); у босса — радиус подъёма (не задан — wakeRadius из Bosses.json).</summary>
            public float? AggroRadius { get; set; }

            /// <summary>Враг: радиус тревоги, м. Не задан — равен радиусу агро.</summary>
            public float? AlertRadius { get; set; }

            /// <summary>Враг: поле зрения, градусы. Не задано — <see cref="LevelEnemy.DefaultViewAngle"/>.</summary>
            public float? ViewAngle { get; set; }

            /// <summary>Враг: id двери на ключ, ключ от которой он роняет. Пишется только у врагов с ключом.</summary>
            public string Key { get; set; }

            /// <summary>Костёр перед боссом. Пишется только у таких костров.</summary>
            public bool? BeforeBoss { get; set; }
        }

        [Preserve]
        public sealed class PointData
        {
            public string Id { get; set; }
            public InteractionAction Action { get; set; }
            public string Cell { get; set; }
            public string RequiredItem { get; set; }
            public string RequiredOpen { get; set; }
            public string TargetPoint { get; set; }
            public string TargetObject { get; set; }
            public string TargetFloor { get; set; }
            public bool TwoWay { get; set; }
        }

        /// <summary>
        /// Реквизит в файле. <see cref="Cell"/> — "x,y,z" клетки, где стоит; <see cref="Offset"/> — "dx,dz" сдвиг центра
        /// от центра клетки (м, шаг 0.25, нет — "0,0"); <see cref="Size"/> — "w,d,h" (м, шаг 0.25, нет — размер типа);
        /// <see cref="Variant"/> — номер варианта с 0. Проходимость — из каталога Props.json, в файле её нет.
        /// </summary>
        [Preserve]
        public sealed class PropData
        {
            public string Id { get; set; }
            public string Type { get; set; }
            public string Cell { get; set; }
            public string Offset { get; set; }
            public string Size { get; set; }
            public float Yaw { get; set; }
            public int Variant { get; set; }
        }

        /// <summary>
        /// Зона раскрытия в файле. <see cref="Trigger"/> — id объекта карты или "start" (открыта с начала);
        /// <see cref="Cells"/> — столбцы отрезками по X: "x,z,длина" (<see cref="RevealZone.ToRuns"/>).
        /// </summary>
        [Preserve]
        public sealed class ZoneData
        {
            public string Id { get; set; }
            public string Trigger { get; set; }
            public List<string> Cells { get; set; } = new List<string>();
        }

        public static RevealZone ReadZone(ZoneData d)
        {
            var zone = new RevealZone { Id = d.Id, Trigger = string.IsNullOrEmpty(d.Trigger) ? null : d.Trigger };
            zone.AddRuns(d.Cells);
            return zone;
        }

        public static ZoneData WriteZone(RevealZone z) => new ZoneData { Id = z.Id, Trigger = z.Trigger, Cells = z.ToRuns() };

        /// <summary>
        /// Зона среза перекрытий в файле (<see cref="CutZone"/>): диапазон пола <see cref="FloorFrom"/>..<see cref="FloorTo"/>,
        /// своя высота среза <see cref="HeightAbove"/> (нет — из Configs/FloorCut.json), столбцы отрезками "x,z,длина".
        /// </summary>
        [Preserve]
        public sealed class CutZoneData
        {
            public string Id { get; set; }
            public int FloorFrom { get; set; }
            public int FloorTo { get; set; }
            public int? HeightAbove { get; set; }
            public List<string> Cells { get; set; } = new List<string>();
        }

        public static CutZone ReadCutZone(CutZoneData d)
        {
            var zone = new CutZone { Id = d.Id, FloorFrom = d.FloorFrom, FloorTo = d.FloorTo, HeightAbove = d.HeightAbove };
            ColumnRuns.AddRuns(zone.Cells, d.Cells);
            return zone;
        }

        public static CutZoneData WriteCutZone(CutZone z) => new CutZoneData
        {
            Id = z.Id, FloorFrom = z.FloorFrom, FloorTo = z.FloorTo, HeightAbove = z.HeightAbove, Cells = ColumnRuns.ToRuns(z.Cells)
        };

        /// <summary>
        /// Дорожка лазания в файле (<see cref="ClimbRoute"/>): <see cref="Face"/> — сторона стены с выступами (0 +Z, 1 +X,
        /// 2 −Z, 3 −X), <see cref="Cells"/> — блоки стены с выступами "x,y,z" по порядку дорожки (снизу вверх / слева направо).
        /// </summary>
        [Preserve]
        public sealed class ClimbData
        {
            public string Id { get; set; }
            public int Face { get; set; }
            public List<string> Cells { get; set; } = new List<string>();
        }

        public static ClimbRoute ReadClimb(ClimbData d)
        {
            if (string.IsNullOrEmpty(d.Id))
                throw new FormatException("climb without id");
            var route = new ClimbRoute { Id = d.Id, Face = ((d.Face % 4) + 4) % 4 };
            if (d.Cells != null)
                route.Holds.AddRange(d.Cells.Select(Int3.Parse));
            return route;
        }

        /// <summary>Выступы пишутся по порядку дорожки (<see cref="ClimbRules.Order"/>), если они складываются в цепочку.</summary>
        public static ClimbData WriteClimb(ClimbRoute r)
        {
            var order = ClimbRules.Order(r.Holds, r.Face, out _) ?? r.Holds.ToList();
            return new ClimbData { Id = r.Id, Face = r.Face, Cells = order.Select(c => c.ToString()).ToList() };
        }

        // ------------------------------------------------------------------ формат блока

        private const string ShapeCodes = "FHSLTXDQ";

        public static string FormatBlock(Int3 cell, Block block)
        {
            var s = string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4}",
                cell.X, cell.Y, cell.Z, ShapeCodes[(int)block.Shape], block.Rotation);
            var scatter = ScatterCode(block.Scatter);
            if (block.Color == null && block.Surface == null && scatter == null && block.Body == null)
                return s;
            s += "," + block.Color;
            if (block.Surface == null && scatter == null && block.Body == null)
                return s;
            s += "," + block.Surface;
            if (block.Body == null)
                return scatter == null ? s : s + "," + scatter;
            return s + "," + scatter + "," + block.Body;
        }

        public static KeyValuePair<Int3, Block> ParseBlock(string text)
        {
            var p = text.Split(',');
            if (p.Length < 4)
                throw new FormatException($"block '{text}' must be 'x,y,z,shape[,rotation[,color[,surface[,scatter[,body]]]]]'");
            var cell = new Int3(int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture),
                int.Parse(p[2], CultureInfo.InvariantCulture));
            var code = p[3].Trim();
            var shapeIndex = code.Length == 1 ? ShapeCodes.IndexOf(code[0]) : -1;
            if (shapeIndex < 0)
                throw new FormatException($"block '{text}': unknown shape '{code}'");
            var rotation = p.Length > 4 && p[4].Trim().Length > 0 ? int.Parse(p[4], CultureInfo.InvariantCulture) : 0;
            var color = p.Length > 5 ? p[5].Trim() : null;
            var surface = p.Length > 6 ? p[6].Trim() : null;
            var scatter = p.Length > 7 ? ParseScatter(p[7].Trim(), text) : ScatterDensity.Normal;
            var body = p.Length > 8 ? p[8].Trim() : null;
            return new KeyValuePair<Int3, Block>(cell, new Block((BlockShape)shapeIndex, rotation, color, surface, scatter, body));
        }

        /// <summary>Код плотности россыпи в строке блока: null (обычно, не пишется), "0" нет, "2" густо.</summary>
        public static string ScatterCode(ScatterDensity density)
        {
            switch (density)
            {
                case ScatterDensity.None: return "0";
                case ScatterDensity.Dense: return "2";
                default: return null;
            }
        }

        private static ScatterDensity ParseScatter(string code, string text)
        {
            switch (code)
            {
                case "":
                case "1": return ScatterDensity.Normal;
                case "0": return ScatterDensity.None;
                case "2": return ScatterDensity.Dense;
                default: throw new FormatException($"block '{text}': unknown scatter density '{code}' (0, 1 or 2)");
            }
        }

        // ------------------------------------------------------------------ реквизит

        public static LevelProp ReadProp(PropData d)
        {
            if (string.IsNullOrEmpty(d.Id))
                throw new FormatException("prop without id");
            if (string.IsNullOrEmpty(d.Type))
                throw new FormatException($"prop '{d.Id}' without type");
            float ox = 0f, oz = 0f;
            if (!string.IsNullOrEmpty(d.Offset))
            {
                var o = PropRules.SplitFloats(d.Offset, 2, $"prop '{d.Id}' offset", "dx,dz");
                ox = o[0];
                oz = o[1];
            }

            return new LevelProp
            {
                Id = d.Id, Type = d.Type, Cell = Int3.Parse(d.Cell), OffsetX = ox, OffsetZ = oz,
                Size = string.IsNullOrEmpty(d.Size) ? (PropSize?)null : PropSize.Parse(d.Size),
                Yaw = d.Yaw, Variant = Math.Max(0, d.Variant)
            };
        }

        public static PropData WriteProp(LevelProp p) => new PropData
        {
            Id = p.Id, Type = p.Type, Cell = p.Cell.ToString(),
            Offset = p.OffsetX == 0f && p.OffsetZ == 0f ? null : PropRules.Join(p.OffsetX, p.OffsetZ),
            Size = p.Size?.ToString(), Yaw = p.Yaw, Variant = p.Variant
        };

        // ------------------------------------------------------------------ преобразование

        public VoxelLevel ToLevel()
        {
            var level = new VoxelLevel();
            Apply(level);
            return level;
        }

        public void Apply(VoxelLevel level)
        {
            OnConfigLoaded();
            var blocks = Blocks.Select(ParseBlock);
            if (Format < 5)
                blocks = InheritBodies(blocks);
            level.Reset(Name ?? "Уровень",
                blocks,
                Floors.Select(f => new Floor { Id = f.Id, Name = f.Name, BaseY = f.BaseY }),
                Objects.Select(o => new LevelObject
                {
                    Id = o.Id, Kind = o.Kind, Cell = ReadCell(o), Yaw = o.Yaw, Color = o.Color,
                    Barrier = o.Barrier, Height = o.Height, Item = o.Item, Count = Math.Max(1, o.Count),
                    // Босс: 0 — радиус из Bosses.json (wakeRadius); врагу без поля — радиус по умолчанию.
                    AggroRadius = o.Kind == LevelObjectKind.Boss ? Math.Max(0f, o.AggroRadius ?? 0f)
                        : Math.Max(0f, o.AggroRadius ?? LevelEnemy.DefaultAggroRadius),
                    AlertRadius = o.AlertRadius.HasValue ? Math.Max(0f, o.AlertRadius.Value) : (float?)null,
                    ViewAngle = Math.Max(0f, Math.Min(360f, o.ViewAngle ?? LevelEnemy.DefaultViewAngle)),
                    Key = string.IsNullOrEmpty(o.Key) ? null : o.Key,
                    BeforeBoss = o.Kind == LevelObjectKind.Bonfire && o.BeforeBoss == true
                }),
                Points.Select(p => new InteractionPoint
                {
                    Id = p.Id, Action = p.Action, Cell = Int3.Parse(p.Cell),
                    Condition = new NavCondition { RequiredItem = p.RequiredItem, RequiredOpen = p.RequiredOpen },
                    TargetPoint = p.TargetPoint, TargetObject = p.TargetObject, TargetFloor = p.TargetFloor, TwoWay = p.TwoWay
                }),
                Props.Select(ReadProp),
                Zones.Select(ReadZone),
                CutZones.Select(ReadCutZone),
                Climbs.Select(ReadClimb));
        }

        /// <summary>
        /// Перевод файлов до формата 5: блок с поверхностью, под которым лежит блок другой поверхности, получает её телом
        /// (бока верхнего блока продолжают столбец). Блок без поверхности, с той же поверхностью снизу или без блока снизу
        /// не меняется. Тело, заданное в строке, остаётся.
        /// </summary>
        public static List<KeyValuePair<Int3, Block>> InheritBodies(IEnumerable<KeyValuePair<Int3, Block>> blocks)
        {
            var list = blocks.ToList();
            var surfaces = new Dictionary<Int3, string>();
            foreach (var kv in list)
            {
                if (kv.Value.Surface != null)
                    surfaces[kv.Key] = kv.Value.Surface;
            }

            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i].Value;
                if (b.Surface == null || b.Body != null || !surfaces.TryGetValue(list[i].Key.Below, out var below) || below == b.Surface)
                    continue;
                list[i] = new KeyValuePair<Int3, Block>(list[i].Key, b.WithBody(below));
            }

            return list;
        }

        /// <summary>Клетка объекта; мост из файла версии 1 — переводится с начала моста на якорь.</summary>
        private Int3 ReadCell(ObjectData o)
        {
            var cell = Int3.Parse(o.Cell);
            return o.Kind == LevelObjectKind.DrawBridge && Format < 2 ? DrawBridgeShape.AnchorOf(cell, o.Yaw) : cell;
        }

        /// <summary>Снимок уровня для сохранения. Блоки упорядочены (y, z, x), чтобы diff файла был читаемым.</summary>
        public static VoxelLevelData From(VoxelLevel level)
        {
            return new VoxelLevelData
            {
                Format = CurrentFormat,
                Name = level.Name,
                Floors = level.Floors.Select(f => new FloorData { Id = f.Id, Name = f.Name, BaseY = f.BaseY }).ToList(),
                Blocks = level.Blocks
                    .OrderBy(kv => kv.Key.Y).ThenBy(kv => kv.Key.Z).ThenBy(kv => kv.Key.X)
                    .Select(kv => FormatBlock(kv.Key, kv.Value)).ToList(),
                Objects = level.Objects.Select(o => new ObjectData
                {
                    Id = o.Id, Kind = o.Kind, Cell = o.Cell.ToString(), Yaw = o.Yaw, Color = o.Color,
                    Barrier = o.Barrier, Height = o.Height, Item = o.Item, Count = o.Count,
                    AggroRadius = IsEnemy(o) ? o.AggroRadius
                        : o.Kind == LevelObjectKind.Boss && o.AggroRadius > 0f ? o.AggroRadius : (float?)null,
                    AlertRadius = IsEnemy(o) ? o.AlertRadius : null,
                    ViewAngle = IsEnemy(o) ? o.ViewAngle : (float?)null,
                    Key = IsEnemy(o) && !string.IsNullOrEmpty(o.Key) ? o.Key : null,
                    BeforeBoss = o.Kind == LevelObjectKind.Bonfire && o.BeforeBoss ? true : (bool?)null
                }).ToList(),
                Points = level.Points.Select(p => new PointData
                {
                    Id = p.Id, Action = p.Action, Cell = p.Cell.ToString(),
                    RequiredItem = p.Condition?.RequiredItem, RequiredOpen = p.Condition?.RequiredOpen,
                    TargetPoint = p.TargetPoint, TargetObject = p.TargetObject, TargetFloor = p.TargetFloor, TwoWay = p.TwoWay
                }).ToList(),
                Props = level.Props.Count == 0 ? null : level.Props.Select(WriteProp).ToList(),
                Zones = level.Zones.Count == 0 ? null : level.Zones.Select(WriteZone).ToList(),
                CutZones = level.CutZones.Count == 0 ? null : level.CutZones.Select(WriteCutZone).ToList(),
                Climbs = level.Climbs.Count == 0 ? null : level.Climbs.Select(WriteClimb).ToList()
            };
        }

        /// <summary>Настоящий враг (не манекен): у него есть радиус агро.</summary>
        public static bool IsEnemy(LevelObject o) =>
            o.Kind == LevelObjectKind.EnemySpawn && !string.IsNullOrEmpty(o.Item) && o.Item != VoxelPlayLayout.DummyType;

        /// <summary>
        /// Импорт карты высот прототипа (<see cref="LevelConfig"/>): каждый столбик превращается в полные кубы
        /// и верхушку из полублока/ступенек по остатку высоты. Точка появления, предметы, манекены, подсказки,
        /// двери и костры переносятся объектами.
        /// </summary>
        public static VoxelLevel FromHeightmap(LevelConfig config, int depthCells = 1)
        {
            var level = new VoxelLevel { Name = config.Name ?? "Импорт" };
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            var stepsPerCube = Math.Max(1, (int)Math.Round(1f / config.Step));
            for (int z = 0; z < config.Length; z++)
            for (int x = 0; x < config.Width; x++)
            {
                var steps = config.HeightSteps(x, z);
                if (steps == LevelConfig.Hole)
                    continue;
                var full = steps / stepsPerCube;
                var rest = steps % stepsPerCube;
                for (int y = -depthCells; y < full; y++)
                    blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, y, z), Block.Cube()));
                if (rest > 0)
                {
                    var top = rest * config.Step;
                    var shape = top >= 0.75f ? BlockShape.ThreeQuarter : top >= 0.5f ? BlockShape.Half : BlockShape.Step;
                    blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, full, z), new Block(shape)));
                }
            }

            level.SetMany(blocks);

            Int3 StandCell(int x, int z)
            {
                var steps = Math.Max(0, config.HeightSteps(x, z));
                var full = steps / stepsPerCube;
                return new Int3(x, full, z);
            }

            level.PutObject(new LevelObject
            {
                Id = "spawn", Kind = LevelObjectKind.PlayerSpawn, Cell = StandCell(config.Spawn.X, config.Spawn.Z),
                Yaw = config.Spawn.Yaw
            });
            foreach (var item in config.Items)
            {
                level.PutObject(new LevelObject
                {
                    Id = level.NewObjectId(LevelObjectKind.WeaponPedestal), Kind = LevelObjectKind.WeaponPedestal,
                    Cell = StandCell(item.X, item.Z), Yaw = item.Yaw, Item = item.Item
                });
            }

            foreach (var d in config.Dummies)
            {
                level.PutObject(new LevelObject
                {
                    Id = level.NewObjectId(LevelObjectKind.EnemySpawn), Kind = LevelObjectKind.EnemySpawn,
                    Cell = StandCell(d.X, d.Z), Yaw = d.Yaw, Item = "dummy"
                });
            }

            foreach (var e in config.Enemies)
            {
                level.PutObject(new LevelObject
                {
                    Id = level.NewObjectId(LevelObjectKind.EnemySpawn), Kind = LevelObjectKind.EnemySpawn,
                    Cell = StandCell(e.X, e.Z), Yaw = e.Yaw, Item = e.Type, Color = e.Color, AggroRadius = e.AggroRadius,
                    AlertRadius = e.AlertRadius, ViewAngle = e.ViewAngle, Key = e.Key
                });
            }

            foreach (var h in config.Hints)
            {
                level.PutObject(new LevelObject
                {
                    Id = level.NewObjectId(LevelObjectKind.Hint), Kind = LevelObjectKind.Hint,
                    Cell = StandCell(h.X, h.Z), Yaw = h.Yaw, Item = h.Action
                });
            }

            foreach (var d in config.Doors)
            {
                level.PutObject(new LevelObject
                {
                    Id = string.IsNullOrEmpty(d.Id) ? level.NewObjectId(LevelObjectKind.ShortcutDoor) : d.Id,
                    Kind = LevelObjectKind.ShortcutDoor, Cell = StandCell(d.X, d.Z), Yaw = d.Yaw,
                    Height = Math.Max(1, (int)Math.Ceiling(d.Height - 1e-3f))
                });
            }

            foreach (var d in config.KeyDoors)
            {
                level.PutObject(new LevelObject
                {
                    Id = string.IsNullOrEmpty(d.Id) ? level.NewObjectId(LevelObjectKind.KeyDoor) : d.Id,
                    Kind = LevelObjectKind.KeyDoor, Cell = StandCell(d.X, d.Z), Yaw = d.Yaw,
                    Height = Math.Max(1, (int)Math.Ceiling(d.Height - 1e-3f))
                });
            }

            foreach (var b in config.Bonfires)
            {
                level.PutObject(new LevelObject
                {
                    Id = string.IsNullOrEmpty(b.Id) ? level.NewObjectId(LevelObjectKind.Bonfire) : b.Id,
                    Kind = LevelObjectKind.Bonfire, Cell = StandCell(b.X, b.Z), Yaw = b.Yaw
                });
            }

            foreach (var c in config.Crates)
            {
                level.PutObject(new LevelObject
                {
                    Id = string.IsNullOrEmpty(c.Id) ? level.NewObjectId(LevelObjectKind.CrateStack) : c.Id,
                    Kind = LevelObjectKind.CrateStack, Cell = StandCell(c.X, c.Z), Yaw = c.Yaw, Height = Math.Max(1, c.Height)
                });
            }

            foreach (var c in config.Chests)
            {
                level.PutObject(new LevelObject
                {
                    Id = string.IsNullOrEmpty(c.Id) ? level.NewObjectId(LevelObjectKind.Chest) : c.Id,
                    Kind = LevelObjectKind.Chest, Cell = StandCell(c.X, c.Z), Yaw = c.Yaw, Item = c.Item, Count = Math.Max(1, c.Count)
                });
            }

            foreach (var b in config.Bridges)
            {
                var anchor = DrawBridgeShape.AnchorOf(new Int3(b.X, 0, b.Z), b.Yaw);
                level.PutObject(new LevelObject
                {
                    Id = string.IsNullOrEmpty(b.Id) ? level.NewObjectId(LevelObjectKind.DrawBridge) : b.Id,
                    Kind = LevelObjectKind.DrawBridge, Cell = new Int3(anchor.X, StandCell(b.X, b.Z).Y, anchor.Z), Yaw = b.Yaw, Height = DrawBridgeShape.Height
                });
            }

            return level;
        }
    }
}
