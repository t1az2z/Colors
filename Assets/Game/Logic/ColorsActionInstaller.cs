using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Localization;
using ColorsAction.Progression;
using ColorsAction.Save;
using ColorsAction.Settings;
using ColorsAction.States;
using ColorsAction.WorldTime;
using GameCore;
using GameCore.Config;
using GameCore.DI;
using GameCore.Events;
using GameCore.Fsm;
using GameCore.Hosting;
using GameCore.Ticking;
using GameCore.UI;

using ColorsAction.Level;

namespace ColorsAction
{
    /// <summary>
    /// Сервисы и состояния игры поверх ядра. Платформа (Unity) регистрирует логгер, источник конфигов и сериализатор.
    /// Регистрация фабриками, без рефлексии: безопасно для IL2CPP.
    /// </summary>
    public sealed class ColorsActionInstaller : IInstaller
    {
        public void Install(Container container)
        {
            container
                .Register(r => new ItemDatabase(r.Resolve<ConfigService>()))
                .Register(r => Strings.Load(r.Resolve<ConfigService>(), Strings.DefaultLanguage))
                .Register(r => new DamageRules(r.Resolve<ConfigService>().Load<CombatConfig>(ConfigKeys.Combat)))
                .Register(r =>
                {
                    var session = new GameSession(r.Resolve<ConfigService>(), r.Resolve<ItemDatabase>(), r.Resolve<IEventBus>());
                    r.Resolve<TickScheduler>().Add(session.Stamina);
                    r.Resolve<TickScheduler>().Add(session.Vitals);
                    r.Resolve<TickScheduler>().Add(session.PlayerStatus);
                    // Стартовое оружие и опыт из окна «Параметры запуска» (платформа регистрирует LaunchOptions сама).
                    if (r.TryResolve<LaunchOptions>(out var launch))
                        launch.Apply(session);
                    return session;
                })
                .Register(r =>
                {
                    var director = new CombatDirector(r.Resolve<ConfigService>().Load<CombatConfig>(ConfigKeys.Combat));
                    r.Resolve<TickScheduler>().Add(director);
                    return director;
                })
                // Главное меню — если платформа зарегистрировала IGamePlatform (Unity); без неё (тесты) — сразу в игру.
                .Register(r => new LevelLoading())
                .Register(r => new BootState(r.Resolve<ConfigService>(), r.Resolve<StateMachine>(),
                    r.TryResolve<LaunchOptions>(out var launch) ? launch : LaunchOptions.None,
                    r.TryResolve<IGamePlatform>(out _), r.Resolve<SaveService>(), r.Resolve<LevelLoading>()))
                .Register(r => new MainMenuState(r.Resolve<GameSession>(), r.Resolve<StateMachine>(), r.Resolve<ScreenStack>(),
                    r.Resolve<IGamePlatform>(), r.Resolve<Strings>(), r.Resolve<SaveService>()))
                .Register(r => new PauseState(r.Resolve<StateMachine>(), r.Resolve<ScreenStack>(), r.Resolve<IGamePlatform>(), r.Resolve<Strings>(),
                    r.Resolve<SaveService>()))
                .Register(r => new PlayState(r.Resolve<GameSession>(), r.Resolve<StateMachine>(), r.Resolve<IEventBus>()))
                .Register(r => new InventoryState(r.Resolve<GameSession>(), r.Resolve<StateMachine>(),
                    r.Resolve<IEventBus>(), r.Resolve<ScreenStack>()))
                .Register(r =>
                {
                    var session = r.Resolve<GameSession>();
                    var items = r.Resolve<ItemDatabase>();
                    return new WeaponUpgradeShop(session.Upgrades, session.Experience,
                        r.Resolve<ConfigService>().LoadTable<WeaponUpgradeConfig>(ConfigKeys.Upgrades), session.Inventory,
                        id => items.Exists(id) ? items.Get(id).Name ?? id : id);
                })
                .Register(r => r.Resolve<ConfigService>().Load<DayNightConfig>(DayNightConfig.Key))
                // Время суток: одно на весь мир, идёт в игре, инвентаре и у костра; в главном меню и паузе стоит.
                .Register(r =>
                {
                    var fsm = r.Resolve<StateMachine>();
                    var clock = new WorldClock(r.Resolve<DayNightConfig>(),
                        () => fsm.Current is PlayState || fsm.Current is InventoryState || fsm.Current is BonfireState);
                    r.Resolve<TickScheduler>().Add(clock);
                    return clock;
                })
                // Сохранение: файлы даёт платформа (ISaveFileSystem + ISaveSerializer). Без них или с «Без главного меню»
                // (автопрогоны, быстрые запуски) сервис выключен — сохранение игрока не читается и не пишется.
                .Register(r =>
                {
                    var launch = r.TryResolve<LaunchOptions>(out var l) ? l : LaunchOptions.None;
                    var level = launch.LevelKey(r.Resolve<ConfigService>().Load<GameConfig>(ConfigKeys.Game));
                    SaveFile file = null;
                    if (!launch.SkipMainMenu && r.TryResolve<ISaveFileSystem>(out var files) && r.TryResolve<ISaveSerializer>(out var serializer))
                        file = new SaveFile(files, serializer);
                    var fsm = r.Resolve<StateMachine>();
                    var saves = new SaveService(file, r.Resolve<GameSession>(), r.Resolve<WorldClock>(), r.Resolve<ItemDatabase>(), level,
                        () => fsm.Current is PlayState || fsm.Current is InventoryState || fsm.Current is BonfireState,
                        r.TryResolve<ILogger>(out var logger) ? logger : null);
                    // Мир из регионов: состояние карты в сохранении — по регионам (WorldSave).
                    if (WorldManifest.IsWorldKey(level) && r.Resolve<ConfigService>().Exists(level))
                        saves.Regions = r.Resolve<ConfigService>().Load<WorldManifest>(level).Regions;
                    r.Resolve<TickScheduler>().Add(saves);
                    return saves;
                })
                // Сцены, которые логика пережидает (отлёт камеры на раскрытие зоны: меню костра — после него).
                .Register(_ => new CinematicGate())
                // Путешествие между кострами: костры карты записывает уровень (Bonfire), имена — Configs/World/Names.json.
                .Register(_ => new BonfireDirectory())
                .Register(r =>
                {
                    var configs = r.Resolve<ConfigService>();
                    var travel = configs.TryLoad<TravelConfig>(TravelConfig.Key, out var config) ? config : new TravelConfig();
                    var names = configs.TryLoad<WorldNames>(WorldNames.Key, out var n) ? n : null;
                    return new BonfireTravel(r.Resolve<GameSession>(), r.Resolve<BonfireDirectory>(), travel, names);
                })
                .Register(r => new BonfireState(r.Resolve<GameSession>(), r.Resolve<StateMachine>(),
                    r.Resolve<IEventBus>(), r.Resolve<ScreenStack>(), r.Resolve<WeaponUpgradeShop>(), r.Resolve<WorldClock>(),
                    r.Resolve<SaveService>(), r.Resolve<CinematicGate>(), r.Resolve<BonfireTravel>()));
        }
    }
}
