using System;
using System.Collections.Generic;
using ColorsAction.Localization;
using ColorsAction.Settings;
using GameCore.UI;

namespace ColorsAction.UI
{
    /// <summary>Пункт главного меню.</summary>
    public enum MainMenuItem
    {
        /// <summary>Есть сохранение — продолжить с него.</summary>
        Continue,

        /// <summary>Новая игра (с сохранением — вторым пунктом, после подтверждения).</summary>
        NewGame,

        /// <summary>Меню паузы: вернуться в игру.</summary>
        Resume,
        Settings,
        Quit,

        /// <summary>Страница подтверждения новой игры: «Да, начать заново».</summary>
        ConfirmYes,

        /// <summary>Страница подтверждения новой игры: «Нет» — назад.</summary>
        ConfirmNo
    }

    /// <summary>Строка экрана настроек.</summary>
    public enum SettingsRow
    {
        MasterVolume,
        MusicVolume,
        EffectsVolume,
        Vibration,

        /// <summary>Схема управления геймпада: основная / альтернативная.</summary>
        PadScheme,

        /// <summary>Галочка инверсии поворота камеры.</summary>
        InvertCamera,
        Resolution,
        DisplayMode,
        FrameRate,
        Back
    }

    public enum MainMenuPage
    {
        Main,
        Settings,

        /// <summary>«Новая игра» поверх сохранения: прогресс сотрётся — да / нет. Пункты — в <see cref="MainMenuScreenViewModel.Items"/>.</summary>
        ConfirmNewGame
    }

    /// <summary>
    /// Главное меню: «Продолжить» (есть сохранение) или «Начать игру», «Настройки», «Выход»; страница настроек — звук,
    /// вибрация, разрешение, режим экрана, ограничение FPS. Клавиатура и геймпад: <see cref="Navigate"/> (вверх-вниз —
    /// пункт, влево-вправо — значение), <see cref="Confirm"/>, <see cref="Cancel"/>; мышь — <see cref="Hover"/> и
    /// <see cref="Click"/>/<see cref="Change"/>. Громкость, вибрация и FPS применяются сразу, экран — при выходе из
    /// настроек или по <see cref="Confirm"/> на строке экрана; при выходе из настроек они сохраняются.
    /// <para>Та же модель — меню паузы (<see cref="IsPause"/>): «Продолжить» и Esc/B возвращают в игру.</para>
    /// </summary>
    public sealed class MainMenuScreenViewModel : ViewModel, IExclusiveScreen
    {
        private static readonly SettingsRow[] Rows = (SettingsRow[])Enum.GetValues(typeof(SettingsRow));

        private readonly IGamePlatform platform;
        private readonly Strings strings;
        private readonly Action startGame;
        private readonly Action newGame;
        private readonly bool confirmNewGame;
        private readonly List<MainMenuItem> mainItems = new List<MainMenuItem>();
        private readonly List<MainMenuItem> confirmItems = new List<MainMenuItem> { MainMenuItem.ConfirmNo, MainMenuItem.ConfirmYes };
        private int mainCursor;
        private GameSettings settings;
        private bool displayDirty;
        private bool settingsDirty;
        private bool started;

        /// <summary>Пункты текущей страницы: главной или подтверждения новой игры.</summary>
        public IReadOnlyList<MainMenuItem> Items => items;

        private List<MainMenuItem> items => Page != null && Page.Value == MainMenuPage.ConfirmNewGame ? confirmItems : mainItems;

        /// <summary>Есть сохранение: первый пункт «Продолжить», вторым — «Новая игра».</summary>
        public bool HasSave { get; }
        public IReadOnlyList<SettingsRow> SettingsRows => Rows;

        public ReactiveProperty<MainMenuPage> Page { get; }

        /// <summary>Выбранный пункт главной страницы (индекс в <see cref="Items"/>).</summary>
        public ReactiveProperty<int> Cursor { get; }

        /// <summary>Выбранная строка настроек (индекс в <see cref="SettingsRows"/>).</summary>
        public ReactiveProperty<int> SettingsCursor { get; }

        /// <summary>Счётчик изменений значений настроек: вью перерисовывает строки.</summary>
        public ReactiveProperty<int> Revision { get; } = new ReactiveProperty<int>();

        /// <summary>Игра запущена (меню уходит).</summary>
        public bool Started => started;

        /// <summary>Текущие настройки (копия; меняются через <see cref="Change"/>).</summary>
        public GameSettings Settings => settings;

        /// <summary>Уровень вибрации сменили не на «Выкл» — вью коротко вибрирует геймпадом с новой силой.</summary>
        public event Action<VibrationLevel> VibrationChanged;

        /// <summary>Игра начинается из главного меню: «Продолжить», «Новая игра» или «Да, начать заново» (не пауза).</summary>
        public event Action GameStarting;

        /// <summary>Меню паузы, а не главное.</summary>
        public bool IsPause { get; }

        /// <param name="startGame">«Продолжить»; без <paramref name="newGame"/> — и «Новая игра»; в паузе — вернуться в игру.</param>
        /// <param name="pause">Меню паузы: первый пункт — «Продолжить» (в игру), Esc/B на главной странице — тоже.</param>
        /// <param name="hasSave">Есть ли сохранение («Продолжить» первым пунктом); null — спросить платформу.</param>
        /// <param name="newGame">«Новая игра»; null — то же, что <paramref name="startGame"/>.</param>
        /// <param name="confirmNewGame">Перед новой игрой спросить «прогресс сотрётся?»; null — когда есть сохранение.</param>
        public MainMenuScreenViewModel(IGamePlatform platform, Strings strings, Action startGame, bool pause = false,
            bool? hasSave = null, Action newGame = null, bool? confirmNewGame = null)
        {
            this.platform = platform ?? throw new ArgumentNullException(nameof(platform));
            this.strings = strings;
            this.startGame = startGame ?? (() => { });
            this.newGame = newGame ?? this.startGame;
            IsPause = pause;
            HasSave = !pause && (hasSave ?? platform.HasSave);
            this.confirmNewGame = !pause && (confirmNewGame ?? HasSave);
            settings = (platform.LoadSettings() ?? new GameSettings()).Clone().Normalize();

            if (pause)
            {
                mainItems.Add(MainMenuItem.Resume);
            }
            else
            {
                if (HasSave)
                    mainItems.Add(MainMenuItem.Continue);
                mainItems.Add(MainMenuItem.NewGame);
            }

            mainItems.Add(MainMenuItem.Settings);
            mainItems.Add(MainMenuItem.Quit);

            Page = Own(new ReactiveProperty<MainMenuPage>(MainMenuPage.Main));
            Cursor = Own(new ReactiveProperty<int>(0));
            SettingsCursor = Own(new ReactiveProperty<int>(0));
        }

        public MainMenuItem Selected => items[Cursor.Value];
        public SettingsRow SelectedRow => Rows[SettingsCursor.Value];

        // ------------------------------------------------------------------ тексты

        public string Text(string key) => strings != null ? strings.Get(key) : key;

        /// <summary>Заголовок главной страницы: название игры или «Пауза»; на подтверждении — вопрос.</summary>
        public string Title => Page.Value == MainMenuPage.ConfirmNewGame ? Text("menu.newGame.confirm") : Text(IsPause ? "menu.pause" : "menu.title");

        public string Label(MainMenuItem item)
        {
            switch (item)
            {
                case MainMenuItem.Continue:
                case MainMenuItem.Resume: return Text("menu.continue");
                case MainMenuItem.NewGame: return Text("menu.newGame");
                case MainMenuItem.Settings: return Text("menu.settings");
                case MainMenuItem.ConfirmYes: return Text("menu.newGame.yes");
                case MainMenuItem.ConfirmNo: return Text("menu.newGame.no");
                default: return Text("menu.quit");
            }
        }

        public string Label(SettingsRow row)
        {
            switch (row)
            {
                case SettingsRow.MasterVolume: return Text("menu.volume.master");
                case SettingsRow.MusicVolume: return Text("menu.volume.music");
                case SettingsRow.EffectsVolume: return Text("menu.volume.effects");
                case SettingsRow.Vibration: return Text("menu.vibration");
                case SettingsRow.PadScheme: return Text("menu.padScheme");
                case SettingsRow.InvertCamera: return Text("menu.invertCamera");
                case SettingsRow.Resolution: return Text("menu.resolution");
                case SettingsRow.DisplayMode: return Text("menu.displayMode");
                case SettingsRow.FrameRate: return Text("menu.frameRate");
                default: return Text("menu.back");
            }
        }

        /// <summary>Значение строки текстом: «80%», «вкл», «1920 × 1080», «60», «без ограничения». У «Назад» — пусто.</summary>
        public string Value(SettingsRow row)
        {
            switch (row)
            {
                case SettingsRow.MasterVolume:
                case SettingsRow.MusicVolume:
                case SettingsRow.EffectsVolume:
                    return $"{Math.Round(Volume(row) * 100f)}%";
                case SettingsRow.Vibration: return Text(VibrationKey(settings.VibrationLevel));
                case SettingsRow.PadScheme:
                    return Text(settings.PadScheme == PadScheme.Alternative ? "menu.padScheme.alternative" : "menu.padScheme.main");
                case SettingsRow.InvertCamera: return Text(settings.InvertCamera ? "menu.on" : "menu.off");
                case SettingsRow.DisplayMode: return Text(DisplayModeKey(settings.DisplayMode));
                case SettingsRow.Resolution: return CurrentResolution().ToString();
                case SettingsRow.FrameRate:
                    return settings.FrameRateLimit > 0 ? settings.FrameRateLimit.ToString() : Text("menu.frameRate.unlimited");
                default: return string.Empty;
            }
        }

        /// <summary>Заполнение полосы громкости 0..1; у строк без полосы — -1.</summary>
        public float Fill(SettingsRow row) => IsVolume(row) ? Volume(row) : -1f;

        /// <summary>У строки есть значение, которое листается влево-вправо.</summary>
        public static bool HasValue(SettingsRow row) => row != SettingsRow.Back;

        public static bool IsVolume(SettingsRow row) =>
            row == SettingsRow.MasterVolume || row == SettingsRow.MusicVolume || row == SettingsRow.EffectsVolume;

        private float Volume(SettingsRow row)
        {
            switch (row)
            {
                case SettingsRow.MasterVolume: return settings.MasterVolume;
                case SettingsRow.MusicVolume: return settings.MusicVolume;
                default: return settings.EffectsVolume;
            }
        }

        private ScreenResolution CurrentResolution() =>
            settings.ResolutionWidth > 0 ? new ScreenResolution(settings.ResolutionWidth, settings.ResolutionHeight) : platform.NativeResolution;

        // ------------------------------------------------------------------ ввод

        /// <summary>Клавиатура/геймпад: dy &gt; 0 — вниз по списку, dx — значение строки настроек.</summary>
        public void Navigate(int dx, int dy)
        {
            if (started)
                return;
            if (Page.Value != MainMenuPage.Settings)
            {
                if (dy != 0)
                    Cursor.Value = Wrap(Cursor.Value + Math.Sign(dy), items.Count);
                return;
            }

            if (dy != 0)
                SettingsCursor.Value = Wrap(SettingsCursor.Value + Math.Sign(dy), Rows.Length);
            else if (dx != 0)
                Change(SelectedRow, dx);
        }

        /// <summary>Enter / A: пункт меню; в настройках — переключить или следующее значение, «Назад» — назад.</summary>
        public void Confirm()
        {
            if (started)
                return;
            if (Page.Value != MainMenuPage.Settings)
            {
                Activate(Selected);
                return;
            }

            var row = SelectedRow;
            if (row == SettingsRow.Back)
            {
                Back();
                return;
            }

            if (row == SettingsRow.Resolution || row == SettingsRow.DisplayMode)
            {
                // Режим экрана листается дальше по кругу; на разрешении Enter применяет выбранное.
                if (row == SettingsRow.DisplayMode)
                    Change(row, 1);
                ApplyDisplay();
                return;
            }

            Change(row, 1);
        }

        /// <summary>Esc / B: из настроек — назад (с сохранением); в паузе на главной странице — вернуться в игру.</summary>
        public void Cancel()
        {
            if (started)
                return;
            if (Page.Value == MainMenuPage.Settings)
                Back();
            else if (Page.Value == MainMenuPage.ConfirmNewGame)
                Activate(MainMenuItem.ConfirmNo);
            else if (IsPause)
                Activate(MainMenuItem.Resume);
        }

        /// <summary>Мышь над пунктом (индекс в <see cref="Items"/> или <see cref="SettingsRows"/> — по текущей странице).</summary>
        public void Hover(int index)
        {
            if (started)
                return;
            if (Page.Value != MainMenuPage.Settings)
            {
                if (index >= 0 && index < items.Count)
                    Cursor.Value = index;
            }
            else if (index >= 0 && index < Rows.Length)
            {
                SettingsCursor.Value = index;
            }
        }

        /// <summary>Щелчок по пункту: выбрать и нажать.</summary>
        public void Click(int index)
        {
            Hover(index);
            // Строка громкости щелчком только выбирается: значение ставит щелчок по полосе или стрелки
            // (иначе щелчок по подписи прибавлял громкость).
            if (Page.Value == MainMenuPage.Settings && index >= 0 && index < Rows.Length && IsVolume(Rows[index]))
                return;
            Confirm();
        }

        /// <summary>Значение строки на шаг влево (-1) или вправо (+1).</summary>
        public void Change(SettingsRow row, int direction)
        {
            if (started || direction == 0)
                return;
            var dir = Math.Sign(direction);
            switch (row)
            {
                case SettingsRow.MasterVolume: settings.MasterVolume = GameSettings.StepVolume(settings.MasterVolume, dir); break;
                case SettingsRow.MusicVolume: settings.MusicVolume = GameSettings.StepVolume(settings.MusicVolume, dir); break;
                case SettingsRow.EffectsVolume: settings.EffectsVolume = GameSettings.StepVolume(settings.EffectsVolume, dir); break;
                case SettingsRow.Vibration:
                    settings.VibrationLevel = GameSettings.StepVibration(settings.VibrationLevel, dir);
                    if (settings.VibrationLevel != VibrationLevel.Off)
                        VibrationChanged?.Invoke(settings.VibrationLevel);
                    break;
                case SettingsRow.PadScheme: settings.PadScheme = GameSettings.StepPadScheme(settings.PadScheme, dir); break;
                case SettingsRow.InvertCamera: settings.InvertCamera = !settings.InvertCamera; break;
                case SettingsRow.DisplayMode:
                    settings.DisplayMode = GameSettings.StepDisplayMode(settings.DisplayMode, dir);
                    displayDirty = true;
                    break;
                case SettingsRow.Resolution:
                    StepResolution(dir);
                    displayDirty = true;
                    break;
                case SettingsRow.FrameRate: settings.FrameRateLimit = GameSettings.StepFrameRate(settings.FrameRateLimit, dir); break;
                default: return;
            }

            settingsDirty = true;
            if (row != SettingsRow.Resolution && row != SettingsRow.DisplayMode)
                platform.ApplySettings(settings, false);
            Revision.Value++;
        }

        /// <summary>Шаг громкости, когда её ставят мышью по полосе (щелчок, перетаскивание).</summary>
        public const float VolumeSnap = 0.05f;

        /// <summary>
        /// Мышь по полосе громкости: значение 0..1 (доля полосы), округляется до <see cref="VolumeSnap"/>.
        /// Строки без полосы не меняются. false — значение не изменилось.
        /// </summary>
        public bool SetVolume(SettingsRow row, float value)
        {
            if (started || !IsVolume(row) || float.IsNaN(value))
                return false;
            var snapped = (float)Math.Round(Math.Round(Math.Max(0f, Math.Min(1f, value)) / VolumeSnap) * VolumeSnap, 3);
            if (Math.Abs(Volume(row) - snapped) < 0.0001f)
                return false;
            switch (row)
            {
                case SettingsRow.MasterVolume: settings.MasterVolume = snapped; break;
                case SettingsRow.MusicVolume: settings.MusicVolume = snapped; break;
                default: settings.EffectsVolume = snapped; break;
            }

            settingsDirty = true;
            platform.ApplySettings(settings, false);
            Revision.Value++;
            return true;
        }

        private void StepResolution(int dir)
        {
            var list = platform.Resolutions;
            if (list == null || list.Count == 0)
                return;
            var current = CurrentResolution();
            var index = -1;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Equals(current))
                    index = i;
            if (index < 0)
            {
                // Нынешнего нет в списке — ближайшее по ширине.
                index = 0;
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Width <= current.Width)
                        index = i;
            }

            var next = list[Math.Max(0, Math.Min(list.Count - 1, index + dir))];
            settings.ResolutionWidth = next.Width;
            settings.ResolutionHeight = next.Height;
        }

        private void Activate(MainMenuItem item)
        {
            switch (item)
            {
                case MainMenuItem.Continue:
                case MainMenuItem.Resume:
                    started = true;
                    if (!IsPause)
                        GameStarting?.Invoke();
                    startGame();
                    break;
                case MainMenuItem.NewGame:
                    if (confirmNewGame)
                    {
                        // Сначала «Нет»: случайное нажатие не сотрёт прогресс.
                        mainCursor = Cursor.Value;
                        Page.Value = MainMenuPage.ConfirmNewGame;
                        Cursor.Value = 0;
                        break;
                    }

                    started = true;
                    GameStarting?.Invoke();
                    newGame();
                    break;
                case MainMenuItem.ConfirmYes:
                    started = true;
                    GameStarting?.Invoke();
                    newGame();
                    break;
                case MainMenuItem.ConfirmNo:
                    Page.Value = MainMenuPage.Main;
                    Cursor.Value = mainCursor;
                    break;
                case MainMenuItem.Settings:
                    mainCursor = Cursor.Value;
                    SettingsCursor.Value = 0;
                    Page.Value = MainMenuPage.Settings;
                    break;
                case MainMenuItem.Quit:
                    platform.Quit();
                    break;
            }
        }

        private void ApplyDisplay()
        {
            if (!displayDirty)
                return;
            displayDirty = false;
            platform.ApplySettings(settings, true);
        }

        /// <summary>Выйти из настроек: применить экран, если меняли, и сохранить.</summary>
        private void Back()
        {
            ApplyDisplay();
            if (settingsDirty)
            {
                settingsDirty = false;
                platform.SaveSettings(settings.Clone());
            }

            Page.Value = MainMenuPage.Main;
        }

        protected override void OnDispose()
        {
            // Меню закрыли, не выходя из настроек (например, сменили состояние): изменения не теряются.
            if (Page.Value == MainMenuPage.Settings)
                Back();
        }

        private static string VibrationKey(VibrationLevel level)
        {
            switch (level)
            {
                case VibrationLevel.Weak: return "menu.vibration.weak";
                case VibrationLevel.Medium: return "menu.vibration.medium";
                case VibrationLevel.Strong: return "menu.vibration.strong";
                default: return "menu.off";
            }
        }

        private static string DisplayModeKey(DisplayMode mode)
        {
            switch (mode)
            {
                case DisplayMode.Windowed: return "menu.displayMode.windowed";
                case DisplayMode.Fullscreen: return "menu.displayMode.fullscreen";
                default: return "menu.displayMode.borderless";
            }
        }

        private static int Wrap(int value, int count) => count <= 0 ? 0 : ((value % count) + count) % count;
    }
}
