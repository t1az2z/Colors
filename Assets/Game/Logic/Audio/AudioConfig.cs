using System.Collections.Generic;
using GameCore;

namespace ColorsAction.Audio
{
    /// <summary>Куда звук относится: громкость эффектов (мир, интерфейс) или музыки.</summary>
    public enum SoundCategory
    {
        /// <summary>Звуки мира и эмбиент: ползунок «Эффекты», приглушаются колесом, паузой и утоплением.</summary>
        World,

        /// <summary>Интерфейс: ползунок «Эффекты», не приглушается.</summary>
        Ui,

        /// <summary>Музыка: ползунок «Музыка».</summary>
        Music
    }

    /// <summary>Как выбрать вариант звука из <see cref="SoundEventConfig.Clips"/>.</summary>
    public enum SoundPick
    {
        /// <summary>Случайный, без повтора подряд.</summary>
        Random,

        /// <summary>По номеру, который даёт код (удар серии, сила трещины).</summary>
        Index,

        /// <summary>Серия монет: номер растёт с каждым звуком и сбрасывается после паузы (<see cref="AudioConfig.CoinSeriesReset"/>).</summary>
        Series
    }

    /// <summary>
    /// Configs/Audio.json — банк звуков: id события → варианты клипов, громкость, разброс высоты, приоритет, категория.
    /// Клип — путь в паке Assets/Game/Sounds без P0/P1 и расширения, например "Player/jump"
    /// (сами клипы собирает <c>SoundLibrary</c>, меню ColorsAction/Audio/Rebuild Sound Library).
    /// </summary>
    [Preserve]
    public sealed class AudioConfig
    {
        public const string Key = "Audio";

        /// <summary>Одновременно звучащих разовых звуков (без музыки и лупов).</summary>
        public int Voices { get; set; } = 24;

        /// <summary>Сколько секунд тишины сбрасывает серию монет на первую ноту.</summary>
        public float CoinSeriesReset { get; set; } = 1.2f;

        /// <summary>Панорама по удалённым звукам: 0 — всё по центру, 1 — полностью в сторону источника.</summary>
        public float Pan { get; set; } = 0.35f;

        /// <summary>На каком расстоянии вбок (метры) панорама доходит до <see cref="Pan"/>.</summary>
        public float PanDistance { get; set; } = 8f;

        public MusicConfig Music { get; set; } = new MusicConfig();

        public MuffleConfig Muffle { get; set; } = new MuffleConfig();

        /// <summary>Фоновые лупы мира по id: ветер, болото, вода.</summary>
        public Dictionary<string, AmbienceLoopConfig> Ambience { get; set; } = new Dictionary<string, AmbienceLoopConfig>();

        public Dictionary<string, SoundEventConfig> Events { get; set; } = new Dictionary<string, SoundEventConfig>();
    }

    [Preserve]
    public sealed class SoundEventConfig
    {
        /// <summary>Варианты клипов ("Player/footstep_01").</summary>
        public string[] Clips { get; set; } = new string[0];

        public float Volume { get; set; } = 1f;

        /// <summary>Разброс высоты ± (0.05 — 0.95…1.05).</summary>
        public float Pitch { get; set; } = 0.05f;

        /// <summary>Приоритет 0..100: при нехватке голосов вытесняется самый низкий; новый звук ниже всех занятых не играет.</summary>
        public int Priority { get; set; } = 50;

        public SoundCategory Category { get; set; } = SoundCategory.World;

        public SoundPick Pick { get; set; } = SoundPick.Random;

        /// <summary>Сколько копий этого звука одновременно; 0 — без ограничения. Лишняя вытесняет самую старую.</summary>
        public int MaxInstances { get; set; }

        /// <summary>Не чаще раза в столько секунд (реальное время).</summary>
        public float Cooldown { get; set; }

        /// <summary>Задержка перед звуком, секунды реального времени (перезарядка после выстрела).</summary>
        public float Delay { get; set; }

        /// <summary>
        /// Пропустить начало клипа, секунды: тихий заход перед ударом (залп осколков босса) — звук совпадает с событием.
        /// </summary>
        public float Start { get; set; }

        /// <summary>
        /// Звук с точкой в мире тише с расстоянием от игрока: полный до <see cref="MinDistance"/>, тишина с <see cref="MaxDistance"/>.
        /// 0 — без затухания. Звуки 2D, затухание и панорама считаются кодом (дёшево для веба).
        /// </summary>
        public float MaxDistance { get; set; }

        public float MinDistance { get; set; } = 3f;

        /// <summary>Зациклить (удержание заряда): звучит, пока код не остановит его ручкой.</summary>
        public bool Loop { get; set; }

        /// <summary>Не приглушать колесом, паузой и утоплением (сам звук утопления, предупреждения).</summary>
        public bool IgnoreMuffle { get; set; }

        /// <summary>
        /// Доиграть, даже если сцену перезагрузили (старт из главного меню: «Новая игра» поверх сохранения перезапускает мир).
        /// Звучит отдельным источником вне пула голосов, без приглушения.
        /// </summary>
        public bool SurviveReload { get; set; }

        /// <summary>
        /// Луп-источник (<c>AddEmitter</c>, костёр): высота плавно гуляет ± столько (0.03 — 0.97…1.03), чтобы короткий луп
        /// не звучал одинаково. Своя высота каждого источника — из <see cref="Pitch"/> (разброс на старте).
        /// </summary>
        public float PitchDrift { get; set; }

        /// <summary>Луп-источник: громкость плавно гуляет ± эта доля (0.2 — 80…120 %, сверху не громче 1).</summary>
        public float VolumeDrift { get; set; }

        /// <summary>Скорость колебаний <see cref="PitchDrift"/>/<see cref="VolumeDrift"/>, раз в секунду (0.2 — волна ~5 с).</summary>
        public float DriftSpeed { get; set; } = 0.2f;
    }

    [Preserve]
    public sealed class MusicConfig
    {
        /// <summary>Тема главного меню; пусто — без музыки (звучит только эмбиент меню, <see cref="AmbienceLoopConfig.Menu"/>).</summary>
        public string Menu { get; set; } = "Music/menu_theme_loop";

        /// <summary>Тема исследования (в игре).</summary>
        public string Exploration { get; set; } = "Music/exploration_theme_loop";

        public float Volume { get; set; } = 0.7f;

        /// <summary>Секунды перехода между темами.</summary>
        public float Crossfade { get; set; } = 2f;

        /// <summary>
        /// Боевой слой поверх темы исследования (той же длины): стартует с ней в один dspTime и звучит всегда,
        /// но вне боя на нуле; пусто — слоя нет.
        /// </summary>
        public string CombatLayer { get; set; } = "combat_layer_loop_v2";

        /// <summary>Громкость боевого слоя относительно темы.</summary>
        public float CombatVolume { get; set; } = 1f;

        /// <summary>Секунды проявления слоя, когда враг заметил игрока.</summary>
        public float CombatFadeIn { get; set; } = 0.75f;

        /// <summary>Секунды затухания слоя после конца боя (нет агрессивных врагов).</summary>
        public float CombatFadeOut { get; set; } = 4f;

        /// <summary>
        /// Темы боя с боссом по стадиям: в бою с боссом глушат остальную музыку (и боевой слой), стадии переключаются
        /// между собой. Тема начинается, когда босс поднимается. Стадии — части одной темы одинаковой длины
        /// (Sounds/BossBattle): следующая вступает с того же места, что звучала предыдущая, — переход в такт.
        /// </summary>
        public string[] BossPhases { get; set; } = { "boss_phase_1_loop", "boss_phase_2_loop" };

        /// <summary>
        /// Костёр перед боссом (галочка в редакторе уровней): ближе этого к нему музыки нет, только эмбиент — и в игре,
        /// и в главном меню у этого костра. Кубы.
        /// </summary>
        public float BossBonfireRadius { get; set; } = 8f;

        /// <summary>Тема стадии <paramref name="phase"/> (1, 2…); нет такой — последняя, тем нет — null.</summary>
        public string BossTheme(int phase)
        {
            if (BossPhases == null || BossPhases.Length == 0)
                return null;
            var i = phase - 1;
            return BossPhases[i < 0 ? 0 : i >= BossPhases.Length ? BossPhases.Length - 1 : i];
        }

        /// <summary>Тема сцены подбора предмета (Tools/Audio/make_pickup_theme.py): играет со старта сцены поверх приглушённой музыки.</summary>
        public string PickupTheme { get; set; } = "Music/pickup_theme";

        /// <summary>Громкость темы подбора относительно музыки.</summary>
        public float PickupThemeVolume { get; set; } = 1f;

        /// <summary>За сколько секунд тема исследования и боевой слой уходят в начале сцены подбора и возвращаются после.</summary>
        public float CinematicFadeOut { get; set; } = 0.3f;
        public float CinematicFadeIn { get; set; } = 1.5f;
    }

    /// <summary>
    /// «Глухой» мир (колесо оружия, пауза, утопление): без AudioMixer и фильтров (WebGL их не умеет) —
    /// звуки мира тише и чуть ниже, музыка немного тише.
    /// </summary>
    [Preserve]
    public sealed class MuffleConfig
    {
        public float WorldVolume { get; set; } = 0.4f;
        public float WorldPitch { get; set; } = 0.93f;
        public float MusicVolume { get; set; } = 0.6f;

        /// <summary>Секунды перехода в глухой мир и обратно.</summary>
        public float Fade { get; set; } = 0.15f;
    }

    [Preserve]
    public sealed class AmbienceLoopConfig
    {
        public string Clip { get; set; }
        public float Volume { get; set; } = 0.3f;

        /// <summary>Громкость задаёт игра (вода — по близости к поверхности); иначе луп звучит всегда.</summary>
        public bool Driven { get; set; }

        /// <summary>Эмбиент главного меню (волны): звучит только в меню, после старта игры гаснет; лупы мира — наоборот.</summary>
        public bool Menu { get; set; }

        /// <summary>Громкость плавно гуляет ± эта доля (0.35 — наплывы 65…135 %, сверху не громче 1): короткий луп не монотонный.</summary>
        public float VolumeDrift { get; set; }

        /// <summary>Высота плавно гуляет ± столько (0.04 — 0.96…1.04): повторы лупа не совпадают по ритму.</summary>
        public float PitchDrift { get; set; }

        /// <summary>Скорость колебаний, раз в секунду (0.07 — наплыв ~14 с, с неровным вторым колебанием).</summary>
        public float DriftSpeed { get; set; } = 0.1f;
    }
}
