using System;
using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>Номер куска мира по сетке <see cref="WorldChunks.Size"/> × <see cref="WorldChunks.Size"/> клеток.</summary>
    public readonly struct ChunkKey : IEquatable<ChunkKey>
    {
        public readonly int X;
        public readonly int Z;

        public ChunkKey(int x, int z)
        {
            X = x;
            Z = z;
        }

        public static ChunkKey Of(int cellX, int cellZ) =>
            new ChunkKey(FloorDiv(cellX, WorldChunks.Size), FloorDiv(cellZ, WorldChunks.Size));

        public static ChunkKey Of(Int3 cell) => Of(cell.X, cell.Z);

        /// <summary>Куски, которые задевает прямоугольник клеток [minX..maxX] × [minZ..maxZ].</summary>
        public static IEnumerable<ChunkKey> Covering(int minX, int minZ, int maxX, int maxZ)
        {
            var a = Of(minX, minZ);
            var b = Of(maxX, maxZ);
            for (int z = a.Z; z <= b.Z; z++)
            for (int x = a.X; x <= b.X; x++)
                yield return new ChunkKey(x, z);
        }

        /// <summary>Первая клетка куска (угол с меньшими x и z).</summary>
        public int MinX => X * WorldChunks.Size;
        public int MinZ => Z * WorldChunks.Size;
        public int MaxX => MinX + WorldChunks.Size - 1;
        public int MaxZ => MinZ + WorldChunks.Size - 1;

        public bool Contains(int cellX, int cellZ) => cellX >= MinX && cellX <= MaxX && cellZ >= MinZ && cellZ <= MaxZ;

        /// <summary>Расстояние Чебышёва между кусками (0 — тот же, 1 — сосед, в том числе по диагонали).</summary>
        public int Distance(ChunkKey other) => Math.Max(Math.Abs(X - other.X), Math.Abs(Z - other.Z));

        public bool Equals(ChunkKey other) => X == other.X && Z == other.Z;
        public override bool Equals(object obj) => obj is ChunkKey other && Equals(other);
        public override int GetHashCode() => unchecked(X * 73856093 ^ Z * 19349663);
        public override string ToString() => $"{X},{Z}";

        internal static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
    }

    /// <summary>Содержимое куска: блоки, номера объектов, реквизита и зон раскрытия мира (зоны — с 1, как в шейдере).</summary>
    public sealed class WorldChunk
    {
        public ChunkKey Key { get; }
        public List<KeyValuePair<Int3, Block>> Blocks { get; } = new List<KeyValuePair<Int3, Block>>();
        public List<int> Objects { get; } = new List<int>();
        public List<int> Props { get; } = new List<int>();

        /// <summary>Мировые номера зон (с 1) столбцов куска и полосы <see cref="WorldChunks.ZoneMargin"/> вокруг него, по возрастанию.</summary>
        public List<int> Zones { get; } = new List<int>();

        public WorldChunk(ChunkKey key)
        {
            Key = key;
        }

        /// <summary>
        /// Местный номер зоны для карты поверхностей куска: 0 — вне зон, иначе 1..<see cref="WorldChunks.MaxLocalZones"/>
        /// (позиция в <see cref="Zones"/> + 1). Мировых зон сотни, а шейдер знает только <see cref="WorldChunks.MaxLocalZones"/>.
        /// </summary>
        public int LocalZone(int worldZone)
        {
            if (worldZone <= 0)
                return 0;
            var i = Zones.BinarySearch(worldZone);
            return i >= 0 ? i + 1 : 0;
        }

        /// <summary>Мировой номер зоны по местному (обратное к <see cref="LocalZone"/>).</summary>
        public int WorldZone(int localZone) => localZone > 0 && localZone <= Zones.Count ? Zones[localZone - 1] : 0;
    }

    /// <summary>
    /// Нарезка мира на куски 64 × 64 клетки по горизонтали (вся высота — в одном куске), без оглядки на границы регионов
    /// (решение автора, Docs/WorldStreaming.html). По кускам строится и стримится вид мира; данные мира остаются целиком.
    /// </summary>
    public sealed class WorldChunks
    {
        public const int Size = 64;

        /// <summary>Сколько зон раскрытия шейдер различает в одной карте поверхностей.</summary>
        public const int MaxLocalZones = 63;

        /// <summary>Полоса вокруг куска, чьи зоны тоже нужны куску: шейдер смешивает столбец с соседями (рваная граница зон).</summary>
        public const int ZoneMargin = 2;

        private readonly Dictionary<ChunkKey, WorldChunk> chunks = new Dictionary<ChunkKey, WorldChunk>();

        public VoxelLevel Level { get; }

        public IReadOnlyDictionary<ChunkKey, WorldChunk> All => chunks;

        /// <summary>Куски, где местных зон больше <see cref="MaxLocalZones"/> (не уместятся в шейдер).</summary>
        public List<string> Problems { get; } = new List<string>();

        private WorldChunks(VoxelLevel level)
        {
            Level = level;
        }

        public WorldChunk Get(ChunkKey key) => chunks.TryGetValue(key, out var c) ? c : null;

        /// <summary>Куски в радиусе <paramref name="radius"/> (Чебышёв) вокруг <paramref name="center"/>, только непустые.</summary>
        public IEnumerable<WorldChunk> Around(ChunkKey center, int radius)
        {
            for (int z = center.Z - radius; z <= center.Z + radius; z++)
            for (int x = center.X - radius; x <= center.X + radius; x++)
                if (chunks.TryGetValue(new ChunkKey(x, z), out var c))
                    yield return c;
        }

        public static WorldChunks Build(VoxelLevel level, IReadOnlyList<PropBox> propBoxes = null)
        {
            if (level == null)
                throw new ArgumentNullException(nameof(level));
            var result = new WorldChunks(level);
            foreach (var kv in level.Blocks)
                result.At(ChunkKey.Of(kv.Key)).Blocks.Add(kv);
            for (int i = 0; i < level.Objects.Count; i++)
                result.At(ChunkKey.Of(level.Objects[i].Cell)).Objects.Add(i);

            // Реквизит — во всех кусках, которые задевает его пятно (коробки), иначе — по клетке.
            if (propBoxes != null && propBoxes.Count > 0)
            {
                var index = new Dictionary<string, int>();
                for (int i = 0; i < level.Props.Count; i++)
                    index[level.Props[i].Id] = i;
                var added = new HashSet<(ChunkKey, int)>();
                foreach (var box in propBoxes)
                {
                    if (box.Id == null || !index.TryGetValue(box.Id, out var i))
                        continue;
                    foreach (var key in ChunkKey.Covering((int)Math.Floor(box.MinX), (int)Math.Floor(box.MinZ),
                                 (int)Math.Floor(box.MaxX - PropBox.Eps), (int)Math.Floor(box.MaxZ - PropBox.Eps)))
                        if (added.Add((key, i)))
                            result.At(key).Props.Add(i);
                }

                for (int i = 0; i < level.Props.Count; i++)
                {
                    var key = ChunkKey.Of(level.Props[i].Cell);
                    if (added.Add((key, i)))
                        result.At(key).Props.Add(i);
                }
            }
            else
            {
                for (int i = 0; i < level.Props.Count; i++)
                    result.At(ChunkKey.Of(level.Props[i].Cell)).Props.Add(i);
            }

            // Зоны раскрытия: номер зоны куска — если её столбец в куске или в полосе вокруг него.
            for (int z = 0; z < level.Zones.Count; z++)
            {
                var keys = new HashSet<ChunkKey>();
                foreach (var col in level.Zones[z].Cells)
                    foreach (var key in ChunkKey.Covering(col.X - ZoneMargin, col.Z - ZoneMargin, col.X + ZoneMargin, col.Z + ZoneMargin))
                        keys.Add(key);
                foreach (var key in keys)
                    if (result.chunks.TryGetValue(key, out var chunk))
                        chunk.Zones.Add(z + 1);
            }

            foreach (var chunk in result.chunks.Values)
            {
                chunk.Zones.Sort();
                if (chunk.Zones.Count > MaxLocalZones)
                    result.Problems.Add($"кусок {chunk.Key}: зон раскрытия {chunk.Zones.Count}, шейдер различает {MaxLocalZones}");
            }

            return result;
        }

        private WorldChunk At(ChunkKey key)
        {
            if (!chunks.TryGetValue(key, out var c))
                chunks[key] = c = new WorldChunk(key);
            return c;
        }
    }
}
