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
        /// Коробки реквизита по каталогу: сдвиг, размер и поворот приводятся к шагам (<see cref="PropRules.Normalize"/>,
        /// карта не меняется), высота — от верха опоры клетки. Тип не из каталога — декоративный 1×1×1 (или свой размер).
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
                var baseY = VoxelPlayLayout.StandHeight(level, prop.Cell);
                boxes.Add(new PropBox(prop.Id, prop.Type, prop.Cell.X + 0.5f + prop.OffsetX, prop.Cell.Z + 0.5f + prop.OffsetZ,
                    baseY, size, prop.Yaw, type != null && type.Blocking));
            }

            return boxes;
        }
    }
}
