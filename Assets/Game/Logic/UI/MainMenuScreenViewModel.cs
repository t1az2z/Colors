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

        /// <summary>Главное меню: выйти из игры.</summary>
        Quit,

        /// <summary>Меню паузы: выйти в главное меню (сохранение уже записано, «Продолжить» вернёт к последнему костру).</summary>
        ExitToMenu,

        /// <summary>Страница подтверждения новой игры: «Да, начать заново».</summary>
        ConfirmYes,

        /// <summary>Страница подтверждения новой игры: «Нет» — назад.</summary>
        ConfirmNo,

        /// <summary>Выход из настроек с несохранёнными изменениями: «Применить».</summary>
        SettingsApply,

        /// <summary>Выход из настроек с несохранёнными изменениями: «Не сохранять» — вернуть как было.</summary>
        SettingsDiscard
    }

    /// <summary>Вкладка экрана настроек (переключение LB/RB, Q/E или мышью по заголовку).</summary>
    public enum SettingsTab
    {
        Game,
        Video,
        Sound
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

        /// <summary>Галочка экспериментальной свободной камеры (плавное вращение вместо четырёх углов).</summary>
        FreeCamera,

        /// <summary>Скорость поворота камеры 10–100% (и шаг на 90°, и свободная камера).</summary>
        CameraSpeed,
        Resolution,
        DisplayMode,

        /// <summary>Галочка вертикальной синхронизации; включённая делает строку <see cref="FrameRate"/> неактивной.</summary>
        VSync,
        FrameRate,

        /// <summary>Кнопка «Применить»: применить и сохранить изменения.</summary>
        Apply,

        /// <summary>Кнопка «По умолчанию»: все настройки — как в новой игре (до «Применить» не сохраняются).</summary>
        Defaults,
        Back
    }

    public enum MainMenuPage
    {
        Main,
        Settings,

        /// <summary>«Новая игра» поверх сохранения: прогресс сотрётся — да / нет. Пункты — в <see cref="MainMenuScreenViewModel.Items"/>.</summary>
        ConfirmNewGame,

        /// <summary>Выход из настроек с изменениями: «Применить» / «Не сохранять»; Esc/B — обратно в настройки.</summary>
        ConfirmSettings
    }

    /// <summary>
    /// Главное меню: «Продолжить» (есть сохранение) или «Начать игру», «Настройки», «Выход»; страница настроек — звук,
    /// вибрация, разрешение, режим экрана, V-Sync, ограничение FPS (при V-Sync — неактивно, <see cref="IsDisabled"/>). Клавиатура и геймпад: <see cref="Navigate"/> (вверх-вниз —
    /// пункт, влево-вправо — значение), <see cref="Confirm"/>, <see cref="Cancel"/>; мышь — <see cref="Hover"/> и
    /// <see cref="Click"/>/<see cref="Change"/>. Настройки — на вкладках «Игра», «Видео», «Звук» (<see cref="SwitchTab"/>, LB/RB);
    /// громкость, вибрация, FPS и схема управления видны сразу (предпросмотр), экран и сохранение — по «Применить»;
    /// «По умолчанию» — все настройки как в новой игре; выход с неприменёнными изменениями спрашивает «применить?».
    /// <para>Та же модель — меню паузы (<see cref="IsPause"/>): «Продолжить» и Esc/B возвращают в игру.</para>
    /// </summary>
    public sealed class MainMenuScreenViewModel : ViewModel, IExclusiveScreen
    {
        /// <summary>Строки вкладок; под каждой вкладкой — кнопки <see cref="Buttons"/>.</summary>
        private static readonly SettingsRow[][] TabRows =
        {
            new[] { SettingsRow.Vibration, SettingsRow.PadScheme, SettingsRow.InvertCamera, SettingsRow.FreeCamera, SettingsRow.CameraSpeed },
            new[] { SettingsRow.Resolution, SettingsRow.DisplayMode, SettingsRow.VSync, SettingsRow.FrameRate },
            new[] { SettingsRow.MasterVolume, SettingsRow.MusicVolume, SettingsRow.EffectsVolume },
        };

        private static readonly SettingsRow[] Buttons = { SettingsRow.Apply, SettingsRow.Defaults, SettingsRow.Back };

        /// <summary>
        /// Кнопки настроек в нижней панели слева направо: «Назад» слева, «По умолчанию» и «Применить» справа.
        /// На кнопке ← → переходят к соседней, ↑ — к последней строке вкладки, ↓ — к первой.
        /// </summary>
        public static readonly SettingsRow[] ButtonBar = { SettingsRow.Back, SettingsRow.Defaults, SettingsRow.Apply };

        public static readonly SettingsTab[] Tabs = (SettingsTab[])Enum.GetValues(typeof(SettingsTab));

        /// <summary>Наибольшее число строк на вкладке (с кнопками) — столько строк держит вью.</summary>
        public static int MaxRows
        {
            get
            {
                var max = 0;
                foreach (var t in TabRows)
                    max = Math.Max(max, t.Length + Buttons.Length);
                return max;
            }
        }

        /// <summary>Вкладка, на которой строка (кнопки — на текущей).</summary>
        public static SettingsTab TabOf(SettingsRow row)
        {
            for (int i = 0; i < TabRows.Length; i++)
                if (Array.IndexOf(TabRows[i], row) >= 0)
                    return (SettingsTab)i;
            return SettingsTab.Game;
        }

        private readonly List<SettingsRow> rows = new List<SettingsRow>();

        private readonly IGamePlatform platform;
        private readonly Strings strings;
        private readonly Action startGame;
        private readonly Action newGame;
        private readonly bool confirmNewGame;
        private readonly Action exitToMenu;
        private readonly List<MainMenuItem> mainItems = new List<MainMenuItem>();
        private readonly List<MainMenuItem> confirmItems = new List<MainMenuItem> { MainMenuItem.ConfirmNo, MainMenuItem.ConfirmYes };
        private readonly List<MainMenuItem> settingsConfirmItems = new List<MainMenuItem> { MainMenuItem.SettingsApply, MainMenuItem.SettingsDiscard };
        private int mainCursor;
        private GameSettings settings;

        /// <summary>Сохранённые (применённые) настройки: с ними сравниваются изменения, к ним возвращает «Не сохранять».</summary>
        private GameSettings saved;
        private bool started;

        /// <summary>Пункты текущей страницы: главной, подтверждения новой игры или выхода из настроек с изменениями.</summary>
        public IReadOnlyList<MainMenuItem> Items => items;

        private List<MainMenuItem> items
        {
            get
            {
                if (Page == null)
                    return mainItems;
                switch (Page.Value)
                {
                    case MainMenuPage.ConfirmNewGame: return confirmItems;
                    case MainMenuPage.ConfirmSettings: return settingsConfirmItems;
                    default: return mainItems;
                }
            }
        }

        /// <summary>Есть сохранение: первый пункт «Продолжить», вторым — «Новая игра».</summary>
        public bool HasSave { get; }

        /// <summary>Строки текущей вкладки настроек и под ними кнопки «Применить», «По умолчанию», «Назад».</summary>
        public IReadOnlyList<SettingsRow> SettingsRows => rows;

        public ReactiveProperty<MainMenuPage> Page { get; }

        /// <summary>Вкладка настроек: «Игра», «Видео», «Звук».</summary>
        public ReactiveProperty<SettingsTab> Tab { get; }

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

        /// <summary>Есть изменения, которые ещё не применены кнопкой «Применить».</summary>
        public bool HasChanges => !settings.SameAs(saved);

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
        /// <param name="exitToMenu">Пауза: «Выход в главное меню»; null — <see cref="IGamePlatform.ReturnToMainMenu"/>.</param>
        public MainMenuScreenViewModel(IGamePlatform platform, Strings strings, Action startGame, bool pause = false,
            bool? hasSave = null, Action newGame = null, bool? confirmNewGame = null, Action exitToMenu = null)
        {
            this.platform = platform ?? throw new ArgumentNullException(nameof(platform));
            this.strings = strings;
            this.startGame = startGame ?? (() => { });
            this.newGame = newGame ?? this.startGame;
            this.exitToMenu = exitToMenu ?? platform.ReturnToMainMenu;
            IsPause = pause;
            HasSave = !pause && (hasSave ?? platform.HasSave);
            this.confirmNewGame = !pause && (confirmNewGame ?? HasSave);
            settings = (platform.LoadSettings() ?? new GameSettings()).Clone().Normalize();
            saved = settings.Clone();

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
            // Из паузы — в главное меню, а не из игры (закрыть игру можно оттуда).
            mainItems.Add(pause ? MainMenuItem.ExitToMenu : MainMenuItem.Quit);

            Page = Own(new ReactiveProperty<MainMenuPage>(MainMenuPage.Main));
            Tab = Own(new ReactiveProperty<SettingsTab>(SettingsTab.Game));
            Cursor = Own(new ReactiveProperty<int>(0));
            SettingsCursor = Own(new ReactiveProperty<int>(0));
            FillRows();
        }

        public MainMenuItem Selected => items[Cursor.Value];
        public SettingsRow SelectedRow => rows[SettingsCursor.Value];

        private void FillRows()
        {
            rows.Clear();
            rows.AddRange(TabRows[(int)Tab.Value]);
            rows.AddRange(Buttons);
        }

        // ------------------------------------------------------------------ тексты

        public string Text(string key) => strings != null ? strings.Get(key) : key;

        /// <summary>Заголовок главной страницы: название игры или «Пауза»; на подтверждении — вопрос.</summary>
        public string Title
        {
            get
            {
                switch (Page.Value)
                {
                    case MainMenuPage.ConfirmNewGame: return Text("menu.newGame.confirm");
                    case MainMenuPage.ConfirmSettings: return Text("menu.settings.confirm");
                    default: return Text(IsPause ? "menu.pause" : "menu.title");
                }
            }
        }

        /// <summary>Страница-вопрос (новая игра, выход из настроек с изменениями): заголовок мельче, без логотипа.</summary>
        public bool IsConfirmPage => Page.Value == MainMenuPage.ConfirmNewGame || Page.Value == MainMenuPage.ConfirmSettings;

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
                case MainMenuItem.SettingsApply: return Text("menu.apply");
                case MainMenuItem.SettingsDiscard: return Text("menu.discard");
                case MainMenuItem.ExitToMenu: return Text("menu.exitToMenu");
                default: return Text("menu.quit");
            }
        }

        public string Label(SettingsTab tab)
        {
            switch (tab)
            {
                case SettingsTab.Video: return Text("menu.tab.video");
                case SettingsTab.Sound: return Text("menu.tab.sound");
                default: return Text("menu.tab.game");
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
                case SettingsRow.FreeCamera: return Text("menu.freeCamera");
                case SettingsRow.CameraSpeed: return Text("menu.cameraSpeed");
                case SettingsRow.Resolution: return Text("menu.resolution");
                case SettingsRow.DisplayMode: return Text("menu.displayMode");
                case SettingsRow.VSync: return Text("menu.vsync");
                case SettingsRow.FrameRate: return Text("menu.frameRate");
                case SettingsRow.Apply: return Text("menu.apply");
                case SettingsRow.Defaults: return Text("menu.defaults");
                default: return Text("menu.back");
            }
        }

        /// <summary>Значение строки текстом: «80%», «вкл», «1920 × 1080», «60», «без ограничения». У кнопок — пусто.</summary>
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
                    return Text(settings.PadScheme == PadScheme.Alternative ? "menu.padScheme.alternative"
                        : settings.PadScheme == PadScheme.Third ? "menu.padScheme.third" : "menu.padScheme.main");
                case SettingsRow.InvertCamera: return Text(settings.InvertCamera ? "menu.on" : "menu.off");
                case SettingsRow.FreeCamera: return Text(settings.FreeCamera ? "menu.on" : "menu.off");
                case SettingsRow.CameraSpeed: return $"{Math.Round(settings.CameraSpeed * 100f)}%";
                case SettingsRow.DisplayMode: return Text(DisplayModeKey(settings.DisplayMode));
                case SettingsRow.Resolution: return CurrentResolution().ToString();
                case SettingsRow.VSync: return Text(settings.VSync ? "menu.on" : "menu.off");
                case SettingsRow.FrameRate:
                    if (settings.VSync)
                        return Text("menu.frameRate.vsync");
                    return settings.FrameRateLimit > 0 ? settings.FrameRateLimit.ToString() : Text("menu.frameRate.unlimited");
                default: return string.Empty;
            }
        }

        /// <summary>
        /// Строка неактивна (серая, без стрелок, не листается): ограничение FPS при включённом V-Sync — Unity его не слушает.
        /// Выбрать её курсором можно, значение объясняет почему.
        /// </summary>
        public bool IsDisabled(SettingsRow row) => row == SettingsRow.FrameRate && settings.VSync;

        /// <summary>Заполнение полосы громкости 0..1; у строк без полосы — -1.</summary>
        public float Fill(SettingsRow row) => IsVolume(row) ? Volume(row) : -1f;

        /// <summary>У строки есть значение, которое листается влево-вправо (у кнопок — нет).</summary>
        public static bool HasValue(SettingsRow row) => !IsButton(row);

        /// <summary>Кнопка внизу настроек: «Применить», «По умолчанию», «Назад».</summary>
        public static bool IsButton(SettingsRow row) => Array.IndexOf(Buttons, row) >= 0;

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
                SettingsCursor.Value = NextRow(Math.Sign(dy));
            else if (dx != 0 && IsButton(SelectedRow))
                SettingsCursor.Value = rows.IndexOf(ButtonBar[Math.Max(0, Math.Min(ButtonBar.Length - 1, Array.IndexOf(ButtonBar, SelectedRow) + Math.Sign(dx)))]);
            else if (dx != 0)
                Change(SelectedRow, dx);
        }

        /// <summary>
        /// Строка выше или ниже: со строк вкладки вниз за последней (и вверх с первой) — на «Применить» нижней панели;
        /// с любой кнопки панели вверх — последняя строка вкладки, вниз — первая.
        /// </summary>
        private int NextRow(int dir)
        {
            var count = rows.Count - Buttons.Length;
            var apply = rows.IndexOf(SettingsRow.Apply);
            if (IsButton(SelectedRow))
                return dir < 0 ? count - 1 : 0;
            var next = SettingsCursor.Value + dir;
            return next < 0 || next >= count ? apply : next;
        }

        /// <summary>LB/RB (Q/E): соседняя вкладка настроек по кругу, курсор — на первую строку.</summary>
        public void SwitchTab(int direction)
        {
            if (started || Page.Value != MainMenuPage.Settings || direction == 0)
                return;
            SelectTab((SettingsTab)Wrap((int)Tab.Value + Math.Sign(direction), Tabs.Length));
        }

        /// <summary>Открыть вкладку (щелчок мышью по заголовку).</summary>
        public void SelectTab(SettingsTab tab)
        {
            if (started || Page.Value != MainMenuPage.Settings || tab == Tab.Value)
                return;
            Tab.Value = tab;
            FillRows();
            SettingsCursor.Value = 0;
            Revision.Value++;
        }

        /// <summary>Enter / A: пункт меню; в настройках — следующее значение или кнопка («Применить», «По умолчанию», «Назад»).</summary>
        public void Confirm()
        {
            if (started)
                return;
            if (Page.Value != MainMenuPage.Settings)
            {
                Activate(Selected);
                return;
            }

            switch (SelectedRow)
            {
                case SettingsRow.Back: Back(); return;
                case SettingsRow.Apply: Apply(); return;
                case SettingsRow.Defaults: ResetToDefaults(); return;
                default: Change(SelectedRow, 1); return;
            }
        }

        /// <summary>
        /// Esc / B: из настроек — назад (есть изменения — вопрос «применить?»); с вопроса — обратно в настройки;
        /// в паузе на главной странице — вернуться в игру.
        /// </summary>
        public void Cancel()
        {
            if (started)
                return;
            switch (Page.Value)
            {
                case MainMenuPage.Settings: Back(); break;
                case MainMenuPage.ConfirmSettings: Page.Value = MainMenuPage.Settings; break;
                case MainMenuPage.ConfirmNewGame: Activate(MainMenuItem.ConfirmNo); break;
                default:
                    if (IsPause)
                        Activate(MainMenuItem.Resume);
                    break;
            }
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
            else if (index >= 0 && index < rows.Count)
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
            if (Page.Value == MainMenuPage.Settings && index >= 0 && index < rows.Count && IsVolume(rows[index]))
                return;
            Confirm();
        }

        /// <summary>
        /// Значение строки на шаг влево (-1) или вправо (+1). Громкость, вибрация, FPS и схема управления сразу видны
        /// (предпросмотр), экран — только по «Применить»; сохраняется всё по «Применить».
        /// </summary>
        public void Change(SettingsRow row, int direction)
        {
            if (started || direction == 0 || IsDisabled(row))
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
                case SettingsRow.FreeCamera: settings.FreeCamera = !settings.FreeCamera; break;
                case SettingsRow.VSync: settings.VSync = !settings.VSync; break;
                case SettingsRow.CameraSpeed: settings.CameraSpeed = GameSettings.StepCameraSpeed(settings.CameraSpeed, dir); break;
                case SettingsRow.DisplayMode: settings.DisplayMode = GameSettings.StepDisplayMode(settings.DisplayMode, dir); break;
                case SettingsRow.Resolution: StepResolution(dir); break;
                case SettingsRow.FrameRate: settings.FrameRateLimit = GameSettings.StepFrameRate(settings.FrameRateLimit, dir); break;
                default: return;
            }

            Preview();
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

            Preview();
            return true;
        }

        /// <summary>Предпросмотр без экрана: громкость, вибрация, FPS, схема управления, инверсия.</summary>
        private void Preview()
        {
            platform.ApplySettings(settings, false);
            Revision.Value++;
        }

        /// <summary>«Применить»: применить (с экраном, если он менялся) и сохранить.</summary>
        public void Apply()
        {
            if (started)
                return;
            var display = settings.DisplayMode != saved.DisplayMode || settings.ResolutionWidth != saved.ResolutionWidth
                                                                     || settings.ResolutionHeight != saved.ResolutionHeight;
            platform.ApplySettings(settings, display);
            if (HasChanges)
                platform.SaveSettings(settings.Clone());
            saved = settings.Clone();
            Revision.Value++;
        }

        /// <summary>«По умолчанию»: все настройки как в новой игре; сохраняются только по «Применить».</summary>
        public void ResetToDefaults()
        {
            if (started)
                return;
            var vibration = settings.VibrationLevel;
            settings = new GameSettings().Normalize();
            if (settings.VibrationLevel != vibration && settings.VibrationLevel != VibrationLevel.Off)
                VibrationChanged?.Invoke(settings.VibrationLevel);
            Preview();
        }

        /// <summary>«Не сохранять»: вернуть применённые настройки (и предпросмотр — громкость, схему…).</summary>
        private void Revert()
        {
            settings = saved.Clone();
            platform.ApplySettings(settings, false);
            Revision.Value++;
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
                case MainMenuItem.SettingsApply:
                    Apply();
                    ToMain();
                    break;
                case MainMenuItem.SettingsDiscard:
                    Revert();
                    ToMain();
                    break;
                case MainMenuItem.Settings:
                    mainCursor = Cursor.Value;
                    if (Tab.Value != SettingsTab.Game)
                    {
                        Tab.Value = SettingsTab.Game;
                        FillRows();
                    }

                    SettingsCursor.Value = 0;
                    Page.Value = MainMenuPage.Settings;
                    break;
                case MainMenuItem.Quit:
                    platform.Quit();
                    break;
                case MainMenuItem.ExitToMenu:
                    // Меню больше не слушает ввод: пока экран темнеет, «Продолжить» не вернёт в игру.
                    started = true;
                    exitToMenu();
                    break;
            }
        }

        private void ToMain()
        {
            Page.Value = MainMenuPage.Main;
            Cursor.Value = mainCursor;
        }

        /// <summary>Выйти из настроек: есть неприменённые изменения — спросить («Применить» / «Не сохранять»).</summary>
        private void Back()
        {
            if (HasChanges)
            {
                Page.Value = MainMenuPage.ConfirmSettings;
                Cursor.Value = 0;
                return;
            }

            ToMain();
        }

        protected override void OnDispose()
        {
            // Меню закрыли, не выходя из настроек (например, сменили состояние): неприменённое возвращается как было.
            if (HasChanges)
                Revert();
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
