using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Настроение локаций: доли у границ, сглаживание, своя земля и ссылки конфига.</summary>
    public class RegionMoodTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        /// <summary>Полоса столбцов: a — x 0..99, b — 100..199; ниже z 0 при x ≥ 100 — c.</summary>
        private static (VoxelLevel level, WorldMap map) World()
        {
            var level = new VoxelLevel();
            var owner = new Dictionary<Int3, string>();
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            for (int x = 0; x < 200; x++)
            for (int z = -40; z < 40; z++)
            {
                var c = new Int3(x, 0, z);
                blocks.Add(new KeyValuePair<Int3, Block?>(c, new Block(BlockShape.Full, 0, null, "grass", ScatterDensity.Dense, "stone")));
                owner[c] = x < 100 ? "a" : z < 0 ? "c" : "b";
            }

            level.SetMany(blocks);
            return (level, WorldMap.Build(level.Blocks, owner));
        }

        [Test]
        public void Blend_DeepInside_IsOneRegion_AndHalfAtBorder()
        {
            var blend = new RegionMoodBlend(World().map, 24f);
            var w = new Dictionary<string, float>();
            Assert.That(blend.Evaluate(60f, 20f, w), Is.True);
            Assert.That(w.Keys, Is.EquivalentTo(new[] { "a" }));
            Assert.That(w["a"], Is.EqualTo(1f));
            blend.Evaluate(100f, 25f, w);
            Assert.That(w["a"], Is.EqualTo(0.5f).Within(0.01f));
            blend.Evaluate(87f, 25f, w);
            Assert.That(w["a"], Is.EqualTo(1f).Within(1e-3f), "дальше половины полосы соседа нет");
        }

        [Test]
        public void Blend_IsContinuous_AcrossTripleBorder()
        {
            var blend = new RegionMoodBlend(World().map, 24f);
            var previous = new Dictionary<string, float>();
            var now = new Dictionary<string, float>();
            for (int path = 0; path < 2; path++)
            {
                previous.Clear();
                for (float s = 0f; s <= 40f; s += 0.1f)
                {
                    // наискось через стык трёх локаций и вдоль границы b/c рядом с a
                    var ok = path == 0 ? blend.Evaluate(80f + s, -20f + s, now) : blend.Evaluate(103f, -20f + s, now);
                    Assert.That(ok, Is.True);
                    Assert.That(now.Values.Sum(), Is.EqualTo(1f).Within(1e-3f));
                    if (previous.Count > 0)
                        foreach (var id in new[] { "a", "b", "c" })
                        {
                            previous.TryGetValue(id, out var p);
                            now.TryGetValue(id, out var n);
                            Assert.That(n, Is.EqualTo(p).Within(0.03f), $"{id} at {s}");
                        }

                    previous.Clear();
                    foreach (var kv in now)
                        previous[kv.Key] = kv.Value;
                }
            }
        }

        [Test]
        public void Blend_FarFromLand_KeepsPrevious()
        {
            var blend = new RegionMoodBlend(World().map, 24f);
            var w = new Dictionary<string, float> { ["a"] = 1f };
            Assert.That(blend.Evaluate(50f, 500f, w), Is.False);
            Assert.That(w["a"], Is.EqualTo(1f));
        }

        [Test]
        public void Approach_ReachesTarget_AndSnapsWithoutSmoothing()
        {
            var current = new Dictionary<string, float> { ["a"] = 1f };
            var target = new Dictionary<string, float> { ["b"] = 1f };
            RegionMoodBlend.Approach(current, target, 0.1f, 2f);
            Assert.That(current["a"], Is.GreaterThan(0.8f));
            Assert.That(current.Values.Sum(), Is.EqualTo(1f).Within(1e-4f));
            for (int i = 0; i < 60; i++)
                RegionMoodBlend.Approach(current, target, 0.1f, 2f);
            Assert.That(current.Keys, Is.EquivalentTo(new[] { "b" }));
            RegionMoodBlend.Approach(current, new Dictionary<string, float> { ["c"] = 1f }, 0f, 0f);
            Assert.That(current.Keys, Is.EquivalentTo(new[] { "c" }));
        }

        [Test]
        public void Paint_ReplacesTopAndBody_OnlyInItsRegion()
        {
            var (level, map) = World();
            var moods = new RegionMoodsConfig();
            moods.Regions["b"] = new RegionMood { Paint = { ["grass"] = "b_grass", ["stone"] = "b_stone" } };
            Assert.That(RegionPaint.Apply(level, map, moods), Is.EqualTo(100 * 40));
            level.TryGet(new Int3(150, 0, 5), out var painted);
            Assert.That((painted.Surface, painted.Body, painted.Scatter), Is.EqualTo(("b_grass", "b_stone", ScatterDensity.Dense)));
            level.TryGet(new Int3(10, 0, 5), out var other);
            Assert.That((other.Surface, other.Body), Is.EqualTo(("grass", "stone")));
        }

        [Test]
        public void RealConfig_ReferencesExist()
        {
            var configs = Configs();
            var moods = configs.Load<RegionMoodsConfig>(RegionMoodsConfig.Key);
            Assert.That(RegionPaint.Problems(moods, configs.LoadTable<SurfaceConfig>(ConfigKeys.Surfaces)), Is.Empty);
            var regions = configs.Load<WorldManifest>("World/World").Regions.Select(r => r.Id).ToList();
            var audio = configs.Load<ColorsAction.Audio.AudioConfig>(ColorsAction.Audio.AudioConfig.Key);
            var root = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(TestPaths.ConfigsRoot()))!, "Game", "Resources");
            foreach (var kv in moods.Regions)
            {
                Assert.That(regions, Does.Contain(kv.Key));
                if (!string.IsNullOrEmpty(kv.Value.Atmosphere))
                    Assert.That(System.IO.File.Exists(System.IO.Path.Combine(root, kv.Value.Atmosphere + ".asset")), kv.Value.Atmosphere);
                foreach (var fx in kv.Value.Fx)
                    Assert.That(System.IO.File.Exists(System.IO.Path.Combine(root, fx.Material + ".mat")), fx.Material);
                foreach (var id in kv.Value.Ambience.Keys)
                    Assert.That(audio.Ambience.TryGetValue(id, out var a) && a.Driven, $"{kv.Key}: луп {id}");
                foreach (var s in kv.Value.Sounds)
                    Assert.That(audio.Events.ContainsKey(s.Event), s.Event);
            }

            Assert.That(moods.Regions.ContainsKey("hub") && moods.Regions.ContainsKey("cemetery"), Is.True);
        }

        [Test]
        public void RealConfig_CloudsOnlyOnSunnyRegions()
        {
            var moods = Configs().Load<RegionMoodsConfig>(RegionMoodsConfig.Key);
            foreach (var id in new[] { "hub", "tutor", "river", "oldcastle", "colliseum" })
                Assert.That(moods.Of(id)?.Clouds ?? 0f, Is.GreaterThan(0.2f), id);
            foreach (var id in new[] { "cemetery", "belltower", "church", "newcastle" })
                Assert.That(moods.Of(id)?.Clouds ?? 0f, Is.EqualTo(0f), id);
        }

        [Test]
        public void RealGrass_GrowsOnRegionGrass()
        {
            var configs = Configs();
            var grass = configs.Load<GrassConfig>(GrassConfig.Key);
            foreach (var mood in configs.Load<RegionMoodsConfig>(RegionMoodsConfig.Key).Regions.Values)
                if (mood.Paint.TryGetValue("grass", out var id))
                    Assert.That(grass.Surfaces, Does.Contain(id));
        }
    }
}
