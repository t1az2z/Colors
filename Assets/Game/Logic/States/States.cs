using System;
using ColorsAction.Configs;
using ColorsAction.WorldTime;
using ColorsAction.Localization;
using ColorsAction.Progression;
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
    public sealed class BootState : State
    {
        private readonly ConfigService configs;
        private readonly StateMachine fsm;
        private readonly LaunchOptions launch;
        private readonly bool mainMenu;

        public BootState(ConfigService configs, StateMachine fsm, LaunchOptions launch = null, bool mainMenu = false)
        {
            this.configs = configs;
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
            else
                configs.Load<LevelConfig>(level);
            if (mainMenu)
                fsm.SetState<MainMenuState>();
            else
                fsm.SetState<PlayState>();
        }
    }

    /// <summary>
    /// Главное меню поверх мира: персонаж сидит на точке спавна (позже — у костра из сохранения), камера рядом с ним
    /// (это делает платформа, глядя на текущее состояние). Управления нет. «Начать игру»/«Продолжить» — <see cref="PlayState"/>.
    /// </summary>
    public sealed class MainMenuState : State
    {
        private readonly GameSession session;
        private readonly StateMachine fsm;
        private readonly ScreenStack screens;
        private readonly IGamePlatform platform;
        private readonly Strings strings;
        private MainMenuScreenViewModel screen;

        public MainMenuState(GameSession session, StateMachine fsm, ScreenStack screens, IGamePlatform platform, Strings strings)
        {
            this.session = session;
            this.fsm = fsm;
            this.screens = screens;
            this.platform = platform;
            this.strings = strings;
            AllowTransitionsTo(typeof(PlayState));
        }

        public MainMenuScreenViewModel Screen => screen;

        public override void Enter()
        {
            session.PlayerControl.Value = false;
            screen = screens.Open(new MainMenuScreenViewModel(platform, strings, StartGame));
        }

        /// <summary>Начать игру (кнопка меню; автотесты зовут напрямую, чтобы пропустить меню).</summary>
        public void StartGame()
        {
            if (fsm.Current == this)
                fsm.SetState<PlayState>();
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
        private MainMenuScreenViewModel screen;

        public PauseState(StateMachine fsm, ScreenStack screens, IGamePlatform platform, Strings strings)
        {
            this.fsm = fsm;
            this.screens = screens;
            this.platform = platform;
            this.strings = strings;
            AllowTransitionsTo(typeof(PlayState));
        }

        public MainMenuScreenViewModel Screen => screen;

        public override void Enter()
        {
            screen = screens.Open(new MainMenuScreenViewModel(platform, strings, Resume, pause: true));
        }

        public void Resume()
        {
            if (fsm.Current == this)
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
        private BonfireScreenViewModel screen;

        public BonfireState(GameSession session, StateMachine fsm, IEventBus events, ScreenStack screens, WeaponUpgradeShop shop,
            WorldClock clock = null)
        {
            this.session = session;
            this.fsm = fsm;
            this.events = events;
            this.screens = screens;
            this.shop = shop;
            this.clock = clock;
            AllowTransitionsTo(typeof(PlayState));
        }

        public BonfireScreenViewModel Screen => screen;

        /// <summary>Сел у костра, время проматывается (<see cref="DayNightConfig.BonfireSkipHours"/>) — меню ещё не открыто.</summary>
        public bool Resting => screen == null && clock != null && clock.IsSkipping;

        public override void Enter()
        {
            session.Vitals.Revive();
            session.Stamina.Restore();
            session.RefillConsumables();
            events.Publish(new BonfireRested(session.LastBonfire));
            // Сначала промотка времени (небо и свет быстро меняются), меню — когда она закончится (Tick).
            if (clock != null)
                clock.BeginSkip(clock.Config.BonfireSkipHours, clock.Config.BonfireSkipSeconds);
            OpenMenuWhenRested();
        }

        public void Tick(float deltaTime) => OpenMenuWhenRested();

        private void OpenMenuWhenRested()
        {
            if (screen != null || (clock != null && clock.IsSkipping))
                return;
            screen = screens.Open(new BonfireScreenViewModel(shop, session.Inventory, () => fsm.SetState<PlayState>()));
        }

        public override void Exit()
        {
            if (screen != null)
                screens.Close(screen);
            screen = null;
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
