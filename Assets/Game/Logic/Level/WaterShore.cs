using System;

namespace ColorsAction.Level
{
    /// <summary>
    /// Расстояние от каждой точки воды до ближайшего берега (клетки суши у поверхности) — для пены, мелководья и
    /// перехода в глубину. Раньше шейдер воды брал глубину сцены из текстуры глубины, но на качестве Mobile (веб-билд
    /// на телефоне) её нет; поле считается один раз при постройке уровня и кладётся в маленькую текстуру.
    /// Сетка — <see cref="TexelsPerCell"/> текселей на клетку карты плюс поле <see cref="MarginCells"/> клеток вокруг
    /// (дальше — открытая вода). Расстояние приближённо евклидово (фаска 3-4 в два прохода), в метрах, не больше
    /// <see cref="MaxDistance"/>.
    /// </summary>
    public sealed class WaterShore
    {
        /// <summary>Мировые X/Z левого нижнего угла поля.</summary>
        public float OriginX { get; }
        public float OriginZ { get; }
        /// <summary>Размер поля в текселях.</summary>
        public int Width { get; }
        public int Length { get; }
        /// <summary>Сторона текселя, метры.</summary>
        public float TexelSize { get; }
        public float MaxDistance { get; }
        public int TexelsPerCell { get; }
        public int MarginCells { get; }

        /// <summary>Расстояние до берега по текселям, метры (0 — суша).</summary>
        public float[] Distances { get; }

        private WaterShore(float originX, float originZ, int width, int length, float texelSize, float maxDistance,
            int texelsPerCell, int margin, float[] distances)
        {
            OriginX = originX;
            OriginZ = originZ;
            Width = width;
            Length = length;
            TexelSize = texelSize;
            MaxDistance = maxDistance;
            TexelsPerCell = texelsPerCell;
            MarginCells = margin;
            Distances = distances;
        }

        /// <summary>
        /// Поле для карты из <paramref name="cellsX"/> × <paramref name="cellsZ"/> клеток со стороной 1 м, левый нижний
        /// угол — (<paramref name="minX"/>, <paramref name="minZ"/>). <paramref name="land"/>(x, z) — есть ли суша у
        /// поверхности воды в клетке (индексы от 0). Размер текстуры ограничен <paramref name="maxTexels"/> по стороне.
        /// </summary>
        public static WaterShore Build(float minX, float minZ, int cellsX, int cellsZ, Func<int, int, bool> land,
            float maxDistance, int texelsPerCell = 4, int maxTexels = 1024)
        {
            if (land == null)
                throw new ArgumentNullException(nameof(land));
            cellsX = Math.Max(1, cellsX);
            cellsZ = Math.Max(1, cellsZ);
            maxDistance = Math.Max(0.1f, maxDistance);
            var margin = (int)Math.Ceiling(maxDistance);
            var spanCells = Math.Max(cellsX, cellsZ) + 2 * margin;
            texelsPerCell = Math.Max(1, Math.Min(texelsPerCell, maxTexels / Math.Max(1, spanCells)));
            var width = (cellsX + 2 * margin) * texelsPerCell;
            var length = (cellsZ + 2 * margin) * texelsPerCell;
            var texel = 1f / texelsPerCell;

            // Шаги фаски в текселях: 3 — по оси, 4 — по диагонали (≈ 3·√2), потом делим на 3.
            const int inf = int.MaxValue / 4;
            var d = new int[width * length];
            for (var z = 0; z < length; z++)
            for (var x = 0; x < width; x++)
            {
                var cx = x / texelsPerCell - margin;
                var cz = z / texelsPerCell - margin;
                var solid = cx >= 0 && cz >= 0 && cx < cellsX && cz < cellsZ && land(cx, cz);
                d[z * width + x] = solid ? 0 : inf;
            }

            for (var z = 0; z < length; z++)
            for (var x = 0; x < width; x++)
            {
                var i = z * width + x;
                var v = d[i];
                if (v == 0)
                    continue;
                if (x > 0) v = Math.Min(v, d[i - 1] + 3);
                if (z > 0)
                {
                    v = Math.Min(v, d[i - width] + 3);
                    if (x > 0) v = Math.Min(v, d[i - width - 1] + 4);
                    if (x < width - 1) v = Math.Min(v, d[i - width + 1] + 4);
                }
                d[i] = v;
            }

            for (var z = length - 1; z >= 0; z--)
            for (var x = width - 1; x >= 0; x--)
            {
                var i = z * width + x;
                var v = d[i];
                if (v == 0)
                    continue;
                if (x < width - 1) v = Math.Min(v, d[i + 1] + 3);
                if (z < length - 1)
                {
                    v = Math.Min(v, d[i + width] + 3);
                    if (x < width - 1) v = Math.Min(v, d[i + width + 1] + 4);
                    if (x > 0) v = Math.Min(v, d[i + width - 1] + 4);
                }
                d[i] = v;
            }

            var distances = new float[d.Length];
            for (var i = 0; i < d.Length; i++)
                distances[i] = d[i] >= inf
                    ? maxDistance
                    // Шаги считаются между центрами текселей; до края суши — на полтекселя меньше.
                    : d[i] == 0 ? 0f : Math.Min(maxDistance, Math.Max(0f, (d[i] / 3f - 0.5f) * texel));

            return new WaterShore(minX - margin, minZ - margin, width, length, texel, maxDistance, texelsPerCell, margin, distances);
        }

        /// <summary>Расстояние до берега в мировой точке (без интерполяции); за полем — <see cref="MaxDistance"/>.</summary>
        public float DistanceAt(float worldX, float worldZ)
        {
            var x = (int)Math.Floor((worldX - OriginX) / TexelSize);
            var z = (int)Math.Floor((worldZ - OriginZ) / TexelSize);
            if (x < 0 || z < 0 || x >= Width || z >= Length)
                return MaxDistance;
            return Distances[z * Width + x];
        }
    }
}
