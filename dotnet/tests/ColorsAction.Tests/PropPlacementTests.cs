using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Установка блокирующего реквизита: пятно выравнивается по сетке (чётная сторона — центр на границе клеток,
    /// нечётная — в центре клетки), опора — самая низкая под пятном в пределах полублока (врастает в полублоки и ступени,
    /// над обрывом нависает), предупреждение — только если пол выше опоры больше полублока.
    /// </summary>
    public class PropPlacementTests
    {
        private static PropConfig Type(string id, bool blocking, string size)
        {
            var t = new PropConfig { Id = id, Blocking = blocking, Size = size };
            t.OnConfigLoaded();
            return t;
        }

        private static readonly Dictionary<string, PropConfig> Catalog = new Dictionary<string, PropConfig>
        {
            ["arch"] = Type("arch", true, "4,1,4.75"),
            ["stairs"] = Type("stairs", true, "2,2,1"),
            ["column"] = Type("column", true, "1,1,3"),
            ["wall3"] = Type("wall3", true, "3,1,2"),
            ["fence"] = Type("fence", true, "1,0.25,1"),
            ["bush"] = Type("bush", false, "1,1,1"),
        };

        private static VoxelLevel Floor(int w, int d)
        {
            var level = new VoxelLevel();
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            for (int x = 0; x < w; x++)
            for (int z = 0; z < d; z++)
                blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, -1, z), Block.Cube()));
            level.SetMany(blocks);
            return level;
        }

        private static LevelProp Normalized(string type, float ox = 0f, float oz = 0f, float yaw = 0f)
        {
            var p = new LevelProp { Id = "p", Type = type, Cell = new Int3(2, 0, 2), OffsetX = ox, OffsetZ = oz, Yaw = yaw };
            PropRules.Normalize(p, Catalog[type]);
            return p;
        }

        [Test]
        public void EvenSides_CenterOnCellBorder_OddSides_OnCellCenter()
        {
            var arch = Normalized("arch");
            Assert.That(arch.OffsetX, Is.EqualTo(0.5f), "ширина 4 — на границе клеток");
            Assert.That(arch.OffsetZ, Is.EqualTo(0f), "глубина 1 — в центре клетки");
            var turned = Normalized("arch", yaw: 90f);
            Assert.That(turned.OffsetX, Is.EqualTo(0f));
            Assert.That(turned.OffsetZ, Is.EqualTo(0.5f), "при 90° длинная сторона идёт по Z");
            var stairs = Normalized("stairs", ox: -0.25f);
            Assert.That(stairs.OffsetX, Is.EqualTo(-0.5f), "знак сдвига сохраняется");
            Assert.That(stairs.OffsetZ, Is.EqualTo(0.5f));
            var wall = Normalized("wall3", ox: 0.5f);
            Assert.That(wall.OffsetX, Is.EqualTo(0f), "нечётная 3 — в центре клетки");
            var fence = Normalized("fence", oz: 0.5f);
            Assert.That(fence.OffsetZ, Is.EqualTo(0.375f), "тоньше клетки (ограда 0.25) — к краю своей клетки изнутри");
            Assert.That(Normalized("fence", oz: -0.25f).OffsetZ, Is.EqualTo(-0.375f), "знак сохраняется");
            Assert.That(Normalized("fence").OffsetZ, Is.EqualTo(0f), "без сдвига — по центру клетки");
            var bush = new LevelProp { Id = "b", Type = "bush", OffsetX = 0.25f };
            PropRules.Normalize(bush, Catalog["bush"]);
            Assert.That(bush.OffsetX, Is.EqualTo(0.25f), "декор не выравнивается");

            // Выровненное пятно накрывает целые клетки.
            var level = Floor(6, 6);
            level.PutProp(new LevelProp { Id = "a", Type = "arch", Cell = new Int3(2, 0, 2) });
            var box = PropBoxes.Build(level, Catalog).Single();
            Assert.That(box.MinX, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(box.MaxX, Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void UnevenFloor_SinksIntoHalfBlocks_WarnsOnlyAboveHalf()
        {
            var level = Floor(6, 6);
            // Под лестницей 2×2 (клетки x 2..3, z 2..3) — полублок и ступенька: врастает, не ругается.
            level.SetMany(new List<KeyValuePair<Int3, Block?>>
            {
                new KeyValuePair<Int3, Block?>(new Int3(3, 0, 2), new Block(BlockShape.Half, 0, null)),
                new KeyValuePair<Int3, Block?>(new Int3(3, 0, 3), new Block(BlockShape.Step, 0, null)),
            });
            level.PutProp(new LevelProp { Id = "s", Type = "stairs", Cell = new Int3(2, 0, 2) });
            var box = PropBoxes.Build(level, Catalog).Single();
            Assert.That(box.Base, Is.EqualTo(0f).Within(1e-4f), "низ — самая низкая опора под пятном");
            Assert.That(PropRules.Problems(level, null, Catalog), Is.Empty);

            // Целый куб под пятном (выше опоры на 1) — предупреждение.
            level.SetMany(new List<KeyValuePair<Int3, Block?>> { new KeyValuePair<Int3, Block?>(new Int3(2, 0, 3), Block.Cube()) });
            Assert.That(PropRules.Problems(level, null, Catalog).Single(), Does.Contain("занята блоком"));
        }

        [Test]
        public void DeepDrop_DoesNotLowerBase()
        {
            // Ограда на краю уступа высотой 1: опора — уступ, а не низ обрыва.
            var level = Floor(3, 3);
            level.SetMany(new List<KeyValuePair<Int3, Block?>> { new KeyValuePair<Int3, Block?>(new Int3(1, 0, 1), Block.Cube()) });
            level.PutProp(new LevelProp { Id = "f", Type = "fence", Cell = new Int3(1, 1, 1), OffsetZ = 0.5f });
            Assert.That(PropBoxes.Build(level, Catalog).Single().Base, Is.EqualTo(1f).Within(1e-4f));
        }
    }
}
