using System;
using System.Collections.Generic;
using ColorsAction.Inventory;
using ColorsAction.WorldTime;

namespace ColorsAction.Save
{
    /// <summary>
    /// Перенос состояния между <see cref="GameSession"/> (+ <see cref="WorldClock"/>) и <see cref="SaveData"/>.
    /// <see cref="Capture"/> пишет общее состояние и карту <c>level</c>, не трогая другие карты в файле;
    /// <see cref="Apply"/> полностью заменяет состояние сессии сохранённым (инвентарь, апгрейды, опыт, карта).
    /// </summary>
    public static class SaveSnapshot
    {
        /// <summary>Записать сессию в <paramref name="data"/> (новый объект, если null). Карта — под ключом <paramref name="level"/>.</summary>
        public static SaveData Capture(GameSession session, WorldClock clock, string level, SaveData data = null)
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));
            data ??= new SaveData();
            data.Version = SaveData.CurrentVersion;
            data.SavedAt = DateTime.UtcNow.ToString("o");
            data.Level = level;
            data.Experience = session.Experience.Value;
            data.Upgrades = new Dictionary<string, int>();
            foreach (var pair in session.Upgrades.Levels)
                if (pair.Value > 0)
                    data.Upgrades[pair.Key] = pair.Value;
            data.Inventory = CaptureInventory(session.Inventory);
            if (clock != null)
            {
                data.Hour = clock.Hour;
                data.Day = clock.Day;
            }

            if (level != null)
            {
                var map = data.LevelOf(level, true);
                map.LastBonfire = session.LastBonfire;
                map.Shortcuts = Sorted(session.OpenedShortcuts);
                map.KeyDoors = Sorted(session.OpenedKeyDoors);
                map.Bridges = Sorted(session.OpenedBridges);
                map.Crates = Sorted(session.BrokenCrates);
                map.Chests = Sorted(session.OpenedChests);
                map.Hints = Sorted(session.CompletedHints);
                map.Zones = Sorted(session.RevealedZones);
                map.Bonfires = Sorted(session.LitBonfires);
                map.PickedItems = Sorted(session.PickedItems);
                map.Bosses = Sorted(session.DefeatedBosses);
                map.DroppedKeys = Sorted(session.DroppedKeys);
                map.GroundKeys = new List<SavedGroundKey>();
                foreach (var pair in session.GroundKeys)
                {
                    // Ключ, который уже подобран или потрачен, на земле не лежит.
                    if (!session.DroppedKeys.Contains(pair.Key) || session.OpenedKeyDoors.Contains(pair.Key) || session.HasKey(pair.Key))
                        continue;
                    map.GroundKeys.Add(new SavedGroundKey
                    {
                        Door = pair.Key, X = pair.Value.X, Y = pair.Value.Y, Z = pair.Value.Z, Yaw = pair.Value.Yaw
                    });
                }

                map.GroundKeys.Sort((a, b) => string.CompareOrdinal(a.Door, b.Door));
            }

            return data;
        }

        /// <summary>
        /// Заменить состояние сессии сохранённым: инвентарь, опыт, апгрейды, время, состояние карты <paramref name="level"/>
        /// (нет такой карты в файле — карта как новая). Здоровье и выносливость полные, фляги восполнены — игрок
        /// просыпается у костра. Предметы, которых больше нет в Items.json, пропускаются.
        /// </summary>
        public static void Apply(SaveData data, GameSession session, WorldClock clock, string level, ItemDatabase items)
        {
            if (data == null || session == null)
                return;
            session.Experience.Value = Math.Max(0, data.Experience);
            session.Upgrades.Clear();
            if (data.Upgrades != null)
                foreach (var pair in data.Upgrades)
                    if (!string.IsNullOrEmpty(pair.Key))
                        session.Upgrades.Set(pair.Key, pair.Value);
            ApplyInventory(data.Inventory, session.Inventory, items);
            if (clock != null && data.Hour >= 0f)
                clock.Restore(data.Hour, data.Day);

            var map = data.LevelOf(level, false) ?? new SavedLevel();
            session.LastBonfire = string.IsNullOrEmpty(map.LastBonfire) ? null : map.LastBonfire;
            Fill(session.OpenedShortcuts, map.Shortcuts);
            Fill(session.OpenedKeyDoors, map.KeyDoors);
            Fill(session.OpenedBridges, map.Bridges);
            Fill(session.BrokenCrates, map.Crates);
            Fill(session.OpenedChests, map.Chests);
            Fill(session.CompletedHints, map.Hints);
            Fill(session.RevealedZones, map.Zones);
            Fill(session.LitBonfires, map.Bonfires);
            // Сохранения до путешествий: последний костёр точно зажжён.
            if (session.LastBonfire != null)
                session.LitBonfires.Add(session.LastBonfire);
            Fill(session.PickedItems, map.PickedItems);
            Fill(session.DefeatedBosses, map.Bosses);
            Fill(session.DroppedKeys, map.DroppedKeys);
            session.GroundKeys.Clear();
            if (map.GroundKeys != null)
                foreach (var key in map.GroundKeys)
                    if (key != null && !string.IsNullOrEmpty(key.Door))
                    {
                        session.GroundKeys[key.Door] = new GroundSpot(key.X, key.Y, key.Z, key.Yaw);
                        session.DroppedKeys.Add(key.Door);
                    }

            session.Vitals.Revive();
            session.Stamina.Restore();
            session.PlayerStatus.Clear();
            session.RefillConsumables();
        }

        private static SavedInventory CaptureInventory(PlayerInventory inventory)
        {
            var saved = new SavedInventory();
            foreach (var w in inventory.Weapons)
                saved.Weapons.Add(new SavedItem { Id = w.Id });
            saved.Active = inventory.Active?.Id;
            saved.Previous = inventory.Previous?.Id;
            for (int i = 0; i < inventory.GridSize; i++)
            {
                var item = inventory.Get(SlotRef.Grid(i));
                if (item != null)
                    saved.Grid.Add(Item(item, i));
            }

            for (int i = 0; i < inventory.QuickCount; i++)
            {
                var item = inventory.Get(SlotRef.Quick(i));
                if (item != null)
                    saved.Quick.Add(Item(item, i));
            }

            return saved;
        }

        private static SavedItem Item(Item item, int slot) => new SavedItem
        {
            Id = item.Id,
            Slot = slot,
            Count = item.Count,
            Charges = item.MaxCharges > 0 && item.Charges != item.MaxCharges ? item.Charges : (int?)null,
            KeyFor = item.KeyFor
        };

        private static void ApplyInventory(SavedInventory saved, PlayerInventory inventory, ItemDatabase items)
        {
            inventory.Clear();
            if (saved == null || items == null)
                return;
            if (saved.Weapons != null)
                foreach (var w in saved.Weapons)
                    if (w != null && items.Exists(w.Id) && items.Get(w.Id).IsWeapon && !items.IsOffhandOnly(w.Id))
                        inventory.AddWeapon(items.Create(w.Id), false);
            if (!string.IsNullOrEmpty(saved.Active))
                inventory.SetActive(saved.Active);
            if (!string.IsNullOrEmpty(saved.Previous))
                inventory.RestorePrevious(saved.Previous);
            var lost = new List<Item>();
            Place(saved.Grid, SlotKind.Grid, inventory, items, lost);
            Place(saved.Quick, SlotKind.Quick, inventory, items, lost);
            // Слот занят или пропал (сетку уменьшили в Inventory.json) — предмет в первую свободную клетку.
            foreach (var item in lost)
                inventory.TryAdd(item);
        }

        private static void Place(List<SavedItem> list, SlotKind kind, PlayerInventory inventory, ItemDatabase items, List<Item> lost)
        {
            if (list == null)
                return;
            foreach (var s in list)
            {
                if (s == null || string.IsNullOrEmpty(s.Id) || !items.Exists(s.Id) || items.Get(s.Id).IsWeapon)
                    continue;
                var item = items.Create(s.Id);
                item.Count = Math.Max(1, Math.Min(Math.Max(1, item.Config.MaxStack), s.Count));
                if (s.Charges.HasValue)
                    item.Charges = Math.Max(0, Math.Min(item.MaxCharges, s.Charges.Value));
                item.KeyFor = string.IsNullOrEmpty(s.KeyFor) ? null : s.KeyFor;
                // Ключ без двери ничего не открывает.
                if (item.Config.IsKey && item.KeyFor == null)
                    continue;
                if (!inventory.Place(new SlotRef(kind, s.Slot), item))
                    lost.Add(item);
            }
        }

        private static List<string> Sorted(HashSet<string> set)
        {
            var list = new List<string>(set);
            list.Sort(string.CompareOrdinal);
            return list;
        }

        private static void Fill(HashSet<string> set, List<string> values)
        {
            set.Clear();
            if (values == null)
                return;
            foreach (var v in values)
                if (!string.IsNullOrEmpty(v))
                    set.Add(v);
        }
    }
}
