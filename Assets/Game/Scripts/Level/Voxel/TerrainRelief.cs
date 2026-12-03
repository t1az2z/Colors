using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Неровный верх раскрытых блоков текущего уровня (Logic <see cref="TopRelief"/>, Reveal.json edges.relief).
    /// Ставит LevelBuilder до сборки меша: меш (<see cref="VoxelMesher"/>) делит верх держащих клеток сеткой, шейдер
    /// Terrain поднимает её (глобальная _TopRelief). Коллизия и навигация кубические — персонажи сдвигают только вид
    /// (<see cref="Offset"/>, сглаживание — <see cref="Smooth"/>), трава и россыпь ставятся на рельеф при сборке.
    /// </summary>
    public static class TerrainRelief
    {
        private static readonly int ReliefId = Shader.PropertyToID("_TopRelief");

        public static TopRelief Current { get; private set; }

        public static void Set(TopRelief relief)
        {
            Current = relief != null && relief.Enabled ? relief : null;
            Shader.SetGlobalVector(ReliefId, new Vector4(Current != null ? Current.Height : 0f, 0f, 0f, 0f));
        }

        /// <summary>Высота рельефа полностью раскрытого верха под точкой (без панча), м. Нет рельефа — 0.</summary>
        public static float HeightAt(float x, float floorTop, float z) =>
            Current == null ? 0f : Current.HeightAt(x, Mathf.RoundToInt(floorTop) - 1, z);

        /// <summary>Подъём вида персонажа, стоящего ногами в <paramref name="feet"/>: рельеф × доля раскрытия, м.</summary>
        public static float Offset(Vector3 feet)
        {
            if (Current == null)
                return 0f;
            var h = Current.UnderFeet(feet.x, feet.y, feet.z);
            if (h <= 0f)
                return 0f;
            var view = WorldRevealView.Current;
            return view == null ? h : h * view.ReliefScale(feet.x, Mathf.Floor(feet.y + 0.3f), feet.z);
        }

        /// <summary>
        /// Сглаженный подъём вида: на земле тянется к <see cref="Offset"/>, в воздухе — к 0. Шаг рельефа под ногами
        /// не дёргает модель.
        /// </summary>
        public static float Smooth(float current, Vector3 feet, bool grounded, float dt)
        {
            var target = grounded ? Offset(feet) : 0f;
            return Mathf.Lerp(current, target, 1f - Mathf.Exp(-dt * 14f));
        }
    }
}
