using System;
using System.Collections.Generic;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/Foliage.json — палитра листвы: цвет листьев задаёт она, а не текстура (сезон меняется одной правкой).
    /// Красит листья кита руин замка (плющ, лианы, опавшие листья) всегда, листву кита природы (деревья, кусты) —
    /// если <see cref="KitLeaves"/>. Каждое дерево, куст и плеть берёт свой оттенок по месту, у кита замка ещё и каждый
    /// лист в грозди — свой. Шейдер ColorsAction/Foliage (FoliageLeafColor), глобалы ставит FoliagePalette.
    /// </summary>
    [Preserve]
    public sealed class FoliageConfig : IConfigPostLoad
    {
        public const string Key = "Foliage";

        /// <summary>Три цвета палитры (hex): оттенок идёт от первого через второй к третьему и обратно.</summary>
        public List<string> Palette { get; set; } = new List<string> { "#9E2A14", "#D9531A", "#E3A21A" };

        /// <summary>Красить палитрой и листву кита природы (деревья, кусты); false — у неё свои зелёные текстуры.</summary>
        public bool KitLeaves { get; set; } = true;

        /// <summary>Разброс оттенка между штуками: 0 — все одного цвета (первого), 1 — по всей палитре.</summary>
        public float Spread { get; set; } = 1f;

        /// <summary>
        /// Палитры по локациям мира (id региона из Configs/World/World.json → три цвета hex): листва региона берёт свою
        /// палитру вместо <see cref="Palette"/>. Регион без записи и карты не из регионов — общая палитра.
        /// </summary>
        public Dictionary<string, List<string>> Regions { get; set; } = new Dictionary<string, List<string>>();

        public void OnConfigLoaded()
        {
            if (Palette == null || Palette.Count == 0)
                Palette = new List<string> { "#9E2A14", "#D9531A", "#E3A21A" };
            while (Palette.Count < 3)
                Palette.Add(Palette[Palette.Count - 1]);
            Spread = Math.Max(0f, Spread);
            Regions ??= new Dictionary<string, List<string>>();
            foreach (var colors in Regions.Values)
            {
                if (colors == null)
                    continue;
                if (colors.Count == 0)
                    colors.AddRange(Palette);
                while (colors.Count < 3)
                    colors.Add(colors[colors.Count - 1]);
            }
        }
    }
}
