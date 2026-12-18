using System.Collections.Generic;
using GameCore;

namespace ColorsAction.Save
{
    /// <summary>
    /// Файл сохранения (save.json): всё, что игрок изменил в мире. Общее для всего мира — инвентарь, опыт, апгрейды,
    /// время суток; состояние карты — отдельно для каждой карты (<see cref="Levels"/>, ключ уровня), чтобы тестовые карты
    /// не портили прогресс на основной. Позиции игрока нет: после загрузки он у последнего костра (Souls).
    /// </summary>
    [Preserve]
    public sealed class SaveData
    {
        /// <summary>Текущая версия формата. Файл новее — не читается (и не перезаписывается).</summary>
        public const int CurrentVersion = 1;

        public int Version { get; set; } = CurrentVersion;

        /// <summary>Когда записано (UTC, ISO 8601) — для отладки.</summary>
        public string SavedAt { get; set; }

        /// <summary>Карта, на которой играли последней.</summary>
        public string Level { get; set; }

        public int Experience { get; set; }

        /// <summary>Апгрейды оружия: id предмета → уровень 1..3.</summary>
        public Dictionary<string, int> Upgrades { get; set; } = new Dictionary<string, int>();

        public SavedInventory Inventory { get; set; } = new SavedInventory();

        /// <summary>Час суток 0..24 и номер дня (<see cref="WorldTime.WorldClock"/>).</summary>
        public float Hour { get; set; } = -1f;

        public int Day { get; set; }

        /// <summary>Состояние каждой карты, на которой играли: ключ уровня → карта.</summary>
        public Dictionary<string, SavedLevel> Levels { get; set; } = new Dictionary<string, SavedLevel>();

        public SavedLevel LevelOf(string key, bool create)
        {
            Levels ??= new Dictionary<string, SavedLevel>();
            if (key != null && Levels.TryGetValue(key, out var level) && level != null)
                return level;
            if (!create || key == null)
                return null;
            level = new SavedLevel();
            Levels[key] = level;
            return level;
        }
    }

    /// <summary>Инвентарь: оружие на колесе (по порядку подбора), оружие в руках, сетка и быстрые слоты.</summary>
    [Preserve]
    public sealed class SavedInventory
    {
        public List<SavedItem> Weapons { get; set; } = new List<SavedItem>();

        /// <summary>Id оружия в руках, пусто — без оружия.</summary>
        public string Active { get; set; }

        /// <summary>Id предыдущего оружия (короткое нажатие кнопки колеса), пусто — нет.</summary>
        public string Previous { get; set; }

        /// <summary>Предметы сетки (<see cref="SavedItem.Slot"/> — клетка).</summary>
        public List<SavedItem> Grid { get; set; } = new List<SavedItem>();

        /// <summary>Быстрые слоты 1–4 (<see cref="SavedItem.Slot"/> — номер с нуля).</summary>
        public List<SavedItem> Quick { get; set; } = new List<SavedItem>();
    }

    [Preserve]
    public sealed class SavedItem
    {
        public string Id { get; set; }

        /// <summary>Номер слота (сетка или быстрые слоты); у оружия -1.</summary>
        public int Slot { get; set; } = -1;

        /// <summary>Штук в стопке (ресурсы).</summary>
        public int Count { get; set; } = 1;

        /// <summary>Заряды расходника (фляга). null — полный.</summary>
        public int? Charges { get; set; }

        /// <summary>Ключ: id двери, которую он открывает.</summary>
        public string KeyFor { get; set; }
    }

    /// <summary>Состояние одной карты: что открыто, разбито, подобрано, где лежат ключи и у какого костра отдыхали.</summary>
    [Preserve]
    public sealed class SavedLevel
    {
        /// <summary>Последний костёр на этой карте (там игрок появится), пусто — точка старта карты.</summary>
        public string LastBonfire { get; set; }

        public List<string> Shortcuts { get; set; } = new List<string>();
        public List<string> KeyDoors { get; set; } = new List<string>();
        public List<string> Bridges { get; set; } = new List<string>();
        public List<string> Crates { get; set; } = new List<string>();
        public List<string> Chests { get; set; } = new List<string>();
        public List<string> Hints { get; set; } = new List<string>();

        /// <summary>Раскрытые зоны мира (<see cref="GameSession.RevealedZones"/>).</summary>
        public List<string> Zones { get; set; } = new List<string>();

        /// <summary>Зажжённые костры (<see cref="GameSession.LitBonfires"/>): между ними можно путешествовать.</summary>
        public List<string> Bonfires { get; set; } = new List<string>();

        /// <summary>Подобранные предметы с земли (<see cref="Configs.LevelItem.SaveId"/>).</summary>
        public List<string> PickedItems { get; set; } = new List<string>();

        /// <summary>Побеждённые боссы (<see cref="GameSession.DefeatedBosses"/>).</summary>
        public List<string> Bosses { get; set; } = new List<string>();

        /// <summary>Двери, ключ от которых уже выпал из врага.</summary>
        public List<string> DroppedKeys { get; set; } = new List<string>();

        /// <summary>Ключи, которые лежат на земле и ещё не подобраны.</summary>
        public List<SavedGroundKey> GroundKeys { get; set; } = new List<SavedGroundKey>();
    }

    [Preserve]
    public sealed class SavedGroundKey
    {
        public string Door { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Yaw { get; set; }
    }
}
