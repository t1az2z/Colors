using System.Collections.Generic;
using System.IO;
using ColorsAction.Configs;
using ColorsAction.Settings;
using ColorsAction.States;
using ColorsAction.UI;
using GameCore;
using GameCore.Config;
using GameCore.Hosting;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    public class MainMenuTests
    {
        private sealed class FakePlatform : IGamePlatform
        {
            public bool HasSave { get; set; }
            public GameSettings Stored = new GameSettings();
            public int Saves;
            public int Applies;
            public int DisplayApplies;
            public int Quits;

            public GameSettings LoadSettings() => Stored.Clone();

            public void SaveSettings(GameSettings settings)
            {
                Saves++;
                Stored = settings.Clone();
            }

            public void ApplySettings(GameSettings settings, bool display)
            {
                Applies++;
                if (display)
                    DisplayApplies++;
            }

            public IReadOnlyList<ScreenResolution> Resolutions { get; } = new List<ScreenResolution>
            {
                new ScreenResolution(1280, 720), new ScreenResolution(1600, 900), new ScreenResolution(1920, 1080)
            };

            public ScreenResolution NativeResolution => new ScreenResolution(1920, 1080);

            public void Quit() => Quits++;

            public int Restarts;

            public void RestartNewGame() => Restarts++;
        }

        private static MainMenuScreenViewModel Menu(FakePlatform platform, System.Action start = null) =>
            new MainMenuScreenViewModel(platform, null, start);

        [Test]
        public void FirstItem_DependsOnSave()
        {
            Assert.That(Menu(new FakePlatform()).Items[0], Is.EqualTo(MainMenuItem.NewGame));
            Assert.That(Menu(new FakePlatform { HasSave = true }).Items[0], Is.EqualTo(MainMenuItem.Continue));
            Assert.That(Menu(new FakePlatform()).Items, Is.EqualTo(new[] { MainMenuItem.NewGame, MainMenuItem.Settings, MainMenuItem.Quit }));
            Assert.That(Menu(new FakePlatform { HasSave = true }).Items,
                Is.EqualTo(new[] { MainMenuItem.Continue, MainMenuItem.NewGame, MainMenuItem.Settings, MainMenuItem.Quit }),
                "with a save: continue first, new game second");
        }

        [Test]
        public void NewGame_OverSave_AsksFirst_NoByDefault()
        {
            var started = 0;
            var fresh = 0;
            var vm = new MainMenuScreenViewModel(new FakePlatform { HasSave = true }, null, () => started++, newGame: () => fresh++);
            vm.Navigate(0, 1);
            Assert.That(vm.Selected, Is.EqualTo(MainMenuItem.NewGame));
            vm.Confirm();
            Assert.That(vm.Page.Value, Is.EqualTo(MainMenuPage.ConfirmNewGame));
            Assert.That(vm.Selected, Is.EqualTo(MainMenuItem.ConfirmNo), "the safe answer is selected first");
            vm.Confirm();
            Assert.That(vm.Page.Value, Is.EqualTo(MainMenuPage.Main));
            Assert.That(vm.Selected, Is.EqualTo(MainMenuItem.NewGame), "back on the same item");
            Assert.That(fresh, Is.Zero);

            vm.Confirm();
            vm.Cancel();
            Assert.That(vm.Page.Value, Is.EqualTo(MainMenuPage.Main), "Esc / B answers no");
            vm.Confirm();
            vm.Navigate(0, 1);
            Assert.That(vm.Selected, Is.EqualTo(MainMenuItem.ConfirmYes));
            vm.Confirm();
            Assert.That(fresh, Is.EqualTo(1));
            Assert.That(started, Is.Zero);
            Assert.That(vm.Started, Is.True);
        }

        /// <summary>Звук старта: «Продолжить», «Новая игра» и «Да, начать заново»; «Нет», настройки и пауза — без него.</summary>
        [Test]
        public void GameStarting_FiresOnStartOnly()
        {
            var starts = 0;
            var vm = new MainMenuScreenViewModel(new FakePlatform { HasSave = true }, null, () => { }, newGame: () => { });
            vm.GameStarting += () => starts++;
            vm.Navigate(0, 1);
            vm.Confirm();
            Assert.That(starts, Is.Zero, "the confirmation page is not a start");
            vm.Confirm();
            Assert.That(starts, Is.Zero, "No goes back");
            vm.Confirm();
            vm.Navigate(0, 1);
            vm.Confirm();
            Assert.That(vm.Selected, Is.EqualTo(MainMenuItem.ConfirmYes));
            Assert.That(starts, Is.EqualTo(1));

            var cont = new MainMenuScreenViewModel(new FakePlatform { HasSave = true }, null, () => { });
            cont.GameStarting += () => starts++;
            cont.Confirm();
            Assert.That(starts, Is.EqualTo(2), "Continue");

            var fresh = new MainMenuScreenViewModel(new FakePlatform(), null, () => { }, newGame: () => { });
            fresh.GameStarting += () => starts++;
            fresh.Confirm();
            Assert.That(starts, Is.EqualTo(3), "New game without a save");

            var pause = new MainMenuScreenViewModel(new FakePlatform { HasSave = true }, null, () => { }, pause: true);
            pause.GameStarting += () => starts++;
            pause.Confirm();
            Assert.That(starts, Is.EqualTo(3), "Resume in the pause menu is not a start");
        }

        [Test]
        public void NewGame_WithoutSave_StartsAtOnce()
        {
            var fresh = 0;
            var vm = new MainMenuScreenViewModel(new FakePlatform(), null, () => { }, newGame: () => fresh++);
            vm.Confirm();
            Assert.That(fresh, Is.EqualTo(1));
            Assert.That(vm.Page.Value, Is.EqualTo(MainMenuPage.Main));
        }

        [Test]
        public void Navigate_WrapsAndConfirmActivates()
        {
            var platform = new FakePlatform();
            var started = 0;
            var vm = Menu(platform, () => started++);
            vm.Navigate(0, -1);
            Assert.That(vm.Selected, Is.EqualTo(MainMenuItem.Quit), "up from the first item wraps to the last");
            vm.Confirm();
            Assert.That(platform.Quits, Is.EqualTo(1));
            vm.Navigate(0, 1);
            Assert.That(vm.Selected, Is.EqualTo(MainMenuItem.NewGame));
            vm.Confirm();
            Assert.That(started, Is.EqualTo(1));
            vm.Confirm();
            vm.Navigate(0, 1);
            Assert.That(started, Is.EqualTo(1), "after start the menu ignores input");
            Assert.That(vm.Cursor.Value, Is.EqualTo(0));
        }

        [Test]
        public void Settings_ChangeAppliesAndBackSaves()
        {
            var platform = new FakePlatform();
            var vm = Menu(platform);
            vm.Click(1);
            Assert.That(vm.Page.Value, Is.EqualTo(MainMenuPage.Settings));

            vm.Navigate(-1, 0); // общая громкость 0.6 (по умолчанию) → 0.5
            Assert.That(vm.Settings.MasterVolume, Is.EqualTo(0.5f).Within(1e-4));
            Assert.That(vm.Value(SettingsRow.MasterVolume), Is.EqualTo("50%"));
            Assert.That(vm.Fill(SettingsRow.MasterVolume), Is.EqualTo(0.5f).Within(1e-4));
            Assert.That(platform.Applies, Is.EqualTo(1), "volume applies at once");
            Assert.That(platform.Saves, Is.Zero, "saved only when leaving settings");

            vm.Cancel();
            Assert.That(vm.Page.Value, Is.EqualTo(MainMenuPage.Main));
            Assert.That(platform.Saves, Is.EqualTo(1));
            Assert.That(platform.Stored.MasterVolume, Is.EqualTo(0.5f).Within(1e-4));

            // Без изменений — не пишем файл.
            vm.Click(1);
            vm.Cancel();
            Assert.That(platform.Saves, Is.EqualTo(1));
        }

        [Test]
        public void Settings_SetVolume_ByMouse_SnapsAndApplies()
        {
            var platform = new FakePlatform();
            var vm = Menu(platform);
            var revision = vm.Revision.Value;
            Assert.That(vm.SetVolume(SettingsRow.MusicVolume, 0.312f), Is.True);
            Assert.That(vm.Settings.MusicVolume, Is.EqualTo(0.3f).Within(1e-4), "snaps to 5%");
            Assert.That(vm.Value(SettingsRow.MusicVolume), Is.EqualTo("30%"));
            Assert.That(vm.Revision.Value, Is.GreaterThan(revision));
            Assert.That(platform.Applies, Is.EqualTo(1));
            Assert.That(vm.SetVolume(SettingsRow.MusicVolume, 0.31f), Is.False, "same snapped value — no change");
            Assert.That(platform.Applies, Is.EqualTo(1));
            Assert.That(vm.SetVolume(SettingsRow.EffectsVolume, 2f), Is.True);
            Assert.That(vm.Settings.EffectsVolume, Is.EqualTo(1f));
            Assert.That(vm.SetVolume(SettingsRow.MasterVolume, -1f), Is.True);
            Assert.That(vm.Settings.MasterVolume, Is.EqualTo(0f));
            Assert.That(vm.SetVolume(SettingsRow.Vibration, 0.5f), Is.False, "rows without a bar ignore it");
            // Щелчок по строке громкости (по подписи) только выбирает её, значение не меняет.
            vm.Click(1);
            Assert.That(vm.Page.Value, Is.EqualTo(MainMenuPage.Settings));
            var musicRow = 0;
            while (vm.SettingsRows[musicRow] != SettingsRow.MusicVolume)
                musicRow++;
            var music = vm.Settings.MusicVolume;
            vm.Click(musicRow);
            Assert.That(vm.SettingsCursor.Value, Is.EqualTo(musicRow), "click selects the row");
            Assert.That(vm.Settings.MusicVolume, Is.EqualTo(music), "click on a volume row doesn't change it");
            vm.Confirm();
            Assert.That(vm.Settings.MusicVolume, Is.GreaterThan(music), "Enter / A still steps it");
            // Клавиатура/геймпад листают дальше обычным шагом (0.3 → Enter 0.4 → вправо 0.5).
            vm.Change(SettingsRow.MusicVolume, 1);
            Assert.That(vm.Settings.MusicVolume, Is.EqualTo(0.5f).Within(1e-4));
        }

        [Test]
        public void Settings_VolumeClampsAndSteps()
        {
            Assert.That(GameSettings.StepVolume(1f, 1), Is.EqualTo(1f));
            Assert.That(GameSettings.StepVolume(0.04f, -1), Is.EqualTo(0f));
            Assert.That(GameSettings.StepVolume(0.3f, 1), Is.EqualTo(0.4f).Within(1e-4));
        }

        [Test]
        public void Settings_FrameRateCyclesAndUnlimited()
        {
            var vm = Menu(new FakePlatform());
            vm.Click(1);
            vm.Hover((int)SettingsRow.FrameRate);
            Assert.That(vm.Value(SettingsRow.FrameRate), Is.EqualTo("60"));
            vm.Navigate(1, 0);
            Assert.That(vm.Settings.FrameRateLimit, Is.EqualTo(120));
            vm.Navigate(1, 0);
            vm.Navigate(1, 0);
            Assert.That(vm.Settings.FrameRateLimit, Is.EqualTo(0));
            Assert.That(vm.Value(SettingsRow.FrameRate), Is.EqualTo("menu.frameRate.unlimited"), "no Strings — key itself");
            vm.Navigate(1, 0);
            Assert.That(vm.Settings.FrameRateLimit, Is.EqualTo(30), "wraps around");
            Assert.That(new GameSettings { FrameRateLimit = 75 }.Normalize().FrameRateLimit, Is.EqualTo(60));
        }

        [Test]
        public void Settings_DisplayAppliesOnConfirmOrBack()
        {
            var platform = new FakePlatform();
            var vm = Menu(platform);
            vm.Click(1);
            vm.Hover((int)SettingsRow.Resolution);
            Assert.That(vm.Value(SettingsRow.Resolution), Is.EqualTo("1920 × 1080"), "0 × 0 shows the native resolution");
            vm.Navigate(-1, 0);
            Assert.That(vm.Value(SettingsRow.Resolution), Is.EqualTo("1600 × 900"));
            vm.Navigate(1, 0);
            vm.Navigate(1, 0);
            Assert.That(vm.Settings.ResolutionWidth, Is.EqualTo(1920), "stops at the biggest");
            Assert.That(platform.DisplayApplies, Is.Zero, "browsing resolutions does not switch the screen");
            vm.Confirm();
            Assert.That(platform.DisplayApplies, Is.EqualTo(1));

            vm.Hover((int)SettingsRow.DisplayMode);
            Assert.That(vm.Value(SettingsRow.DisplayMode), Is.EqualTo("menu.displayMode.borderless"), "borderless by default");
            vm.Confirm();
            Assert.That(vm.Settings.DisplayMode, Is.EqualTo(DisplayMode.Fullscreen));
            Assert.That(platform.DisplayApplies, Is.EqualTo(2));

            vm.Navigate(1, 0);
            Assert.That(vm.Settings.DisplayMode, Is.EqualTo(DisplayMode.Windowed), "three modes in a circle");
            vm.Hover((int)SettingsRow.Back);
            vm.Confirm();
            Assert.That(platform.DisplayApplies, Is.EqualTo(3), "leaving settings applies pending screen changes");
            Assert.That(platform.Stored.DisplayMode, Is.EqualTo(DisplayMode.Windowed));
            Assert.That(GameSettings.StepDisplayMode(DisplayMode.Windowed, -1), Is.EqualTo(DisplayMode.Fullscreen));
            Assert.That(new GameSettings { DisplayMode = (DisplayMode)7 }.Normalize().DisplayMode, Is.EqualTo(DisplayMode.Borderless));
        }

        [Test]
        public void Settings_VibrationLevelStepsAndRaisesEvent()
        {
            var vm = Menu(new FakePlatform());
            VibrationLevel? buzz = null;
            var count = 0;
            vm.VibrationChanged += level => { buzz = level; count++; };
            vm.Click(1);
            vm.Hover((int)SettingsRow.Vibration);
            Assert.That(vm.Settings.VibrationLevel, Is.EqualTo(VibrationLevel.Medium), "default — medium");
            vm.Confirm();
            Assert.That(vm.Settings.VibrationLevel, Is.EqualTo(VibrationLevel.Strong));
            Assert.That(buzz, Is.EqualTo(VibrationLevel.Strong));
            vm.Navigate(1, 0);
            Assert.That(vm.Settings.VibrationLevel, Is.EqualTo(VibrationLevel.Off));
            Assert.That(count, Is.EqualTo(1), "switching off does not buzz");
            Assert.That(vm.Value(SettingsRow.Vibration), Is.EqualTo("menu.off"));
            vm.Navigate(1, 0);
            Assert.That(vm.Settings.VibrationLevel, Is.EqualTo(VibrationLevel.Weak));
            Assert.That(vm.Value(SettingsRow.Vibration), Is.EqualTo("menu.vibration.weak"));
            Assert.That(count, Is.EqualTo(2));
        }

        [Test]
        public void Settings_PadSchemeAndInvertCamera()
        {
            var platform = new FakePlatform();
            var vm = Menu(platform);
            vm.Click(1);
            vm.Hover((int)SettingsRow.PadScheme);
            Assert.That(vm.Settings.PadScheme, Is.EqualTo(PadScheme.Main), "default — main scheme");
            Assert.That(vm.Value(SettingsRow.PadScheme), Is.EqualTo("menu.padScheme.main"));
            vm.Navigate(1, 0);
            Assert.That(vm.Settings.PadScheme, Is.EqualTo(PadScheme.Alternative));
            Assert.That(vm.Value(SettingsRow.PadScheme), Is.EqualTo("menu.padScheme.alternative"));
            vm.Confirm();
            Assert.That(vm.Settings.PadScheme, Is.EqualTo(PadScheme.Main), "wraps around");
            vm.Navigate(-1, 0);
            Assert.That(vm.Settings.PadScheme, Is.EqualTo(PadScheme.Alternative));

            vm.Hover((int)SettingsRow.InvertCamera);
            Assert.That(vm.Value(SettingsRow.InvertCamera), Is.EqualTo("menu.off"), "not inverted by default");
            vm.Confirm();
            Assert.That(vm.Settings.InvertCamera, Is.True);
            Assert.That(vm.Value(SettingsRow.InvertCamera), Is.EqualTo("menu.on"));
            vm.Navigate(-1, 0);
            Assert.That(vm.Settings.InvertCamera, Is.False, "left and right both toggle");
            vm.Navigate(1, 0);
            vm.Cancel();
            Assert.That(platform.Stored.PadScheme, Is.EqualTo(PadScheme.Alternative), "saved on leaving settings");
            Assert.That(platform.Stored.InvertCamera, Is.True);
        }

        [Test]
        public void Settings_SerializeRoundTrip()
        {
            var serializer = new NewtonsoftConfigSerializer();
            var text = serializer.Serialize(new GameSettings { MasterVolume = 0.5f, VibrationLevel = VibrationLevel.Weak, FrameRateLimit = 144, ResolutionWidth = 1600, ResolutionHeight = 900, PadScheme = PadScheme.Alternative, InvertCamera = true });
            var back = (GameSettings)serializer.Deserialize(text, typeof(GameSettings));
            Assert.That(back.PadScheme, Is.EqualTo(PadScheme.Alternative));
            Assert.That(back.InvertCamera, Is.True);
            Assert.That(back.MasterVolume, Is.EqualTo(0.5f));
            Assert.That(back.VibrationLevel, Is.EqualTo(VibrationLevel.Weak));
            Assert.That(back.FrameRateLimit, Is.EqualTo(144));
            Assert.That(back.ResolutionHeight, Is.EqualTo(900));
        }

        // ------------------------------------------------------------------ состояния

        private static string ConfigsRoot() => TestPaths.ConfigsRoot();

        private static GameHost CreateHost(FakePlatform platform, LaunchOptions launch = null) =>
            new GameHost(new ConsoleLogger(),
                new ConfigInstaller(new FileConfigSource(ConfigsRoot()), new NewtonsoftConfigSerializer()),
                new ColorsActionInstaller(),
                new ActionInstaller(c =>
                {
                    c.RegisterInstance<IGamePlatform>(platform);
                    if (launch != null)
                        c.RegisterInstance(launch);
                }));

        [Test]
        public void Boot_WithPlatform_OpensMainMenu_ThenStartPlays()
        {
            var platform = new FakePlatform();
            using var host = CreateHost(platform);
            host.Start<BootState>();
            Assert.That(host.States.Current, Is.InstanceOf<MainMenuState>());
            var session = host.Container.Resolve<GameSession>();
            Assert.That(session.PlayerControl.Value, Is.False);
            var menu = ((MainMenuState)host.States.Current).Screen;
            Assert.That(menu, Is.Not.Null);
            Assert.That(menu.Label(MainMenuItem.NewGame), Is.EqualTo("Новая игра"));
            menu.Confirm();
            Assert.That(host.States.Current, Is.InstanceOf<PlayState>());
            Assert.That(session.PlayerControl.Value, Is.True);
            Assert.That(menu.IsDisposed, Is.True, "screen closed");
        }

        [Test]
        public void PauseMenu_ResumeItemAndCancel()
        {
            var resumed = 0;
            var vm = new MainMenuScreenViewModel(new FakePlatform { HasSave = true }, null, () => resumed++, pause: true);
            Assert.That(vm.Items, Is.EqualTo(new[] { MainMenuItem.Resume, MainMenuItem.Settings, MainMenuItem.Quit }));
            Assert.That(vm.Title, Is.EqualTo("menu.pause"));
            vm.Click(1);
            vm.Cancel();
            Assert.That(resumed, Is.Zero, "Esc in settings goes back to the pause page");
            vm.Cancel();
            Assert.That(resumed, Is.EqualTo(1), "Esc on the pause page resumes");

            var main = Menu(new FakePlatform());
            main.Cancel();
            Assert.That(main.Started, Is.False, "Esc does nothing on the main menu page");
        }

        [Test]
        public void Play_PauseRequest_OpensPause_ResumeReturns()
        {
            using var host = CreateHost(new FakePlatform(), new LaunchOptions { SkipMainMenu = true });
            host.Start<BootState>();
            var session = host.Container.Resolve<GameSession>();
            host.Events.Publish(new PauseRequested());
            Assert.That(host.States.Current, Is.InstanceOf<PauseState>());
            Assert.That(session.PlayerControl.Value, Is.False);
            var pause = ((PauseState)host.States.Current).Screen;
            Assert.That(pause.Label(MainMenuItem.Resume), Is.EqualTo("Продолжить"));
            pause.Confirm();
            Assert.That(host.States.Current, Is.InstanceOf<PlayState>());
            Assert.That(session.PlayerControl.Value, Is.True);
            Assert.That(pause.IsDisposed, Is.True);
        }

        [Test]
        public void Boot_SkipMainMenu_GoesStraightToPlay()
        {
            using var host = CreateHost(new FakePlatform(), new LaunchOptions { SkipMainMenu = true });
            host.Start<BootState>();
            Assert.That(host.States.Current, Is.InstanceOf<PlayState>());
        }

        [Test]
        public void MainMenuConfig_Loads()
        {
            var configs = new ConfigService(new FileConfigSource(ConfigsRoot()), new NewtonsoftConfigSerializer());
            var config = configs.Load<MainMenuConfig>(MainMenuConfig.Key);
            Assert.That(config.Camera.Distance, Is.GreaterThan(1f));
            Assert.That(config.Sit.Squash, Is.LessThan(0f));
            Assert.That(config.StartBlend, Is.GreaterThan(0f));
            Assert.That(File.Exists(Path.Combine(ConfigsRoot(), "MainMenu.json")));
        }
    }
}
