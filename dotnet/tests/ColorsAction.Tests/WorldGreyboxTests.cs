using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Грейбокс мира (Configs/World/World.json + VoxelLevels/World_*.json, генератор Tools/Level/make_world_greybox.py):
    /// мир собирается без предупреждений, у каждого региона свой файл, ключ на арене элиты ведёт к двери хаба, раскладка для
    /// игры строится без пропусков (игра умеет все объекты и точки), объекты стоят на полу. Проходимость по оружию —
    /// Tools/Level/check_world_greybox.py (строгий: код выхода 1 при любом расхождении), его запускает тест ниже.
    /// </summary>
    public class WorldGreyboxTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static WorldBuild Build(ConfigService configs) =>
            WorldLayout.Build(configs.Load<WorldManifest>(WorldManifest.Key), k => configs.Exists(k) ? configs.Load<VoxelLevelData>(k) : null);

        [Test]
        public void World_BuildsWithoutProblems()
        {
            var configs = Configs();
            var manifest = configs.Load<WorldManifest>(WorldManifest.Key);
            Assert.That(manifest.Regions.Select(r => r.Id), Is.EquivalentTo(new[]
                { "hub", "tutor", "river", "oldcastle", "newcastle", "cemetery", "colliseum", "church", "belltower" }));
            Assert.That(manifest.Regions.All(r => r.Level.StartsWith("VoxelLevels/World_")), "регионы лежат прямо в VoxelLevels — их видит веб-редактор");

            var world = Build(configs);
            Assert.That(world.Problems, Is.Empty, string.Join("\n", world.Problems));
            var level = world.Level;
            Assert.That(level.Objects.Count(o => o.Kind == LevelObjectKind.PlayerSpawn), Is.EqualTo(1));
            Assert.That(level.Objects.Count(o => o.Kind == LevelObjectKind.Bonfire), Is.EqualTo(12), "12 костров по карте мира (Docs/WorldPlan.html)");
            // ключ от кладбища — в старом замке, три ключа секретной двери — по одному в тайниках
            var keyHolders = level.Objects.Where(o => o.Key != null).ToList();
            Assert.That(keyHolders.Select(o => o.Key), Is.Unique);
            Assert.That(keyHolders.Count, Is.EqualTo(4));
            foreach (var holder in keyHolders)
            {
                Assert.That(holder.Kind, Is.EqualTo(LevelObjectKind.Item), holder.Id);
                Assert.That(holder.Item, Is.EqualTo("key"), holder.Id);
                Assert.That(level.FindObject(holder.Key).Kind, Is.EqualTo(LevelObjectKind.KeyDoor), holder.Id);
            }

            Assert.That(keyHolders.Single(o => o.Key.StartsWith("cemetery/")).Id, Does.StartWith("oldcastle/"));
            var weapons = level.Objects.Where(o => o.Kind == LevelObjectKind.WeaponPedestal).Select(o => o.Item).ToList();
            Assert.That(weapons, Is.EquivalentTo(new[] { "sword", "shield", "daggers", "shuanggou", "stick", "censer", "shotgun" }));
            var items = configs.LoadTable<ItemConfig>(ConfigKeys.Items);
            foreach (var w in weapons)
                Assert.That(items.TryGet(w, out var item) && item.IsWeapon, $"оружия {w} нет в Items.json");
        }

        [Test]
        public void Caches_RevealWhenTheirKeyIsPicked()
        {
            var level = Build(Configs()).Level;
            // три ключа секретной двери лежат в тайниках; у кладбищенского ключа своей зоны нет
            var cacheKeys = level.Objects.Where(o => o.Kind == LevelObjectKind.Item && o.Item == "key" &&
                                                     !o.Key.StartsWith("cemetery/")).ToList();
            Assert.That(cacheKeys.Count, Is.EqualTo(3));
            foreach (var key in cacheKeys)
            {
                var zones = level.Zones.Where(z => z.Trigger == key.Id).ToList();
                Assert.That(zones.Count, Is.EqualTo(1), $"тайник с ключом {key.Id}: одна зона раскрытия по подбору ключа");
                Assert.That(zones[0].Cells.Contains(new Column(key.Cell.X, key.Cell.Z)), $"зона тайника {key.Id} накрывает сам ключ");
            }
        }

        [Test]
        public void Foliage_HasPaletteForEveryRegion()
        {
            var configs = Configs();
            var foliage = configs.Load<FoliageConfig>(FoliageConfig.Key);
            var manifest = configs.Load<WorldManifest>(WorldManifest.Key);
            foreach (var region in manifest.Regions)
            {
                Assert.That(foliage.Regions.TryGetValue(region.Id, out var palette), $"нет палитры листвы у локации {region.Id}");
                Assert.That(palette.Count, Is.EqualTo(3), region.Id);
            }

            Assert.That(foliage.Regions.Count, Is.LessThanOrEqualTo(15), "шейдер различает 15 палитр локаций (FoliagePalette.MaxRegions)");
        }

        [Test]
        public void Names_CoverEveryRegionAndBonfireUniquely()
        {
            var configs = Configs();
            var names = configs.Load<WorldNames>(WorldNames.Key);
            var world = Build(configs);
            foreach (var r in world.Regions)
                Assert.That(names.Regions.ContainsKey(r.Id), $"нет имени локации {r.Id}");
            var bonfires = world.Level.Objects.Where(o => o.Kind == LevelObjectKind.Bonfire).Select(o => o.Id).ToList();
            foreach (var id in bonfires)
                Assert.That(names.Bonfires.ContainsKey(id), $"нет имени костра {id}");
            var shown = bonfires.Select(names.Bonfire).ToList();
            Assert.That(shown.Distinct().Count(), Is.EqualTo(shown.Count), "имена костров повторяются: " + string.Join(", ", shown));
            Assert.That(names.Bonfires.Keys, Is.SubsetOf(bonfires), "имя у костра, которого нет в мире");
        }

        [Test]
        public void Map_FindsBonfireRegionUnderIt()
        {
            var world = Build(Configs());
            var map = world.Map;
            Assert.That(map.Width, Is.GreaterThan(0));
            foreach (var b in world.Level.Objects.Where(o => o.Kind == LevelObjectKind.Bonfire))
                Assert.That(map.RegionNear(b.Cell.X + 0.5f, b.Cell.Z + 0.5f), Is.EqualTo(WorldIds.Region(b.Id)), b.Id);
        }

        [Test]
        public void World_LaysOutForPlay()
        {
            var world = Build(Configs()).Level;
            var skipped = new List<string>();
            var layout = VoxelPlayLayout.ToLevelConfig(world, skipped);
            Assert.That(layout.Spawn, Is.Not.Null);
            Assert.That(skipped, Is.Empty, "игра не умеет: " + string.Join("\n", skipped));
            Assert.That(layout.Barriers.Count, Is.GreaterThan(0), "цветные барьеры уходят в игру");
            Assert.That(layout.Links.Select(l => l.Action).Distinct(), Is.EquivalentTo(new[] { "Lift", "GrappleAnchor", "Raft" }));
            foreach (var l in layout.Links.Where(l => l.Action != "Lift"))
                Assert.That(l.RequiredItem, Is.EqualTo(l.Action == "Raft" ? "stick" : "shuanggou"), l.Id);
        }

        /// <summary>Костры, постаменты, предметы, двери стоят на полу своей клетки: не в блоке и не в воздухе.</summary>
        [Test]
        public void StandingObjects_SitOnTheFloor()
        {
            var level = Build(Configs()).Level;
            var kinds = new[]
            {
                LevelObjectKind.Bonfire, LevelObjectKind.WeaponPedestal, LevelObjectKind.Item, LevelObjectKind.PlayerSpawn,
                LevelObjectKind.ShortcutDoor, LevelObjectKind.KeyDoor, LevelObjectKind.Chest
            };
            var wrong = new List<string>();
            foreach (var o in level.Objects.Where(o => kinds.Contains(o.Kind)))
            {
                var y = VoxelPlayLayout.StandHeight(level, o.Cell);
                if (level.IsSolid(o.Cell) || System.Math.Abs(y - o.Cell.Y) > 0.01f)
                    wrong.Add($"{o.Id} {o.Cell}: опора {y}");
            }

            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        /// <summary>Проходимость мира по оружию: Tools/Level/check_world_greybox.py должен пройти без расхождений.</summary>
        [Test]
        public void Passability_CheckerFindsNoProblems()
        {
            var root = Path.GetFullPath(Path.Combine(TestPaths.ConfigsRoot(), "..", "..", ".."));
            var script = Path.Combine(root, "Tools", "Level", "check_world_greybox.py");
            var info = new ProcessStartInfo("python", $"\"{script}\"")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            info.Environment["PYTHONIOENCODING"] = "utf-8";
            using var process = Process.Start(info);
            Assert.That(process, Is.Not.Null, "python не запустился");
            var output = process!.StandardOutput.ReadToEnd();
            var errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            TestContext.Out.WriteLine(output);
            Assert.That(process.ExitCode, Is.EqualTo(0), "проверка проходимости нашла расхождения:\n" + output + errors);
        }
    }
}
