using ColorsAction.Combat;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Проверка удара ближнего боя по миру: цель по высоте в досягаемости (<see cref="MeleeReach.VerticalOverlap"/>) и
    /// между атакующим и целью нет стен. Стены — геометрия мира (блоки, двери, реквизит с коллайдером); не мешают живые
    /// цели (<see cref="IHittable"/>: враги, части босса, ящики, бочки), тела врагов и босса, осколки, триггеры, игрок.
    /// Лучей два (<see cref="MeleeReach.SightHeights"/>): удар проходит, если свободен хотя бы один.
    /// </summary>
    public static class MeleeLine
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[32];

        /// <summary>Слои, которые проверяются лучом: всё, кроме слоя атакующего/игрока, врагов и осколков.</summary>
        public static int WorldMask(int playerLayer)
        {
            var excluded = (1 << playerLayer) | (1 << Debris.Layer);
            var enemy = EnemyController.EnemyLayer;
            // Без слоя врагов EnemyLayer = 0 (Default) — тогда его не исключаем, иначе луч не увидит уровень.
            if (enemy != 0)
                excluded |= 1 << enemy;
            return ~excluded;
        }

        /// <summary>
        /// Удар от тела атакующего (ноги <paramref name="attackerFeet"/>, высота <paramref name="attackerHeight"/>)
        /// достаёт тело цели (<paramref name="target"/>): по высоте и без стен между ними.
        /// </summary>
        public static bool Reaches(Vector3 attackerFeet, float attackerHeight, Bounds target, int mask)
        {
            var bottom = attackerFeet.y;
            var top = bottom + attackerHeight;
            if (!MeleeReach.VerticalOverlap(bottom, top, target.min.y, target.max.y))
                return false;
            MeleeReach.SightHeights(bottom, top, target.min.y, target.max.y,
                out var lowFrom, out var lowTo, out var highFrom, out var highTo);
            var to = target.center;
            return Clear(new Vector3(attackerFeet.x, lowFrom, attackerFeet.z), new Vector3(to.x, lowTo, to.z), mask)
                   || Clear(new Vector3(attackerFeet.x, highFrom, attackerFeet.z), new Vector3(to.x, highTo, to.z), mask);
        }

        /// <summary>Между точками нет стен (живые цели, тела врагов и триггеры лучу не мешают).</summary>
        public static bool Clear(Vector3 from, Vector3 to, int mask)
        {
            var delta = to - from;
            var length = delta.magnitude;
            if (length < 0.001f)
                return true;
            var count = Physics.RaycastNonAlloc(from, delta / length, Hits, length, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var c = Hits[i].collider;
                if (c == null || Passable(c))
                    continue;
                return false;
            }

            return true;
        }

        private static bool Passable(Collider c)
        {
            return c.GetComponentInParent<IHittable>() != null
                   || c.GetComponentInParent<EnemyController>() != null
                   || c.GetComponentInParent<BossController>() != null
                   || c.GetComponentInParent<PlayerController>() != null;
        }
    }
}
