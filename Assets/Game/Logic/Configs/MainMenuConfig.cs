using GameCore;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/MainMenu.json — главное меню: кадр камеры у сидящего персонажа (на точке спавна, позже — у костра),
    /// поза «сидит» и переход в игру. Углы — градусы, расстояния — метры.
    /// </summary>
    [Preserve]
    public sealed class MainMenuConfig
    {
        public const string Key = "MainMenu";

        public MainMenuCameraConfig Camera { get; set; } = new MainMenuCameraConfig();
        public MainMenuSitConfig Sit { get; set; } = new MainMenuSitConfig();

        /// <summary>Сколько секунд камера возвращается к обычному виду и персонаж встаёт после «Начать игру».</summary>
        public float StartBlend { get; set; } = 1.4f;

        /// <summary>Сколько секунд проявляется меню при запуске (мир виден сразу).</summary>
        public float FadeIn { get; set; } = 0.6f;

        /// <summary>Скорость времени в паузе (около нуля: мир почти стоит).</summary>
        public float PauseTimeScale { get; set; } = 0.001f;
    }

    [Preserve]
    public sealed class MainMenuCameraConfig
    {
        /// <summary>Угол камеры от лица персонажа: 0 — ровно в лицо, знак — в какую сторону.</summary>
        public float Yaw { get; set; } = -28f;

        /// <summary>Наклон камеры (обычный в игре — около 35).</summary>
        public float Pitch { get; set; } = 14f;

        public float Distance { get; set; } = 5.5f;

        /// <summary>Высота точки взгляда над ногами персонажа.</summary>
        public float LookHeight { get; set; } = 0.6f;

        /// <summary>Сдвиг точки взгляда вбок по экрану, метры: плюс — персонаж уходит вправо (слева — меню).</summary>
        public float ScreenShift { get; set; } = 1.35f;

        /// <summary>Медленное покачивание камеры по горизонтали: амплитуда, градусы, и период, секунды.</summary>
        public float SwayYaw { get; set; } = 2f;
        public float SwayPeriod { get; set; } = 14f;
    }

    /// <summary>Поза «сидит у костра»: куб приседает, чуть клонится вперёд, глаза прикрыты и смотрят вниз.</summary>
    [Preserve]
    public sealed class MainMenuSitConfig
    {
        /// <summary>Сжатие по высоте (&lt;0 — ниже и шире).</summary>
        public float Squash { get; set; } = -0.22f;

        /// <summary>Поклон вперёд, градусы.</summary>
        public float Pitch { get; set; } = 7f;

        /// <summary>Насколько прикрыты глаза, 0..1.</summary>
        public float EyesClosed { get; set; } = 0.45f;

        /// <summary>Взгляд вниз (-1..1, минус — вниз).</summary>
        public float LookDown { get; set; } = -0.15f;

        /// <summary>Подскок при вставании (скорость сжатия пружины).</summary>
        public float StandImpulse { get; set; } = 2.2f;
    }
}
