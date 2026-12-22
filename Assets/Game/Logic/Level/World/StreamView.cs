using System;

namespace ColorsAction.Level
{
    /// <summary>
    /// Что видит камера вдали на изогнутом мире (Camera.json → curvedWorld): чем выше игрок над землёй, тем дальше горизонт
    /// и тем дальше должны быть построены куски. Направление взгляда не важно — ответ одинаков при любом повороте камеры,
    /// поэтому от поворота ничего не догружается. Всё считается уклоном луча вниз от камеры (на сколько метров луч
    /// опускается за метр пути): меньше уклон — выше на экране.
    /// </summary>
    public readonly struct StreamView
    {
        private const float Step = 4f;

        /// <summary>Центр изгиба мира (игрок или точка взгляда отлёта камеры).</summary>
        public readonly float X;
        public readonly float Z;

        /// <summary>Высота камеры и её удаление от центра по горизонтали (камера позади центра), м.</summary>
        public readonly float CameraY;
        public readonly float Back;

        /// <summary>Уклон луча верхнего края кадра (в углу кадра — там он самый пологий).</summary>
        public readonly float TopSlope;

        public readonly float Curvature;
        public readonly float FlatRadius;

        /// <summary>Самая низкая земля мира: от неё считается горизонт.</summary>
        public readonly float GroundY;

        /// <summary>Расстояние от центра до горизонта, м: земля дальше закрыта более близкой.</summary>
        public readonly float Horizon;

        /// <summary>Уклон луча, касающегося земли на горизонте.</summary>
        public readonly float HorizonSlope;

        /// <param name="pitch">Наклон камеры вниз, градусы.</param>
        /// <param name="fieldOfView">Вертикальный угол обзора, градусы.</param>
        public StreamView(float x, float z, float cameraY, float back, float pitch, float fieldOfView, float aspect,
            float curvature, float flatRadius, float groundY)
        {
            X = x;
            Z = z;
            CameraY = cameraY;
            Back = Math.Max(1f, back);
            Curvature = Math.Max(0f, curvature);
            FlatRadius = Math.Max(0f, flatRadius);
            GroundY = groundY;
            var p = pitch * Math.PI / 180.0;
            var t = Math.Tan(fieldOfView * 0.5 * Math.PI / 180.0);
            var ahead = Math.Cos(p) + t * Math.Sin(p);
            TopSlope = (float)((Math.Sin(p) - t * Math.Cos(p)) / Math.Sqrt(ahead * ahead + t * aspect * t * aspect));

            Horizon = float.MaxValue;
            HorizonSlope = 0f;
            if (Curvature <= 0f)
                return;
            // земля опускается квадратично, поэтому уклон сперва убывает, потом растёт — горизонт в минимуме
            var best = float.MaxValue;
            for (var r = 0f; r < 1000f; r += Step)
            {
                var s = Slope(r, groundY);
                if (s >= best)
                    break;
                best = s;
                Horizon = r;
            }

            HorizonSlope = best;
        }

        private StreamView(StreamView v, float raise)
            : this(v.X, v.Z, v.CameraY + raise, v.Back, 0f, 0f, 0f, v.Curvature, v.FlatRadius, v.GroundY)
        {
            TopSlope = v.TopSlope;
        }

        /// <summary>Тот же вид с камерой выше на <paramref name="metres"/> — запас, чтобы прыжок не гонял куски туда-сюда.</summary>
        public StreamView Raised(float metres) => new StreamView(this, metres);

        private float Slope(float r, float y)
        {
            var d = Math.Max(0f, r - FlatRadius);
            return (CameraY - y + Curvature * d * d) / (Back + r);
        }

        /// <summary>
        /// Может ли попасть в кадр что-то высотой от <paramref name="minY"/> до <paramref name="maxY"/> на расстоянии
        /// от <paramref name="near"/> до <paramref name="far"/> м от центра: не выше верхнего края кадра и не за горизонтом
        /// (высокое выглядывает из-за него верхушкой).
        /// </summary>
        public bool Sees(float near, float far, float minY, float maxY)
        {
            for (var r = near; ; r = Math.Min(r + Step, far))
            {
                var hidden = r > Horizon ? HorizonSlope : float.MaxValue;
                if (TopSlope < hidden && Slope(r, minY) >= TopSlope && Slope(r, maxY) < hidden)
                    return true;
                if (r >= far)
                    return false;
            }
        }
    }
}
