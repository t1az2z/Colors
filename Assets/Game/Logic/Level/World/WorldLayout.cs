using System;
using System.Collections.Generic;
using System.Linq;

namespace ColorsAction.Level
{
    /// <summary>
    /// Id в собранном мире: <c>регион/местный id</c>. Id с «/» в файле региона — уже мировой (ссылка в чужой регион,
    /// например ключ у врага от двери соседней локации) и не меняется.
    /// </summary>
    public static class WorldIds
    {
        public const char Separator = '/';

        public static string Prefix(string region, string id)
        {
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(region) || id.IndexOf(Separator) >= 0)
                return id;
            return region + Separator + id;
        }

        /// <summary>Регион мирового id или null, если у id нет префикса.</summary>
        public static string Region(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            var i = id.IndexOf(Separator);
            return i > 0 ? id.Substring(0, i) : null;
        }

        /// <summary>Местный id внутри региона (без префикса).</summary>
        public static string Local(string id)
        {
            if (string.IsNullOrEmpty(id))
                return id;
            var i = id.IndexOf(Separator);
            return i > 0 ? id.Substring(i + 1) : id;
        }
    }

    /// <summary>Регион в собранном мире: сдвиг и границы его блоков в мировых клетках.</summary>
    public sealed class WorldRegion
    {
        public string Id { get; set; }

        /// <summary>Ключ файла карты региона (<c>VoxelLevels/…</c>), он же ключ его состояния в сохранении.</summary>
        public string Level { get; set; }

        public Int3 Offset { get; set; }

        public Int3 Min { get; set; }
        public Int3 Max { get; set; }

        public int BlockCount { get; set; }
    }

    /// <summary>Итог сборки мира: один <see cref="VoxelLevel"/> на весь мир, регионы и предупреждения.</summary>
    public sealed class WorldBuild
    {
        public VoxelLevel Level { get; set; }
        public List<WorldRegion> Regions { get; } = new List<WorldRegion>();
        public List<string> Problems { get; } = new List<string>();

        /// <summary>Карта сверху: высота, регион и цвет верха каждого столбца (имя локации и карта отладки).</summary>
        public WorldMap Map { get; set; }

        public WorldRegion Region(string id) => Regions.Find(r => r.Id == id);

        /// <summary>Регион, которому принадлежит мировой id объекта, или null.</summary>
        public WorldRegion RegionOf(string worldId) => Region(WorldIds.Region(worldId));
    }

    /// <summary>
    /// Собирает мир из регионов манифеста (<see cref="WorldManifest"/>): блоки, объекты, точки, реквизит, зоны раскрытия,
    /// зоны среза и дорожки лазания сдвигаются в мировые клетки, id получают префикс региона (<see cref="WorldIds"/>),
    /// ссылки на id (триггеры зон, ключи у врагов, цели точек, условия переходов) — тоже. Данные всего мира лёгкие
    /// (замер: 232 тыс. блоков за 60 мс), поэтому мир целиком живёт в памяти; стримится только вид (Docs/WorldStreaming.html).
    /// <para>Этажи: базовый этаж региона границы не добавляет, дополнительные этажи регионов становятся границами этажей
    /// мира (действуют на весь мир — предупреждение, если это задевает чужой регион).</para>
    /// </summary>
    public static class WorldLayout
    {
        /// <param name="load">Чтение файла карты по ключу; null или исключение — регион пропускается с предупреждением.</param>
        public static WorldBuild Build(WorldManifest manifest, Func<string, VoxelLevelData> load)
        {
            if (manifest == null)
                throw new ArgumentNullException(nameof(manifest));
            if (load == null)
                throw new ArgumentNullException(nameof(load));
            manifest.OnConfigLoaded();
            var result = new WorldBuild();
            var loaded = new List<(WorldRegion region, VoxelLevel level)>();
            var seen = new HashSet<string>();
            foreach (var r in manifest.Regions)
            {
                if (r == null)
                    continue;
                if (string.IsNullOrEmpty(r.Id) || r.Id.IndexOf(WorldIds.Separator) >= 0)
                {
                    result.Problems.Add($"регион «{r.Id}»: id пустой или содержит «/» — пропущен");
                    continue;
                }

                if (!seen.Add(r.Id))
                {
                    result.Problems.Add($"регион {r.Id}: id повторяется — пропущен");
                    continue;
                }

                Int3 offset;
                try
                {
                    offset = string.IsNullOrEmpty(r.Offset) ? Int3.Zero : Int3.Parse(r.Offset);
                }
                catch (Exception e)
                {
                    result.Problems.Add($"регион {r.Id}: сдвиг «{r.Offset}» не читается ({e.Message}) — пропущен");
                    continue;
                }

                VoxelLevel level = null;
                try
                {
                    level = load(r.Level)?.ToLevel();
                }
                catch (Exception e)
                {
                    result.Problems.Add($"регион {r.Id}: файл {r.Level} не читается ({e.Message}) — пропущен");
                    continue;
                }

                if (level == null)
                {
                    result.Problems.Add($"регион {r.Id}: файла {r.Level} нет — пропущен");
                    continue;
                }

                loaded.Add((new WorldRegion { Id = r.Id, Level = r.Level, Offset = offset }, level));
            }

            var start = string.IsNullOrEmpty(manifest.Start)
                ? loaded.FirstOrDefault(l => l.level.Objects.Any(o => o.Kind == LevelObjectKind.PlayerSpawn)).region?.Id
                : manifest.Start;
            if (start != null && loaded.All(l => l.region.Id != start))
                result.Problems.Add($"стартовый регион {start} не найден среди регионов");

            // Этажи мира: границы дополнительных этажей регионов.
            var floorSplits = new SortedDictionary<int, Floor>();
            foreach (var (region, level) in loaded)
                for (int i = 1; i < level.Floors.Count; i++)
                {
                    var y = level.Floors[i].BaseY + region.Offset.Y;
                    if (!floorSplits.ContainsKey(y))
                        floorSplits[y] = new Floor { Id = WorldIds.Prefix(region.Id, level.Floors[i].Id), Name = $"{region.Id}: {level.Floors[i].Name}", BaseY = y };
                }

            var floors = new List<Floor> { new Floor { Id = "f0", Name = "Этаж 0", BaseY = floorSplits.Count > 0 ? Math.Min(0, floorSplits.Keys.First() - 1) : 0 } };
            floors.AddRange(floorSplits.Values);
            var worldFloors = new VoxelLevel();
            worldFloors.Reset("floors", Array.Empty<KeyValuePair<Int3, Block>>(), floors.Select(f => f.Clone()), Array.Empty<LevelObject>(), Array.Empty<InteractionPoint>());

            var blocks = new Dictionary<Int3, Block>();
            var owner = new Dictionary<Int3, string>();
            var objects = new List<LevelObject>();
            var points = new List<InteractionPoint>();
            var props = new List<LevelProp>();
            var zones = new List<RevealZone>();
            var cutZones = new List<CutZone>();
            var climbs = new List<ClimbRoute>();
            var overlaps = new Dictionary<(string, string), int>();

            foreach (var (region, level) in loaded)
            {
                var id = region.Id;
                var d = region.Offset;
                int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
                int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
                var count = 0;
                foreach (var kv in level.Blocks)
                {
                    var c = kv.Key + d;
                    if (owner.TryGetValue(c, out var other))
                    {
                        var pair = (other, id);
                        overlaps[pair] = overlaps.TryGetValue(pair, out var n) ? n + 1 : 1;
                        continue;
                    }

                    blocks[c] = kv.Value;
                    owner[c] = id;
                    count++;
                    if (c.X < minX) minX = c.X;
                    if (c.Y < minY) minY = c.Y;
                    if (c.Z < minZ) minZ = c.Z;
                    if (c.X > maxX) maxX = c.X;
                    if (c.Y > maxY) maxY = c.Y;
                    if (c.Z > maxZ) maxZ = c.Z;
                }

                region.BlockCount = count;
                region.Min = count > 0 ? new Int3(minX, minY, minZ) : d;
                region.Max = count > 0 ? new Int3(maxX, maxY, maxZ) : d;
                result.Regions.Add(region);

                foreach (var o in level.Objects)
                {
                    if (o.Kind == LevelObjectKind.PlayerSpawn && id != start)
                        continue;
                    var c = o.Clone();
                    c.Id = o.Kind == LevelObjectKind.PlayerSpawn ? o.Id : WorldIds.Prefix(id, o.Id);
                    c.Cell = o.Cell + d;
                    c.Key = WorldIds.Prefix(id, o.Key);
                    objects.Add(c);
                }

                foreach (var p in level.Points)
                {
                    var c = p.Clone();
                    c.Id = WorldIds.Prefix(id, p.Id);
                    c.Cell = p.Cell + d;
                    c.TargetPoint = WorldIds.Prefix(id, p.TargetPoint);
                    c.TargetObject = WorldIds.Prefix(id, p.TargetObject);
                    c.TargetFloor = WorldIds.Prefix(id, p.TargetFloor);
                    c.Condition.RequiredOpen = WorldIds.Prefix(id, p.Condition?.RequiredOpen);
                    points.Add(c);
                }

                foreach (var p in level.Props)
                {
                    var c = p.Clone();
                    c.Id = WorldIds.Prefix(id, p.Id);
                    c.Cell = p.Cell + d;
                    props.Add(c);
                }

                foreach (var z in level.Zones)
                {
                    var c = new RevealZone
                    {
                        Id = WorldIds.Prefix(id, z.Id),
                        Trigger = z.Trigger == RevealZone.StartTrigger ? z.Trigger : WorldIds.Prefix(id, z.Trigger)
                    };
                    foreach (var col in z.Cells)
                        c.Cells.Add(new Column(col.X + d.X, col.Z + d.Z));
                    zones.Add(c);
                }

                foreach (var z in level.CutZones)
                {
                    var c = new CutZone
                    {
                        Id = WorldIds.Prefix(id, z.Id),
                        FloorFrom = WorldFloor(level, worldFloors, z.FloorFrom, d.Y),
                        FloorTo = WorldFloor(level, worldFloors, z.FloorTo, d.Y),
                        HeightAbove = z.HeightAbove
                    };
                    foreach (var col in z.Cells)
                        c.Cells.Add(new Column(col.X + d.X, col.Z + d.Z));
                    cutZones.Add(c);
                }

                foreach (var r in level.Climbs)
                {
                    var c = new ClimbRoute { Id = WorldIds.Prefix(id, r.Id), Face = r.Face };
                    foreach (var h in r.Holds)
                        c.Holds.Add(h + d);
                    climbs.Add(c);
                }
            }

            foreach (var kv in overlaps)
                result.Problems.Add($"регионы {kv.Key.Item1} и {kv.Key.Item2} пересекаются: {kv.Value} клеток (оставлены клетки {kv.Key.Item1})");
            CheckFloorReach(result, loaded, floorSplits);
            CheckReferences(result, objects, points, zones);

            var world = new VoxelLevel();
            world.Reset(string.IsNullOrEmpty(manifest.Name) ? "Мир" : manifest.Name, blocks, floors, objects, points, props, zones, cutZones, climbs);
            result.Level = world;
            result.Map = WorldMap.Build(blocks, owner);
            return result;
        }

        private static int WorldFloor(VoxelLevel region, VoxelLevel world, int index, int dy)
        {
            if (region.Floors.Count == 0)
                return 0;
            var i = Math.Max(0, Math.Min(region.Floors.Count - 1, index));
            var mapped = world.FloorIndexOf(region.Floors[i].BaseY + dy);
            // Индекс за последним этажом региона («до самого верха») остаётся за последним этажом мира.
            return index >= region.Floors.Count ? Math.Max(mapped, world.Floors.Count - 1) : mapped;
        }

        /// <summary>Граница этажа одного региона режет чужой регион — у того блоки разойдутся по разным этажам мира.</summary>
        private static void CheckFloorReach(WorldBuild result, List<(WorldRegion region, VoxelLevel level)> loaded,
            SortedDictionary<int, Floor> splits)
        {
            foreach (var split in splits.Values)
            {
                var from = WorldIds.Region(split.Id);
                foreach (var r in result.Regions)
                {
                    if (r.Id == from || r.BlockCount == 0 || split.BaseY <= r.Min.Y || split.BaseY > r.Max.Y)
                        continue;
                    var own = loaded.Find(l => l.region.Id == r.Id).level;
                    if (own.Floors.Any(f => f.BaseY + r.Offset.Y == split.BaseY))
                        continue;
                    result.Problems.Add($"этаж {split.Id} (высота {split.BaseY}) режет регион {r.Id}: этажи регионов действуют на весь мир");
                }
            }
        }

        private static void CheckReferences(WorldBuild result, List<LevelObject> objects, List<InteractionPoint> points, List<RevealZone> zones)
        {
            var ids = new HashSet<string>();
            foreach (var o in objects)
                if (!ids.Add(o.Id))
                    result.Problems.Add($"id {o.Id} повторяется");
            var pointIds = new HashSet<string>(points.Select(p => p.Id));
            foreach (var o in objects)
                if (!string.IsNullOrEmpty(o.Key) && !ids.Contains(o.Key))
                    result.Problems.Add($"{o.Id}: ключ от двери {o.Key}, которой нет в мире");
            foreach (var z in zones)
                if (!string.IsNullOrEmpty(z.Trigger) && z.Trigger != RevealZone.StartTrigger && !ids.Contains(z.Trigger))
                    result.Problems.Add($"зона {z.Id}: триггер {z.Trigger}, которого нет в мире");
            foreach (var p in points)
            {
                if (!string.IsNullOrEmpty(p.TargetPoint) && !pointIds.Contains(p.TargetPoint))
                    result.Problems.Add($"точка {p.Id}: цель {p.TargetPoint}, которой нет в мире");
                if (!string.IsNullOrEmpty(p.TargetObject) && !ids.Contains(p.TargetObject))
                    result.Problems.Add($"точка {p.Id}: объект {p.TargetObject}, которого нет в мире");
            }
        }
    }
}
