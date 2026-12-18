using System.Collections.Generic;
using System.IO;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Progression;
using ColorsAction.Save;
using ColorsAction.States;
using ColorsAction.UI;
using GameCore;
using GameCore.Config;
using GameCore.Hosting;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Путешествие между кострами: зажжённые костры, вкладка меню, перенос, сохранение.</summary>
    public class BonfireTravelTests
    {
        private static string ConfigsRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Assets", "StreamingAssets", "Configs")))
                dir = dir.Parent;
            Assert.That(dir, Is.Not.Null);
            return Path.Combine(dir!.FullName, "Assets", "StreamingAssets", "Configs");
        }

        private static GameHost CreateHost() =>
            new GameHost(new ConsoleLogger(),
                new ConfigInstaller(new FileConfigSource(ConfigsRoot()), new NewtonsoftConfigSerializer()),
                new ColorsActionInstaller());

        private static GameHost Start(params string[] bonfires)
        {
            var host = CreateHost();
            host.Start<BootState>();
            var directory = host.Container.Resolve<BonfireDirectory>();
            foreach (var id in bonfires)
                directory.Register(id);
            return host;
        }

        private static void Rest(GameHost host, string bonfireId)
        {
            host.Events.Publish(new BonfireRestRequested(bonfireId));
            for (var i = 0; i < 2000 && !host.Screens.IsOpen<BonfireScreenViewModel>(); i++)
                host.Tick(0.05f);
            Assert.That(host.Screens.IsOpen<BonfireScreenViewModel>(), Is.True, "bonfire menu opened");
        }

        private static void Leave(GameHost host) => host.Screens.Find<BonfireScreenViewModel>().Cancel();

        [Test]
        public void TravelConfig_Loads()
        {
            using var host = CreateHost();
            var travel = host.Container.Resolve<BonfireTravel>();
            Assert.That(travel.Config.Enabled, Is.True);
            Assert.That(travel.Config.UnlockColor, Is.Empty, "открыто сразу, пока цвет не выбран (В5)");
            Assert.That(travel.Config.DebugAllLit, Is.False, "отладка выключена в репозитории");
        }

        [Test]
        public void Rest_LightsBonfire_TabAppearsWithSecondLitBonfire()
        {
            using var host = Start("bonfire_1", "bonfire_2", "bonfire_3");
            var session = host.Container.Resolve<GameSession>();

            Rest(host, "bonfire_1");
            Assert.That(session.LitBonfires, Is.EquivalentTo(new[] { "bonfire_1" }));
            Assert.That(host.Screens.Find<BonfireScreenViewModel>().CanTravel, Is.False, "некуда: зажжён только этот");
            Leave(host);

            Rest(host, "bonfire_2");
            Assert.That(session.LitBonfires, Is.EquivalentTo(new[] { "bonfire_1", "bonfire_2" }));
            var menu = host.Screens.Find<BonfireScreenViewModel>();
            Assert.That(menu.CanTravel, Is.True);

            menu.OpenTravel();
            var tab = host.Screens.Find<BonfireTravelViewModel>();
            Assert.That(tab, Is.Not.Null);
            Assert.That(host.Screens.IsOpen<BonfireScreenViewModel>(), Is.False, "вкладки сменяют друг друга");
            Assert.That(tab.Destinations.Select(d => d.Id), Is.EqualTo(new[] { "bonfire_1", "bonfire_2" }), "незажжённого костра нет");
            Assert.That(tab.Destinations.Select(d => d.Name), Is.EqualTo(new[] { "Костёр 1", "Костёр 2" }));
            Assert.That(tab.Selected?.Id, Is.EqualTo("bonfire_2"), "курсор на текущем костре");
            Assert.That(tab.Confirm(), Is.False, "к текущему костру не переносит");
            Assert.That(tab.Message.Value, Is.Not.Empty);

            tab.Cancel();
            Assert.That(host.Screens.IsOpen<BonfireScreenViewModel>(), Is.True, "назад — к улучшениям");
            Assert.That(host.States.Current, Is.InstanceOf<BonfireState>());
        }

        [Test]
        public void Travel_MovesSpawnToTarget_WithoutRestingThere()
        {
            using var host = Start("bonfire_1", "bonfire_2");
            var session = host.Container.Resolve<GameSession>();
            Rest(host, "bonfire_1");
            Leave(host);
            Rest(host, "bonfire_2");

            var rested = new List<string>();
            host.Events.Subscribe<BonfireRested>(e => rested.Add(e.BonfireId));
            BonfireTravelRequested? requested = null;
            host.Events.Subscribe<BonfireTravelRequested>(e => requested = e);

            host.Screens.Find<BonfireScreenViewModel>().OpenTravel();
            var tab = host.Screens.Find<BonfireTravelViewModel>();
            tab.Navigate(-1);
            Assert.That(tab.Selected?.Id, Is.EqualTo("bonfire_1"));
            Assert.That(tab.Confirm(), Is.True);

            Assert.That(requested?.From, Is.EqualTo("bonfire_2"));
            Assert.That(requested?.To, Is.EqualTo("bonfire_1"));
            var state = (BonfireState)host.States.Current;
            Assert.That(state.Traveling, Is.EqualTo("bonfire_1"));
            Assert.That(host.Screens.Screens, Is.Empty, "меню закрыто на время переноса");
            Assert.That(session.PlayerControl.Value, Is.False, "под шторкой не управляем");
            for (var i = 0; i < 10; i++)
                host.Tick(0.05f);
            Assert.That(host.Screens.Screens, Is.Empty, "меню не открывается снова, пока идёт перенос");

            host.Events.Publish(new BonfireTravelArrived("bonfire_1"));
            Assert.That(host.States.Current, Is.InstanceOf<PlayState>());
            Assert.That(session.LastBonfire, Is.EqualTo("bonfire_1"), "новый костёр — точка возрождения");
            Assert.That(session.PlayerControl.Value, Is.True);
            Assert.That(rested, Is.Empty, "отдыха у нового костра нет: враги не возрождаются");
        }

        [Test]
        public void Travel_RefusesUnlitOrUnknownBonfire()
        {
            using var host = Start("bonfire_1", "bonfire_2", "bonfire_3");
            Rest(host, "bonfire_1");
            Leave(host);
            Rest(host, "bonfire_2");
            var state = (BonfireState)host.States.Current;
            Assert.That(state.Travel("bonfire_3"), Is.False, "не зажжён");
            Assert.That(state.Travel("nowhere"), Is.False, "нет на карте");
            Assert.That(state.Travel("bonfire_2"), Is.False, "уже здесь");
            Assert.That(state.Traveling, Is.Null);
            Assert.That(state.Travel("bonfire_1"), Is.True);
        }

        [Test]
        public void UnlockColor_RequiresWeaponOfThatColor()
        {
            using var host = Start("a", "b");
            var session = host.Container.Resolve<GameSession>();
            session.LitBonfires.Add("a");
            session.LitBonfires.Add("b");
            session.LastBonfire = "a";
            var travel = new BonfireTravel(session, host.Container.Resolve<BonfireDirectory>(), new TravelConfig { UnlockColor = "nocolor" });
            Assert.That(travel.Unlocked, Is.False);
            Assert.That(travel.Available, Is.False);
            Assert.That(travel.CanTravelTo("b"), Is.False);

            var open = new BonfireTravel(session, host.Container.Resolve<BonfireDirectory>(), new TravelConfig());
            Assert.That(open.Available, Is.True);
            Assert.That(open.CanTravelTo("b"), Is.True);

            var off = new BonfireTravel(session, host.Container.Resolve<BonfireDirectory>(), new TravelConfig { Enabled = false });
            Assert.That(off.Available, Is.False);
        }

        [Test]
        public void DebugAllLit_ListsEveryBonfire()
        {
            using var host = Start("a", "b", "c");
            var session = host.Container.Resolve<GameSession>();
            session.LastBonfire = "a";
            var travel = new BonfireTravel(session, host.Container.Resolve<BonfireDirectory>(), new TravelConfig { DebugAllLit = true });
            Assert.That(travel.Destinations().Select(d => d.Id), Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(travel.CanTravelTo("c"), Is.True);
        }

        [Test]
        public void Destinations_GroupedByLocation_InNamesOrder()
        {
            using var host = CreateHost();
            var configs = host.Container.Resolve<ConfigService>();
            var names = configs.Load<WorldNames>(WorldNames.Key);
            var session = host.Container.Resolve<GameSession>();
            var directory = new BonfireDirectory();
            // Уровень ставит костры в своём порядке — в списке они по локациям, как в Names.json.
            foreach (var id in new[] { "newcastle/bonfire_1", "hub/bonfire_1", "cemetery/bonfire_2", "cemetery/bonfire_1", "river/bonfire_1" })
            {
                directory.Register(id);
                session.LitBonfires.Add(id);
            }

            session.LastBonfire = "hub/bonfire_1";
            var travel = new BonfireTravel(session, directory, new TravelConfig(), names);
            var list = travel.Destinations();
            Assert.That(list.Select(d => d.Id), Is.EqualTo(new[]
            {
                "hub/bonfire_1", "river/bonfire_1", "newcastle/bonfire_1", "cemetery/bonfire_1", "cemetery/bonfire_2"
            }));
            Assert.That(list[0].IsCurrent, Is.True);
            Assert.That(list[0].RegionName, Is.EqualTo("Хаб"));
            Assert.That(list[3].Name, Is.EqualTo("К11 · Ворота кладбища"));

            var tab = new BonfireTravelViewModel(travel, _ => true, null);
            Assert.That(Enumerable.Range(0, list.Count).Where(tab.StartsRegion), Is.EqualTo(new[] { 0, 1, 2, 3 }), "заголовок над каждой локацией");
        }

        [Test]
        public void Save_KeepsLitBonfires_OldSaveLightsLastBonfire()
        {
            using var host = CreateHost();
            var session = host.Container.Resolve<GameSession>();
            var items = host.Container.Resolve<ColorsAction.Inventory.ItemDatabase>();
            session.LitBonfires.Add("bonfire_1");
            session.LitBonfires.Add("bonfire_2");
            session.LastBonfire = "bonfire_2";
            var data = SaveSnapshot.Capture(session, null, "VoxelLevels/Test");
            Assert.That(data.LevelOf("VoxelLevels/Test", false).Bonfires, Is.EqualTo(new[] { "bonfire_1", "bonfire_2" }));

            session.LitBonfires.Clear();
            SaveSnapshot.Apply(data, session, null, "VoxelLevels/Test", items);
            Assert.That(session.LitBonfires, Is.EquivalentTo(new[] { "bonfire_1", "bonfire_2" }));

            // Сохранение до путешествий: списка нет, но последний костёр зажжён.
            var old = new SaveData();
            old.LevelOf("VoxelLevels/Test", true).LastBonfire = "bonfire_3";
            old.LevelOf("VoxelLevels/Test", false).Bonfires = null;
            SaveSnapshot.Apply(old, session, null, "VoxelLevels/Test", items);
            Assert.That(session.LitBonfires, Is.EquivalentTo(new[] { "bonfire_3" }));
        }

        [Test]
        public void WorldSave_SplitsLitBonfiresByRegion()
        {
            var regions = new List<WorldRegionData>
            {
                new WorldRegionData { Id = "hub", Level = "VoxelLevels/World_Hub" },
                new WorldRegionData { Id = "river", Level = "VoxelLevels/World_River" }
            };
            var data = new SaveData();
            var world = data.LevelOf(WorldManifest.Key, true);
            world.LastBonfire = "river/bonfire_1";
            world.Bonfires = new List<string> { "hub/bonfire_1", "river/bonfire_1" };

            WorldSave.Split(data, WorldManifest.Key, regions);
            Assert.That(data.LevelOf("VoxelLevels/World_Hub", false).Bonfires, Is.EqualTo(new[] { "bonfire_1" }));
            Assert.That(data.LevelOf("VoxelLevels/World_River", false).Bonfires, Is.EqualTo(new[] { "bonfire_1" }));

            var merged = WorldSave.Merge(data, WorldManifest.Key, regions);
            Assert.That(merged.Bonfires, Is.EquivalentTo(new[] { "hub/bonfire_1", "river/bonfire_1" }));
        }
    }
}
