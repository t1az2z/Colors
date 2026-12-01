using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>
    /// Коробка реквизита в мире (метры): центр основания <see cref="CenterX"/>/<see cref="CenterZ"/> = центр клетки + сдвиг,
    /// низ — верх опоры клетки (<see cref="VoxelPlayLayout.StandHeight"/>), размер и поворот — из карты или каталога.
    /// В нераскрашенном мире игра ставит на это место серый блок этого размера; блокирующий — с коллайдером.
    /// </summary>
    public readonly struct PropBox
    {
        /// <summary>Насколько коробка должна зайти в точку или отрезок, чтобы считаться препятствием, м.</summary>
        public const float Eps = 1e-3f;

        public readonly string Id;
        public readonly string Type;
        public readonly float CenterX;
        public readonly float CenterZ;

        /// <summary>Низ коробки (верх опоры).</summary>
        public readonly float Base;

        /// <summary>Размер по осям модели: W по X, D по Z при yaw 0, H — высота.</summary>
        public readonly PropSize Size;

        public readonly float Yaw;
        public readonly bool Blocking;

        /// <summary>Пятно на полу по осям мира (у блокирующего поворот кратен 90° — пятно точное).</summary>
        public readonly float MinX, MaxX, MinZ, MaxZ;

        public PropBox(string id, string type, float centerX, float centerZ, float baseY, PropSize size, float yaw, bool blocking)
        {
            Id = id;
            Type = type;
            CenterX = centerX;
            CenterZ = centerZ;
            Base = baseY;
            Size = size;
            Yaw = yaw;
            Blocking = blocking;
            // Пятно повёрнутого прямоугольника: при 90/270 стороны меняются, при другом угле — описанный прямоугольник.
            var rad = yaw * Math.PI / 180.0;
            var c = Math.Abs(Math.Cos(rad));
            var s = Math.Abs(Math.Sin(rad));
            var ex = (float)(size.W * c + size.D * s) * 0.5f;
            var ez = (float)(size.W * s + size.D * c) * 0.5f;
            MinX = centerX - ex;
            MaxX = centerX + ex;
            MinZ = centerZ - ez;
            MaxZ = centerZ + ez;
        }

        public float Top => Base + Size.H;

        /// <summary>Пятно накрывает точку (x, z) больше чем на <see cref="Eps"/>.</summary>
        public bool Covers(float x, float z) =>
            x > MinX + Eps && x < MaxX - Eps && z > MinZ + Eps && z < MaxZ - Eps;

        /// <summary>Пятно пересекает отрезок (ax, az) — (bx, bz) больше чем на <see cref="Eps"/> (касание не считается).</summary>
        public bool Crosses(float ax, float az, float bx, float bz)
        {
            float t0 = 0f, t1 = 1f;
            return Clip(bx - ax, ax, MinX + Eps, MaxX - Eps, ref t0, ref t1) &&
                   Clip(bz - az, az, MinZ + Eps, MaxZ - Eps, ref t0, ref t1) && t1 > t0;
        }

        /// <summary>Отсечение отрезка a + t·d слэбом [min, max] (Лян — Барски).</summary>
        private static bool Clip(float d, float a, float min, float max, ref float t0, ref float t1)
        {
            if (min >= max)
                return false;
            if (Math.Abs(d) < 1e-6f)
                return a > min && a < max;
            var u0 = (min - a) / d;
            var u1 = (max - a) / d;
            if (u0 > u1)
                (u0, u1) = (u1, u0);
            t0 = Math.Max(t0, u0);
            t1 = Math.Min(t1, u1);
            return t0 < t1;
        }
    }

    /// <summary>Коробки всего реквизита уровня (<see cref="PropBox"/>): для серых блоков в игре и для карты пути врагов.</summary>
    public static class PropBoxes
    {
        /// <summary>
        /// Коробки реквизита по каталогу: сдвиг, размер и поворот приводятся к шагам, блокирующий — к сетке
        /// (<see cref="PropRules.Normalize"/>, карта не меняется), низ — опора пятна (<see cref="PropRules.Base"/>). Тип не из каталога — декоративный 1×1×1 (или свой размер).
        /// В конце — столбы оград (<see cref="PropConfig.Post"/>), их на карте нет.
        /// </summary>
        public static List<PropBox> Build(VoxelLevel level, IReadOnlyDictionary<string, PropConfig> catalog)
        {
            var boxes = new List<PropBox>();
            if (level == null)
                return boxes;
            foreach (var source in level.Props)
            {
                PropConfig type = null;
                if (catalog != null && source.Type != null)
                    catalog.TryGetValue(source.Type, out type);
                var prop = source.Clone();
                PropRules.Normalize(prop, type);
                var size = PropRules.SizeOf(prop, type);
                var baseY = PropRules.Base(level, prop, type);
                boxes.Add(new PropBox(prop.Id, prop.Type, prop.Cell.X + 0.5f + prop.OffsetX, prop.Cell.Z + 0.5f + prop.OffsetZ,
                    baseY, size, prop.Yaw, type != null && type.Blocking));
            }

            AddPosts(boxes, catalog);
            return boxes;
        }

        /// <summary>Концы отрезков ближе этого (м) — один столб: продолжение линии или угол.</summary>
        public const float PostJoin = 0.3f;

        private readonly struct PostEnd
        {
            public readonly PropBox Box;
            public readonly float X, Z;
            public readonly bool AlongX;

            public PostEnd(PropBox box, float x, float z, bool alongX)
            {
                Box = box;
                X = x;
                Z = z;
                AlongX = alongX;
            }
        }

        /// <summary>
        /// Столбы линейного реквизита (<see cref="PropConfig.Post"/>): по одному на каждый конец отрезка, близкие концы
        /// (меньше <see cref="PostJoin"/>) — один общий столб. Если среди них есть отрезки обоих направлений (угол),
        /// столб — на пересечении их осей: и при ограде по границе клеток, и внутри клетки он закрывает угол.
        /// Низ — самая низкая опора концов, высота добирает перепад. Id столба — "{тип}@x,z" (на карте его нет).
        /// </summary>
        private static void AddPosts(List<PropBox> boxes, IReadOnlyDictionary<string, PropConfig> catalog)
        {
            if (catalog == null)
                return;
            var ends = new List<PostEnd>();
            foreach (var box in boxes)
            {
                if (box.Type == null || !catalog.TryGetValue(box.Type, out var type) || string.IsNullOrEmpty(type.Post) ||
                    !catalog.ContainsKey(type.Post))
                    continue;
                // Ось X модели в мире (как Quaternion.Euler(0, yaw, 0) · (1, 0, 0)).
                var rad = box.Yaw * Math.PI / 180.0;
                var dx = (float)Math.Round(Math.Cos(rad), 5);
                var dz = (float)-Math.Round(Math.Sin(rad), 5);
                var half = box.Size.W * 0.5f;
                var alongX = Math.Abs(dx) >= Math.Abs(dz);
                ends.Add(new PostEnd(box, box.CenterX + dx * half, box.CenterZ + dz * half, alongX));
                ends.Add(new PostEnd(box, box.CenterX - dx * half, box.CenterZ - dz * half, alongX));
            }

            var used = new bool[ends.Count];
            var group = new List<PostEnd>();
            for (int i = 0; i < ends.Count; i++)
            {
                if (used[i])
                    continue;
                used[i] = true;
                group.Clear();
                group.Add(ends[i]);
                var postType = catalog[ends[i].Box.Type].Post;
                for (int j = i + 1; j < ends.Count; j++)
                {
                    if (used[j] || catalog[ends[j].Box.Type].Post != postType)
                        continue;
                    foreach (var e in group)
                    {
                        if (Math.Abs(e.X - ends[j].X) < PostJoin && Math.Abs(e.Z - ends[j].Z) < PostJoin)
                        {
                            used[j] = true;
                            group.Add(ends[j]);
                            break;
                        }
                    }
                }

                boxes.Add(Post(group, postType, catalog[postType]));
            }
        }

        private static PropBox Post(List<PostEnd> group, string postType, PropConfig type)
        {
            float sumX = 0f, sumZ = 0f, lineX = 0f, lineZ = 0f;
            int linesX = 0, linesZ = 0;
            float low = float.MaxValue, high = float.MinValue;
            foreach (var e in group)
            {
                sumX += e.X;
                sumZ += e.Z;
                // отрезок вдоль X лежит на линии z = CenterZ, вдоль Z — на x = CenterX
                if (e.AlongX)
                {
                    lineZ += e.Box.CenterZ;
                    linesZ++;
                }
                else
                {
                    lineX += e.Box.CenterX;
                    linesX++;
                }

                low = Math.Min(low, e.Box.Base);
                high = Math.Max(high, e.Box.Base);
            }

            var x = linesX > 0 && linesZ > 0 ? lineX / linesX : sumX / group.Count;
            var z = linesX > 0 && linesZ > 0 ? lineZ / linesZ : sumZ / group.Count;
            var size = type.SizeValue;
            var id = $"{postType}@{PropRules.Join(x, z)}";
            return new PropBox(id, postType, x, z, low, new PropSize(size.W, size.D, size.H + (high - low)), 0f, type.Blocking);
        }

        /// <summary>
        /// Твёрдые части коробок: у блокирующего реквизита с <see cref="PropConfig.Solids"/> — по коробке на часть
        /// (сдвинута и повёрнута вместе с реквизитом, растянута его размером), остальные — как есть. Для проходимости:
        /// коллайдеров в игре и карты пути врагов (проём арки свободен, ступени лестницы — отдельные полы).
        /// </summary>
        public static List<PropBox> Solids(IReadOnlyList<PropBox> boxes, IReadOnlyDictionary<string, PropConfig> catalog)
        {
            var result = new List<PropBox>(boxes.Count);
            foreach (var box in boxes)
                AddSolids(box, catalog, result);
            return result;
        }

        /// <summary>Части одной коробки (см. <see cref="Solids"/>) — в <paramref name="into"/>.</summary>
        public static void AddSolids(PropBox box, IReadOnlyDictionary<string, PropConfig> catalog, List<PropBox> into)
        {
            PropConfig type = null;
            if (!box.Blocking || catalog == null || box.Type == null || !catalog.TryGetValue(box.Type, out type) ||
                type.SolidParts.Count == 0)
            {
                into.Add(box);
                return;
            }

            var def = type.SizeValue;
            var sx = box.Size.W / def.W;
            var sz = box.Size.D / def.D;
            var sy = box.Size.H / def.H;
            var rad = box.Yaw * Math.PI / 180.0;
            var cos = (float)Math.Round(Math.Cos(rad), 5);
            var sin = (float)Math.Round(Math.Sin(rad), 5);
            foreach (var part in type.SolidParts)
            {
                var lx = ((part.X0 + part.X1) * 0.5f - def.W * 0.5f) * sx;
                var lz = ((part.Z0 + part.Z1) * 0.5f - def.D * 0.5f) * sz;
                // Поворот как Quaternion.Euler(0, yaw, 0): x' = x·cos + z·sin, z' = −x·sin + z·cos.
                var wx = lx * cos + lz * sin;
                var wz = -lx * sin + lz * cos;
                into.Add(new PropBox(box.Id, box.Type, box.CenterX + wx, box.CenterZ + wz, box.Base + part.Y0 * sy,
                    new PropSize((part.X1 - part.X0) * sx, (part.Z1 - part.Z0) * sz, (part.Y1 - part.Y0) * sy), box.Yaw, true));
            }
        }
    }
}
