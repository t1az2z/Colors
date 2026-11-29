using System;
using System.Collections.Generic;
using ColorsAction.Level;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Запись Configs/Surfaces.json — именованная поверхность для раскраски арт-слоя (трава, камень, песок).
    /// На карте блок хранит только id (<see cref="Block.Surface"/>), всё остальное — здесь. На игру не влияет.
    /// </summary>
    [Preserve]
    public sealed class SurfaceConfig : IIdentified, IConfigPostLoad
    {
        public string Id { get; set; }
        public string Name { get; set; }

        /// <summary>Цвет значка в редакторе (hex). Только значок: в игре вид задают <see cref="Top"/> и <see cref="Side"/>.</summary>
        public string Icon { get; set; } = "#9EA0A6";

        /// <summary>Ключ вида верха (текстура или материал темы); пусто — грейбокс.</summary>
        public string Top { get; set; }

        /// <summary>Ключ вида боков блока под покрашенным верхом (у травы — земля); пусто — как <see cref="Top"/>.</summary>
        public string Side { get; set; }

        /// <summary>Правило россыпи; null — у поверхности россыпи нет.</summary>
        public ScatterRule Scatter { get; set; }

        public void OnConfigLoaded()
        {
            if (string.IsNullOrEmpty(Name))
                Name = Id;
            Scatter?.Validate(Id);
        }
    }

    /// <summary>
    /// Что рассыпается по поверхности и сколько. Карта задаёт на клетку только плотность (<see cref="ScatterDensity"/>),
    /// раскладка внутри клетки считается в игре детерминированно от координат клетки.
    /// </summary>
    [Preserve]
    public sealed class ScatterRule
    {
        /// <summary>Что рассыпать, с весами.</summary>
        public List<ScatterItem> Items { get; set; } = new List<ScatterItem>();

        /// <summary>Среднее число штук на клетку при плотности «обычно».</summary>
        public float Normal { get; set; } = 1f;

        /// <summary>Среднее число штук на клетку при плотности «густо».</summary>
        public float Dense { get; set; } = 3f;

        /// <summary>Разброс масштаба каждой штуки.</summary>
        public float MinScale { get; set; } = 0.8f;

        public float MaxScale { get; set; } = 1.2f;

        /// <summary>Среднее число штук на клетку для плотности.</summary>
        public float PerCell(ScatterDensity density)
        {
            switch (density)
            {
                case ScatterDensity.None: return 0f;
                case ScatterDensity.Dense: return Math.Max(0f, Dense);
                default: return Math.Max(0f, Normal);
            }
        }

        internal void Validate(string surface)
        {
            Items ??= new List<ScatterItem>();
            if (Items.Count == 0)
                throw new InvalidOperationException($"surface '{surface}': scatter.items is empty");
            foreach (var item in Items)
            {
                if (item == null || string.IsNullOrEmpty(item.Asset))
                    throw new InvalidOperationException($"surface '{surface}': scatter item without asset");
            }

            if (MaxScale < MinScale)
                throw new InvalidOperationException($"surface '{surface}': scatter maxScale < minScale");
        }
    }

    [Preserve]
    public sealed class ScatterItem
    {
        /// <summary>Ключ ассета (как пути префабов в остальных конфигах).</summary>
        public string Asset { get; set; }

        /// <summary>Относительная частота среди <see cref="ScatterRule.Items"/>.</summary>
        public float Weight { get; set; } = 1f;
    }

    /// <summary>
    /// Запись Configs/Props.json — тип реквизита. На карте реквизит хранит id типа и номер варианта
    /// (<see cref="LevelProp"/>), проходимость и размер по умолчанию — здесь.
    /// </summary>
    [Preserve]
    public sealed class PropConfig : IIdentified, IConfigPostLoad
    {
        public string Id { get; set; }
        public string Name { get; set; }

        /// <summary>Группа в палитре редактора (растения, камни, постройки).</summary>
        public string Category { get; set; }

        /// <summary>Цвет коробки-заглушки в веб-редакторе (hex).</summary>
        public string Icon { get; set; } = "#9EA0A6";

        /// <summary>
        /// Мешает проходу: в игре серый блок с коллайдером, в карте пути врагов — препятствие (<see cref="PropBoxes"/>),
        /// для редакторов занимает целые клетки (<see cref="PropRules.Cells"/>), поворот по 90°.
        /// false — декоративный: проходим, поворот по 15°.
        /// </summary>
        public bool Blocking { get; set; }

        /// <summary>Размер по умолчанию "w,d,h", м, шаг 0.25 (W по X и D по Z при yaw 0).</summary>
        public string Size { get; set; } = "1,1,1";

        /// <summary>Сколько вариантов ассета (номера 0..Variants−1).</summary>
        public int Variants { get; set; } = 1;

        /// <summary>Ключ ассета; вариант i — <c>{Asset}_{i}</c>.</summary>
        public string Asset { get; set; }

        /// <summary>Разобранный <see cref="Size"/>.</summary>
        public PropSize SizeValue { get; private set; } = new PropSize(1f, 1f, 1f);

        public void OnConfigLoaded()
        {
            if (string.IsNullOrEmpty(Name))
                Name = Id;
            Variants = Math.Max(1, Variants);
            SizeValue = PropSize.Parse(string.IsNullOrEmpty(Size) ? "1,1,1" : Size).Snapped();
        }

        /// <summary>Ключ ассета варианта.</summary>
        public string AssetFor(int variant) => $"{Asset}_{Math.Max(0, Math.Min(Variants - 1, variant))}";
    }
}
