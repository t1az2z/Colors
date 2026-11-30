using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Тёплый свет на земле от костров: источники собираются здесь, перед рендером в шейдеры уходят до
    /// <see cref="Max"/> ближайших к игроку (Art/Shaders/GroundGlow.hlsl — считают ColorsAction/Terrain и Foliage).
    /// Вместо прозрачного квада на полу: круглое мягкое пятно по мировым метрам, без артефактов при любом зуме
    /// и изгибе мира, дешевле настоящего света. Квад остаётся только там, где земля не на шейдере мира
    /// (<see cref="TerrainShaded"/> — старые карты высот и неокрашенные воксельные уровни).
    /// </summary>
    public static class GroundGlow
    {
        public const int Max = 4;

        private static readonly int PosId = Shader.PropertyToID("_GroundGlowPos");
        private static readonly int ColorId = Shader.PropertyToID("_GroundGlowColor");
        private static readonly int ParamsId = Shader.PropertyToID("_GroundGlowParams");

        private struct Source
        {
            public Object Owner;
            public Vector3 Position;
            public float Radius;
            public Color Color;
        }

        private static readonly List<Source> sources = new List<Source>();
        private static readonly Vector4[] positions = new Vector4[Max];
        private static readonly Vector4[] colors = new Vector4[Max];
        private static readonly int[] picked = new int[Max];
        private static bool hooked;
        private static bool pushedEmpty;

        /// <summary>Земля уровня рисуется шейдером мира (окрашенный воксельный уровень) — свет считает он.</summary>
        public static bool TerrainShaded { get; set; }

        /// <summary>Добавить или обновить источник (позиция — у пола, плоский мир; цвет — уже с яркостью).</summary>
        public static void Set(Object owner, Vector3 position, float radius, Color color)
        {
            Hook();
            var s = new Source { Owner = owner, Position = position, Radius = Mathf.Max(0.05f, radius), Color = color };
            for (int i = 0; i < sources.Count; i++)
                if (sources[i].Owner == owner)
                {
                    sources[i] = s;
                    return;
                }
            sources.Add(s);
        }

        public static void Remove(Object owner)
        {
            for (int i = sources.Count - 1; i >= 0; i--)
                if (sources[i].Owner == owner || sources[i].Owner == null)
                    sources.RemoveAt(i);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            sources.Clear();
            TerrainShaded = false;
            pushedEmpty = false;
        }

        private static void Hook()
        {
            if (hooked)
                return;
            hooked = true;
            RenderPipelineManager.beginContextRendering += (_, _) => Push();
        }

        private static void Push()
        {
            if (sources.Count == 0)
            {
                if (!pushedEmpty)
                    Shader.SetGlobalVector(ParamsId, Vector4.zero);
                pushedEmpty = true;
                return;
            }

            pushedEmpty = false;
            // Ближайшие к центру изгиба (игроку): простой выбор, источников — единицы.
            var center = CurvedWorld.Center;
            var count = 0;
            for (int i = 0; i < sources.Count; i++)
            {
                if (sources[i].Owner == null)
                    continue;
                var d = (sources[i].Position - center).sqrMagnitude;
                if (count < Max)
                {
                    picked[count++] = i;
                    continue;
                }

                var worst = 0;
                for (int j = 1; j < Max; j++)
                    if ((sources[picked[j]].Position - center).sqrMagnitude > (sources[picked[worst]].Position - center).sqrMagnitude)
                        worst = j;
                if (d < (sources[picked[worst]].Position - center).sqrMagnitude)
                    picked[worst] = i;
            }

            for (int k = 0; k < Max; k++)
            {
                if (k < count)
                {
                    var s = sources[picked[k]];
                    positions[k] = new Vector4(s.Position.x, s.Position.y, s.Position.z, 1f / (s.Radius * s.Radius));
                    colors[k] = new Vector4(s.Color.r, s.Color.g, s.Color.b, 0f);
                }
                else
                {
                    positions[k] = Vector4.zero;
                    colors[k] = Vector4.zero;
                }
            }

            Shader.SetGlobalVectorArray(PosId, positions);
            Shader.SetGlobalVectorArray(ColorId, colors);
            Shader.SetGlobalVector(ParamsId, new Vector4(count, 0f, 0f, 0f));
        }
    }
}
