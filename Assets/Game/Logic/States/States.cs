using System;
using ColorsAction.Configs;
using ColorsAction.WorldTime;
using ColorsAction.Localization;
using ColorsAction.Progression;
using ColorsAction.Save;
using ColorsAction.Settings;
using ColorsAction.UI;
using GameCore.Config;
using GameCore.Events;
using GameCore.Fsm;
using GameCore.UI;

namespace ColorsAction.States
{
    /// <summary>
    /// Проверяет, что все конфиги читаются, и запускает игру: в главное меню (<see cref="MainMenuState"/>), если платформа
    /// его умеет (<paramref name="mainMenu"/>) и параметры запуска не просят его пропустить, иначе сразу в <see cref="PlayState"/>.
    /// </summary>
    public sealed class BootState : State, GameCore.Fsm.ITickableState
    {
        private readonly ConfigService configs;
        private readonly StateMachine fsm;
        private readonly LaunchOptions launch;
        private readonly bool mainMenu;
        private readonly SaveService saves;
        private readonly LevelLoading loading;
        private bool waiting;

        /// <param name="loading">Загрузка уровня под экраном загрузки: пока идёт — ждать (null — не ждать).</param>
        public BootState(ConfigService configs, StateMachine fsm, LaunchOptions launch = null, bool mainMenu = false,
            SaveService saves = null, LevelLoading loading = null)
        {
            this.configs = configs;
            this.saves = saves;
            this.loading = loading;
            this.fsm = fsm;
            this.launch = launch ?? LaunchOptions.None;
            this.mainMenu = mainMenu && !this.launch.SkipMainMenu;
            AllowTransitionsTo(typeof(PlayState), typeof(MainMenuState));
        }

        public override void Enter()
        {
            var game = configs.Load<GameConfig>(ConfigKeys.Game);
            configs.Load<PlayerConfig>(ConfigKeys.Player);
            configs.Load<CameraConfig>(ConfigKeys.Camera);
            configs.Load<CombatConfig>(ConfigKeys.Combat);
            configs.Load<DummyConfig>(ConfigKeys.Dummy);
            configs.Load<InventoryConfig>(ConfigKeys.Inventory);
            configs.LoadTable<ColorConfig>(ConfigKeys.Colors);
            configs.LoadTable<ItemConfig>(ConfigKeys.Items);
            configs.LoadTable<EnemyConfig>(ConfigKeys.Enemies);
            configs.LoadTable<WeaponUpgradeConfig>(ConfigKeys.Upgrades);
            configs.Load<ChestConfig>(ConfigKeys.Chests);
            configs.Load<PickupSequenceConfig>(PickupSequenceConfig.Key);
            var level = launch.LevelKey(game);
            if (LevelKeys.IsVoxel(level))
                configs.Load<Level.VoxelLevelData>(level);
            else if (Level.WorldManifest.IsWorldKey(level))
                configs.Load<Level.WorldManifest>(level);
            else
                configs.Load<LevelConfig>(level);
            // Сохранение — в сессию до того, как уровень построится: меню уже показывает мир из него.
            saves?.Load();
            waiting = loading != null && loading.Active;
            if (!waiting)
                Leave();
        }

        /// <summary>Ждём конца загрузки уровня (экран загрузки), потом — в меню или в игру.</summary>
        public void Tick(float deltaTime)
        {
            if (!waiting || (loading != null && loading.Active))
                return;
            waiting = false;
            Leave();
        }

        private void Leave()
        {
            if (mainMenu)
                fsm.SetState<MainMenuState>();
            else
                fsm.SetState<PlayState>();
        }
    }

    /// <summary>
    /// Главное меню поверх мира: персонаж у последнего костра из сохранения (без него — на точке старта карты), камера
    /// рядом с ним (это делает платформа, глядя на текущее состояние). Управления нет. «Продолжить» — <see cref="PlayState"/>
    /// с загруженным сохранением; «Новая игра» без сохранения — сразу в игру, с сохранением — стереть его и перезапустить
    /// мир (<see cref="IGamePlatform.RestartNewGame"/>).
    /// </summary>
    public sealed class MainMenuState : State
    {
        private readonly GameSession session;
        private readonly StateMachine fsm;
        private readonly ScreenStack screens;
        private readonly IGamePlatform platform;
        private readonly Strings strings;
        private readonly SaveService saves;
        private MainMenuScreenViewModel screen;

        public MainMenuState(GameSession session, StateMachine fsm, ScreenStack screens, IGamePlatform platform, Strings strings,
            SaveService saves = null)
        {
            this.session = session;
            this.fsm = fsm;
            this.screens = screens;
            this.platform = platform;
            this.strings = strings;
            this.saves = saves;
            AllowTransitionsTo(typeof(PlayState));
        }

        /// <summary>Есть сохранение, с которого можно продолжить.</summary>
        public bool CanContinue => saves != null && saves.Enabled ? saves.Loaded : platform.HasSave;

        public MainMenuScreenViewModel Screen => screen;

        public override void Enter()
        {
            session.PlayerControl.Value = false;
            var confirm = saves != null && saves.Enabled ? saves.FileExists : platform.HasSave;
            screen = screens.Open(new MainMenuScreenViewModel(platform, strings, StartGame, hasSave: CanContinue, newGame: NewGame,
                confirmNewGame: confirm));
        }

        /// <summary>
        /// «Продолжить» или «Новая игра» без сохранения (автотесты зовут напрямую, чтобы пропустить меню). У новой игры
        /// сохранение заводится сразу: выйти и продолжить можно, даже ничего не сделав.
        /// </summary>
        public void StartGame()
        {
            if (fsm.Current != this)
                return;
            fsm.SetState<PlayState>();
            if (saves != null && !saves.Loaded)
                saves.SaveNow();
        }

        /// <summary>«Новая игра»: есть сохранение — стереть и перезапустить мир с нуля, нет — просто начать.</summary>
        public void NewGame()
        {
            if (fsm.Current != this)
                return;
            var hadSave = saves != null && saves.Enabled ? saves.FileExists : platform.HasSave;
            if (!hadSave)
            {
                StartGame();
                return;
            }

            saves?.Delete();
            platform.RestartNewGame();
        }

        public override void Exit()
        {
            if (screen != null)
                screens.Close(screen);
            screen = null;
        }
    }

    /// <summary>Игрок управляет персонажем. I / Select открывает инвентарь, F / X у костра — меню костра.</summary>
    public sealed class PlayState : State
    {
        private readonly GameSession session;
        private readonly StateMachine fsm;
        private readonly IEventBus events;
        private IDisposable subscription;
        private IDisposable bonfireSubscription;
        private IDisposable pauseSubscription;

        public PlayState(GameSession session, StateMachine fsm, IEventBus events)
        {
            this.session = session;
            this.fsm = fsm;
            this.events = events;
            AllowTransitionsTo(typeof(InventoryState), typeof(BonfireState), typeof(PauseState));
        }

        public override void Enter()
        {
            session.PlayerControl.Value = true;
            subscription = events.Subscribe<InventoryToggleRequested>(() => fsm.SetState<InventoryState>());
            pauseSubscription = events.Subscribe<PauseRequested>(() => fsm.SetState<PauseState>());
            bonfireSubscription = events.Subscribe<BonfireRestRequested>(e =>
            {
                session.LastBonfire = e.BonfireId;
                // Костёр зажжён: к нему можно путешествовать (BonfireTravel).
                if (!string.IsNullOrEmpty(e.BonfireId))
                    session.LitBonfires.Add(e.BonfireId);
                fsm.SetState<BonfireState>();
            });
        }

        public override void Exit()
        {
            subscription?.Dispose();
            subscription = null;
            bonfireSubscription?.Dispose();
            bonfireSubscription = null;
            pauseSubscription?.Dispose();
            pauseSubscription = null;
            session.PlayerControl.Value = false;
        }
    }

    /// <summary>
    /// Пауза (Esc / Start в игре): то же меню, что главное, первым пунктом «Продолжить». Время почти стоит — это делает
    /// платформа, глядя на состояние; персонаж не управляется. «Продолжить», Esc/B — обратно в <see cref="PlayState"/>.
    /// </summary>
    public sealed class PauseState : State
    {
        private readonly StateMachine fsm;
        private readonly ScreenStack screens;
        private readonly IGamePlatform platform;
        private readonly Strings strings;
        private readonly SaveService saves;
        private MainMenuScreenViewModel screen;

        public PauseState(StateMachine fsm, ScreenStack screens, IGamePlatform platform, Strings strings, SaveService saves = null)
        {
            this.fsm = fsm;
            this.screens = screens;
            this.platform = platform;
            this.strings = strings;
            this.saves = saves;
            AllowTransitionsTo(typeof(PlayState));
        }

        public MainMenuScreenViewModel Screen => screen;

        public override void Enter()
        {
            // Из паузы игру часто закрывают («Выход», вкладка): всё сделанное — на диск сразу.
            exiting = false;
            saves?.SaveNow();
            screen = screens.Open(new MainMenuScreenViewModel(platform, strings, Resume, pause: true, exitToMenu: ExitToMenu));
        }

        /// <summary>
        /// «Выход в главное меню»: записать сохранение (один слот) и перезапустить мир — в меню «Продолжить» загрузит его,
        /// как при новом запуске (у последнего костра). Из паузы в игру после этого не вернуться.
        /// </summary>
        public void ExitToMenu()
        {
            if (fsm.Current != this || exiting)
                return;
            exiting = true;
            saves?.SaveNow();
            platform.ReturnToMainMenu();
        }

        private bool exiting;

        public void Resume()
        {
            if (fsm.Current == this && !exiting)
                fsm.SetState<PlayState>();
        }

        public override void Exit()
        {
            if (screen != null)
                screens.Close(screen);
            screen = null;
        }
    }

    /// <summary>
    /// Отдых у костра: здоровье и выносливость восстанавливаются, враги уровня возрождаются (<see cref="BonfireRested"/>),
    /// открывается меню апгрейдов оружия. Как и в инвентаре, мир не на паузе, но персонаж не управляется.
    /// </summary>
    public sealed class BonfireState : State, ITickableState
    {
        private readonly GameSession session;
        private readonly StateMachine fsm;
        private readonly IEventBus events;
        private readonly ScreenStack screens;
        private readonly WeaponUpgradeShop shop;
        private readonly WorldClock clock;
        private readonly SaveService saves;
        private readonly CinematicGate cinematic;
        private readonly BonfireTravel travel;
        private BonfireScreenViewModel screen;
        private BonfireTravelViewModel travelScreen;
        private IDisposable arrivedSubscription;
        private bool menuShown;

        public BonfireState(GameSession session, StateMachine fsm, IEventBus events, ScreenStack screens, WeaponUpgradeShop shop,
            WorldClock clock = null, SaveService saves = null, CinematicGate cinematic = null, BonfireTravel travel = null)
        {
            this.travel = travel;
            this.saves = saves;
            this.cinematic = cinematic;
            this.session = session;
            this.fsm = fsm;
            this.events = events;
            this.screens = screens;
            this.shop = shop;
            this.clock = clock;
            AllowTransitionsTo(typeof(PlayState));
        }

        public BonfireScreenViewModel Screen => screen;

        /// <summary>Открыта вкладка «Путешествие».</summary>
        public BonfireTravelViewModel TravelScreen => travelScreen;

        /// <summary>Идёт перенос к другому костру (<see cref="Travel"/>): меню закрыто, ждём <see cref="BonfireTravelArrived"/>.</summary>
        public string Traveling { get; private set; }

        /// <summary>
        /// Сел у костра, время проматывается (<see cref="DayNightConfig.BonfireSkipHours"/>) или идёт отлёт камеры на
        /// раскрытие зоны (<see cref="CinematicGate"/>) — меню ещё не открыто.
        /// </summary>
        public bool Resting => !menuShown && ((clock != null && clock.IsSkipping) || (cinematic != null && cinematic.Busy));

        public override void Enter()
        {
            session.Vitals.Revive();
            session.Stamina.Restore();
            session.RefillConsumables();
            Traveling = null;
            menuShown = false;
            arrivedSubscription = events.Subscribe<BonfireTravelArrived>(OnArrived);
            events.Publish(new BonfireRested(session.LastBonfire));
            // Сначала промотка времени (небо и свет быстро меняются), меню — когда она закончится (Tick).
            if (clock != null)
                clock.BeginSkip(clock.Config.BonfireSkipHours, clock.Config.BonfireSkipSeconds);
            OpenMenuWhenRested();
        }

        public void Tick(float deltaTime) => OpenMenuWhenRested();

        private void OpenMenuWhenRested()
        {
            // Меню — после промотки времени и после отлёта камеры на раскрытие зоны (первый отдых у этого костра).
            if (menuShown || (clock != null && clock.IsSkipping) || (cinematic != null && cinematic.Busy))
                return;
            menuShown = true;
            OpenUpgrades();
            // Отдых закончен (время промотано): костёр — точка возрождения, сохраняем.
            saves?.SaveNow();
        }

        /// <summary>Вкладка улучшений оружия (с неё меню начинается).</summary>
        public void OpenUpgrades()
        {
            if (Traveling != null)
                return;
            var fromTab = travelScreen != null;
            CloseScreens();
            screen = screens.Open(new BonfireScreenViewModel(shop, session.Inventory, () => fsm.SetState<PlayState>(),
                travel != null && travel.Available ? OpenTravel : (Action)null) { FadeIn = !fromTab });
        }

        /// <summary>Вкладка «Путешествие»: зажжённые костры карты (<see cref="BonfireTravel"/>).</summary>
        public void OpenTravel()
        {
            if (Traveling != null || travel == null || !travel.Available)
                return;
            CloseScreens();
            travelScreen = screens.Open(new BonfireTravelViewModel(travel, Travel, OpenUpgrades));
        }

        /// <summary>
        /// Перенестись к зажжённому костру <paramref name="bonfireId"/>: меню закрывается, платформа по
        /// <see cref="BonfireTravelRequested"/> закрывает экран шторкой, переносит игрока и публикует
        /// <see cref="BonfireTravelArrived"/>. Отдыха у нового костра нет: враги не возрождаются, время не идёт.
        /// </summary>
        public bool Travel(string bonfireId)
        {
            if (Traveling != null || travel == null || !travel.CanTravelTo(bonfireId))
                return false;
            Traveling = bonfireId;
            CloseScreens();
            events.Publish(new BonfireTravelRequested(session.LastBonfire, bonfireId));
            return true;
        }

        private void OnArrived(BonfireTravelArrived e)
        {
            if (Traveling == null || e.BonfireId != Traveling)
                return;
            // Новый костёр — точка возрождения (сохранение — в Exit).
            session.LastBonfire = e.BonfireId;
            session.LitBonfires.Add(e.BonfireId);
            fsm.SetState<PlayState>();
        }

        private void CloseScreens()
        {
            if (screen != null)
                screens.Close(screen);
            screen = null;
            if (travelScreen != null)
                screens.Close(travelScreen);
            travelScreen = null;
        }

        public override void Exit()
        {
            arrivedSubscription?.Dispose();
            arrivedSubscription = null;
            Traveling = null;
            // Покупки апгрейдов у костра, новый костёр после путешествия.
            saves?.SaveNow();
            CloseScreens();
        }
    }

    /// <summary>Открыт экран инвентаря. Мир не на паузе, но персонаж не управляется.</summary>
    public sealed class InventoryState : State
    {
        private readonly GameSession session;
        private readonly StateMachine fsm;
        private readonly IEventBus events;
        private readonly ScreenStack screens;
        private InventoryScreenViewModel screen;
        private IDisposable subscription;

        public InventoryState(GameSession session, StateMachine fsm, IEventBus events, ScreenStack screens)
        {
            this.session = session;
            this.fsm = fsm;
            this.events = events;
            this.screens = screens;
            AllowTransitionsTo(typeof(PlayState));
        }

        public InventoryScreenViewModel Screen => screen;

        public override void Enter()
        {
            screen = screens.Open(new InventoryScreenViewModel(session.Inventory, () => fsm.SetState<PlayState>(), session.Upgrades));
            subscription = events.Subscribe<InventoryToggleRequested>(() => fsm.SetState<PlayState>());
        }

        public override void Exit()
        {
            subscription?.Dispose();
            subscription = null;
            if (screen != null)
                screens.Close(screen);
            screen = null;
        }
    }
}
