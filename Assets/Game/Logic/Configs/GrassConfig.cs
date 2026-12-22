using System;
using System.Collections.Generic;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>Цвета травы одной локации (Grass.json <c>regions</c>).</summary>
    [Preserve]
    public sealed class GrassColors
    {
        public string Root { get; set; } = "#3E6B2A";
        public string Tip { get; set; } = "#A9C95C";
        public string Dry { get; set; } = "#C9C46A";
        public float DryShare { get; set; } = 0.15f;
    }

    /// <summary>
    /// Configs/Grass.json — густая трава на поверхностях из <see cref="Surfaces"/> (раскладка — <see cref="Level.GrassLayout"/>,
    /// рисует GrassField через GPU instancing, шейдер ColorsAction/Grass). В открытом поле трава низкая, к подножию стены
    /// (блок карты выше клетки или твёрдый реквизит) растёт до <see cref="HeightWall"/>. Качание на ветру и расступание
    /// под игроком и врагами — в вершинном шейдере. На игру не влияет.
    /// </summary>
    [Preserve]
    public sealed class GrassConfig : IConfigPostLoad
    {
        public const string Key = "Grass";

        /// <summary>Id поверхностей (Surfaces.json), на которых растёт трава.</summary>
        public List<string> Surfaces { get; set; } = new List<string> { "grass" };

        /// <summary>Пучков на клетку при плотности россыпи «обычно» и «густо» (плотность «нет» — без травы).</summary>
        public float Normal { get; set; } = 14f;

        public float Dense { get; set; } = 22f;

        /// <summary>Высота травы в открытом поле и у самой стены, м.</summary>
        public float HeightOpen { get; set; } = 0.25f;

        public float HeightWall { get; set; } = 0.6f;

        /// <summary>На каком расстоянии от стены трава уже как в поле, м.</summary>
        public float WallRadius { get; set; } = 3f;

        /// <summary>Разброс высоты пучка, доля (0.25 — ±25%).</summary>
        public float HeightJitter { get; set; } = 0.25f;

        /// <summary>Разброс высоты каждой травинки внутри пучка, доля (0.2 — ±20%), считается в шейдере.</summary>
        public float BladeHeightJitter { get; set; } = 0.2f;

        /// <summary>Разброс ширины пучка, доля.</summary>
        public float WidthJitter { get; set; } = 0.25f;

        /// <summary>Реквизит ниже этой высоты, м, стеной не считается (камешки, плиты).</summary>
        public float PropWallHeight { get; set; } = 0.5f;

        /// <summary>Отступ пучка от края клетки, м (у обрыва трава не свисает).</summary>
        public float Margin { get; set; } = 0.03f;

        // ------------------------------------------------------------------ вид пучка (меш строит игра)

        /// <summary>Травинок в пучке.</summary>
        public int Blades { get; set; } = 5;

        /// <summary>Ширина травинки у корня, м.</summary>
        public float BladeWidth { get; set; } = 0.05f;

        /// <summary>Радиус пучка, м: на каком расстоянии от центра растут травинки.</summary>
        public float ClumpRadius { get; set; } = 0.09f;

        /// <summary>Наклон травинок наружу, доля высоты.</summary>
        public float Lean { get; set; } = 0.3f;

        /// <summary>Цвет у корня и у кончика (hex), разброс яркости и оттенка между пучками.</summary>
        public string RootColor { get; set; } = "#3E6B2A";

        public string TipColor { get; set; } = "#A9C95C";

        public float ColorJitter { get; set; } = 0.12f;

        /// <summary>Сухие кончики: доля пучков с этим цветом кончика (0 — нет).</summary>
        public string DryColor { get; set; } = "#C9C46A";

        public float DryShare { get; set; } = 0.15f;

        /// <summary>Цвета травы по локациям мира (id региона); без записи — общие.</summary>
        public Dictionary<string, GrassColors> Regions { get; set; } = new Dictionary<string, GrassColors>();

        // ------------------------------------------------------------------ ветер

        /// <summary>Смещение кончика порывом, м.</summary>
        public float Wind { get; set; } = 0.12f;

        /// <summary>Скорость бегущих по полю волн, м/с, и их длина, м.</summary>
        public float WindSpeed { get; set; } = 2.2f;

        public float WindWave { get; set; } = 7f;

        /// <summary>Мелкое дрожание каждой травинки, м.</summary>
        public float WindFlutter { get; set; } = 0.025f;

        /// <summary>Направление ветра в градусах по XZ (0 — к +X, 90 — к +Z).</summary>
        public float WindAngle { get; set; } = 30f;

        // ------------------------------------------------------------------ расступание

        /// <summary>Радиус, в котором трава расступается вокруг игрока, м (враги — свой, см. Radius у толкателя).</summary>
        public float PushRadius { get; set; } = 0.8f;

        /// <summary>Сила: на какую долю высоты кончик уходит в сторону у самого центра.</summary>
        public float PushStrength { get; set; } = 1.1f;

        /// <summary>Сколько держится след, с: трава возвращается не сразу.</summary>
        public float PushTrail { get; set; } = 0.5f;

        /// <summary>Толкатель выше или ниже корня больше чем на это, м, траву не трогает (прыжок над травой).</summary>
        public float PushHeight { get; set; } = 0.9f;

        // ------------------------------------------------------------------ дальность

        /// <summary>До этого расстояния от камеры, м, — вся трава; дальше редеет до <see cref="FarShare"/>.</summary>
        public float NearDistance { get; set; } = 30f;

        /// <summary>Дальше этого расстояния, м, трава не рисуется.</summary>
        public float FarDistance { get; set; } = 70f;

        /// <summary>Доля пучков на дальней границе.</summary>
        public float FarShare { get; set; } = 0.25f;

        public void OnConfigLoaded()
        {
            Surfaces ??= new List<string>();
            Regions ??= new Dictionary<string, GrassColors>();
            Normal = Math.Max(0f, Normal);
            Dense = Math.Max(0f, Dense);
            HeightOpen = Math.Max(0.01f, HeightOpen);
            HeightWall = Math.Max(HeightOpen, HeightWall);
            WallRadius = Math.Max(0.01f, WallRadius);
            HeightJitter = Clamp01(HeightJitter);
            WidthJitter = Clamp01(WidthJitter);
            BladeHeightJitter = Clamp01(BladeHeightJitter);
            Margin = Math.Max(0f, Math.Min(0.45f, Margin));
            Blades = Math.Max(1, Math.Min(12, Blades));
            BladeWidth = Math.Max(0.005f, BladeWidth);
            ClumpRadius = Math.Max(0f, ClumpRadius);
            PushRadius = Math.Max(0.05f, PushRadius);
            PushTrail = Math.Max(0f, PushTrail);
            NearDistance = Math.Max(1f, NearDistance);
            FarDistance = Math.Max(NearDistance + 1f, FarDistance);
            FarShare = Clamp01(FarShare);
            DryShare = Clamp01(DryShare);
        }

        /// <summary>Пучков на клетку при плотности.</summary>
        public float PerCell(Level.ScatterDensity density)
        {
            switch (density)
            {
                case Level.ScatterDensity.None: return 0f;
                case Level.ScatterDensity.Dense: return Dense;
                default: return Normal;
            }
        }

        /// <summary>Высота травы на расстоянии <paramref name="wallDistance"/> м от стены (плавно, smoothstep).</summary>
        public float HeightAt(float wallDistance)
        {
            var t = Clamp01(wallDistance / WallRadius);
            t = t * t * (3f - 2f * t);
            return HeightWall + (HeightOpen - HeightWall) * t;
        }

        /// <summary>Доля пучков куска на расстоянии <paramref name="distance"/> м от камеры (0 — не рисовать).</summary>
        public float ShareAt(float distance)
        {
            if (distance >= FarDistance)
                return 0f;
            if (distance <= NearDistance)
                return 1f;
            var t = (distance - NearDistance) / (FarDistance - NearDistance);
            return 1f + (FarShare - 1f) * t;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
