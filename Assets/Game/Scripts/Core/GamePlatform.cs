using System;
using System.Collections.Generic;
using System.IO;
using ColorsAction.Settings;
using GameCore.Newtonsoft;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Платформа для главного меню (<see cref="IGamePlatform"/>): настройки в файле
    /// <c>Application.persistentDataPath/settings.json</c>, применение (громкость — общая <see cref="AudioListener.volume"/>, музыка и эффекты — <see cref="AudioService.ApplyVolumes"/>,
    /// V-Sync — <see cref="QualitySettings.vSyncCount"/>, FPS — <see cref="Application.targetFrameRate"/> (только без V-Sync), экран — <see cref="Screen.SetResolution(int,int,FullScreenMode)"/> (в окне / без рамки / эксклюзивный полный экран),
    /// вибрация — <see cref="Rumble"/>), список разрешений монитора, выход.
    /// <para>Сохранение — <see cref="ColorsAction.Save.SaveService"/> (файлы — <see cref="SaveFiles"/>); <see cref="HasSave"/> —
    /// запасной ответ, есть ли файл. «Новая игра» поверх сохранения — <see cref="RestartNewGame"/>: шторка, перезапуск
    /// сцены, игра начинается сразу (<see cref="ConsumeNewGameStart"/>).</para>
    /// </summary>
    public sealed class GamePlatform : IGamePlatform
    {
        public const string SettingsFileName = "settings.json";

        /// <summary>Сколько секунд экран темнеет перед перезапуском мира и проявляется после.</summary>
        public const float RestartFade = 0.45f;

        /// <summary>Сцена перезапущена «Новой игрой»: меню не ждёт, игра начинается сразу.</summary>
        private static bool newGameStart;

        private readonly NewtonsoftConfigSerializer serializer = new NewtonsoftConfigSerializer();
        private List<ScreenResolution> resolutions;

        /// <summary>Текущие настройки (после <see cref="ApplySettings"/>): вибрация и громкость для всего, что их читает.</summary>
        public static GameSettings Current { get; private set; } = new GameSettings();

        public static string SettingsFilePath => Path.Combine(Application.persistentDataPath, SettingsFileName);
        public bool HasSave => SaveFiles.AnyExists();

        /// <summary>Параметры этого запуска: перезапуск «Новой игры» берёт их же.</summary>
        public LaunchOptions Launch { get; set; }

        public void RestartNewGame()
        {
            ScreenFade.ToBlack(RestartFade, () =>
            {
                newGameStart = true;
                if (Launch != null)
                    LaunchOptionsStore.NextRunOverride = Launch;
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                UnityEngine.SceneManagement.SceneManager.LoadScene(scene.buildIndex >= 0 ? scene.buildIndex : 0);
            });
        }

        /// <summary>Сцена перезапущена выходом в главное меню: шторка проявляется над меню.</summary>
        private static bool menuReturn;

        public void ReturnToMainMenu()
        {
            ScreenFade.ToBlack(RestartFade, () =>
            {
                menuReturn = true;
                if (Launch != null)
                    LaunchOptionsStore.NextRunOverride = Launch;
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                UnityEngine.SceneManagement.SceneManager.LoadScene(scene.buildIndex >= 0 ? scene.buildIndex : 0);
            });
        }

        /// <summary>Один раз после <see cref="ReturnToMainMenu"/>: true — проявить экран над главным меню.</summary>
        public static bool ConsumeMenuReturn()
        {
            var value = menuReturn;
            menuReturn = false;
            return value;
        }

        /// <summary>Один раз после <see cref="RestartNewGame"/>: true — сразу начать игру и проявить экран.</summary>
        public static bool ConsumeNewGameStart()
        {
            var start = newGameStart;
            newGameStart = false;
            return start;
        }

        public GameSettings LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    var loaded = (GameSettings)serializer.Deserialize(File.ReadAllText(SettingsFilePath), typeof(GameSettings));
                    if (loaded != null)
                        return loaded.Normalize();
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Настройки не прочитаны ({SettingsFilePath}): {e.Message}");
            }

            return new GameSettings();
        }

        public void SaveSettings(GameSettings settings)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath));
                File.WriteAllText(SettingsFilePath, serializer.Serialize(settings));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Настройки не сохранены ({SettingsFilePath}): {e.Message}");
            }
        }

        public void ApplySettings(GameSettings settings, bool display)
        {
            if (settings == null)
                return;
            Current = settings.Clone();
            AudioListener.volume = settings.MasterVolume;
            // Музыка и эффекты — категории AudioService (меняются сразу, пока листается ползунок).
            AudioService.ApplyVolumes(settings.MusicVolume, settings.EffectsVolume);
            // С V-Sync кадры идут по частоте монитора, targetFrameRate Unity не слушает — ограничение FPS снимаем;
            // без V-Sync действует ограничение из настроек.
            QualitySettings.vSyncCount = settings.VSync ? 1 : 0;
            Application.targetFrameRate = !settings.VSync && settings.FrameRateLimit > 0 ? settings.FrameRateLimit : -1;
            if (settings.VibrationLevel == VibrationLevel.Off)
                Rumble.Stop();
            if (display)
                ApplyDisplay(settings);
        }

        private void ApplyDisplay(GameSettings settings)
        {
#if UNITY_EDITOR
            // В редакторе окно игры — вкладка Game: разрешение и полный экран не трогаем.
            return;
#else
            var size = settings.ResolutionWidth > 0 ? new ScreenResolution(settings.ResolutionWidth, settings.ResolutionHeight) : NativeResolution;
            FullScreenMode mode;
            switch (settings.DisplayMode)
            {
                case DisplayMode.Windowed: mode = FullScreenMode.Windowed; break;
                case DisplayMode.Fullscreen:
                    // Эксклюзивный полный экран есть только на Windows; на других платформах — без рамки.
                    mode = Application.platform == RuntimePlatform.WindowsPlayer ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.FullScreenWindow;
                    break;
                default: mode = FullScreenMode.FullScreenWindow; break;
            }

            if (Screen.width != size.Width || Screen.height != size.Height || Screen.fullScreenMode != mode)
                Screen.SetResolution(size.Width, size.Height, mode);
#endif
        }

        public IReadOnlyList<ScreenResolution> Resolutions
        {
            get
            {
                if (resolutions != null)
                    return resolutions;
                resolutions = new List<ScreenResolution>();
                foreach (var r in Screen.resolutions)
                {
                    var item = new ScreenResolution(r.width, r.height);
                    if (!resolutions.Contains(item))
                        resolutions.Add(item);
                }

                if (resolutions.Count == 0)
                    resolutions.Add(NativeResolution);
                resolutions.Sort((a, b) => a.Width != b.Width ? a.Width.CompareTo(b.Width) : a.Height.CompareTo(b.Height));
                return resolutions;
            }
        }

        public ScreenResolution NativeResolution
        {
            get
            {
                var r = Screen.currentResolution;
                return r.width > 0 ? new ScreenResolution(r.width, r.height) : new ScreenResolution(Screen.width, Screen.height);
            }
        }

        public void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
