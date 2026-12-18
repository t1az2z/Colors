using System;
using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Progression;
using GameCore.UI;

namespace ColorsAction.UI
{
    /// <summary>Ячейка экрана костра: строка — оружие, ступень — 1..<see cref="WeaponUpgrades.MaxTier"/>.</summary>
    public readonly struct UpgradeCell : IEquatable<UpgradeCell>
    {
        public readonly int Row;
        public readonly int Tier;

        public UpgradeCell(int row, int tier)
        {
            Row = row;
            Tier = tier;
        }

        public bool Equals(UpgradeCell other) => Row == other.Row && Tier == other.Tier;
        public override bool Equals(object obj) => obj is UpgradeCell other && Equals(other);
        public override int GetHashCode() => Row * 31 + Tier;
        public override string ToString() => $"{Row}:{Tier}";
    }

    /// <summary>Оружие игрока в списке костра.</summary>
    public sealed class BonfireWeaponRow
    {
        public string ItemId { get; }
        public string Name { get; }

        /// <summary>Id цвета из Colors.json.</summary>
        public string Color { get; }

        public BonfireWeaponRow(string itemId, string name, string color)
        {
            ItemId = itemId;
            Name = name;
            Color = color;
        }
    }

    /// <summary>
    /// Модель меню костра: оружие игрока (строки) и по 3 последовательных апгрейда (столбцы).
    /// Геймпад/клавиатура: <see cref="Navigate"/> + <see cref="Confirm"/>, мышь: <see cref="Hover"/> + <see cref="Select"/>.
    /// Покупка — <see cref="WeaponUpgradeShop"/> (за опыт и ресурс оружия).
    /// </summary>
    public sealed class BonfireScreenViewModel : ViewModel, IExclusiveScreen
    {
        /// <summary>Первая строка описания каждой ступени: любой уровень прокачки прибавляет урон (CombatConfig.UpgradeDamagePerLevel).</summary>
        public const string UpgradeDamageLine = "+ урон";

        private readonly WeaponUpgradeShop shop;
        private readonly List<BonfireWeaponRow> rows = new List<BonfireWeaponRow>();

        public IReadOnlyList<BonfireWeaponRow> Rows => rows;

        public ReactiveProperty<UpgradeCell> Cursor { get; }

        /// <summary>Счётчик изменений (покупка, опыт): вью перерисовывает ячейки.</summary>
        public ReactiveProperty<int> Revision { get; } = new ReactiveProperty<int>();

        /// <summary>
        /// Описание ячейки под курсором: название и что даёт (без цены). Разметка строки подсказки: кнопки —
        /// <c>{action:attack}</c>/<c>{action:block}</c> из Upgrades.json, вью рисует их глифами текущего устройства.
        /// </summary>
        public ReactiveProperty<string> Description { get; } = new ReactiveProperty<string>(string.Empty);

        /// <summary>
        /// Цена и запас ячейки под курсором разметкой строки подсказки: <c>{icon:xp} 40 · {icon:metal} 1</c>
        /// (значки — <see cref="ExperienceIcon"/> и id ресурса оружия; рисует PromptLine).
        /// </summary>
        public ReactiveProperty<string> PriceLine { get; } = new ReactiveProperty<string>(string.Empty);

        /// <summary>
        /// Короткое сообщение о неудачной попытке: «Уже изучено», «Не хватает {icon:xp}» — с разметкой значков.
        /// Удачная покупка его очищает; сдвиг курсора тоже.
        /// </summary>
        public ReactiveProperty<string> Message { get; } = new ReactiveProperty<string>(string.Empty);

        public IReadOnlyReactiveProperty<int> Experience => shop.Experience;

        /// <summary>Значок опыта (он же деньги прокачки) в строках: <c>Resources/UI/PromptIcons/xp</c>.</summary>
        public const string ExperienceIcon = "{icon:xp}";

        /// <summary>Значок ресурса предмета: id ресурса = имя значка в Resources/UI/PromptIcons.</summary>
        public static string ResourceIcon(string resourceId) => string.IsNullOrEmpty(resourceId) ? string.Empty : "{icon:" + resourceId + "}";

        public ReactiveCommand Close { get; }

        private readonly Action openTravel;

        /// <summary>Есть вкладка «Путешествие» (открыто и зажжены другие костры): Q/E / LB/RB.</summary>
        public bool CanTravel => openTravel != null;

        /// <summary>Меню проявляется (первое открытие у костра); при возврате с вкладки «Путешествие» — сразу.</summary>
        public bool FadeIn { get; set; } = true;

        /// <summary>Перейти на вкладку «Путешествие» (<see cref="BonfireTravelViewModel"/>), если она есть.</summary>
        public void OpenTravel() => openTravel?.Invoke();

        public BonfireScreenViewModel(WeaponUpgradeShop shop, PlayerInventory inventory, Action close, Action openTravel = null)
        {
            this.shop = shop ?? throw new ArgumentNullException(nameof(shop));
            this.openTravel = openTravel;
            Close = Own(new ReactiveCommand(close ?? (() => { })));
            if (inventory != null)
                CollectWeapons(inventory);

            Cursor = Own(new ReactiveProperty<UpgradeCell>(new UpgradeCell(0, FirstOpenTier(0))));
            Own(Cursor.Subscribe(_ => Refresh(), false));
            Own(shop.Experience.Subscribe(_ => Changed(), false));
            shop.Upgrades.Changed += OnUpgradesChanged;
            if (shop.Inventory != null)
                shop.Inventory.Changed += OnInventoryChanged;
            Refresh();
        }

        public bool IsEmpty => rows.Count == 0;

        public UpgradeTierConfig TierConfig(UpgradeCell cell) => InRange(cell) ? shop.Tier(rows[cell.Row].ItemId, cell.Tier) : null;

        public UpgradeTierStatus Status(UpgradeCell cell) =>
            InRange(cell) ? shop.Status(rows[cell.Row].ItemId, cell.Tier) : UpgradeTierStatus.Locked;

        public int Level(int row) => row >= 0 && row < rows.Count ? shop.Upgrades.Level(rows[row].ItemId) : 0;

        /// <summary>
        /// Видна ли ступень: видны все ступени оружия (изученные, следующая и закрытые дальние — тёмной карточкой «закрыто»),
        /// чтобы было видно, сколько прокачки впереди. Курсор встаёт и на закрытые: описание видно, покупка объясняет отказ.
        /// </summary>
        public bool IsRevealed(UpgradeCell cell) => InRange(cell);

        /// <summary>Цена ступени значками: <c>{icon:xp} 40   {icon:metal} 1</c>.</summary>
        public string Price(UpgradeCell cell)
        {
            var tier = TierConfig(cell);
            if (tier == null)
                return string.Empty;
            var id = rows[cell.Row].ItemId;
            var resources = shop.ResourceCost(id, cell.Tier);
            var xp = $"{ExperienceIcon} {tier.Cost}";
            return resources > 0 ? $"{xp}   {ResourceIcon(shop.ResourceId(id))} {resources}" : xp;
        }

        /// <summary>Сколько ресурса оружия у игрока: <c>{icon:metal} 2</c> (пусто — ресурса нет).</summary>
        public string ResourceLine(int row)
        {
            if (row < 0 || row >= rows.Count || shop.Inventory == null)
                return string.Empty;
            var id = rows[row].ItemId;
            var resource = shop.ResourceId(id);
            return string.IsNullOrEmpty(resource) ? string.Empty : $"{ResourceIcon(resource)} {shop.ResourceOwned(id)}";
        }

        /// <summary>
        /// Ресурсы прокачки, которые есть у игрока, значками для верхней плашки рядом с опытом:
        /// <c>{icon:metal} 2   {icon:gears} 1</c>; ресурсов нет — пусто.
        /// </summary>
        public string OwnedResources()
        {
            var parts = new List<string>();
            var seen = new HashSet<string>();
            foreach (var row in rows)
            {
                var resource = shop.ResourceId(row.ItemId);
                if (string.IsNullOrEmpty(resource) || !seen.Add(resource))
                    continue;
                var owned = shop.ResourceOwned(row.ItemId);
                if (owned > 0)
                    parts.Add($"{ResourceIcon(resource)} {owned}");
            }

            return string.Join("   ", parts);
        }

        // ------------------------------------------------------------------ ввод

        /// <summary>Сдвиг курсора: dx — по ступеням, dy > 0 — вниз по списку оружия.</summary>
        public void Navigate(int dx, int dy)
        {
            if (rows.Count == 0)
                return;
            var c = Cursor.Value;
            var row = Math.Max(0, Math.Min(rows.Count - 1, c.Row + Math.Sign(dy)));
            var tier = Math.Max(1, Math.Min(WeaponUpgrades.MaxTier, c.Tier + Math.Sign(dx)));
            Message.Value = string.Empty;
            Cursor.Value = new UpgradeCell(row, tier);
        }

        /// <summary>Мышь навелась на ячейку.</summary>
        public void Hover(UpgradeCell cell)
        {
            if (!IsRevealed(cell) || cell.Equals(Cursor.Value))
                return;
            // Сообщение относится к прошлой ячейке: «уже изучено» не висит над другой.
            Message.Value = string.Empty;
            Cursor.Value = cell;
        }

        /// <summary>Щелчок мышью: выбрать ячейку и купить.</summary>
        public bool Select(UpgradeCell cell)
        {
            if (!IsRevealed(cell))
                return false;
            Cursor.Value = cell;
            return Confirm();
        }

        /// <summary>Купить апгрейд под курсором (A / Enter). false — нельзя, в <see cref="Message"/> причина.</summary>
        public bool Confirm()
        {
            var cell = Cursor.Value;
            if (!InRange(cell))
                return false;
            var id = rows[cell.Row].ItemId;
            switch (shop.Status(id, cell.Tier))
            {
                case UpgradeTierStatus.Owned:
                    Message.Value = "Уже изучено";
                    return false;
                case UpgradeTierStatus.Locked:
                    Message.Value = "Сначала изучите предыдущее улучшение";
                    return false;
                case UpgradeTierStatus.TooExpensive:
                    Message.Value = ShortageText(id, cell.Tier);
                    return false;
            }

            if (!shop.TryBuy(id))
                return false;
            // Удачная покупка без текста: её видно по карточке («изучено»), звуку и курсору на следующей ступени.
            Message.Value = string.Empty;
            // Курсор — на следующую ступень этого оружия, если она есть.
            if (cell.Tier < WeaponUpgrades.MaxTier)
                Cursor.Value = new UpgradeCell(cell.Row, cell.Tier + 1);
            Changed();
            return true;
        }

        /// <summary>Esc / B — закрыть меню.</summary>
        public void Cancel() => Close.Execute();

        // ------------------------------------------------------------------ внутреннее

        private void CollectWeapons(PlayerInventory inventory)
        {
            // Порядок строк постоянный — как оружие идёт в Upgrades.json (меч, потом дробовик), а не по тому, что в руках
            // или подобрано раньше: иначе строки меняются местами от костра к костру.
            foreach (var id in shop.WeaponIds)
            {
                Item found = null;
                foreach (var weapon in inventory.Weapons)
                {
                    if (weapon != null && weapon.Id == id)
                    {
                        found = weapon;
                        break;
                    }
                }

                if (found != null)
                    rows.Add(new BonfireWeaponRow(found.Id, found.Config.Name ?? found.Id, found.Config.Color));
            }
        }

        private int FirstOpenTier(int row)
        {
            if (row >= rows.Count)
                return 1;
            return Math.Min(WeaponUpgrades.MaxTier, shop.Upgrades.Level(rows[row].ItemId) + 1);
        }

        private bool InRange(UpgradeCell cell) =>
            cell.Row >= 0 && cell.Row < rows.Count && cell.Tier >= 1 && cell.Tier <= WeaponUpgrades.MaxTier;

        private void OnUpgradesChanged(string itemId, int level) => Changed();

        private void OnInventoryChanged() => Changed();

        private string ShortageText(string itemId, int tier)
        {
            var missing = shop.Missing(itemId, tier);
            var resource = ResourceIcon(shop.ResourceId(itemId));
            if (missing == (UpgradeShortage.Experience | UpgradeShortage.Resource))
                return $"Не хватает {ExperienceIcon} и {resource}";
            return missing == UpgradeShortage.Resource ? $"Не хватает {resource}" : $"Не хватает {ExperienceIcon}";
        }

        private void Changed()
        {
            Revision.Value++;
            Refresh();
        }

        private void Refresh()
        {
            var cell = Cursor.Value;
            var tier = TierConfig(cell);
            if (tier == null)
            {
                Description.Value = rows.Count == 0 ? "Нет оружия для улучшения. Подберите оружие и возвращайтесь к костру." : string.Empty;
                PriceLine.Value = string.Empty;
                return;
            }

            string state;
            var price = Price(cell);
            switch (Status(cell))
            {
                case UpgradeTierStatus.Owned: state = "Изучено"; break;
                case UpgradeTierStatus.Available: state = $"Цена:  {price}"; break;
                case UpgradeTierStatus.TooExpensive: state = $"Цена:  {price}   ·   {ShortageText(rows[cell.Row].ItemId, cell.Tier)}"; break;
                default: state = $"Цена:  {price}   ·   сначала предыдущее улучшение"; break;
            }

            var owned = ResourceLine(cell.Row);
            if (!string.IsNullOrEmpty(owned))
                state += $"   ·   У вас:  {owned}";

            Description.Value = $"{rows[cell.Row].Name} · {cell.Tier}. {tier.Name}\n{UpgradeDamageLine}\n{tier.Description}";
            PriceLine.Value = state;
        }

        protected override void OnDispose()
        {
            shop.Upgrades.Changed -= OnUpgradesChanged;
            if (shop.Inventory != null)
                shop.Inventory.Changed -= OnInventoryChanged;
        }
    }
}
