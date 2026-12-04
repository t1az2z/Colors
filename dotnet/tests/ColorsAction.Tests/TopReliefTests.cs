using System;
using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Неровный верх раскрытых блоков (<see cref="TopRelief"/>, Reveal.json <c>edges.relief</c>).</summary>
    public class TopReliefTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        /// <summary>Платформа 8×8 (верх y = 1), раскрашена; <paramref name="extra"/> — блоки на верхе (y = 1).</summary>
        private static VoxelLevel Platform(params (int x, int z)[] extra)
        {
            var level = new VoxelLevel();
            for (int x = 0; x < 8; x++)
            for (int z = 0; z < 8; z++)
                level.Set(new Int3(x, 0, z), Block.Cube().WithSurface("grass"));
            foreach (var (x, z) in extra)
                level.Set(new Int3(x, 1, z), Block.Cube().WithSurface("grass"));
            return level;
        }

        private static TopRelief Relief(VoxelLevel level, float height = 0.08f) =>
            new TopRelief(level, new RevealReliefConfig { Height = height, EdgeWidth = 0.4f });

        /// <summary>Эталон шума: те же значения должен давать Reveal.hlsl TopReliefNoise (проверка в Unity — TopReliefGpuCheck).</summary>
        public static readonly (float x, float z, float n)[] NoiseTable =
        {
            (0f, 0f, 0.5f + 0.5f * (0.35f * (float)Math.Sin(1.7) + 0.2f * (float)Math.Sin(0.6))),
            (1.5f, -2.25f, TopRelief.Noise01(1.5f, -2.25f)),
            (10.3f, 7.7f, TopRelief.Noise01(10.3f, 7.7f)),
        };

        [Test]
        public void Noise_InRange_AndMatchesFormula()
        {
            Assert.That(TopRelief.Noise01(0f, 0f), Is.EqualTo(NoiseTable[0].n).Within(1e-6));
            for (int i = 0; i < 400; i++)
            {
                var n = TopRelief.Noise01(i * 0.37f - 30f, i * 0.91f - 50f);
                Assert.That(n, Is.InRange(0f, 1f));
            }
        }

        [Test]
        public void Height_NeverAboveLimit()
        {
            var r = Relief(Platform(), 5f);
            Assert.That(r.Height, Is.EqualTo(TopRelief.MaxHeight));
            for (float x = 0f; x < 8f; x += 0.13f)
            for (float z = 0f; z < 8f; z += 0.17f)
                Assert.That(r.HeightAt(x, 0, z), Is.InRange(0f, TopRelief.MaxHeight + 1e-6f));
        }

        [Test]
        public void OpenEdge_Zero_Inside_Full()
        {
            var r = Relief(Platform());
            for (float t = 0f; t <= 8f; t += 0.25f)
            {
                Assert.That(r.HeightAt(0f, 0, t), Is.EqualTo(0f), "край платформы −x");
                Assert.That(r.HeightAt(7.9999f, 0, t), Is.LessThan(1e-3f), "край +x");
                Assert.That(r.HeightAt(t, 0, 0f), Is.EqualTo(0f), "край −z");
            }

            Assert.That(r.FadeAt(4f, 0, 4f), Is.EqualTo(1f), "в середине — полный рельеф");
            Assert.That(r.FadeAt(0.2f, 0, 4f), Is.InRange(0.01f, 0.99f), "на 0.2 м от края — сходит");
            Assert.That(r.HeightAt(4.3f, 0, 4.6f), Is.EqualTo(0.08f * TopRelief.Noise01(4.3f, 4.6f)).Within(1e-6));
        }

        [Test]
        public void WallAndObject_Zero_NoSeamBetweenCells()
        {
            // стена — блок на (4,4); у его подножия рельеф сходит к нулю
            var level = Platform((4, 4));
            level.PutObject(new LevelObject { Id = "b", Kind = LevelObjectKind.Bonfire, Cell = new Int3(1, 1, 6) });
            var r = Relief(level);
            Assert.That(r.HeightAt(3.999f, 0, 4.5f), Is.LessThan(1e-3f), "у подножия стены");
            Assert.That(r.HeightAt(4.5f, 0, 4.5f), Is.EqualTo(0f), "под стеной верха нет");
            Assert.That(r.HeightAt(1.5f, 0, 6.5f), Is.EqualTo(0f), "под костром ровно");
            // по шву клеток (x = 2) значения с обеих сторон одинаковы
            for (float z = 1f; z < 7f; z += 0.3f)
                Assert.That(Math.Abs(r.HeightAt(1.9999f, 0, z) - r.HeightAt(2.0001f, 0, z)), Is.LessThan(1e-3f));
        }

        [Test]
        public void UnderDrawBridgeDeck_Flat()
        {
            // мост по +Z (yaw 270) с якорем (2, 1, 8): клетки z 0..7, x 0..2 (ширина по −X) — доски на верхе пола
            var level = Platform();
            level.PutObject(new LevelObject { Id = "drawbridge_1", Kind = LevelObjectKind.DrawBridge, Cell = new Int3(2, 1, 8), Yaw = 270, Height = 4 });
            var r = Relief(level);
            for (int x = 0; x <= 2; x++)
            for (int z = 0; z < 8; z++)
                Assert.That(r.Holds(new Int3(x, 0, z)), Is.False, $"под мостом ({x}, {z}) ровно");
            Assert.That(r.Holds(new Int3(6, 0, 4)), Is.True, "в стороне от моста рельеф есть");
        }

        [Test]
        public void ZoneBorder_Zero()
        {
            var level = Platform();
            var a = new RevealZone { Id = "a", Trigger = "start" };
            var b = new RevealZone { Id = "b", Trigger = "start" };
            for (int x = 0; x < 8; x++)
            for (int z = 0; z < 8; z++)
                (x < 4 ? a : b).Cells.Add(new Column(x, z));
            level.PutZone(a);
            level.PutZone(b);
            var r = Relief(level);
            for (float z = 1f; z < 7f; z += 0.5f)
                Assert.That(r.HeightAt(4f, 0, z), Is.LessThan(1e-4f), "граница зон — рельефа нет (зоны раскрываются порознь)");
        }

        [Test]
        public void ClosedZone_Zero_RevealPunch()
        {
            Assert.That(TopRelief.RevealScale(-1f, 0.45f, 2.4f), Is.EqualTo(0f), "закрыто");
            Assert.That(TopRelief.RevealScale(0f, 0.45f, 2.4f), Is.EqualTo(0f));
            Assert.That(TopRelief.RevealScale(10f, 0.45f, 2.4f), Is.EqualTo(1f).Within(1e-5), "раскрыто давно");
            var peak = 0f;
            for (float t = 0.01f; t < 0.45f; t += 0.01f)
                peak = Math.Max(peak, TopRelief.RevealScale(t, 0.45f, 2.4f));
            Assert.That(peak, Is.GreaterThan(1f).And.LessThanOrEqualTo(1.3f), "панч с перелётом");
        }

        [Test]
        public void GreyboxAndCovered_NoRelief()
        {
            var level = new VoxelLevel();
            for (int x = 0; x < 4; x++)
                level.Set(new Int3(x, 0, 0), Block.Cube());
            Assert.That(Relief(level).HeightAt(1.5f, 0, 0.5f), Is.EqualTo(0f), "грейбокс без раскраски");
        }

        [Test]
        public void UnderFeet_UsesBlockBelow()
        {
            var r = Relief(Platform());
            Assert.That(r.UnderFeet(4.3f, 1f, 4.6f), Is.EqualTo(r.HeightAt(4.3f, 0, 4.6f)));
            Assert.That(r.UnderFeet(4.3f, 1.05f, 4.6f), Is.EqualTo(r.HeightAt(4.3f, 0, 4.6f)), "стоит чуть выше — тот же блок");
            Assert.That(r.UnderFeet(4.3f, 3f, 4.6f), Is.EqualTo(0f), "высоко в воздухе — под ногами пусто");
        }

        [Test]
        public void Config_Default008_Limits()
        {
            var relief = Configs().Load<RevealConfig>(RevealConfig.Key).Edges.Relief;
            Assert.That(relief.Height, Is.EqualTo(0.08f).Within(1e-6));
            Assert.That(relief.EdgeWidth, Is.InRange(0.3f, 0.5f));
            var c = new RevealReliefConfig { Height = 1f, EdgeWidth = 2f };
            c.Normalize();
            Assert.That(c.Height, Is.EqualTo(TopRelief.MaxHeight));
            Assert.That(c.EdgeWidth, Is.EqualTo(0.5f));
        }

        [Test]
        public void Gradients_MatchFiniteDifferences()
        {
            const float e = 1e-3f;
            for (int i = 0; i < 50; i++)
            {
                float x = i * 0.53f - 7f, z = i * 0.29f + 3f;
                var (dx, dz) = TopRelief.NoiseGrad(x, z);
                Assert.That(dx, Is.EqualTo((TopRelief.Noise01(x + e, z) - TopRelief.Noise01(x - e, z)) / (2 * e)).Within(2e-3));
                Assert.That(dz, Is.EqualTo((TopRelief.Noise01(x, z + e) - TopRelief.Noise01(x, z - e)) / (2 * e)).Within(2e-3));
            }

            var relief = Relief(Platform((5, 5)));
            for (int i = 0; i < 60; i++)
            {
                float x = 0.05f + i * 0.13f, z = 0.11f + (i * 0.37f) % 7.8f;
                var f = relief.FadeAt(x, 0, z, out var gx, out var gz);
                var fx = (relief.FadeAt(x + e, 0, z) - relief.FadeAt(x - e, 0, z)) / (2 * e);
                var fz = (relief.FadeAt(x, 0, z + e) - relief.FadeAt(x, 0, z - e)) / (2 * e);
                if (f <= 0f || f >= 1f)
                    continue;
                Assert.That(gx, Is.EqualTo(fx).Within(0.05f), $"d/dx в ({x}, {z})");
                Assert.That(gz, Is.EqualTo(fz).Within(0.05f), $"d/dz в ({x}, {z})");
            }
        }
    }
}
