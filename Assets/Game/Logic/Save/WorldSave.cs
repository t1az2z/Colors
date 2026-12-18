using System;
using System.Collections.Generic;
using ColorsAction.Level;

namespace ColorsAction.Save
{
    /// <summary>
    /// Состояние мира в сохранении — по регионам. В игре id мира с префиксом региона (<see cref="WorldIds"/>), а в файле
    /// каждый регион лежит под ключом своего файла карты (<see cref="WorldRegionData.Level"/>) с местными id — так же, как
    /// раньше лежала отдельная карта. Поэтому старое сохранение среза читается как регион с файлом VerticalSlice3.
    /// Запись мира (<c>Levels[ключ мира]</c>) держит последний костёр с префиксом и то, что не отнести ни к одному региону.
    /// </summary>
    public static class WorldSave
    {
        /// <summary>Раскладывает собранное <see cref="SaveSnapshot.Capture"/> состояние мира по регионам.</summary>
        public static void Split(SaveData data, string worldKey, IReadOnlyList<WorldRegionData> regions)
        {
            if (data == null || worldKey == null || regions == null)
                return;
            var world = data.LevelOf(worldKey, false);
            if (world == null)
                return;
            var byId = Index(regions);
            var parts = new Dictionary<string, SavedLevel>();
            SavedLevel Part(string region)
            {
                if (!parts.TryGetValue(region, out var part))
                    parts[region] = part = new SavedLevel();
                return part;
            }

            var rest = new SavedLevel { LastBonfire = world.LastBonfire };
            void Move(Func<SavedLevel, List<string>> list)
            {
                foreach (var id in list(world) ?? new List<string>())
                {
                    var region = WorldIds.Region(id);
                    if (region != null && byId.ContainsKey(region))
                        list(Part(region)).Add(WorldIds.Local(id));
                    else
                        list(rest).Add(id);
                }
            }

            ForEachList(Move);
            foreach (var key in world.GroundKeys ?? new List<SavedGroundKey>())
            {
                var region = WorldIds.Region(key.Door);
                if (region != null && byId.TryGetValue(region, out var r))
                    Part(region).GroundKeys.Add(Copy(key, WorldIds.Local(key.Door), Offset(r), -1));
                else
                    rest.GroundKeys.Add(key);
            }

            var bonfireRegion = WorldIds.Region(world.LastBonfire);
            var keys = SaveKeys(regions);
            foreach (var r in regions)
            {
                if (r?.Id == null || r.Level == null || !keys.TryGetValue(r.Id, out var saveKey))
                    continue;
                var part = parts.TryGetValue(r.Id, out var p) ? p : new SavedLevel();
                part.LastBonfire = bonfireRegion == r.Id ? WorldIds.Local(world.LastBonfire) : null;
                data.Levels[saveKey] = part;
            }

            data.Levels[worldKey] = rest;
        }

        /// <summary>Собирает состояние мира с префиксами из записей регионов (обратное к <see cref="Split"/>).</summary>
        public static SavedLevel Merge(SaveData data, string worldKey, IReadOnlyList<WorldRegionData> regions)
        {
            var merged = new SavedLevel();
            if (data == null)
                return merged;
            var world = worldKey != null ? data.LevelOf(worldKey, false) : null;
            if (world != null)
            {
                merged.LastBonfire = world.LastBonfire;
                ForEachList(list => list(merged).AddRange(list(world) ?? new List<string>()));
                if (world.GroundKeys != null)
                    merged.GroundKeys.AddRange(world.GroundKeys);
            }

            if (regions == null)
                return merged;
            var keys = SaveKeys(regions);
            foreach (var r in regions)
            {
                if (r?.Id == null || r.Level == null || !keys.TryGetValue(r.Id, out var saveKey))
                    continue;
                var part = data.LevelOf(saveKey, false);
                if (part == null)
                    continue;
                ForEachList(list =>
                {
                    foreach (var id in list(part) ?? new List<string>())
                        if (!string.IsNullOrEmpty(id))
                            list(merged).Add(WorldIds.Prefix(r.Id, id));
                });
                if (part.GroundKeys != null)
                    foreach (var key in part.GroundKeys)
                        if (key != null && !string.IsNullOrEmpty(key.Door))
                            merged.GroundKeys.Add(Copy(key, WorldIds.Prefix(r.Id, key.Door), Offset(r), 1));
                if (string.IsNullOrEmpty(merged.LastBonfire) && !string.IsNullOrEmpty(part.LastBonfire))
                    merged.LastBonfire = WorldIds.Prefix(r.Id, part.LastBonfire);
            }

            return merged;
        }

        private static void ForEachList(Action<Func<SavedLevel, List<string>>> action)
        {
            action(l => l.Shortcuts ??= new List<string>());
            action(l => l.KeyDoors ??= new List<string>());
            action(l => l.Bridges ??= new List<string>());
            action(l => l.Crates ??= new List<string>());
            action(l => l.Chests ??= new List<string>());
            action(l => l.Hints ??= new List<string>());
            action(l => l.Zones ??= new List<string>());
            action(l => l.Bonfires ??= new List<string>());
            action(l => l.PickedItems ??= new List<string>());
            action(l => l.Bosses ??= new List<string>());
            action(l => l.DroppedKeys ??= new List<string>());
        }

        /// <summary>
        /// Ключ записи региона в сохранении: ключ его файла карты; если тот же файл стоит в мире ещё раз (копии одного
        /// региона), у повторов — <c>файл#id</c>, иначе копии затирали бы состояние друг друга.
        /// </summary>
        private static Dictionary<string, string> SaveKeys(IReadOnlyList<WorldRegionData> regions)
        {
            var keys = new Dictionary<string, string>();
            var usedFiles = new HashSet<string>();
            foreach (var r in regions)
            {
                if (r?.Id == null || r.Level == null || keys.ContainsKey(r.Id))
                    continue;
                keys[r.Id] = usedFiles.Add(r.Level) ? r.Level : r.Level + "#" + r.Id;
            }

            return keys;
        }

        private static Dictionary<string, WorldRegionData> Index(IReadOnlyList<WorldRegionData> regions)
        {
            var map = new Dictionary<string, WorldRegionData>();
            foreach (var r in regions)
                if (r?.Id != null && r.Level != null && !map.ContainsKey(r.Id))
                    map[r.Id] = r;
            return map;
        }

        /// <summary>Ключ на земле с местным id двери и позицией в координатах региона (<paramref name="sign"/> −1) или мира (+1).</summary>
        private static SavedGroundKey Copy(SavedGroundKey key, string door, Int3 offset, int sign) => new SavedGroundKey
        {
            Door = door, X = key.X + sign * offset.X, Y = key.Y + sign * offset.Y, Z = key.Z + sign * offset.Z, Yaw = key.Yaw
        };

        private static Int3 Offset(WorldRegionData region)
        {
            try
            {
                return string.IsNullOrEmpty(region?.Offset) ? Int3.Zero : Int3.Parse(region.Offset);
            }
            catch (FormatException)
            {
                return Int3.Zero;
            }
        }
    }
}
