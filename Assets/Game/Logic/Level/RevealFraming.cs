using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>Кадр отлёта камеры на раскрытие: куда смотреть в начале и в конце кадра и с какого расстояния.</summary>
    public readonly struct RevealFrame
    {
        /// <summary>Точка кольца (среднее точек всех колец отлёта) — сюда камера смотрит, подлетая.</summary>
        public readonly float StartX, StartZ;

        /// <summary>Куда смещается взгляд к концу кадра (к центру зон).</summary>
        public readonly float EndX, EndZ;

        /// <summary>Радиус зоны, который должен войти в кадр (уже обрезан <see cref="RevealCinematicConfig.MaxFitRadius"/>), м.</summary>
        public readonly float Radius;

        /// <summary>Расстояние камеры до точки взгляда, м.</summary>
        public readonly float Distance;

        public RevealFrame(float startX, float startZ, float endX, float endZ, float radius, float distance)
        {
            StartX = startX;
            StartZ = startZ;
            EndX = endX;
            EndZ = endZ;
            Radius = radius;
            Distance = distance;
        }
    }

    /// <summary>
    /// Подбор кадра отлёта на раскрытие (<see cref="RevealCinematicConfig"/>): взгляд — от точки кольца к центру зон
    /// (на долю <see cref="RevealCinematicConfig.FocusShift"/>, не дальше <see cref="RevealCinematicConfig.MaxFocusShift"/>),
    /// расстояние — чтобы в кадр вошла заданная доля столбцов зон вокруг конечной точки взгляда при данном наклоне и
    /// угле обзора, в пределах min..max. Огромная зона показывается частично (<see cref="RevealCinematicConfig.MaxFitRadius"/>).
    /// </summary>
    public static class RevealFraming
    {
        /// <param name="origins">Точки колец (x, z центра клетки триггера).</param>
        /// <param name="zones">Раскрываемые зоны.</param>
        /// <param name="verticalFov">Вертикальный угол обзора камеры, градусы.</param>
        /// <param name="aspect">Ширина кадра к высоте.</param>
        public static RevealFrame Frame(IReadOnlyList<(float X, float Z)> origins, IEnumerable<RevealZone> zones,
            RevealCinematicConfig config, float verticalFov, float aspect)
        {
            if (origins == null || origins.Count == 0)
                throw new ArgumentException("at least one ring origin is needed", nameof(origins));
            config ??= new RevealCinematicConfig();

            float sx = 0f, sz = 0f;
            foreach (var o in origins)
            {
                sx += o.X;
                sz += o.Z;
            }

            sx /= origins.Count;
            sz /= origins.Count;

            // Центр зон — по столбцам (центры клеток).
            var cells = new List<(float X, float Z)>();
            if (zones != null)
                foreach (var zone in zones)
                    if (zone != null)
                        foreach (var c in zone.Cells)
                            cells.Add((c.X + 0.5f, c.Z + 0.5f));

            float ex = sx, ez = sz;
            if (cells.Count > 0)
            {
                float cx = 0f, cz = 0f;
                foreach (var c in cells)
                {
                    cx += c.X;
                    cz += c.Z;
                }

                cx /= cells.Count;
                cz /= cells.Count;
                var dx = (cx - sx) * config.FocusShift;
                var dz = (cz - sz) * config.FocusShift;
                var len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len > config.MaxFocusShift && len > 1e-4f)
                {
                    dx *= config.MaxFocusShift / len;
                    dz *= config.MaxFocusShift / len;
                }

                ex = sx + dx;
                ez = sz + dz;
            }

            // Радиус, в который попадает доля FitCoverage столбцов вокруг конечной точки взгляда (и точка кольца).
            var radius = Dist(sx, sz, ex, ez);
            if (cells.Count > 0)
            {
                var d = new float[cells.Count];
                for (int i = 0; i < d.Length; i++)
                    d[i] = Dist(cells[i].X, cells[i].Z, ex, ez) + 0.5f;
                Array.Sort(d);
                var k = Math.Min(d.Length - 1, Math.Max(0, (int)Math.Ceiling(d.Length * config.FitCoverage) - 1));
                radius = Math.Max(radius, d[k]);
            }

            radius = Math.Min(radius, config.MaxFitRadius);
            return new RevealFrame(sx, sz, ex, ez, radius, DistanceFor(radius, config, verticalFov, aspect));
        }

        /// <summary>
        /// Расстояние, с которого круг земли радиуса <paramref name="radius"/> входит в кадр с запасом: по вертикали круг
        /// сжат наклоном (виден как R·sin(наклона)), по горизонтали — нет. В пределах min..max конфига.
        /// </summary>
        public static float DistanceFor(float radius, RevealCinematicConfig config, float verticalFov, float aspect)
        {
            config ??= new RevealCinematicConfig();
            var halfV = Math.Max(1f, Math.Min(170f, verticalFov)) * 0.5f * (float)(Math.PI / 180.0);
            var tanV = (float)Math.Tan(halfV);
            var tanH = tanV * Math.Max(0.1f, aspect);
            var pitch = config.Pitch * (float)(Math.PI / 180.0);
            var vertical = radius * (float)Math.Sin(pitch) / tanV;
            var horizontal = radius / tanH;
            var d = Math.Max(vertical, horizontal) * config.FitMargin;
            return d < config.MinDistance ? config.MinDistance : d > config.MaxDistance ? config.MaxDistance : d;
        }

        private static float Dist(float ax, float az, float bx, float bz)
        {
            var dx = ax - bx;
            var dz = az - bz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
