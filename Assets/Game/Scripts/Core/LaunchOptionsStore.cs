using System;
using System.IO;
using GameCore.Newtonsoft;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Где лежат параметры запуска (<see cref="LaunchOptions"/>): в редакторе — UserSettings/ColorsActionLaunch.json
    /// (личный файл, не в git), его пишет окно «Параметры запуска». В сборке параметров нет — игра идёт по Game.json (уровень — buildLevel).
    /// </summary>
    public static class LaunchOptionsStore
    {
        public const string FileName = "ColorsActionLaunch.json";

        public static string FilePath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserSettings", FileName));

        /// <summary>
        /// Разовая подмена параметров на следующий запуск игры (автопрогоны со своей картой, редактор):
        /// <see cref="Load"/> отдаёт её один раз и сбрасывает, файл пользователя не трогается.
        /// </summary>
        public static LaunchOptions NextRunOverride { get; set; }

        /// <summary>
        /// Запуск из автопрогона (разовая подмена не от перезапуска сцены): экран загрузки не показывается, уровень
        /// строится сразу, как раньше, — плейтесты ждут его с первых кадров. Перезапуск сцены (<see cref="Restart"/>)
        /// признак сохраняет.
        /// </summary>
        public static bool FromPlaytest { get; private set; }

        /// <summary>Показать экран загрузки и в автопрогоне (плейтест самой загрузки, и после перезапуска сцены); снимает плейтест.</summary>
        public static bool ForceLoadingScreen { get; set; }

        private static bool restart;

        /// <summary>Перезапуск сцены (новая игра, выход в меню) с теми же параметрами.</summary>
        public static void Restart(LaunchOptions options)
        {
            NextRunOverride = options;
            restart = true;
        }

        public static LaunchOptions Load()
        {
            if (NextRunOverride != null)
            {
                var once = NextRunOverride;
                NextRunOverride = null;
                if (!restart)
                    FromPlaytest = true;
                restart = false;
                return once;
            }

            FromPlaytest = false;
            restart = false;
            return LoadFile();
        }

        /// <summary>Параметры из файла пользователя, без разовой подмены (окно «Параметры запуска»).</summary>
        public static LaunchOptions LoadFile()
        {
#if UNITY_EDITOR
            try
            {
                if (File.Exists(FilePath))
                {
                    var options = (LaunchOptions)new NewtonsoftConfigSerializer().Deserialize(File.ReadAllText(FilePath), typeof(LaunchOptions));
                    if (options != null)
                        return options;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Параметры запуска не прочитаны ({FilePath}): {e.Message}");
            }

            return LaunchOptions.None;
#else
            var player = LaunchOptions.Player;
            player.MapOverride = PlayerPrefs.GetString(MapPrefsKey, string.Empty);
            return player;
#endif
        }

        /// <summary>Ключ PlayerPrefs: карта из главного меню собранной игры (в редакторе не запоминается — автопрогоны идут на своих картах).</summary>
        public const string MapPrefsKey = "ColorsAction.Map";

        public static void Save(LaunchOptions options)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, new NewtonsoftConfigSerializer().Serialize(options));
        }
    }
}
