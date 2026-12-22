using System.Collections.Generic;
using System.Linq;
using ColorsAction.Level;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Стриминг (шаг 3): кольца вокруг точек фокуса, запас при выгрузке, очередь, готовность для отлёта.</summary>
    public class WorldStreamerTests
    {
        /// <summary>Сетка кусков 9×9 вокруг (0,0).</summary>
        private static WorldStreamer Grid(StreamingConfig config = null)
        {
            var keys = new List<ChunkKey>();
            for (int z = -4; z <= 4; z++)
            for (int x = -4; x <= 4; x++)
                keys.Add(new ChunkKey(x, z));
            return new WorldStreamer(keys, config ?? new StreamingConfig { FullRadius = 48, MiddleRadius = 96, Hysteresis = 16 });
        }

        private static void Drain(WorldStreamer s)
        {
            while (s.TryNext(out var job))
                s.Complete(job);
        }

        private static void Settle(WorldStreamer s, params StreamFocus[] foci)
        {
            for (int i = 0; i < 4; i++)
            {
                s.Update(foci);
                Drain(s);
            }
        }

        [Test]
        public void Rings_ByDistanceToChunk()
        {
            var s = Grid();
            Settle(s, new StreamFocus(32, 32));
            Assert.That(s.Built(new ChunkKey(0, 0)), Is.EqualTo(ChunkRing.Full), "внутри");
            Assert.That(s.Built(new ChunkKey(1, 0)), Is.EqualTo(ChunkRing.Full), "32 м — полное");
            Assert.That(s.Built(new ChunkKey(2, 0)), Is.EqualTo(ChunkRing.Middle), "96 м — среднее");
            Assert.That(s.Built(new ChunkKey(3, 0)), Is.EqualTo(ChunkRing.None), "160 м — ничего");
            Assert.That(s.Built(new ChunkKey(-1, -1)), Is.EqualTo(ChunkRing.Full), "по диагонали ≈45 м");
        }

        [Test]
        public void Upgrade_GoesOneRingPerJob_AndNothingWithoutComplete()
        {
            var s = Grid();
            s.Update(new[] { new StreamFocus(32, 32) });
            Assert.That(s.TryNext(out var job), Is.True);
            Assert.That(job.From, Is.EqualTo(ChunkRing.None));
            Assert.That(job.To, Is.EqualTo(ChunkRing.Middle));
            Assert.That(s.Built(job.Key), Is.EqualTo(ChunkRing.None));
        }

        [Test]
        public void Hysteresis_KeepsChunk_UntilFarEnough()
        {
            var s = Grid();
            Settle(s, new StreamFocus(32, 32));
            // кусок (1,0): ближняя клетка x = 64. Фокус в 56 м от неё — ещё полное (48 + 16)
            Settle(s, new StreamFocus(8, 32));
            Assert.That(s.Built(new ChunkKey(1, 0)), Is.EqualTo(ChunkRing.Full));
            Settle(s, new StreamFocus(-10, 32));
            Assert.That(s.Built(new ChunkKey(1, 0)), Is.EqualTo(ChunkRing.Middle), "74 м — опустился в среднее");
        }

        [Test]
        public void Unload_ComesBeforeLoad_AndNearestFirst()
        {
            var s = Grid();
            Settle(s, new StreamFocus(32, 32));
            s.Update(new[] { new StreamFocus(32 + 64 * 3, 32) });
            Assert.That(s.TryNext(out var first), Is.True);
            Assert.That(first.Up, Is.False, "сначала выгрузка");
            var ups = new List<StreamJob>();
            while (s.TryNext(out var job))
                if (job.Up)
                    ups.Add(job);
            Assert.That(ups.First().Key, Is.EqualTo(new ChunkKey(3, 0)), "ближайший кусок — первым");
        }

        [Test]
        public void Movement_PrefersChunksAhead()
        {
            var s = Grid(new StreamingConfig { FullRadius = 48, MiddleRadius = 96, ForwardBias = 24 });
            s.Update(new[] { new StreamFocus(32, 32, 5f, 0f) });
            var order = new List<ChunkKey>();
            while (s.TryNext(out var job))
                order.Add(job.Key);
            Assert.That(order.IndexOf(new ChunkKey(1, 0)), Is.LessThan(order.IndexOf(new ChunkKey(-1, 0))), "впереди раньше, чем сзади");
        }

        [Test]
        public void UrgentFocus_FirstAndReady()
        {
            var s = Grid();
            Settle(s, new StreamFocus(32, 32));
            var far = new StreamFocus(-200, -200, urgent: true);
            Assert.That(s.Ready(far.X, far.Z, 40f, ChunkRing.Middle), Is.False);
            s.Update(new[] { new StreamFocus(32, 32), far });
            Assert.That(s.TryNext(out var job), Is.True);
            Assert.That(WorldStreamer.Distance(job.Key, far.X, far.Z), Is.LessThan(64f), "куски отлёта — первыми");
            s.Complete(job);
            Drain(s);
            Assert.That(s.Ready(far.X, far.Z, 40f, ChunkRing.Middle), Is.True);
            Assert.That(s.Built(new ChunkKey(0, 0)), Is.EqualTo(ChunkRing.Full), "кольца игрока на время отлёта остаются");
        }

        [Test]
        public void EmptyChunks_AreNotBuilt()
        {
            var s = new WorldStreamer(new[] { new ChunkKey(0, 0) });
            Settle(s, new StreamFocus(32, 32));
            Assert.That(s.BuiltChunks.Keys, Is.EqualTo(new[] { new ChunkKey(0, 0) }));
        }

        // ------------------------------------------------------------------ вид с высоты

        /// <summary>Игровая камера (наклон 35°, 22 м, обзор 25°) над игроком на высоте <paramref name="playerY"/>.</summary>
        private static StreamView Look(float playerY, float curvature = 0.0035f) =>
            new StreamView(32, 32, playerY + 12.6f, 18f, 35f, 25f, 16f / 9f, curvature, 6f, 0f);

        private static WorldStreamer Seen(float playerY, float top = 4f, StreamingConfig config = null)
        {
            var s = Grid(config ?? new StreamingConfig { FullRadius = 48, MiddleRadius = 64, Hysteresis = 8, ViewFullRadius = 72, ViewRadius = 176 });
            var heights = new Dictionary<ChunkKey, (float, float)>();
            for (int z = -4; z <= 4; z++)
            for (int x = -4; x <= 4; x++)
                heights[new ChunkKey(x, z)] = (0f, top);
            s.SetHeights(heights);
            s.View = Look(playerY);
            Settle(s, new StreamFocus(32, 32));
            return s;
        }

        [Test]
        public void View_OnGround_AddsNothing()
        {
            var s = Seen(0f);
            Assert.That(s.Built(new ChunkKey(1, 0)), Is.EqualTo(ChunkRing.Full));
            Assert.That(s.Built(new ChunkKey(2, 0)), Is.EqualTo(ChunkRing.None), "96 м: земля выше кадра или за горизонтом");
        }

        [Test]
        public void View_FromHeight_BuildsWhatIsInFrame_AllAround()
        {
            var s = Seen(40f);
            foreach (var key in new[] { new ChunkKey(2, 0), new ChunkKey(-2, 0), new ChunkKey(0, 2), new ChunkKey(0, -2) })
                Assert.That(s.Built(key), Is.EqualTo(ChunkRing.Middle), $"{key}: 96 м, видно с высоты, в любую сторону");
            Assert.That(s.Built(new ChunkKey(4, 0)), Is.EqualTo(ChunkRing.None), "224 м — дальше предела");
        }

        [Test]
        public void View_TallThings_PeekOverHorizon()
        {
            var v = Look(20f);
            var far = v.Horizon + 40f;
            Assert.That(v.Sees(far, far, 0f, 1f), Is.False, "низкое за горизонтом не видно");
            Assert.That(v.Sees(far, far, 0f, 40f), Is.True, "башня выглядывает");
        }

        [Test]
        public void View_Horizon_GrowsWithHeight_AndShrinksWithCurvature()
        {
            Assert.That(Look(40f).Horizon, Is.GreaterThan(Look(10f).Horizon));
            Assert.That(Look(40f, 0.005f).Horizon, Is.LessThan(Look(40f, 0.0035f).Horizon), "кривизна из конфига учитывается");
        }

        [Test]
        public void View_Jump_DoesNotReloadChunks()
        {
            var s = Seen(40f);
            var before = s.BuiltChunks.Count;
            s.View = Look(37f);
            s.Update(new[] { new StreamFocus(32, 32) });
            Assert.That(s.Pending, Is.EqualTo(0), "спуск на 3 м ничего не выгружает");
            Assert.That(s.BuiltChunks.Count, Is.EqualTo(before));
        }

        [Test]
        public void View_FromHeight_ExtendsFullRing()
        {
            var s = Seen(40f, config: new StreamingConfig { FullRadius = 20, MiddleRadius = 64, Hysteresis = 0, ViewFullRadius = 72, ViewRadius = 176 });
            Assert.That(s.Built(new ChunkKey(1, 0)), Is.EqualTo(ChunkRing.Full), "32 м: дальше полного радиуса, но в кадре — трава и враги на месте");
        }

        [Test]
        public void Config_LoadsFromFile()
        {
            var c = WorldScaleBenchmark.Configs().Load<StreamingConfig>(StreamingConfig.Key);
            Assert.That(c.FullRadius, Is.GreaterThan(30f));
            Assert.That(c.MiddleRadius, Is.GreaterThan(c.FullRadius));
            Assert.That(c.ViewFullRadius, Is.GreaterThanOrEqualTo(c.FullRadius));
            Assert.That(c.ViewRadius, Is.GreaterThan(c.MiddleRadius));
        }
    }
}
