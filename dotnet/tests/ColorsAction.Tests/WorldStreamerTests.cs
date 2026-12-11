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

        [Test]
        public void Config_LoadsFromFile()
        {
            var c = WorldScaleBenchmark.Configs().Load<StreamingConfig>(StreamingConfig.Key);
            Assert.That(c.FullRadius, Is.GreaterThan(30f));
            Assert.That(c.MiddleRadius, Is.GreaterThan(c.FullRadius));
        }
    }
}
