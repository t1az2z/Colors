using System;
using System.Collections.Generic;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Серые блоки реквизита и разрушаемый реквизит мира по кускам (Docs/WorldStreaming.html, шаг 3).
    /// Кусок — по центру коробки реквизита. Среднее кольцо: видимые серые блоки (реквизит без модели) без коллайдеров
    /// и разрушаемый реквизит (у него своя модель и состояние; разбитый не строится). Полное кольцо: коллайдеры
    /// блокирующих блоков, в том числе невидимые блоки реквизита с моделью. Дальше героя и бодрых врагов нет —
    /// коллайдеры там не нужны.
    /// </summary>
    public sealed class PropBlockStreamLayer : IStreamLayer
    {
        /// <summary>Часть реквизита: блок (часть твёрдого реквизита) и его имя.</summary>
        public readonly struct Part
        {
            public readonly PropBox Box;
            public readonly string Name;
            public readonly bool Visible;

            public Part(PropBox box, string name, bool visible)
            {
                Box = box;
                Name = name;
                Visible = visible;
            }
        }

        private sealed class Area
        {
            public readonly List<GameObject> Visible = new List<GameObject>();
            public readonly List<GameObject> Hidden = new List<GameObject>();
            public readonly List<GameObject> Breakables = new List<GameObject>();
        }

        /// <summary>Объектов за шаг: блок — дешёвый куб, шагом считать каждый слишком мелко.</summary>
        private const int PerStep = 24;

        private readonly Dictionary<ChunkKey, List<Part>> parts = new Dictionary<ChunkKey, List<Part>>();
        private readonly Dictionary<ChunkKey, List<PropBox>> breakables = new Dictionary<ChunkKey, List<PropBox>>();
        private readonly Dictionary<ChunkKey, Area> areas = new Dictionary<ChunkKey, Area>();
        private readonly Func<Part, bool, GameObject> buildBlock;
        private readonly Func<PropBox, GameObject> buildBreakable;

        /// <param name="buildBlock">Блок части: (часть, с коллайдером) → объект; коллайдер только у блокирующих.</param>
        /// <param name="buildBreakable">Разрушаемый реквизит → объект (null — уже разбит).</param>
        public PropBlockStreamLayer(IEnumerable<Part> blockParts, IEnumerable<PropBox> breakableBoxes,
            Func<Part, bool, GameObject> buildBlock, Func<PropBox, GameObject> buildBreakable)
        {
            this.buildBlock = buildBlock;
            this.buildBreakable = buildBreakable;
            foreach (var p in blockParts)
                Add(parts, KeyOf(p.Box), p);
            foreach (var b in breakableBoxes)
                Add(breakables, KeyOf(b), b);
        }

        public int Blocks { get; private set; }
        public int Colliders { get; private set; }
        public int Breakables { get; private set; }
        public int TotalParts { get; private set; }

        private static ChunkKey KeyOf(PropBox box) => ChunkKey.Of(Mathf.FloorToInt(box.CenterX), Mathf.FloorToInt(box.CenterZ));

        private void Add<T>(Dictionary<ChunkKey, List<T>> map, ChunkKey key, T item)
        {
            if (!map.TryGetValue(key, out var list))
                map[key] = list = new List<T>();
            list.Add(item);
            if (item is Part)
                TotalParts++;
        }

        public IEnumerable<int> Apply(ChunkKey key, ChunkRing from, ChunkRing to)
        {
            parts.TryGetValue(key, out var blockParts);
            breakables.TryGetValue(key, out var boxes);
            if (blockParts == null && boxes == null)
                yield break;
            if (!areas.TryGetValue(key, out var area))
                areas[key] = area = new Area();
            var n = 0;
            StreamProbe.Label = "prop blocks";

            // уход из полного кольца: коллайдеры прочь
            if (from == ChunkRing.Full && to < ChunkRing.Full)
            {
                foreach (var go in area.Hidden)
                    Destroy(go);
                Colliders -= area.Hidden.Count;
                area.Hidden.Clear();
                foreach (var go in area.Visible)
                {
                    var c = go != null ? go.GetComponent<Collider>() : null;
                    if (c != null && c.enabled)
                    {
                        c.enabled = false;
                        Colliders--;
                    }
                }
            }

            // выгрузка куска
            if (to == ChunkRing.None)
            {
                foreach (var go in area.Visible)
                    Destroy(go);
                foreach (var go in area.Breakables)
                    Destroy(go);
                Blocks -= area.Visible.Count;
                Breakables -= area.Breakables.Count;
                areas.Remove(key);
                yield break;
            }

            // вход в кольца: видимые блоки и разрушаемый реквизит
            if (from == ChunkRing.None)
            {
                if (blockParts != null)
                    foreach (var p in blockParts)
                    {
                        if (!p.Visible)
                            continue;
                        var go = buildBlock(p, false);
                        if (go == null)
                            continue;
                        area.Visible.Add(go);
                        Blocks++;
                        if (++n % PerStep == 0)
                            yield return 0;
                    }

                if (boxes != null)
                    foreach (var b in boxes)
                    {
                        var go = buildBreakable(b);
                        if (go == null)
                            continue;
                        area.Breakables.Add(go);
                        Breakables++;
                        if (++n % (PerStep / 4) == 0)
                            yield return 0;
                    }
            }

            // вход в полное кольцо: коллайдеры видимых блоков и невидимые блоки реквизита с моделью
            if (to == ChunkRing.Full && from < ChunkRing.Full && blockParts != null)
            {
                foreach (var go in area.Visible)
                {
                    var c = go != null ? go.GetComponent<Collider>() : null;
                    if (c != null && !c.enabled)
                    {
                        c.enabled = true;
                        Colliders++;
                    }
                }

                foreach (var p in blockParts)
                {
                    if (p.Visible || !p.Box.Blocking)
                        continue;
                    var go = buildBlock(p, true);
                    if (go == null)
                        continue;
                    area.Hidden.Add(go);
                    Colliders++;
                    if (++n % PerStep == 0)
                        yield return 0;
                }
            }

            if (n > 0)
                yield return 0;
        }

        private static void Destroy(GameObject go)
        {
            if (go != null)
                UnityEngine.Object.Destroy(go);
        }
    }
}
