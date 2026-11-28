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
    /// FPS — <see cref="Application.targetFrameRate"/> без VSync, экран — <see cref="Screen.SetResolution(int,int,FullScreenMode)"/> (в окне / без рамки / эксклюзивный полный экран),
    /// вибрация — <see cref="Rumble"/>), список разрешений монитора, выход.
    /// <para>Сохранений пока нет: <see cref="HasSave"/> — заглушка, проверяет файл <see cref="SaveFilePath"/>, который
    /// никто ещё не пишет, поэтому в меню всегда «Начать игру».</para>
    /// </summary>
    public sealed class GamePlatform : IGamePlatform
    {
        public const string SettingsFileName = "settings.json";

        /// <summary>Файл сохранения (заглушка до системы сохранений).</summary>
        public const string SaveFileName = "save.json";

        private readonly NewtonsoftConfigSerializer serializer = new NewtonsoftConfigSerializer();
        private List<ScreenResolution> resolutions;

        /// <summary>Текущие настройки (после <see cref="ApplySettings"/>): вибрация и громкость для всего, что их читает.</summary>
        public static GameSettings Current { get; private set; } = new GameSettings();

        public static string SettingsFilePath => Path.Combine(Application.persistentDataPath, SettingsFileName);
        public static string SaveFilePath => Path.Combine(Application.persistentDataPath, SaveFileName);

        public bool HasSave => File.Exists(SaveFilePath);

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
            // Ограничение FPS работает только без вертикальной синхронизации.
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = settings.FrameRateLimit > 0 ? settings.FrameRateLimit : -1;
            if (!settings.Vibration)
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
