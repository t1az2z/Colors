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

        public static LaunchOptions Load()
        {
            if (NextRunOverride != null)
            {
                var once = NextRunOverride;
                NextRunOverride = null;
                return once;
            }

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
            return LaunchOptions.Player;
#endif
        }

        public static void Save(LaunchOptions options)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, new NewtonsoftConfigSerializer().Serialize(options));
        }
    }
}
