using System;
using System.Collections.Generic;
using System.Diagnostics;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Замер раскладок на синтетическом мире из N копий VerticalSlice3 (стриминг, шаг 2). Не входит в обычный прогон:
    /// <c>dotnet test --filter "FullyQualifiedName~WorldScaleBenchmark"</c>. Итог — в выводе теста.
    /// </summary>
    [TestFixture, Explicit("замер, долгий")]
    public class WorldScaleBenchmark
    {
        internal static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        /// <summary>Манифест из <paramref name="copies"/> копий карты сеткой с зазором <paramref name="gap"/> клеток.</summary>
        internal static WorldManifest Copies(string level, int copies, int sizeX, int sizeZ, int gap = 4)
        {
            var m = new WorldManifest { Name = "copies", Start = "c0" };
            var side = (int)Math.Ceiling(Math.Sqrt(copies));
            for (int i = 0; i < copies; i++)
                m.Regions.Add(new WorldRegionData
                {
                    Id = "c" + i, Level = level, Offset = $"{(i % side) * (sizeX + gap)},0,{(i / side) * (sizeZ + gap)}"
                });
            return m;
        }

        [Test]
        public void Layouts_1_vs_10_copies()
        {
            var configs = Configs();
            var data = configs.Load<VoxelLevelData>("VoxelLevels/VerticalSlice3");
            var one = data.ToLevel();
            var (min, max) = one.Bounds();
            var catalog = configs.LoadTable<PropConfig>(ConfigKeys.Props);
            var surfaces = configs.LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            var scatter = configs.Load<ScatterConfig>(ConfigKeys.Scatter);
            var grass = configs.Load<GrassConfig>(GrassConfig.Key);

            foreach (var n in new[] { 1, 10 })
            {
                var sw = Stopwatch.StartNew();
                var world = WorldLayout.Build(Copies("VoxelLevels/VerticalSlice3", n, max.X - min.X + 1, max.Z - min.Z + 1),
                    key => configs.Load<VoxelLevelData>(key));
                var merge = sw.ElapsedMilliseconds;
                var level = world.Level;
                sw.Restart();
                var boxes = PropBoxes.Build(level, catalog);
                var tBoxes = sw.ElapsedMilliseconds;
                sw.Restart();
                var chunks = WorldChunks.Build(level, boxes);
                var tChunks = sw.ElapsedMilliseconds;
                sw.Restart();
                var clumps = GrassLayout.Build(level, grass, boxes, scatter);
                var tGrass = sw.ElapsedMilliseconds;
                sw.Restart();
                var items = ScatterLayout.Build(level, surfaces, boxes, scatter);
                var tScatter = sw.ElapsedMilliseconds;
                sw.Restart();
                var graph = Level.Navigation.NavGraph.Build(level, new Level.Navigation.NavBuildSettings { Props = catalog });
                var tNav = sw.ElapsedMilliseconds;
                TestContext.Out.WriteLine(
                    $"{n} копий: блоков {level.BlockCount}, кусков {chunks.All.Count}; сборка {merge} мс, коробки {tBoxes} мс ({boxes.Count}), куски {tChunks} мс, " +
                    $"трава {tGrass} мс ({clumps.Count}), россыпь {tScatter} мс ({items.Count}), граф пути {tNav} мс ({graph.Nodes.Count}); " +
                    $"проблем {world.Problems.Count}");
            }
        }
    }
}
