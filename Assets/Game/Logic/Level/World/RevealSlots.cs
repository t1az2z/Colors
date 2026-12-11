using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ColorsAction.Level
{
    /// <summary>
    /// Номера зон раскрытия для шейдера. Шейдер знает <see cref="Max"/> зон (массив <c>_RevealZones</c> и 7 бит канала A
    /// карты этажа), а в мире их сотни. Карта до <see cref="Max"/> зон — номер шейдера равен номеру зоны. В мире каждой
    /// зоне дан «слот» 1..63 так, что зоны, которые могут попасть в одно окно 2×2 куска (<see cref="ChunkKey"/>), не
    /// делят слот (раскраска графа). Окно ставится вокруг точки взгляда камеры (игрок или отлёт на раскрытие):
    /// <see cref="Window"/> говорит, какая зона мира сейчас стоит в каждом слоте. Окно 2×2 куска закрывает не меньше
    /// ±32 м вокруг точки — с запасом больше кадра камеры (≈47×35 м на самом дальнем приближении).
    /// Карты, сетка блоков и шейдеры остаются прежними: в них пишется слот вместо номера зоны.
    /// </summary>
    public sealed class RevealSlots
    {
        /// <summary>Сколько зон различает шейдер (слоты 1..Max, 0 — вне зон).</summary>
        public const int Max = 63;

        private static readonly ConditionalWeakTable<VoxelLevel, RevealSlots> Cache = new ConditionalWeakTable<VoxelLevel, RevealSlots>();

        private readonly int[] slotOf;
        private readonly Dictionary<ChunkKey, List<int>> byChunk;
        private int version;

        private RevealSlots(int[] slotOf, Dictionary<ChunkKey, List<int>> byChunk, bool identity, List<string> problems)
        {
            this.slotOf = slotOf;
            this.byChunk = byChunk;
            Identity = identity;
            Problems = problems;
        }

        /// <summary>Номер шейдера равен номеру зоны (карта до <see cref="Max"/> зон) — окно не нужно.</summary>
        public bool Identity { get; }

        /// <summary>Зон больше, чем слотов вокруг одного окна (лишние получили слот 0 — для шейдера «вне зон»).</summary>
        public List<string> Problems { get; }

        /// <summary>Число зон карты (номера 1..Count).</summary>
        public int Count => slotOf.Length - 1;

        /// <summary>Слот зоны с номером <paramref name="index"/> (1..Count); 0 — вне зон.</summary>
        public int SlotOf(int index) => index > 0 && index < slotOf.Length ? slotOf[index] : 0;

        /// <summary>Слоты карты (кешируются до правки карты).</summary>
        public static RevealSlots Of(VoxelLevel level)
        {
            if (level == null)
                return Build(null);
            if (Cache.TryGetValue(level, out var cached) && cached.version == level.Version)
                return cached;
            var built = Build(level);
            built.version = level.Version;
            Cache.Remove(level);
            Cache.Add(level, built);
            return built;
        }

        /// <summary>Столбец → слот (как <see cref="RevealTriggers.IndexByColumn"/>, но номера для шейдера).</summary>
        public static Dictionary<Column, int> ByColumn(VoxelLevel level)
        {
            var index = RevealTriggers.IndexByColumn(level);
            var slots = Of(level);
            if (slots.Identity)
                return index;
            var result = new Dictionary<Column, int>(index.Count);
            foreach (var kv in index)
                result[kv.Key] = slots.SlotOf(kv.Value);
            return result;
        }

        public static RevealSlots Build(VoxelLevel level)
        {
            var count = level?.Zones.Count ?? 0;
            var slotOf = new int[count + 1];
            if (count <= Max)
            {
                for (int i = 1; i <= count; i++)
                    slotOf[i] = i;
                return new RevealSlots(slotOf, null, true, new List<string>());
            }

            // зона → куски, которых она касается (с полосой WorldChunks.ZoneMargin, как у границы раскрытия)
            var chunksOf = new List<HashSet<ChunkKey>>(count + 1) { null };
            var byChunk = new Dictionary<ChunkKey, List<int>>();
            for (int i = 1; i <= count; i++)
            {
                var set = new HashSet<ChunkKey>();
                foreach (var c in level.Zones[i - 1].Cells)
                {
                    var lo = ChunkKey.Of(c.X - WorldChunks.ZoneMargin, c.Z - WorldChunks.ZoneMargin);
                    var hi = ChunkKey.Of(c.X + WorldChunks.ZoneMargin, c.Z + WorldChunks.ZoneMargin);
                    for (int z = lo.Z; z <= hi.Z; z++)
                    for (int x = lo.X; x <= hi.X; x++)
                        set.Add(new ChunkKey(x, z));
                }

                chunksOf.Add(set);
                foreach (var key in set)
                {
                    if (!byChunk.TryGetValue(key, out var list))
                        byChunk[key] = list = new List<int>();
                    list.Add(i);
                }
            }

            // жадная раскраска: соседи — зоны в кусках на расстоянии ≤ 1 (могут попасть в одно окно 2×2)
            var problems = new List<string>();
            var used = new bool[Max + 1];
            for (int i = 1; i <= count; i++)
            {
                Array.Clear(used, 0, used.Length);
                foreach (var key in chunksOf[i])
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!byChunk.TryGetValue(new ChunkKey(key.X + dx, key.Z + dz), out var near))
                        continue;
                    foreach (var j in near)
                        if (j < i)
                            used[slotOf[j]] = true;
                }

                var slot = 1;
                while (slot <= Max && used[slot])
                    slot++;
                if (slot > Max)
                {
                    problems.Add($"Зона {level.Zones[i - 1].Id}: рядом больше {Max} зон, шейдер её не различит — укрупните зоны");
                    slot = 0;
                }

                slotOf[i] = slot;
            }

            return new RevealSlots(slotOf, byChunk, false, problems);
        }

        /// <summary>
        /// Окно вокруг точки (<paramref name="x"/>, <paramref name="z"/>, м): <paramref name="zoneBySlot"/>[слот] = номер
        /// зоны мира в этом слоте (0 — слот свободен). Массив длиной не меньше Max + 1.
        /// </summary>
        public void Window(float x, float z, int[] zoneBySlot)
        {
            Array.Clear(zoneBySlot, 0, zoneBySlot.Length);
            if (Identity)
            {
                for (int i = 1; i < slotOf.Length && i < zoneBySlot.Length; i++)
                    zoneBySlot[i] = i;
                return;
            }

            var x0 = (int)Math.Floor((x - WorldChunks.Size * 0.5f) / WorldChunks.Size);
            var z0 = (int)Math.Floor((z - WorldChunks.Size * 0.5f) / WorldChunks.Size);
            for (int cz = z0; cz <= z0 + 1; cz++)
            for (int cx = x0; cx <= x0 + 1; cx++)
            {
                if (!byChunk.TryGetValue(new ChunkKey(cx, cz), out var list))
                    continue;
                foreach (var i in list)
                {
                    var s = slotOf[i];
                    if (s > 0 && s < zoneBySlot.Length)
                        zoneBySlot[s] = i;
                }
            }
        }
    }
}
