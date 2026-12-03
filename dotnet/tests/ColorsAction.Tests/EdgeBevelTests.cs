using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Скосы верхних рёбер раскрытых блоков (<see cref="EdgeBevel"/>, Reveal.json <c>edges</c>).</summary>
    public class EdgeBevelTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        [Test]
        public void Size_NeverAboveMax()
        {
            Assert.That(EdgeBevel.Clamp(0.5f), Is.EqualTo(EdgeBevel.MaxSize));
            Assert.That(EdgeBevel.Clamp(-1f), Is.EqualTo(0f));
            for (int i = 0; i < 50; i++)
            {
                var s = EdgeBevel.SizeAt(i * 0.37f, i * 1.13f, 1f);
                Assert.That(s, Is.InRange(EdgeBevel.MaxSize * 0.6f - 1e-5f, EdgeBevel.MaxSize + 1e-5f));
            }
        }

        [Test]
        public void SizeAt_SameWorldCornerSameSize_NeighboursMatch()
        {
            Assert.That(EdgeBevel.SizeAt(3f, 5f, 0.1f), Is.EqualTo(EdgeBevel.SizeAt(3f, 5f, 0.1f)));
        }

        [Test]
        public void Config_EdgeBevelWithinLimit()
        {
            var edges = Configs().Load<RevealConfig>(RevealConfig.Key).Edges;
            Assert.That(edges.Bevel, Is.InRange(0.01f, EdgeBevel.MaxSize));
        }

        [Test]
        public void CanBevel_OnlyPaintedFullCubes()
        {
            Assert.That(EdgeBevel.CanBevel(new Block(BlockShape.Full, surface: "grass")), Is.True);
            Assert.That(EdgeBevel.CanBevel(new Block(BlockShape.Full)), Is.False, "грейбокс без раскраски");
            Assert.That(EdgeBevel.CanBevel(new Block(BlockShape.Half, surface: "grass")), Is.False);
            Assert.That(EdgeBevel.CanBevel(new Block(BlockShape.Slope, surface: "grass")), Is.False);
        }

        [Test]
        public void OpenEdges_NeighbourBelowOrEmptyIsOpen_CoveredTopHasNone()
        {
            var solid = new HashSet<Int3> { new Int3(1, 0, 0), new Int3(0, -1, 0) };
            bool Covers(Int3 c) => solid.Contains(c);
            var open = EdgeBevel.OpenEdges(new Int3(0, 0, 0), Covers);
            Assert.That(open, Is.EqualTo(EdgeMask.XNeg | EdgeMask.ZNeg | EdgeMask.ZPos), "сосед +x — закрыто");
            solid.Add(new Int3(0, 1, 0));
            Assert.That(EdgeBevel.OpenEdges(new Int3(0, 0, 0), Covers), Is.EqualTo(EdgeMask.None), "верх закрыт");
        }

        [Test]
        public void TopInset_MovesInwardOnlyOnOpenSides()
        {
            var open = EdgeMask.XPos | EdgeMask.ZNeg;
            Assert.That(EdgeBevel.TopInset(1, 0, open, 0.1f), Is.EqualTo((-0.1f, 0.1f)), "угол двух открытых сторон");
            Assert.That(EdgeBevel.TopInset(0, 1, open, 0.1f), Is.EqualTo((0f, 0f)), "угол закрытых сторон");
            Assert.That(EdgeBevel.Drops(open, 1, 0), Is.True);
            Assert.That(EdgeBevel.Drops(open, -1, 0), Is.False);
        }
    }
}
