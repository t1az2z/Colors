using System;
using System.Collections.Generic;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/RegionMoods.json — настроение локаций мира: у каждого региона (id из Configs/World/World.json) свой свет,
    /// небо и туман (пресет атмосферы), своя земля (<see cref="RegionMood.Paint"/>), частицы у земли и фоновые звуки.
    /// Между локациями настроение смешивается плавно (<see cref="Level.RegionMoodBlend"/>). Регион без записи — общий
    /// вид сцены. Карты не из регионов настроений не имеют.
    /// </summary>
    [Preserve]
    public sealed class RegionMoodsConfig : IConfigPostLoad
    {
        public const string Key = "RegionMoods";

        /// <summary>Ширина перехода между локациями, м: по половине в каждую сторону от границы.</summary>
        public float Band { get; set; } = 24f;

        /// <summary>Сглаживание по времени, с: рывок точки взгляда (сцена, прыжок) не дёргает свет.</summary>
        public float SmoothSeconds { get; set; } = 1.5f;

        /// <summary>Точка сместилась за кадр дальше этого, м, — перенос (костёр, возрождение): настроение сразу новое.</summary>
        public float SnapDistance { get; set; } = 30f;

        /// <summary>Общий вид облаков; силу тени задаёт локация (<see cref="RegionMood.Clouds"/>).</summary>
        public CloudsConfig Clouds { get; set; } = new CloudsConfig();

        public Dictionary<string, RegionMood> Regions { get; set; } = new Dictionary<string, RegionMood>();

        public RegionMood Of(string region) => region != null && Regions.TryGetValue(region, out var m) ? m : null;

        public void OnConfigLoaded()
        {
            Band = Math.Max(1f, Band);
            SmoothSeconds = Math.Max(0f, SmoothSeconds);
            SnapDistance = Math.Max(1f, SnapDistance);
            Clouds ??= new CloudsConfig();
            Clouds.Validate();
            Regions ??= new Dictionary<string, RegionMood>();
            foreach (var kv in Regions)
            {
                if (kv.Value == null)
                    throw new InvalidOperationException($"region mood '{kv.Key}' is empty");
                kv.Value.Validate(kv.Key);
            }
        }
    }

    /// <summary>Тени облаков от солнца: размер, скорость и густота одни на весь мир (облака не прыгают на границе).</summary>
    [Preserve]
    public sealed class CloudsConfig
    {
        /// <summary>Размер крупного облака поперёк, м.</summary>
        public float CloudSize { get; set; } = 14f;

        /// <summary>Скорость ветра, м/с.</summary>
        public float Speed { get; set; } = 1.2f;

        /// <summary>Доля неба под облаками, 0..1.</summary>
        public float Cover { get; set; } = 0.45f;

        /// <summary>Мягкость края, 0.02..0.5.</summary>
        public float Softness { get; set; } = 0.08f;

        internal void Validate()
        {
            CloudSize = Math.Max(1f, CloudSize);
            Cover = Math.Max(0f, Math.Min(1f, Cover));
            Softness = Math.Max(0.02f, Math.Min(0.5f, Softness));
        }
    }

    /// <summary>Настроение одной локации.</summary>
    [Preserve]
    public sealed class RegionMood
    {
        /// <summary>Ключ пресета атмосферы (Resources, например «Moods/Mood_Hub»); пусто — пресет сцены.</summary>
        public string Atmosphere { get; set; }

        /// <summary>Сила теней от облаков, 0..1: сколько прямого солнца съедает облако. 0 — нет (ночь, пасмурно).</summary>
        public float Clouds { get; set; }

        /// <summary>
        /// Замена поверхностей карты на свои: id из карты → id из Surfaces.json (и верх, и тело блока). Карты остаются
        /// с общими «трава», «камень», «земля», вид локации меняется здесь.
        /// </summary>
        public Dictionary<string, string> Paint { get; set; } = new Dictionary<string, string>();

        /// <summary>
        /// То же, но только для тела столбца, чей верх — другая поверхность (склон под травой или дорожкой); id нет
        /// здесь — берётся <see cref="Paint"/>. Так камень стен отличается от скал: у Церкви стены кирпичные, обрывы — нет.
        /// </summary>
        public Dictionary<string, string> PaintBody { get; set; } = new Dictionary<string, string>();

        /// <summary>Частицы над раскрытой землёй.</summary>
        public List<MoodFx> Fx { get; set; } = new List<MoodFx>();

        /// <summary>Фоновые лупы (Audio.json ambience, driven) → громкость 0..1 в глубине локации.</summary>
        public Dictionary<string, float> Ambience { get; set; } = new Dictionary<string, float>();

        /// <summary>Редкие разовые звуки (сова).</summary>
        public List<MoodSound> Sounds { get; set; } = new List<MoodSound>();

        /// <summary>Дождь над локацией; null — сухо.</summary>
        public MoodRain Rain { get; set; }

        /// <summary>Вспышки молний; null — нет.</summary>
        public MoodLightning Lightning { get; set; }

        internal void Validate(string region)
        {
            Rain?.Validate(region);
            Lightning?.Validate();
            Clouds = Math.Max(0f, Math.Min(1f, Clouds));
            Paint ??= new Dictionary<string, string>();
            PaintBody ??= new Dictionary<string, string>();
            Fx ??= new List<MoodFx>();
            Ambience ??= new Dictionary<string, float>();
            Sounds ??= new List<MoodSound>();
            foreach (var fx in Fx)
                fx.Validate(region);
            foreach (var s in Sounds)
            {
                if (string.IsNullOrEmpty(s.Event))
                    throw new InvalidOperationException($"region mood '{region}': sound without event");
                s.MinDelay = Math.Max(0.5f, s.MinDelay);
                s.MaxDelay = Math.Max(s.MinDelay, s.MaxDelay);
            }
        }
    }

    /// <summary>
    /// Один вид частиц локации (огоньки, клочья тумана): рождаются вокруг точки взгляда над раскрытыми столбцами своего
    /// региона. Рисует AmbientFx.
    /// </summary>
    [Preserve]
    public sealed class MoodFx
    {
        /// <summary>Материал частиц (Resources).</summary>
        public string Material { get; set; }

        /// <summary>Цвет (hex) и непрозрачность в середине жизни.</summary>
        public string Color { get; set; } = "#FFFFFF";

        public float Alpha { get; set; } = 1f;

        /// <summary>Сколько частиц живёт разом (на телефоне — половина).</summary>
        public int Count { get; set; } = 20;

        public float MinLife { get; set; } = 4f;
        public float MaxLife { get; set; } = 8f;
        public float MinSize { get; set; } = 0.1f;
        public float MaxSize { get; set; } = 0.2f;

        /// <summary>Высота рождения над землёй, м.</summary>
        public float MinHeight { get; set; } = 0.3f;

        public float MaxHeight { get; set; } = 1.5f;

        /// <summary>Радиус вокруг точки взгляда, м.</summary>
        public float Radius { get; set; } = 20f;

        /// <summary>Скорость дрейфа по ветру и вверх, м/с.</summary>
        public float Drift { get; set; } = 0.2f;

        public float Rise { get; set; }

        /// <summary>Блуждание (шум скорости), м/с.</summary>
        public float Wander { get; set; }

        /// <summary>Вращение, градусов в секунду в обе стороны (листья).</summary>
        public float Spin { get; set; }

        /// <summary>Лежит плашмя (туман над землёй), а не лицом к камере.</summary>
        public bool Flat { get; set; }

        internal void Validate(string region)
        {
            if (string.IsNullOrEmpty(Material))
                throw new InvalidOperationException($"region mood '{region}': fx without material");
            if (!Level.SurfaceColor.TryParse(Color, out _))
                throw new InvalidOperationException($"region mood '{region}': fx color '{Color}' is not #RRGGBB");
            Count = Math.Max(0, Math.Min(256, Count));
            MinLife = Math.Max(0.1f, MinLife);
            MaxLife = Math.Max(MinLife, MaxLife);
            MaxSize = Math.Max(MinSize, MaxSize);
            MaxHeight = Math.Max(MinHeight, MaxHeight);
            Radius = Math.Max(1f, Radius);
        }
    }

    /// <summary>
    /// Мелкий дождь локации: идёт и над нераскрытым миром. Рисует RainFx, капли и круги — материалы Fx/RainDrop и Fx/RainSplash.
    /// </summary>
    [Preserve]
    public sealed class MoodRain
    {
        /// <summary>Капель в секунду вокруг точки взгляда.</summary>
        public float Rate { get; set; } = 260f;

        public string Color { get; set; } = "#B8C8E8";
        public float Alpha { get; set; } = 0.4f;

        /// <summary>Радиус вокруг точки взгляда и высота, с которой падают капли, м.</summary>
        public float Radius { get; set; } = 16f;

        public float Height { get; set; } = 8f;

        /// <summary>Скорость падения и снос ветром, м/с.</summary>
        public float Speed { get; set; } = 11f;

        public float Wind { get; set; } = 0.8f;

        /// <summary>Толщина и длина капли, м.</summary>
        public float Width { get; set; } = 0.025f;

        public float Length { get; set; } = 0.35f;

        /// <summary>Фоновый луп дождя (Audio.json ambience, driven): громкость — от доли дождливой земли вокруг.</summary>
        public string Sound { get; set; }

        /// <summary>Где сухо, хотя это та же локация: прямоугольники мира «minX,minZ,maxX,maxZ» (клетки).</summary>
        public List<string> Except { get; set; } = new List<string>();

        private readonly List<float[]> dry = new List<float[]>();

        public bool IsExcluded(float x, float z)
        {
            foreach (var r in dry)
                if (x >= r[0] && z >= r[1] && x < r[2] && z < r[3])
                    return true;
            return false;
        }

        internal void Validate(string region)
        {
            if (!Level.SurfaceColor.TryParse(Color, out _))
                throw new InvalidOperationException($"region mood '{region}': rain color '{Color}' is not #RRGGBB");
            Rate = Math.Max(1f, Math.Min(2000f, Rate));
            Radius = Math.Max(1f, Radius);
            Height = Math.Max(1f, Height);
            Speed = Math.Max(1f, Speed);
            Width = Math.Max(0.005f, Width);
            Length = Math.Max(Width, Length);
            dry.Clear();
            foreach (var text in Except ?? new List<string>())
            {
                var parts = text.Split(',');
                var r = new float[4];
                var ok = parts.Length == 4;
                for (int i = 0; ok && i < 4; i++)
                    ok = float.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r[i]);
                if (!ok || r[0] >= r[2] || r[1] >= r[3])
                    throw new InvalidOperationException($"region mood '{region}': rain except '{text}' is not minX,minZ,maxX,maxZ");
                dry.Add(r);
            }
        }
    }

    /// <summary>Зарницы и далёкий гром (<see cref="Level.Lightning"/>).</summary>
    [Preserve]
    public sealed class MoodLightning
    {
        /// <summary>Пауза между вспышками, с.</summary>
        public float MinDelay { get; set; } = 9f;

        public float MaxDelay { get; set; } = 24f;

        /// <summary>Яркость вспышки, 0..1.</summary>
        public float Strength { get; set; } = 0.8f;

        /// <summary>Гром — событие Audio.json, через сколько секунд после вспышки.</summary>
        public string Thunder { get; set; }

        public float MinThunder { get; set; } = 1.5f;
        public float MaxThunder { get; set; } = 4f;

        internal void Validate()
        {
            MinDelay = Math.Max(4f, MinDelay);
            MaxDelay = Math.Max(MinDelay, MaxDelay);
            Strength = Math.Max(0f, Math.Min(1f, Strength));
            MinThunder = Math.Max(0f, MinThunder);
            MaxThunder = Math.Max(MinThunder, MaxThunder);
        }
    }

    [Preserve]
    public sealed class MoodSound
    {
        /// <summary>Событие Audio.json.</summary>
        public string Event { get; set; }

        /// <summary>Пауза между звуками, с.</summary>
        public float MinDelay { get; set; } = 12f;

        public float MaxDelay { get; set; } = 30f;
    }
}
