using System;
using System.Collections.Generic;
using ColorsAction.Inventory;
using ColorsAction.Save;
using ColorsAction.Settings;
using ColorsAction.States;
using ColorsAction.UI;
using ColorsAction.WorldTime;
using GameCore;
using GameCore.Config;
using GameCore.Hosting;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Сохранение: файл с копией, снимок сессии и его применение, отдельные карты, автосейв, меню.</summary>
    public class SaveTests
    {
        private sealed class MemoryFiles : ISaveFileSystem
        {
            public readonly Dictionary<string, string> Files = new Dictionary<string, string>();
            public int Flushes;

            public bool Exists(string name) => Files.ContainsKey(name);
            public string Read(string name) => Files.TryGetValue(name, out var t) ? t : null;
            public void Write(string name, string text) => Files[name] = text;

            public void Copy(string from, string to)
            {
                if (!Files.TryGetValue(from, out var text))
                    throw new InvalidOperationException("no " + from);
                Files[to] = text;
            }

            public void Delete(string name) => Files.Remove(name);
            public void Flush() => Flushes++;
        }

        private sealed class Json : ISaveSerializer
        {
            private readonly NewtonsoftConfigSerializer inner = new NewtonsoftConfigSerializer();
            public string Serialize(object value) => inner.Serialize(value);
            public object Deserialize(string text, Type type) => inner.Deserialize(text, type);
        }

        private sealed class Platform : IGamePlatform
        {
            public int Restarts;
            public bool HasSave => false;
            public GameSettings LoadSettings() => new GameSettings();
            public void SaveSettings(GameSettings settings) { }
            public void ApplySettings(GameSettings settings, bool display) { }
            public IReadOnlyList<ScreenResolution> Resolutions { get; } = new List<ScreenResolution> { new ScreenResolution(1920, 1080) };
            public ScreenResolution NativeResolution => new ScreenResolution(1920, 1080);
            public void Quit() { }
            public void RestartNewGame() => Restarts++;
            public int MenuReturns;
            public void ReturnToMainMenu() => MenuReturns++;
        }

        private static GameHost Host(MemoryFiles files, LaunchOptions launch = null, IGamePlatform platform = null)
        {
            var host = new GameHost(new ConsoleLogger(),
                new ConfigInstaller(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer()),
                new ColorsActionInstaller(),
                new ActionInstaller(c =>
                {
                    c.RegisterInstance<ISaveFileSystem>(files).RegisterInstance<ISaveSerializer>(new Json());
                    if (launch != null)
                        c.RegisterInstance(launch);
                    if (platform != null)
                        c.RegisterInstance(platform);
                }));
            host.Start<BootState>();
            return host;
        }

        private static GameSession Session(GameHost host) => host.Container.Resolve<GameSession>();
        private static SaveService Saves(GameHost host) => host.Container.Resolve<SaveService>();

        [Test]
        public void SaveFile_WritesBackupAndFallsBackWhenMainIsBroken()
        {
            var files = new MemoryFiles();
            var file = new SaveFile(files, new Json());
            Assert.That(file.Read(out _), Is.EqualTo(SaveReadResult.None));
            Assert.That(file.Write(new SaveData { Experience = 1 }), Is.True);
            Assert.That(file.Write(new SaveData { Experience = 2 }), Is.True);
            Assert.That(files.Exists(SaveFile.TempName), Is.False, "the temporary file is removed after the write");
            Assert.That(files.Flushes, Is.EqualTo(2), "every write is flushed (IndexedDB in the web build)");

            Assert.That(file.Read(out var data), Is.EqualTo(SaveReadResult.Loaded));
            Assert.That(data.Experience, Is.EqualTo(2));

            files.Files[SaveFile.FileName] = "{ broken";
            Assert.That(file.Read(out data), Is.EqualTo(SaveReadResult.LoadedBackup));
            Assert.That(data.Experience, Is.EqualTo(1), "the previous write is kept as the backup");

            files.Files[SaveFile.BackupName] = "";
            Assert.That(file.Read(out data), Is.EqualTo(SaveReadResult.Corrupt));
            Assert.That(data, Is.Null);
        }

        [Test]
        public void SaveFile_InterruptedWrite_ReadsTheTemporaryFile()
        {
            var files = new MemoryFiles();
            var file = new SaveFile(files, new Json());
            file.Write(new SaveData { Experience = 1 });
            // Запись оборвалась: временный файл дописан, основной ещё нет (или пропал).
            files.Files[SaveFile.TempName] = new Json().Serialize(new SaveData { Experience = 5 });
            files.Delete(SaveFile.FileName);
            Assert.That(file.Read(out var data), Is.EqualTo(SaveReadResult.LoadedBackup));
            Assert.That(data.Experience, Is.EqualTo(5));
        }

        [Test]
        public void SaveFile_NewerVersion_IsNotReadNorOverwritten()
        {
            var files = new MemoryFiles();
            files.Files[SaveFile.FileName] = new Json().Serialize(new SaveData { Version = SaveData.CurrentVersion + 1, Experience = 9 });
            var host = Host(files);
            var saves = Saves(host);
            Assert.That(saves.LastRead, Is.EqualTo(SaveReadResult.TooNew));
            Assert.That(saves.Loaded, Is.False);
            Assert.That(saves.SaveNow(), Is.False, "a save from a newer game is never overwritten");
            Assert.That(files.Files[SaveFile.FileName], Does.Contain("\"Experience\": 9"));
        }

        [Test]
        public void WholeState_SurvivesARestart()
        {
            var files = new MemoryFiles();
            var host = Host(files);
            var session = Session(host);
            Assert.That(Saves(host).Loaded, Is.False, "no save yet");

            Assert.That(session.PickUp("sword"), Is.True);
            Assert.That(session.PickUp("shotgun"), Is.True);
            session.Inventory.SetActive("shotgun");
            Assert.That(session.PickUp("flask"), Is.True);
            var flask = session.Inventory.Get(SlotRef.Quick(0));
            Assert.That(flask?.Id, Is.EqualTo("flask"));
            flask.Charges = 1;
            Assert.That(session.GiveResources("metal", 7), Is.True);
            Assert.That(session.PickUpKey("door_a"), Is.True);
            session.Experience.Value = 345;
            session.Upgrades.Set("sword", 2);
            session.OpenedShortcuts.Add("sc_1");
            session.OpenedKeyDoors.Add("kd_1");
            session.OpenedBridges.Add("br_1");
            session.BrokenCrates.Add("cr_1");
            session.OpenedChests.Add("ch_1");
            session.RevealedZones.Add("zone_1");
            session.CompletedHints.Add("hint_1");
            session.PickedItems.Add("ped_1");
            session.DroppedKeys.Add("door_a");
            session.DroppedKeys.Add("door_b");
            session.GroundKeys["door_b"] = new GroundSpot(3.5f, 2f, -4.5f, 90f);
            session.LastBonfire = "bf_2";
            host.Container.Resolve<WorldClock>().Restore(21.5f, 3);
            Assert.That(Saves(host).SaveNow(), Is.True);

            var again = Host(files);
            var loaded = Session(again);
            Assert.That(Saves(again).Loaded, Is.True);
            var inv = loaded.Inventory;
            Assert.That(inv.Weapons.Count, Is.EqualTo(2));
            Assert.That(inv.Weapons[0].Id, Is.EqualTo("sword"), "wheel order is kept");
            Assert.That(inv.Active?.Id, Is.EqualTo("shotgun"));
            Assert.That(inv.Previous?.Id, Is.EqualTo("sword"), "the previous weapon (quick swap) is kept");
            Assert.That(inv.Get(SlotRef.Quick(0))?.Id, Is.EqualTo("flask"), "the flask stays in quick slot 1");
            Assert.That(inv.Get(SlotRef.Quick(0)).Charges, Is.EqualTo(inv.Get(SlotRef.Quick(0)).MaxCharges), "waking at the bonfire refills flasks");
            Assert.That(inv.CountOf("metal"), Is.EqualTo(7));
            Assert.That(loaded.HasKey("door_a"), Is.True, "keys keep their door");
            Assert.That(loaded.Experience.Value, Is.EqualTo(345));
            Assert.That(loaded.Upgrades.Level("sword"), Is.EqualTo(2));
            Assert.That(loaded.OpenedShortcuts, Does.Contain("sc_1"));
            Assert.That(loaded.OpenedKeyDoors, Does.Contain("kd_1"));
            Assert.That(loaded.OpenedBridges, Does.Contain("br_1"));
            Assert.That(loaded.BrokenCrates, Does.Contain("cr_1"));
            Assert.That(loaded.OpenedChests, Does.Contain("ch_1"));
            Assert.That(loaded.RevealedZones, Does.Contain("zone_1"));
            Assert.That(loaded.CompletedHints, Does.Contain("hint_1"));
            Assert.That(loaded.PickedItems, Does.Contain("ped_1"));
            Assert.That(loaded.DroppedKeys, Is.EquivalentTo(new[] { "door_a", "door_b" }));
            Assert.That(loaded.GroundKeys.Keys, Is.EquivalentTo(new[] { "door_b" }), "only the key still lying on the ground");
            Assert.That(loaded.GroundKeys["door_b"].X, Is.EqualTo(3.5f));
            Assert.That(loaded.LastBonfire, Is.EqualTo("bf_2"));
            var clock = again.Container.Resolve<WorldClock>();
            Assert.That(clock.Hour, Is.EqualTo(clock.Config.StartHour).Within(0.01f), "часы выключены: час из сохранения не берётся");
            Assert.That(clock.Day, Is.EqualTo(3));
            Assert.That(loaded.Vitals.Health.Current.Value, Is.EqualTo(loaded.Vitals.Health.Max));
        }

        [Test]
        public void SaveOverridesLaunchOptionWeapons()
        {
            var files = new MemoryFiles();
            var host = Host(files);
            Session(host).PickUp("sword");
            Saves(host).SaveNow();

            var launch = new LaunchOptions { Enabled = true, Weapons = { new StartWeapon { Item = "shotgun", Upgrade = 3 } } };
            var again = Host(files, launch);
            var inv = Session(again).Inventory;
            Assert.That(inv.Weapons.Count, Is.EqualTo(1));
            Assert.That(inv.Weapons[0].Id, Is.EqualTo("sword"));
            Assert.That(Session(again).Upgrades.Level("shotgun"), Is.Zero);
        }

        [Test]
        public void EachMapKeepsItsOwnWorld_SharedInventory()
        {
            var files = new MemoryFiles();
            var a = new LaunchOptions { Enabled = true, Level = "Levels/Test" };
            var b = new LaunchOptions { Enabled = true, Level = "VoxelLevels/BridgeTest" };
            var host = Host(files, a);
            Session(host).OpenedShortcuts.Add("on_a");
            Session(host).LastBonfire = "bf_a";
            Session(host).PickUp("sword");
            Saves(host).SaveNow();

            var onB = Host(files, b);
            Assert.That(Session(onB).OpenedShortcuts, Is.Empty, "another map starts untouched");
            Assert.That(Session(onB).LastBonfire, Is.Null);
            Assert.That(Session(onB).Inventory.HasWeapon("sword"), Is.True, "the inventory is shared by the whole world");
            Session(onB).OpenedBridges.Add("on_b");
            Saves(onB).SaveNow();

            var backOnA = Host(files, a);
            Assert.That(Session(backOnA).OpenedShortcuts, Does.Contain("on_a"), "saving on map B kept map A");
            Assert.That(Session(backOnA).OpenedBridges, Is.Empty);
            Assert.That(Session(backOnA).LastBonfire, Is.EqualTo("bf_a"));
        }

        [Test]
        public void Autosave_AfterChange_WithDelay_OnlyInGame()
        {
            var files = new MemoryFiles();
            var host = Host(files);
            var saves = Saves(host);
            Assert.That(host.States.Current, Is.TypeOf<PlayState>());
            host.Tick(0.1f);
            Assert.That(saves.Writes, Is.Zero, "nothing changed — nothing written");

            Session(host).OpenedChests.Add("chest");
            host.Tick(0.1f);
            Assert.That(saves.Pending, Is.True);
            Assert.That(saves.Writes, Is.Zero, "waits for the delay");
            for (var i = 0; i < 12; i++)
                host.Tick(0.1f);
            Assert.That(saves.Writes, Is.EqualTo(1));
            Assert.That(files.Exists(SaveFile.FileName), Is.True);

            for (var i = 0; i < 20; i++)
                host.Tick(0.1f);
            Assert.That(saves.Writes, Is.EqualTo(1), "one change — one write");

            Session(host).Experience.Value += 10;
            for (var i = 0; i < 15; i++)
                host.Tick(0.1f);
            Assert.That(saves.Writes, Is.EqualTo(2), "experience is saved too");
        }

        [Test]
        public void SkipMainMenu_DisablesSaves()
        {
            var files = new MemoryFiles();
            files.Files[SaveFile.FileName] = new Json().Serialize(new SaveData { Experience = 77 });
            var host = Host(files, new LaunchOptions { SkipMainMenu = true });
            Assert.That(Saves(host).Enabled, Is.False);
            Assert.That(Session(host).Experience.Value, Is.Zero, "autotests never read the player's save");
            Session(host).OpenedChests.Add("chest");
            for (var i = 0; i < 30; i++)
                host.Tick(0.1f);
            Assert.That(Saves(host).SaveNow(), Is.False);
            Assert.That(files.Files[SaveFile.FileName], Does.Contain("77"), "and never write it");
        }

        [Test]
        public void Pause_ExitToMenu_SavesAndContinueLoadsAtTheLastBonfire()
        {
            var files = new MemoryFiles();
            var platform = new Platform();
            var host = Host(files, platform: platform);
            ((MainMenuState)host.States.Current).Screen.Confirm();
            Session(host).LastBonfire = "bonfire_1";
            Session(host).OpenedChests.Add("chest_exit");
            host.Events.Publish(new PauseRequested());
            var pause = (PauseState)host.States.Current;
            files.Files.Remove(SaveFile.FileName);
            pause.ExitToMenu();
            Assert.That(platform.MenuReturns, Is.EqualTo(1));
            Assert.That(files.Exists(SaveFile.FileName), Is.True, "the save is written before the world reloads");

            // Перезапуск мира: снова главное меню, «Продолжить» — с того же сохранения.
            var again = Host(files, platform: platform);
            var menu = (MainMenuState)again.States.Current;
            Assert.That(menu.Screen.Items[0], Is.EqualTo(MainMenuItem.Continue));
            Assert.That(Session(again).LastBonfire, Is.EqualTo("bonfire_1"));
            Assert.That(Session(again).OpenedChests, Does.Contain("chest_exit"));
        }

        [Test]
        public void Menu_ContinueOrNewGame()
        {
            var files = new MemoryFiles();
            var platform = new Platform();
            var host = Host(files, platform: platform);
            Assert.That(host.States.Current, Is.TypeOf<MainMenuState>());
            var menu = (MainMenuState)host.States.Current;
            Assert.That(menu.Screen.Items, Is.EqualTo(new[] { MainMenuItem.NewGame, MainMenuItem.Settings, MainMenuItem.Quit }));
            menu.Screen.Confirm();
            Assert.That(host.States.Current, Is.TypeOf<PlayState>());
            Assert.That(files.Exists(SaveFile.FileName), Is.True, "a new game is saved at once");
            Assert.That(platform.Restarts, Is.Zero);

            var again = Host(files, platform: platform);
            menu = (MainMenuState)again.States.Current;
            Assert.That(menu.Screen.Items[0], Is.EqualTo(MainMenuItem.Continue));
            Assert.That(menu.Screen.Items[1], Is.EqualTo(MainMenuItem.NewGame));
            menu.NewGame();
            Assert.That(files.Exists(SaveFile.FileName), Is.False, "new game over a save erases it");
            Assert.That(platform.Restarts, Is.EqualTo(1), "and restarts the world");
        }
    }
}
