using System;
using System.Collections.Generic;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>
    /// Неровный верх раскрытых блоков (Reveal.json <c>edges.relief</c>): плавные волны 2–4 м высотой до
    /// <see cref="RevealReliefConfig.Height"/> (не больше <see cref="MaxHeight"/>), только вверх от верха куба.
    /// Рельеф есть только на «держащих» клетках (<see cref="Holds"/>: полный раскрашенный блок, над ним пусто, нет
    /// объекта карты и реквизита) и сходит к нулю на последних <see cref="RevealReliefConfig.EdgeWidth"/> м к любой
    /// границе: обрыву, стене, клетке другой высоты, другой зоне раскрытия, объекту, реквизиту. Расстояние до границы
    /// считается по миру (стороны клеток 3×3 вокруг точки) — у соседних клеток рельеф стыкуется без шва.
    /// <para>Шум — <see cref="Noise01"/>, тот же в шейдере (TopRelief.hlsl <c>TopReliefNoise</c>); затухание у границ
    /// шейдер получает в вершинах (UV2.w, VoxelMesher), высоту — глобально. Закрытая зона — 0, раскрытие — панч
    /// (в шейдере и <c>WorldRevealView.ReliefScale</c>). Коллизия кубическая: персонажи сдвигают только вид.</para>
    /// </summary>
    public sealed class TopRelief
    {
        public const float MaxHeight = 0.15f;

        private readonly VoxelLevel level;
        private Dictionary<Column, int> zones;
        private readonly HashSet<Int3> blocked = new HashSet<Int3>();
        private readonly Dictionary<Int3, int> cache = new Dictionary<Int3, int>();

        public float Height { get; }
        public float EdgeWidth { get; }

        public TopRelief(VoxelLevel level, RevealReliefConfig config, IReadOnlyList<PropBox> props = null)
        {
            this.level = level ?? new VoxelLevel();
            config ??= new RevealReliefConfig();
            Height = Math.Max(0f, Math.Min(MaxHeight, config.Height));
            EdgeWidth = Math.Max(0.05f, config.EdgeWidth);
            zones = RevealTriggers.IndexByColumn(this.level);
            foreach (var o in this.level.Objects)
            {
                // по клетке спавна ходят — рельеф под ними нужен; остальные объекты стоят на ровном
                if (o.Kind == LevelObjectKind.PlayerSpawn || o.Kind == LevelObjectKind.EnemySpawn)
                    continue;
                blocked.Add(o.Cell.Below);
                // настил разводного моста лежит прямо на верхе пола: неровный верх пробил бы доски
                if (o.Kind == LevelObjectKind.DrawBridge)
                    for (int i = 0; i < DrawBridgeShape.Length; i++)
                    for (int j = 0; j < DrawBridgeShape.Width; j++)
                        blocked.Add(DrawBridgeShape.Cell(o.Cell, o.Yaw, i, j).Below);
            }

            if (props != null)
            {
                foreach (var p in props)
                {
                    var y = (int)Math.Round(p.Base) - 1;
                    for (int x = (int)Math.Floor(p.MinX); x < (int)Math.Ceiling(p.MaxX); x++)
                    for (int z = (int)Math.Floor(p.MinZ); z < (int)Math.Ceiling(p.MaxZ); z++)
                        blocked.Add(new Int3(x, y, z));
                }
            }
        }

        public bool Enabled => Height > 0f;

        public VoxelLevel Level => level;

        /// <summary>Уровень поменялся (редактор, разметка зон): забыть посчитанные клетки.</summary>
        public void Invalidate()
        {
            cache.Clear();
            zones = RevealTriggers.IndexByColumn(level);
        }

        /// <summary>Шум 0..1: три синусоиды с длиной волны 4, 3 и 2.2 м. Тот же код — TopRelief.hlsl <c>TopReliefNoise</c>.</summary>
        public static float Noise01(float x, float z)
        {
            var n = 0.45f * (float)Math.Sin(1.21f * x + 1.0f * z)
                    + 0.35f * (float)Math.Sin(-0.9f * x + 1.88f * z + 1.7f)
                    + 0.2f * (float)Math.Sin(2.3f * x + 1.7f * z + 0.6f);
            return 0.5f + 0.5f * n;
        }

        /// <summary>Градиент <see cref="Noise01"/> по x и z (TopRelief.hlsl <c>TopReliefNoiseGrad</c>).</summary>
        public static (float dx, float dz) NoiseGrad(float x, float z)
        {
            var a = (float)Math.Cos(1.21f * x + 1.0f * z);
            var b = (float)Math.Cos(-0.9f * x + 1.88f * z + 1.7f);
            var c = (float)Math.Cos(2.3f * x + 1.7f * z + 0.6f);
            return (0.5f * (0.45f * 1.21f * a - 0.35f * 0.9f * b + 0.2f * 2.3f * c),
                0.5f * (0.45f * a + 0.35f * 1.88f * b + 0.2f * 1.7f * c));
        }

        /// <summary>Держит ли клетка рельеф: полный раскрашенный блок, верх открыт, без объекта и реквизита.</summary>
        public bool Holds(Int3 c) => Sides(c) >= 0;

        /// <summary>
        /// Продолжается ли рельеф клетки <paramref name="c"/> через сторону (<paramref name="dx"/>, <paramref name="dz"/>):
        /// обе клетки держат рельеф и в одной зоне. Иначе на этой стороне рельеф 0 по всей длине.
        /// </summary>
        public bool Continues(Int3 c, int dx, int dz)
        {
            var m = Sides(c);
            if (m < 0)
                return false;
            var bit = dx < 0 ? 1 : dx > 0 ? 2 : dz < 0 ? 4 : 8;
            return (m & bit) == 0;
        }

        private bool HoldsRaw(Int3 c) =>
            level.TryGet(c, out var b) && b.Shape == BlockShape.Full && b.Surface != null && !level.Has(c.Above) &&
            !blocked.Contains(c) && !SurfaceSmoothing.TryGetCorners(level, c, out _);

        private int Zone(Int3 c) => zones.TryGetValue(Column.Of(c), out var z) ? z : 0;

        /// <summary>
        /// −1 — клетка не держит рельеф; иначе биты сторон-границ (за ними рельефа нет или другая зона):
        /// 1 — −x, 2 — +x, 4 — −z, 8 — +z. Считается один раз на клетку (меш спрашивает тысячи точек).
        /// </summary>
        private int Sides(Int3 c)
        {
            if (cache.TryGetValue(c, out var m))
                return m;
            m = -1;
            if (HoldsRaw(c))
            {
                var zone = Zone(c);
                m = 0;
                if (Breaks(c, -1, 0, zone)) m |= 1;
                if (Breaks(c, 1, 0, zone)) m |= 2;
                if (Breaks(c, 0, -1, zone)) m |= 4;
                if (Breaks(c, 0, 1, zone)) m |= 8;
            }

            cache[c] = m;
            return m;
        }

        private bool Breaks(Int3 c, int dx, int dz, int zone)
        {
            var n = new Int3(c.X + dx, c.Y, c.Z + dz);
            return !HoldsRaw(n) || Zone(n) != zone;
        }

        /// <summary>
        /// Затухание у границ 0..1 в точке (<paramref name="x"/>, <paramref name="z"/>) на верхе блоков этажа
        /// <paramref name="y"/>: 0 на границе и вне держащих клеток, 1 дальше <see cref="EdgeWidth"/>.
        /// </summary>
        public float FadeAt(float x, int y, float z) => FadeAt(x, y, z, out _, out _);

        /// <summary>Затухание и его градиент по миру (<paramref name="gx"/>, <paramref name="gz"/>, 1/м) — для нормали.</summary>
        public float FadeAt(float x, int y, float z, out float gx, out float gz)
        {
            gx = gz = 0f;
            var cx = (int)Math.Floor(x);
            var cz = (int)Math.Floor(z);
            if (Sides(new Int3(cx, y, cz)) < 0)
                return 0f;
            var best = EdgeWidth;
            float qx = 0f, qz = 0f;
            var reach = (int)Math.Ceiling(EdgeWidth);
            for (int ix = cx - reach; ix <= cx + reach; ix++)
            for (int iz = cz - reach; iz <= cz + reach; iz++)
            {
                var m = Sides(new Int3(ix, y, iz));
                if (m <= 0)
                    continue;
                // стороны клетки, за которыми рельефа нет (или другая зона): отрезки по миру
                if ((m & 1) != 0) Nearest(x, z, ix, iz, ix, iz + 1, ref best, ref qx, ref qz);
                if ((m & 2) != 0) Nearest(x, z, ix + 1, iz, ix + 1, iz + 1, ref best, ref qx, ref qz);
                if ((m & 4) != 0) Nearest(x, z, ix, iz, ix + 1, iz, ref best, ref qx, ref qz);
                if ((m & 8) != 0) Nearest(x, z, ix, iz + 1, ix + 1, iz + 1, ref best, ref qx, ref qz);
            }

            var t = best / EdgeWidth;
            if (t < 1f && best > 1e-5f)
            {
                // d(fade)/d(dist) · единичный вектор от ближайшей точки границы
                var k = 6f * t * (1f - t) / EdgeWidth / best;
                gx = (x - qx) * k;
                gz = (z - qz) * k;
            }

            return t * t * (3f - 2f * t);
        }

        private static void Nearest(float px, float pz, float ax, float az, float bx, float bz, ref float best, ref float qx, ref float qz)
        {
            var dx = bx - ax;
            var dz = bz - az;
            var len = dx * dx + dz * dz;
            var t = len > 0f ? Math.Max(0f, Math.Min(1f, ((px - ax) * dx + (pz - az) * dz) / len)) : 0f;
            var nx = ax + dx * t;
            var nz = az + dz * t;
            var d = (float)Math.Sqrt((nx - px) * (nx - px) + (nz - pz) * (nz - pz));
            if (d >= best)
                return;
            best = d;
            qx = nx;
            qz = nz;
        }

        /// <summary>Высота рельефа над верхом блока этажа <paramref name="y"/> в точке, м (полностью раскрытый).</summary>
        public float HeightAt(float x, int y, float z)
        {
            if (Height <= 0f)
                return 0f;
            var fade = FadeAt(x, y, z);
            return fade <= 0f ? 0f : Height * Noise01(x, z) * fade;
        }

        /// <summary>
        /// Доля рельефа по раскрытию, как <c>RevealPunch</c> в Reveal.hlsl: <paramref name="secondsSincePassed"/> — сколько
        /// секунд назад кольцо прошло точку (≤ 0 — закрыто: 0), дальше рост с перелётом до 1. Перелёт не больше 1.3.
        /// </summary>
        public static float RevealScale(float secondsSincePassed, float punchDuration, float overshoot)
        {
            if (secondsSincePassed <= 0f)
                return 0f;
            var u = Math.Min(1f, secondsSincePassed / Math.Max(punchDuration, 1e-3f)) - 1f;
            var c3 = overshoot + 1f;
            var s = 1f + c3 * u * u * u + overshoot * u * u;
            return Math.Min(s, 1.3f);
        }

        /// <summary>Рельеф под ногами на высоте <paramref name="feetY"/> (верх опоры), м: блок под ногами — этаж ниже.</summary>
        public float UnderFeet(float x, float feetY, float z) =>
            HeightAt(x, (int)Math.Floor(feetY + 0.3f) - 1, z);
    }
}
