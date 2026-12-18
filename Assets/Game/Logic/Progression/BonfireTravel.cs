using System;
using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/Travel.json — путешествие между кострами (<see cref="Progression.BonfireTravel"/>): включено ли, каким
    /// цветом открывается (GDD В5, пока не решено — пусто, открыто сразу) и тайминги шторки переноса.
    /// </summary>
    [Preserve]
    public sealed class TravelConfig : IConfigPostLoad
    {
        public const string Key = "Travel";

        /// <summary>Путешествие есть в игре вообще.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Id цвета (Colors.json), с которым открывается путешествие: нужно оружие этого цвета в инвентаре.
        /// Пусто — открыто сразу.
        /// </summary>
        public string UnlockColor { get; set; } = string.Empty;

        /// <summary>Отладка: все костры карты считаются зажжёнными (проверять путешествие, не обходя мир).</summary>
        public bool DebugAllLit { get; set; }

        /// <summary>Шторка закрывается, с.</summary>
        public float FadeOutSeconds { get; set; } = 0.5f;

        /// <summary>Чёрный экран держится после переноса, с (мир на месте достраивается).</summary>
        public float HoldSeconds { get; set; } = 0.25f;

        /// <summary>Шторка открывается, с.</summary>
        public float FadeInSeconds { get; set; } = 0.8f;

        public void OnConfigLoaded()
        {
            UnlockColor ??= string.Empty;
            FadeOutSeconds = Math.Max(0.01f, FadeOutSeconds);
            HoldSeconds = Math.Max(0f, HoldSeconds);
            FadeInSeconds = Math.Max(0.01f, FadeInSeconds);
        }
    }
}

namespace ColorsAction.Progression
{
    /// <summary>
    /// Костры текущей карты, которые стоят в мире: каждый <c>Bonfire</c> (Unity) записывается сюда при постройке уровня.
    /// Порядок — как их поставил уровень.
    /// </summary>
    public sealed class BonfireDirectory
    {
        private readonly List<string> ids = new List<string>();

        public IReadOnlyList<string> Ids => ids;

        public void Register(string id)
        {
            if (!string.IsNullOrEmpty(id) && !ids.Contains(id))
                ids.Add(id);
        }

        public void Unregister(string id) => ids.Remove(id);

        public bool Contains(string id) => id != null && ids.Contains(id);
    }

    /// <summary>Куда можно перенестись: зажжённый костёр карты.</summary>
    public readonly struct TravelDestination
    {
        public readonly string Id;
        public readonly string Name;

        /// <summary>Регион мира (<see cref="WorldIds.Region"/>), на обычной карте — null.</summary>
        public readonly string Region;

        /// <summary>Имя локации для заголовка группы, на обычной карте — пусто.</summary>
        public readonly string RegionName;

        /// <summary>Игрок сейчас у этого костра.</summary>
        public readonly bool IsCurrent;

        public TravelDestination(string id, string name, string region, string regionName, bool isCurrent)
        {
            Id = id;
            Name = name;
            Region = region;
            RegionName = regionName;
            IsCurrent = isCurrent;
        }
    }

    /// <summary>
    /// Путешествие между кострами (GDD, раздел «Сейв-поинты»): из меню костра — к любому зажжённому костру карты
    /// (<see cref="GameSession.LitBonfires"/>, у которого игрок хоть раз отдыхал). Открывается цветом
    /// <see cref="TravelConfig.UnlockColor"/> (пусто — сразу). Сам перенос — <see cref="States.BonfireState.Travel"/>.
    /// </summary>
    public sealed class BonfireTravel
    {
        private readonly GameSession session;
        private readonly BonfireDirectory directory;
        private readonly WorldNames names;

        public TravelConfig Config { get; }

        public BonfireTravel(GameSession session, BonfireDirectory directory, TravelConfig config, WorldNames names = null)
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.directory = directory ?? throw new ArgumentNullException(nameof(directory));
            Config = config ?? new TravelConfig();
            this.names = names ?? new WorldNames();
        }

        /// <summary>Путешествие открыто: включено и есть оружие нужного цвета.</summary>
        public bool Unlocked
        {
            get
            {
                if (!Config.Enabled)
                    return false;
                if (string.IsNullOrEmpty(Config.UnlockColor))
                    return true;
                foreach (var weapon in session.Inventory.Weapons)
                    if (weapon?.Config != null && weapon.Config.Color == Config.UnlockColor)
                        return true;
                return false;
            }
        }

        /// <summary>Есть куда перенестись: открыто и зажжён хоть один костёр, кроме текущего.</summary>
        public bool Available
        {
            get
            {
                if (!Unlocked)
                    return false;
                foreach (var d in Destinations())
                    if (!d.IsCurrent)
                        return true;
                return false;
            }
        }

        public bool CanTravelTo(string id) =>
            Unlocked && id != null && id != session.LastBonfire && IsLit(id) && directory.Contains(id);

        /// <summary>Костёр зажжён (игрок у него отдыхал) или включена отладка <see cref="TravelConfig.DebugAllLit"/>.</summary>
        public bool IsLit(string id) => id != null && (Config.DebugAllLit || session.LitBonfires.Contains(id));

        /// <summary>
        /// Зажжённые костры карты: по локациям (порядок локаций и костров — как в Configs/World/Names.json), внутри
        /// локации и без имён — как их поставил уровень.
        /// </summary>
        public List<TravelDestination> Destinations()
        {
            var list = new List<TravelDestination>();
            foreach (var id in directory.Ids)
            {
                if (!IsLit(id))
                    continue;
                var region = WorldIds.Region(id);
                list.Add(new TravelDestination(id, BonfireName(id), region, region != null ? names.Region(region) : string.Empty,
                    id == session.LastBonfire));
            }

            var regionOrder = Order(names.Regions);
            var bonfireOrder = Order(names.Bonfires);
            var placed = new Dictionary<string, int>();
            for (int i = 0; i < directory.Ids.Count; i++)
                placed[directory.Ids[i]] = i;
            list.Sort((a, b) =>
            {
                var ra = Rank(regionOrder, a.Region);
                var rb = Rank(regionOrder, b.Region);
                if (ra != rb)
                    return ra.CompareTo(rb);
                if (a.Region != b.Region)
                    return string.CompareOrdinal(a.Region, b.Region);
                var ba = Rank(bonfireOrder, a.Id);
                var bb = Rank(bonfireOrder, b.Id);
                return ba != bb ? ba.CompareTo(bb) : placed[a.Id].CompareTo(placed[b.Id]);
            });
            return list;
        }

        /// <summary>Имя костра: из Names.json, иначе «Костёр N» по местному id <c>bonfire_N</c>, иначе id.</summary>
        public string BonfireName(string id)
        {
            var named = names.Bonfire(id);
            if (named != id)
                return named;
            var local = WorldIds.Local(id) ?? id;
            const string prefix = "bonfire_";
            if (local.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(local.Substring(prefix.Length), out var n))
                return $"Костёр {n}";
            return id;
        }

        private static Dictionary<string, int> Order(Dictionary<string, string> map)
        {
            var order = new Dictionary<string, int>();
            if (map == null)
                return order;
            foreach (var key in map.Keys)
                order[key] = order.Count;
            return order;
        }

        private static int Rank(Dictionary<string, int> order, string key) =>
            key != null && order.TryGetValue(key, out var i) ? i : int.MaxValue;
    }
}
