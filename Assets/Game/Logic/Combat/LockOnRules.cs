using System;
using System.Collections.Generic;

namespace ColorsAction.Combat
{
    /// <summary>Кандидат на фиксацию: позиция цели на плоскости XZ.</summary>
    public readonly struct LockOnCandidate
    {
        public readonly float X;
        public readonly float Z;

        public LockOnCandidate(float x, float z)
        {
            X = x;
            Z = z;
        }
    }

    /// <summary>
    /// Выбор цели для фиксации (без движка). Углы — как у персонажа: yaw = atan2(x, z) в градусах,
    /// поворот вправо увеличивает yaw.
    /// </summary>
    public static class LockOnRules
    {
        /// <summary>
        /// Цель при нажатии фиксации: ближайшая к игроку в радиусе <paramref name="range"/>; направление взгляда не важно.
        /// </summary>
        /// <returns>Индекс кандидата или -1.</returns>
        public static int Pick(float px, float pz, IReadOnlyList<LockOnCandidate> candidates, float range) =>
            Nearest(px, pz, px, pz, candidates, range);

        /// <summary>
        /// Переключение цели по направлению ввода (<paramref name="dirX"/>, <paramref name="dirZ"/> — на плоскости XZ, длина
        /// любая): из целей в радиусе фиксации <paramref name="range"/> от игрока берётся ближайшая к ТЕКУЩЕЙ цели среди тех,
        /// что лежат от неё в этом направлении — в конусе ±<paramref name="cone"/>°. В конусе никого — конус расширяется до
        /// ±90° (полуплоскость). Текущая не выбирается.
        /// </summary>
        /// <returns>Индекс кандидата или -1, если в эту сторону никого нет.</returns>
        public static int SwitchToward(float px, float pz, int current, IReadOnlyList<LockOnCandidate> candidates,
            float dirX, float dirZ, float range, float cone)
        {
            if (current < 0 || current >= candidates.Count)
                return -1;
            var length = (float)Math.Sqrt(dirX * dirX + dirZ * dirZ);
            if (length < 1e-4f)
                return -1;
            dirX /= length;
            dirZ /= length;
            var best = Toward(px, pz, current, candidates, dirX, dirZ, range, cone);
            return best >= 0 || cone >= 90f ? best : Toward(px, pz, current, candidates, dirX, dirZ, range, 90f);
        }

        private static int Toward(float px, float pz, int current, IReadOnlyList<LockOnCandidate> candidates,
            float dirX, float dirZ, float range, float cone)
        {
            var cos = (float)Math.Cos(Math.Min(cone, 90f) * Math.PI / 180.0);
            var cx = candidates[current].X;
            var cz = candidates[current].Z;
            var best = -1;
            var bestDistance = float.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i == current)
                    continue;
                var dx = candidates[i].X - px;
                var dz = candidates[i].Z - pz;
                if (dx * dx + dz * dz > range * range)
                    continue;
                var vx = candidates[i].X - cx;
                var vz = candidates[i].Z - cz;
                var d = (float)Math.Sqrt(vx * vx + vz * vz);
                if (d < 1e-3f)
                    continue;
                // Строго впереди по направлению (на границе ±90° — нет: цель «сбоку» не считается «в эту сторону»).
                var along = (vx * dirX + vz * dirZ) / d;
                if (along < cos || along <= 1e-3f || d >= bestDistance)
                    continue;
                bestDistance = d;
                best = i;
            }

            return best;
        }

        /// <summary>
        /// Цель умерла: фиксация переходит на кандидата, ближайшего к месту гибели (<paramref name="fromX"/>, <paramref name="fromZ"/>),
        /// но только из тех, что в радиусе фиксации <paramref name="range"/> от игрока.
        /// </summary>
        /// <returns>Индекс кандидата или -1 — фиксацию снять.</returns>
        public static int Nearest(float fromX, float fromZ, float px, float pz, IReadOnlyList<LockOnCandidate> candidates, float range)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                var dx = candidates[i].X - px;
                var dz = candidates[i].Z - pz;
                if (dx * dx + dz * dz > range * range)
                    continue;
                var fx = candidates[i].X - fromX;
                var fz = candidates[i].Z - fromZ;
                var d = fx * fx + fz * fz;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                }
            }

            return best;
        }

        public static float Yaw(float dx, float dz) => (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI);

        /// <summary>Кратчайшая разница углов в диапазоне (-180, 180].</summary>
        public static float DeltaAngle(float from, float to)
        {
            var d = (to - from) % 360f;
            if (d > 180f)
                d -= 360f;
            if (d <= -180f)
                d += 360f;
            return d;
        }
    }
}
