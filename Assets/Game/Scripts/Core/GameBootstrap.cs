using ColorsAction.Configs;
using ColorsAction.Save;
using ColorsAction.Settings;
using ColorsAction.States;
using ColorsAction.UI;
using GameCore.DI;
using GameCore.Hosting;
using GameCore.Newtonsoft;
using GameCore.UI;
using GameCore.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Точка входа сцены. Собирает <see cref="GameHost"/> шаблона: логгер Unity, конфиги из StreamingAssets/Configs,
    /// логика игры (<see cref="ColorsActionInstaller"/>) и сервисы движка (ввод, палитра).
    /// Затем раздаёт зависимости всем <see cref="GameBehaviour"/> сцены и запускает <see cref="BootState"/>.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [RequireComponent(typeof(GameInput))]
    public sealed class GameBootstrap : GameHostBehaviour
    {
        private const string HudResource = "UI/Hud";
        private const string InventoryResource = "UI/InventoryScreen";

        [SerializeField] private Transform uiRoot;
        [Tooltip("Префаб HUD; пусто — Resources/UI/Hud.")]
        [SerializeField] private Hud hudPrefab;
        [Tooltip("Префаб экрана инвентаря; пусто — Resources/UI/InventoryScreen.")]
        [SerializeField] private InventoryView inventoryPrefab;

        private ScreenViewBinder<GameObject> views;
        private GameInput input;
        private readonly GamePlatform platform = new GamePlatform();
        private AudioService audioService;

        protected override GameHost CreateHost()
        {
            input = GetComponent<GameInput>();
            // Настройки игрока (звук, FPS, экран) — до первого кадра, и с главным меню, и без него.
            platform.ApplySettings(platform.LoadSettings(), true);
            // Звук: пул голосов, музыка, лупы (Configs/Audio.json); игровой код зовёт GameAudio.
            audioService = AudioService.Create(transform);
            var launch = LaunchOptionsStore.Load();
            // «Новая игра» перезапускает сцену с теми же параметрами (автопрогон — со своей картой и папкой сохранения).
            platform.Launch = launch;
            return new GameHost(new UnityLogger(),
                new ConfigInstaller(ConfigSource(), new NewtonsoftConfigSerializer()),
                new ColorsActionInstaller(),
                new ActionInstaller(c => c
                    .RegisterInstance(input)
                    .RegisterInstance(this)
                    .RegisterInstance(audioService)
                    .RegisterInstance(launch)
                    // Платформа главного меню: с ней BootState открывает меню (сохранения пока заглушка — «Начать игру»).
                    .RegisterInstance<IGamePlatform>(platform)
                    // Сохранение в persistentDataPath (веб — IndexedDB); сервис сам выключается в автопрогонах (SkipMainMenu).
                    .RegisterInstance<ISaveFileSystem>(new SaveFiles(launch.SaveFolder))
                    .RegisterInstance<ISaveSerializer>(new SaveJson())
                    .Register(r => new Palette(r.Resolve<GameCore.Config.ConfigService>()))
                    .Register(r => new InputGlyphs(input, r.Resolve<ColorsAction.Localization.Strings>()))));
        }

        /// <summary>Конфиги из StreamingAssets: на Android — через UnityWebRequest (файлы внутри APK), иначе — с диска.</summary>
        private static GameCore.Config.IConfigSource ConfigSource()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return new StreamingAssetsWebSource();
#else
            return UnityConfigSources.StreamingAssets();
#endif
        }

        protected override void OnHostCreated(GameHost host)
        {
            // Интерфейс — префабы со своими Canvas (Resources/UI): HUD живёт всю игру, экраны создаются по требованию.
            var parent = uiRoot != null ? uiRoot : transform;
            EnsureEventSystem(parent);
            if (hudPrefab == null)
                hudPrefab = Resources.Load<Hud>(HudResource);
            if (FindAnyObjectByType<Hud>() == null && hudPrefab != null)
                Instantiate(hudPrefab, parent, false).name = "Hud";
            if (FindAnyObjectByType<WeaponWheel>() == null)
                WeaponWheel.Create(parent, host.Container);
            // Белый контур цели фиксации.
            LockOnOutline.Ensure();
            // Счётчик FPS в левом верхнем углу.
            FpsCounter.Ensure();
            // Визуальные варианты на F1/F2/F3 (Configs/VisualPresets.json).
            var visual = host.Container.Resolve<GameCore.Config.ConfigService>();
            VisualPresets.Ensure(visual.Exists(VisualPresetsConfig.Key) ? visual.Load<VisualPresetsConfig>(VisualPresetsConfig.Key) : new VisualPresetsConfig());
            if (inventoryPrefab == null)
                inventoryPrefab = Resources.Load<InventoryView>(InventoryResource);
            // Меню костра: префаб Resources/UI/BonfireMenu, пока его не собрали в редакторе — строится кодом.
            var bonfirePrefab = Resources.Load<BonfireView>(BonfireView.Resource);
            // Главное меню: префаб Resources/UI/MainMenu (ColorsAction/UI/Rebuild Main Menu), мир под ним — MainMenuStage.
            var mainMenuPrefab = Resources.Load<MainMenuView>(MainMenuView.Resource);
            var configs = host.Container.Resolve<GameCore.Config.ConfigService>();
            var menuConfig = configs.Exists(MainMenuConfig.Key) ? configs.Load<MainMenuConfig>(MainMenuConfig.Key) : new MainMenuConfig();
            if (GetComponent<MainMenuStage>() == null)
                gameObject.AddComponent<MainMenuStage>();
            // Время суток → атмосфера; у костра HUD уходит, персонаж садится.
            if (GetComponent<DayNightDriver>() == null)
                gameObject.AddComponent<DayNightDriver>();
            // Отлёт камеры на раскрытие зоны мира: очередь колец раскрытия (Configs/RevealCinematic.json).
            if (GetComponent<RevealDirector>() == null)
                gameObject.AddComponent<RevealDirector>();
            // Путешествие между кострами: шторка и перенос игрока (Configs/Travel.json).
            if (GetComponent<BonfireTravelDirector>() == null)
                gameObject.AddComponent<BonfireTravelDirector>();
            // Вибрация геймпада: события — id звуков (Configs/Rumble.json).
            var rumble = GetComponent<Rumble>();
            if (rumble == null)
                rumble = gameObject.AddComponent<Rumble>();
            rumble.Init(configs.Exists(RumbleConfig.Key) ? configs.Load<RumbleConfig>(RumbleConfig.Key) : new RumbleConfig(), input);
            audioService.Init(host.Container, () => Host?.States.Current);
            views = new ScreenViewBinder<GameObject>(host.Screens, Destroy, host.Logger)
                .Register<MainMenuScreenViewModel>(vm =>
                {
                    var menu = MainMenuView.Create(mainMenuPrefab, parent, vm, host.Container, menuConfig.FadeIn);
                    // Выбор карты в главном меню (не в паузе и не в автопрогонах).
                    if (!vm.IsPause && !LaunchOptionsStore.FromPlaytest && platform.Launch != null)
                        MapPicker.Attach(menu.transform, vm, platform, configs,
                            platform.Launch.LevelKey(configs.Load<GameConfig>(ConfigKeys.Game)));
                    return menu;
                })
                .Register<InventoryScreenViewModel>(vm => InventoryView.Create(inventoryPrefab, parent, vm, host.Container))
                .Register<BonfireScreenViewModel>(vm => BonfireView.Create(bonfirePrefab, parent, vm, host.Container))
                .Register<BonfireTravelViewModel>(vm => BonfireTravelView.Create(parent, vm, host.Container));

            // Экран загрузки: мир строится по кадрам под ним, BootState ждёт конца загрузки (LevelLoading).
            // Автопрогоны (разовые параметры плейтеста) строят уровень сразу, как раньше.
            var loading = host.Container.Resolve<LevelLoading>();
            if (FindAnyObjectByType<LevelBuilder>() != null && (!LaunchOptionsStore.FromPlaytest || LaunchOptionsStore.ForceLoadingScreen))
            {
                loading.Begin();
                LoadingScreen.Show(loading, parent);
            }

            // BootState читает все конфиги и сохранение и переводит игру в меню или PlayState.
            host.Start<BootState>();
            saves = host.Container.Resolve<SaveService>();

            foreach (var behaviour in FindObjectsByType<GameBehaviour>(FindObjectsInactive.Include))
                behaviour.Construct(host.Container);

            // «Новая игра» поверх сохранения перезапустила сцену: сразу в игру (персонаж встаёт, камера отъезжает), шторка уходит.
            if (GamePlatform.ConsumeNewGameStart())
            {
                if (host.States.Current is MainMenuState)
                    GetComponent<MainMenuStage>().StartOnFirstFrame = true;
                ScreenFade.FromBlack(GamePlatform.RestartFade);
            }
            else if (GamePlatform.ConsumeMenuReturn())
            {
                // Пауза → «Выход в главное меню»: мир загружен заново, меню ждёт игрока.
                ScreenFade.FromBlack(GamePlatform.RestartFade);
            }
        }

        private SaveService saves;

        /// <summary>Записать сохранение сейчас, если идёт игра (не главное меню): выход, вкладка или приложение ушли в фон.</summary>
        private void SaveIfPlaying()
        {
            if (saves == null || Host == null || Host.States.Current is MainMenuState || Host.States.Current is BootState)
                return;
            saves.SaveNow();
        }

        private void OnApplicationQuit() => SaveIfPlaying();

        // Телефон и веб: вкладку свернули или переключили — может больше не вернуться.
        private void OnApplicationPause(bool paused)
        {
            if (paused)
                SaveIfPlaying();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                SaveIfPlaying();
        }

        private static void EnsureEventSystem(Transform parent)
        {
            if (FindAnyObjectByType<EventSystem>() != null)
                return;
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            es.transform.SetParent(parent, false);
        }

        /// <summary>Раздать зависимости объекту, созданному во время игры (предметы, манекены уровня).</summary>
        public void Inject(GameObject root)
        {
            foreach (var behaviour in root.GetComponentsInChildren<GameBehaviour>(true))
                behaviour.Construct(Host.Container);
        }

        public IResolver Resolver => Host.Container;

        /// <summary>Если открыто главное меню — сразу начать игру (автопрогоны в Play Mode).</summary>
        public void SkipMainMenu()
        {
            if (Host?.States.Current is MainMenuState menu)
                menu.StartGame();
            var stage = GetComponent<MainMenuStage>();
            if (stage != null)
                stage.EndNow();
        }

        protected override void Update()
        {
            base.Update();
            // I / Select открывает и закрывает инвентарь: состояния FSM сами решают, что делать.
            // Во время сцены подбора предмета и отлёта на раскрытие зоны инвентарь не открывается.
            if (Host != null && input != null && input.Pressed(GameAction.Inventory) && !PickupSequence.Playing && !RevealDirector.Playing)
                Host.Events.Publish(new InventoryToggleRequested());
            // Esc / Start — пауза, только из игры (в меню, инвентаре и у костра Esc закрывает их), не в сцене подбора и не с колесом.
            // В отлёте на раскрытие зоны Esc / Start — пропуск отлёта (RevealDirector), не пауза.
            if (Host != null && input != null && input.Pressed(GameAction.Pause) && Host.States.Current is PlayState
                && !PickupSequence.Playing && !RevealDirector.OwnsPause && !WeaponWheel.IsOpen)
                Host.Events.Publish(new PauseRequested());
        }

        protected override void OnDestroy()
        {
            views?.Dispose();
            base.OnDestroy();
        }
    }

    /// <summary>
    /// MonoBehaviour, которому нужны сервисы игры. <see cref="Construct"/> вызывается один раз до его Start:
    /// для объектов сцены — бутстрапом, для созданных в игре — через <see cref="GameBootstrap.Inject"/>.
    /// Настройку мира делайте в Start, здесь только забирайте зависимости.
    /// </summary>
    public abstract class GameBehaviour : MonoBehaviour
    {
        public bool IsConstructed { get; private set; }

        public void Construct(IResolver resolver)
        {
            if (IsConstructed)
                return;
            IsConstructed = true;
            OnConstruct(resolver);
        }

        protected abstract void OnConstruct(IResolver resolver);
    }
}
