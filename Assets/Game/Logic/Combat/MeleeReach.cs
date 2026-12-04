using System;

namespace ColorsAction.Combat
{
    /// <summary>
    /// Досягаемость удара ближнего боя по высоте (без движка). Удар достаёт цель, если её тело по высоте перекрывает полосу
    /// атакующего с запасом <see cref="Margin"/> вверх и вниз: на соседней ступени (1 блок) — достаёт, на 2–3 блока
    /// выше или ниже — нет. Высоты лучей проверки стен — <see cref="SightHeights"/>.
    /// </summary>
    public static class MeleeReach
    {
        /// <summary>Запас по высоте над макушкой и под ногами атакующего, м: оружие длиннее тела.</summary>
        public const float Margin = 0.5f;

        /// <summary>
        /// Тело цели [<paramref name="targetBottom"/>, <paramref name="targetTop"/>] перекрывает полосу атакующего
        /// [<paramref name="attackerBottom"/> − запас, <paramref name="attackerTop"/> + запас].
        /// </summary>
        public static bool VerticalOverlap(float attackerBottom, float attackerTop, float targetBottom, float targetTop,
            float margin = Margin)
        {
            return targetBottom < attackerTop + margin && targetTop > attackerBottom - margin;
        }

        /// <summary>
        /// Высоты двух лучей проверки стен: «низкий» — от груди атакующего (в низком коридоре верхний упрётся в потолок),
        /// «высокий» — от уровня, поднятого к центру цели, но не выше макушки + запас (цель на ступень выше: луч идёт
        /// над краем уступа). Для каждого луча — высота у атакующего (from) и у цели (to), обе внутри тел.
        /// </summary>
        public static void SightHeights(float attackerBottom, float attackerTop, float targetBottom, float targetTop,
            out float lowFrom, out float lowTo, out float highFrom, out float highTo, float margin = Margin)
        {
            var attackerHeight = Math.Max(0.01f, attackerTop - attackerBottom);
            lowFrom = attackerBottom + attackerHeight * 0.6f;
            var targetMid = (targetBottom + targetTop) * 0.5f;
            highFrom = Clamp(targetMid, lowFrom, attackerTop + margin * 0.8f);
            lowTo = Inside(lowFrom, targetBottom, targetTop);
            highTo = Inside(highFrom, targetBottom, targetTop);
        }

        /// <summary>Высота <paramref name="y"/>, прижатая внутрь тела [bottom, top] с отступом от краёв.</summary>
        private static float Inside(float y, float bottom, float top)
        {
            var inset = Math.Min(0.15f, (top - bottom) * 0.25f);
            return Clamp(y, bottom + inset, top - inset);
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    }
}
