using System;
using System.Collections.Generic;
using ColorsAction.Configs;
using GameCore;

namespace ColorsAction
{
    /// <summary>Стартовое оружие: id из Items.json и уровень апгрейда 0..3.</summary>
    [Preserve]
    public sealed class StartWeapon
    {
        public string Item { get; set; }
        public int Upgrade { get; set; }
    }

    /// <summary>
    /// Параметры запуска игры поверх конфигов: какой уровень грузить, с каким оружием и опытом начинать.
    /// В редакторе их задаёт окно «Параметры запуска» (ColorsAction/Параметры запуска), в сборке — пустые.
    /// </summary>
    [Preserve]
    public sealed class LaunchOptions
    {
        /// <summary>Выключено — игра запускается как обычно, по Game.json.</summary>
        public bool Enabled { get; set; }

        /// <summary>Ключ уровня: "Levels/Test" (карта высот) или "VoxelLevels/Имя" (из веб-редактора). Пусто — из Game.json.</summary>
        public string Level { get; set; }

        public List<StartWeapon> Weapons { get; set; } = new List<StartWeapon>();

        /// <summary>
        /// Всё оружие (и стартовое, и подобранное потом) сразу с полной прокачкой — все <see cref="Progression.WeaponUpgrades.MaxTier"/>
        /// ступени. Выключено — оружие начинает с базового уровня (кроме уровня, заданного у стартового оружия).
        /// </summary>
        public bool FullWeaponUpgrades { get; set; }

        /// <summary>
        /// Не показывать главное меню — сразу в игру (для быстрых прогонов в редакторе). Действует и при выключенном
        /// <see cref="Enabled"/>: это не параметр игры, а удобство запуска.
        /// </summary>
        public bool SkipMainMenu { get; set; }

        /// <summary>
        /// Своя папка сохранения вместо обычной (автопрогон сохранений пишет во временную, чтобы не тронуть сохранение
        /// игрока). Пусто — обычная. Действует и при выключенном <see cref="Enabled"/>.
        /// </summary>
        public string SaveFolder { get; set; }

        /// <summary>
        /// Id костра, у которого начать (как будто у него последний отдых: там же и возрождение). Пусто — точка старта карты.
        /// Костра с таким id на карте нет — тоже точка старта.
        /// </summary>
        public string StartBonfire { get; set; }

        /// <summary>Лечилка (фляга) сразу в инвентаре, в быстром слоте 1 — не нужно искать её в мире.</summary>
        public bool StartHeal { get; set; }

        /// <summary>Опыт на старте. Меньше нуля — не трогать.</summary>
        public int Experience { get; set; } = -1;

        /// <summary>
        /// Запуск собранной игры (не редактор): уровень по умолчанию — <see cref="GameConfig.BuildLevel"/>, если он задан.
        /// В редакторе по умолчанию остаётся <see cref="GameConfig.Level"/> (на нём стоят автопрогоны).
        /// </summary>
        public bool PlayerBuild { get; set; }

        /// <summary>
        /// Карта, выбранная в главном меню (выпадающий список «Карта»): важнее всех остальных источников уровня. Пусто — как обычно.
        /// </summary>
        public string MapOverride { get; set; }

        public static LaunchOptions None => new LaunchOptions();

        /// <summary>Параметры собранной игры: ничего не подменяют, уровень — из <see cref="GameConfig.BuildLevel"/>.</summary>
        public static LaunchOptions Player => new LaunchOptions { PlayerBuild = true };

        /// <summary>Какой уровень грузить.</summary>
        public string LevelKey(GameConfig game)
        {
            if (!string.IsNullOrEmpty(MapOverride))
                return MapOverride;
            if (Enabled && !string.IsNullOrEmpty(Level))
                return Level;
            return PlayerBuild && !string.IsNullOrEmpty(game.BuildLevel) ? game.BuildLevel : game.Level;
        }

        /// <summary>
        /// Выдаёт стартовое оружие (на колесо; первое — в руки), ставит апгрейды (или полную прокачку всего оружия), лечилку,
        /// костёр старта и опыт.
        /// </summary>
        public void Apply(GameSession session)
        {
            if (!Enabled || session == null)
                return;
            foreach (var w in Weapons ?? new List<StartWeapon>())
            {
                if (w == null || string.IsNullOrEmpty(w.Item))
                    continue;
                // Предмета нет в Items.json (например, старые "fists" в сохранённых параметрах) — пропускаем целиком.
                if (!session.GiveItem(w.Item, equip: true))
                    continue;
                session.Upgrades.Set(w.Item, Math.Max(0, Math.Min(Progression.WeaponUpgrades.MaxTier, w.Upgrade)));
            }

            if (FullWeaponUpgrades)
                session.UpgradeAllWeapons(Progression.WeaponUpgrades.MaxTier);

            if (StartHeal)
                session.GiveHealItem();

            if (!string.IsNullOrEmpty(StartBonfire))
            {
                session.LastBonfire = StartBonfire;
                session.LitBonfires.Add(StartBonfire);
            }

            if (Experience >= 0)
                session.Experience.Value = Experience;
        }
    }

    /// <summary>Виды уровней по ключу конфига.</summary>
    public static class LevelKeys
    {
        public const string VoxelFolder = "VoxelLevels";
        public const string HeightmapFolder = "Levels";

        /// <summary>Воксельный уровень (формат веб-редактора) — ключ в папке VoxelLevels.</summary>
        public static bool IsVoxel(string key) =>
            !string.IsNullOrEmpty(key) && key.Replace('\\', '/').StartsWith(VoxelFolder + "/", StringComparison.OrdinalIgnoreCase);
    }
}
