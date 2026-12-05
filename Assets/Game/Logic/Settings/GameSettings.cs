using System;
using System.Collections.Generic;
using GameCore;

namespace ColorsAction.Settings
{
    /// <summary>
    /// Настройки игрока (меню «Настройки»): звук, вибрация, экран, V-Sync, ограничение FPS. Хранит и применяет их платформа
    /// (<see cref="IGamePlatform"/>), в Unity — файл settings.json в Application.persistentDataPath.
    /// </summary>
    [Preserve]
    public sealed class GameSettings
    {
        /// <summary>Шаг громкости в меню.</summary>
        public const float VolumeStep = 0.1f;

        /// <summary>Варианты ограничения FPS; 0 — без ограничения.</summary>
        public static readonly int[] FrameRateOptions = { 30, 60, 120, 144, 0 };

        /// <summary>Общая громкость 0..1.</summary>
        public float MasterVolume { get; set; } = 0.6f;

        /// <summary>Громкость музыки 0..1 (категория Music звука).</summary>
        public float MusicVolume { get; set; } = 0.5f;

        /// <summary>Громкость эффектов 0..1: звуки мира, эмбиент и интерфейс.</summary>
        public float EffectsVolume { get; set; } = 0.4f;

        /// <summary>
        /// Сила вибрации геймпада (Configs/Rumble.json <c>levels</c>). Старое поле <c>Vibration</c> (вкл/выкл) в файле
        /// настроек больше не читается — после обновления вибрация «Средняя».
        /// </summary>
        public VibrationLevel VibrationLevel { get; set; } = VibrationLevel.Medium;

        /// <summary>Схема управления геймпада: основная или альтернативная (камера на правом стике, бег на L2, D-pad — активный слот).</summary>
        public PadScheme PadScheme { get; set; } = PadScheme.Main;

        /// <summary>Инверсия поворота камеры (кнопки, клавиши и правый стик крутят камеру в другую сторону).</summary>
        public bool InvertCamera { get; set; }

        /// <summary>
        /// Экспериментальная свободная камера: вместо четырёх углов камера вращается плавно, пока держат поворот
        /// (бамперы и Q/E в «Тип 1», правый стик в «Тип 2»), а при фиксации на цели сама следит за целью.
        /// </summary>
        public bool FreeCamera { get; set; }

        /// <summary>Шаг скорости поворота камеры в меню.</summary>
        public const float CameraSpeedStep = 0.1f;

        /// <summary>Скорость поворота камеры по умолчанию — 40% от наибольшей (скорости из Camera.json).</summary>
        public const float DefaultCameraSpeed = 0.4f;

        /// <summary>
        /// Скорость поворота камеры 0.1..1 (в меню 10–100%): и у шага на 90° (быстрее доворачивает), и у свободной камеры.
        /// Числа Camera.json соответствуют <see cref="DefaultCameraSpeed"/>.
        /// </summary>
        public float CameraSpeed { get; set; } = DefaultCameraSpeed;

        /// <summary>Множитель к скоростям камеры из Camera.json: 1 — как по умолчанию (40%), 2.5 — наибольшая.</summary>
        public float CameraSpeedScale => CameraSpeedValue(CameraSpeed) / DefaultCameraSpeed;

        /// <summary>Разрешение экрана; 0 — родное разрешение монитора.</summary>
        public int ResolutionWidth { get; set; }

        public int ResolutionHeight { get; set; }

        /// <summary>Режим экрана: в окне, окно без рамки на весь экран, полный экран.</summary>
        public DisplayMode DisplayMode { get; set; } = DisplayMode.Borderless;

        /// <summary>Ограничение FPS; 0 — без ограничения.</summary>
        public int FrameRateLimit { get; set; } = 60;

        /// <summary>
        /// Вертикальная синхронизация: кадры — по частоте монитора, без разрывов. Пока она включена, Unity не слушает
        /// <see cref="FrameRateLimit"/> (Application.targetFrameRate) — строка ограничения FPS в меню неактивна.
        /// </summary>
        public bool VSync { get; set; }

        public GameSettings Clone() => (GameSettings)MemberwiseClone();

        /// <summary>Все значения совпадают (есть ли что применять в меню настроек).</summary>
        public bool SameAs(GameSettings other) =>
            other != null && Math.Abs(MasterVolume - other.MasterVolume) < 0.0001f && Math.Abs(MusicVolume - other.MusicVolume) < 0.0001f
            && Math.Abs(EffectsVolume - other.EffectsVolume) < 0.0001f && VibrationLevel == other.VibrationLevel
            && PadScheme == other.PadScheme && InvertCamera == other.InvertCamera && FreeCamera == other.FreeCamera
            && Math.Abs(CameraSpeed - other.CameraSpeed) < 0.0001f
            && ResolutionWidth == other.ResolutionWidth && ResolutionHeight == other.ResolutionHeight
            && DisplayMode == other.DisplayMode && FrameRateLimit == other.FrameRateLimit && VSync == other.VSync;

        /// <summary>Привести значения в допустимые пределы (файл могли поправить руками).</summary>
        public GameSettings Normalize()
        {
            MasterVolume = Volume(MasterVolume);
            MusicVolume = Volume(MusicVolume);
            EffectsVolume = Volume(EffectsVolume);
            CameraSpeed = CameraSpeedValue(CameraSpeed);
            if (ResolutionWidth <= 0 || ResolutionHeight <= 0)
                ResolutionWidth = ResolutionHeight = 0;
            if (!Enum.IsDefined(typeof(VibrationLevel), VibrationLevel))
                VibrationLevel = VibrationLevel.Medium;
            if (!Enum.IsDefined(typeof(PadScheme), PadScheme))
                PadScheme = PadScheme.Main;
            if (!Enum.IsDefined(typeof(DisplayMode), DisplayMode))
                DisplayMode = DisplayMode.Borderless;
            if (Array.IndexOf(FrameRateOptions, FrameRateLimit) < 0)
                FrameRateLimit = NearestFrameRate(FrameRateLimit);
            return this;
        }

        /// <summary>Громкость на шаг <see cref="VolumeStep"/> вверх или вниз, в пределах 0..1, кратно шагу.</summary>
        public static float StepVolume(float value, int direction)
        {
            var steps = (int)Math.Round(Volume(value) / VolumeStep) + Math.Sign(direction);
            return Volume(steps * VolumeStep);
        }

        /// <summary>Скорость камеры на шаг <see cref="CameraSpeedStep"/> вверх или вниз, в пределах 10–100%, без круга.</summary>
        public static float StepCameraSpeed(float value, int direction)
        {
            var steps = (int)Math.Round(CameraSpeedValue(value) / CameraSpeedStep) + Math.Sign(direction);
            return CameraSpeedValue(steps * CameraSpeedStep);
        }

        private static float CameraSpeedValue(float v) =>
            float.IsNaN(v) ? DefaultCameraSpeed : (float)Math.Round(Math.Max(CameraSpeedStep, Math.Min(1f, v)), 3);

        /// <summary>Следующий режим экрана по кругу: в окне → без рамки → полный экран.</summary>
        public static DisplayMode StepDisplayMode(DisplayMode current, int direction)
        {
            const int n = 3;
            return (DisplayMode)((((int)current + Math.Sign(direction)) % n + n) % n);
        }

        /// <summary>Следующий уровень вибрации по кругу: выкл → слабая → средняя → сильная.</summary>
        public static VibrationLevel StepVibration(VibrationLevel current, int direction)
        {
            const int n = 4;
            return (VibrationLevel)((((int)current + Math.Sign(direction)) % n + n) % n);
        }

        /// <summary>Следующая схема управления геймпада по кругу.</summary>
        public static PadScheme StepPadScheme(PadScheme current, int direction)
        {
            const int n = 3;
            return (PadScheme)((((int)current + Math.Sign(direction)) % n + n) % n);
        }

        /// <summary>Следующий вариант ограничения FPS по кругу.</summary>
        public static int StepFrameRate(int current, int direction)
        {
            var index = Array.IndexOf(FrameRateOptions, current);
            if (index < 0)
                index = Array.IndexOf(FrameRateOptions, NearestFrameRate(current));
            var n = FrameRateOptions.Length;
            return FrameRateOptions[((index + Math.Sign(direction)) % n + n) % n];
        }

        private static float Volume(float v) => float.IsNaN(v) ? 1f : (float)Math.Round(Math.Max(0f, Math.Min(1f, v)), 3);

        private static int NearestFrameRate(int value)
        {
            if (value <= 0)
                return 0;
            var best = FrameRateOptions[0];
            foreach (var option in FrameRateOptions)
                if (option > 0 && Math.Abs(option - value) < Math.Abs(best - value))
                    best = option;
            return best;
        }
    }

    /// <summary>Сила вибрации геймпада.</summary>
    public enum VibrationLevel
    {
        Off = 0,
        Weak = 1,
        Medium = 2,
        Strong = 3
    }

    /// <summary>Схема управления геймпада.</summary>
    public enum PadScheme
    {
        /// <summary>«Тип 1»: RT/LT — атака и блок, LB/RB — поворот камеры, B — перекат (удержание — бег), D-pad — предметы сразу.</summary>
        Main = 0,

        /// <summary>
        /// «Тип 2»: правый стик влево-вправо — поворот камеры (при фиксации — смена цели), R2/R1 — атака и блок,
        /// L2 — бег (нажатие включает и выключает), B — перекат (удержание — бег), L1 — взаимодействие,
        /// D-pad выбирает активный слот, X — использовать предмет из него.
        /// </summary>
        Alternative = 1,

        /// <summary>
        /// «Тип 3»: кнопки как в «Тип 2» (R2/R1 — атака и блок, L2 — бег, L1 — взаимодействие, X — предмет из слота),
        /// D-pad влево-вправо — поворот камеры на 90°, вверх-вниз — выбор одного из двух слотов предметов, правый стик —
        /// как в «Тип 1» (взгляд, при фиксации — смена цели).
        /// </summary>
        Third = 2
    }

    /// <summary>Режим экрана.</summary>
    public enum DisplayMode
    {
        Windowed = 0,

        /// <summary>Окно без рамки на весь экран.</summary>
        Borderless = 1,

        /// <summary>Эксклюзивный полный экран.</summary>
        Fullscreen = 2
    }

    /// <summary>Разрешение экрана.</summary>
    public readonly struct ScreenResolution : IEquatable<ScreenResolution>
    {
        public readonly int Width;
        public readonly int Height;

        public ScreenResolution(int width, int height)
        {
            Width = width;
            Height = height;
        }

        public bool Equals(ScreenResolution other) => Width == other.Width && Height == other.Height;
        public override bool Equals(object obj) => obj is ScreenResolution other && Equals(other);
        public override int GetHashCode() => Width * 100003 + Height;
        public override string ToString() => $"{Width} × {Height}";
    }

    /// <summary>
    /// Что главному меню нужно от платформы: есть ли сохранение, настройки (чтение, запись, применение), список
    /// разрешений экрана и выход из игры. Unity регистрирует свою реализацию; без неё игра стартует сразу, без меню.
    /// </summary>
    public interface IGamePlatform
    {
        /// <summary>Есть ли файл сохранения (запасной ответ, когда сервиса сохранений нет).</summary>
        bool HasSave { get; }

        GameSettings LoadSettings();

        void SaveSettings(GameSettings settings);

        /// <summary>Применить настройки. <paramref name="display"/> — ещё и разрешение/режим экрана (меняются не на каждый шаг).</summary>
        void ApplySettings(GameSettings settings, bool display);

        /// <summary>Разрешения, которые поддерживает монитор, от меньшего к большему.</summary>
        IReadOnlyList<ScreenResolution> Resolutions { get; }

        /// <summary>Родное разрешение (вариант «0 × 0» в настройках).</summary>
        ScreenResolution NativeResolution { get; }

        void Quit();

        /// <summary>
        /// «Новая игра» поверх сохранения (оно уже стёрто): перезапустить мир с нуля и сразу начать игру — без меню, с тем
        /// же переходом от сидящего персонажа к игре.
        /// </summary>
        void RestartNewGame();

        /// <summary>
        /// Пауза → «Выход в главное меню» (сохранение уже записано): шторка, перезапуск мира, главное меню с «Продолжить» —
        /// загрузка, как при новом запуске игры (у последнего костра).
        /// </summary>
        void ReturnToMainMenu();
    }
}
