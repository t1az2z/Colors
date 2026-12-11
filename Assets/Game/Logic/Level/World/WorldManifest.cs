using System;
using System.Collections.Generic;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Level
{
    /// <summary>
    /// Манифест мира (Configs/World/World.json, ключ <see cref="Key"/>): из каких регионов собран бесшовный мир. Регион —
    /// обычный файл карты (<see cref="VoxelLevelData"/>) в своих координатах, автор правит его в веб-редакторе как раньше;
    /// манифест только ставит его в мир сдвигом <see cref="WorldRegionData.Offset"/>. Собирает мир <see cref="WorldLayout"/>.
    /// </summary>
    [Preserve]
    public sealed class WorldManifest : IConfigPostLoad
    {
        /// <summary>Ключ манифеста; он же ключ уровня в <c>LaunchOptions</c> и в сохранении.</summary>
        public const string Key = "World/World";

        /// <summary>Папка ключей мира: <c>World/…</c>.</summary>
        public const string Folder = "World";

        public const int CurrentFormat = 1;

        public int Format { get; set; } = CurrentFormat;

        public string Name { get; set; }

        /// <summary>Регион, в котором стоит точка появления игрока. Пусто — первый регион со спавном.</summary>
        public string Start { get; set; }

        public List<WorldRegionData> Regions { get; set; } = new List<WorldRegionData>();

        public void OnConfigLoaded()
        {
            Regions ??= new List<WorldRegionData>();
        }

        /// <summary>Ключ уровня — манифест мира (<c>World/…</c>), а не отдельная карта.</summary>
        public static bool IsWorldKey(string key) =>
            !string.IsNullOrEmpty(key) && key.Replace('\\', '/').StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Регион в манифесте: id (он же префикс id объектов), ключ файла карты и сдвиг в мировых клетках.</summary>
    [Preserve]
    public sealed class WorldRegionData
    {
        /// <summary>Короткое имя латиницей без «/», например <c>river</c>. Префикс всех id региона: <c>river/bonfire_1</c>.</summary>
        public string Id { get; set; }

        /// <summary>Ключ файла карты, например <c>VoxelLevels/World/River</c>.</summary>
        public string Level { get; set; }

        /// <summary>Сдвиг клетки (0,0,0) региона в мире, "x,y,z".</summary>
        public string Offset { get; set; } = "0,0,0";
    }
}
