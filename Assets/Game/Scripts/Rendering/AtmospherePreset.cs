using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Пресет атмосферы: небо, солнце, окружающий свет, атмосферный туман и профиль пост-процесса. Применяет его
    /// компонент <see cref="Atmosphere"/> в сцене; править удобнее в окне ColorsAction → Атмосфера — изменения
    /// видны сразу, в том числе в Play Mode, и остаются в ассете.
    /// </summary>
    [CreateAssetMenu(menuName = "ColorsAction/Atmosphere Preset", fileName = "Atmosphere")]
    public sealed class AtmospherePreset : ScriptableObject
    {
        [Header("Небо")]
        [Tooltip("Материал неба (ColorsAction/SkyGradient или любой Skybox). Пусто — фон камеры сплошным цветом.")]
        public Material skybox;
        [Tooltip("Цвет фона камеры, если неба нет.")]
        public Color background = new(0.85f, 0.85f, 0.83f);

        [Header("Солнце")]
        public Color sunColor = new(1f, 0.93f, 0.82f);
        [Min(0f)] public float sunIntensity = 1.3f;
        [Tooltip("Высота солнца над горизонтом, градусы.")]
        [Range(0f, 90f)] public float sunPitch = 50f;
        [Tooltip("Поворот солнца вокруг вертикали, градусы.")]
        [Range(-180f, 180f)] public float sunYaw = -40f;
        [Range(0f, 1f)] public float shadowStrength = 0.8f;

        [Header("Окружающий свет")]
        public AmbientMode ambientMode = AmbientMode.Trilight;
        [ColorUsage(false, true)] public Color ambientSky = new(0.62f, 0.64f, 0.86f);
        [ColorUsage(false, true)] public Color ambientEquator = new(0.66f, 0.60f, 0.76f);
        [ColorUsage(false, true)] public Color ambientGround = new(0.42f, 0.38f, 0.50f);
        [Tooltip("Яркость окружающего света от неба (режим Skybox).")]
        [Range(0f, 3f)] public float ambientIntensity = 1f;
        [Tooltip("Сила отражений неба.")]
        [Range(0f, 2f)] public float reflectionIntensity = 1f;

        [Header("Туман по удалению от игрока")]
        public bool distanceFog = true;
        public Color distanceColor = new(0.80f, 0.78f, 0.95f);
        [Tooltip("Сколько цвета брать из неба в направлении взгляда (0 — только свой цвет).")]
        [Range(0f, 1f)] public float distanceSkyBlend = 0.5f;
        [Tooltip("С какого расстояния от игрока по горизонтали начинается туман, м.")]
        [Min(0f)] public float distanceStart = 16f;
        [Tooltip("Где туман достигает максимума, м.")]
        [Min(0f)] public float distanceEnd = 70f;
        [Range(0f, 1f)] public float distanceMax = 0.8f;
        [Tooltip("Кривая нарастания: < 1 — быстро у начала, > 1 — плавно, густеет к концу.")]
        [Range(0.2f, 4f)] public float distanceCurve = 1.5f;

        [Header("Туман по высоте")]
        public bool heightFog = true;
        public Color heightColor = new(0.70f, 0.66f, 0.92f);
        [Range(0f, 1f)] public float heightSkyBlend = 0.3f;
        [Tooltip("Высота мира, ниже которой начинается туман, м.")]
        public float heightBase = 0f;
        [Tooltip("Сколько метров вниз от базовой высоты до полной плотности.")]
        [Min(0.01f)] public float heightThickness = 12f;
        [Range(0f, 1f)] public float heightMax = 1f;
        [Tooltip("Вклад изгиба мира: 1 — опущенный изгибом горизонт тонет в тумане, 0 — туман по настоящей высоте.")]
        [Range(0f, 1f)] public float horizonBend = 1f;

        [Header("Цвет неба в тумане")]
        [Tooltip("Размытие неба (mip кубмапы окружения): больше — мягче, без деталей облаков.")]
        [Range(0f, 8f)] public float skyBlur = 5f;
        [Range(0f, 3f)] public float skyBrightness = 1f;
        [Tooltip("Насколько поднять взгляд при выборке неба (0 — ровно горизонт).")]
        [Range(0f, 1f)] public float skyLift = 0.05f;

        [Header("Пост-процесс")]
        [Tooltip("Полный профиль (качество PC).")]
        public VolumeProfile postProcess;
        [Tooltip("Лёгкий профиль для слабых устройств (веб-билд на телефоне/планшете): без DOF, bloom дешевле. Пусто — как полный.")]
        public VolumeProfile postProcessLight;
        [Tooltip("Уровень качества (Project Settings → Quality), на котором берётся лёгкий профиль. Веб-билд использует Mobile.")]
        public string lightQualityLevel = "Mobile";

        /// <summary>Профиль для текущего уровня качества.</summary>
        public VolumeProfile ActivePostProcess
        {
            get
            {
                if (postProcessLight == null)
                    return postProcess;
                var names = QualitySettings.names;
                var level = QualitySettings.GetQualityLevel();
                var light = level >= 0 && level < names.Length && names[level] == lightQualityLevel;
                return light ? postProcessLight : postProcess;
            }
        }

        /// <summary>Пресет изменили в инспекторе — <see cref="Atmosphere"/> применяет его заново.</summary>
        public static event Action<AtmospherePreset> Changed;

        private void OnValidate() => Changed?.Invoke(this);
    }
}
