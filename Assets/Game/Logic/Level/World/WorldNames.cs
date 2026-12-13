using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>
    /// Имена локаций и костров мира (Configs/World/Names.json): регион по id манифеста, костёр по мировому id
    /// (<c>регион/местный id</c>, <see cref="WorldIds"/>). Пока — для отладки: имя локации вверху экрана, имя над костром,
    /// подписи на карте (M). Имени нет — показывается id.
    /// </summary>
    public sealed class WorldNames
    {
        public const string Key = "World/Names";

        public Dictionary<string, string> Regions { get; set; } = new Dictionary<string, string>();

        public Dictionary<string, string> Bonfires { get; set; } = new Dictionary<string, string>();

        public string Region(string id) =>
            id != null && Regions != null && Regions.TryGetValue(id, out var name) && !string.IsNullOrEmpty(name) ? name : id;

        public string Bonfire(string id) =>
            id != null && Bonfires != null && Bonfires.TryGetValue(id, out var name) && !string.IsNullOrEmpty(name) ? name : id;
    }
}
