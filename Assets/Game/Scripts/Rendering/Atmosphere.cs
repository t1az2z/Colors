using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Применяет атмосферу к сцене: небо и фон камеры, солнце (ночью — луна), окружающий свет, профиль пост-процесса
    /// (Volume на этом объекте; на качестве Mobile — лёгкий) и параметры атмосферного тумана и цвета неба для шейдеров
    /// (Art/Shaders/AtmosphereFog.hlsl: их считают сами шейдеры мира, воды и частиц — без отдельного прохода).
    /// Без <see cref="dayNight"/> — один пресет (<see cref="Preset"/>). С профилем суток — два соседних по часу пресета
    /// смешиваются каждый кадр: числа, материал неба (Material.Lerp в свой экземпляр), пост-процесс (второй Volume с весом).
    /// В мире из локаций вид задают их настроения (<see cref="SetMoods"/>, ведёт <see cref="RegionMoodDriver"/>): смешиваются
    /// пресеты нескольких локаций с долями, час суток не участвует.
    /// Час — <see cref="ClockHour"/> (в игре его даёт <see cref="DayNightDriver"/>), в редакторе —
    /// <see cref="DayNightProfile.previewHour"/>. Окружение не пересчитывается каждый кадр: свет — тройной цвет, цвет неба для
    /// тумана и воды — из градиента (глобальные _AtmoSky*), поэтому цикл дешёвый и в веб-билде.
    /// Работает и в редакторе без Play Mode. Туман — только для игровой камеры и окна сцены.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class Atmosphere : MonoBehaviour
    {
        private static readonly int CenterId = Shader.PropertyToID("_AtmoCenter");
        private static readonly int FogColorId = Shader.PropertyToID("_AtmoFogColor");
        private static readonly int HeightColorId = Shader.PropertyToID("_AtmoHeightColor");
        private static readonly int DistanceId = Shader.PropertyToID("_AtmoDistance");
        private static readonly int HeightId = Shader.PropertyToID("_AtmoHeight");
        private static readonly int ParamsId = Shader.PropertyToID("_AtmoParams");
        private static readonly int SkyTopId = Shader.PropertyToID("_AtmoSkyTop");
        private static readonly int SkyHorizonId = Shader.PropertyToID("_AtmoSkyHorizon");
        private static readonly int SkyBottomId = Shader.PropertyToID("_AtmoSkyBottom");
        private static readonly int TopColorId = Shader.PropertyToID("_TopColor");
        private static readonly int HorizonColorId = Shader.PropertyToID("_HorizonColor");
        private static readonly int BottomColorId = Shader.PropertyToID("_BottomColor");
        private static readonly int TopExponentId = Shader.PropertyToID("_TopExponent");
        private static readonly int BottomExponentId = Shader.PropertyToID("_BottomExponent");
        private static readonly int HorizonOffsetId = Shader.PropertyToID("_HorizonOffset");

        [SerializeField] private AtmospherePreset preset;
        [Tooltip("Профиль суток локации: пусто — всегда один пресет.")]
        [SerializeField] private DayNightProfile dayNight;
        [SerializeField] private Light sun;
        [SerializeField] private Volume volume;
        [Tooltip("Игровая камера (пусто — Camera.main).")]
        [SerializeField] private Camera gameCamera;

        private Material appliedSkybox;
        private bool environmentDirty = true;
        private Material skyInstance;
        private readonly List<Volume> blendVolumes = new List<Volume>();
        private readonly List<Mood> moods = new List<Mood>();
        private AtmosphereValues values;
        private bool hasValues;

        /// <summary>Доля пресета в смеси.</summary>
        public readonly struct Mood
        {
            public readonly AtmospherePreset Preset;
            public readonly float Weight;

            public Mood(AtmospherePreset preset, float weight)
            {
                Preset = preset;
                Weight = weight;
            }
        }

        /// <summary>Вспышка молнии, 0..1: на это время свет ярче и холоднее, туман и тени светлеют. Ставит <see cref="RegionMoodDriver"/>.</summary>
        public float Flash { get; set; }

        /// <summary>Заданы настроения локаций (<see cref="SetMoods"/>).</summary>
        public bool HasMoods => moods.Count > 0;

        /// <summary>Текущие смешанные числа (для автотестов).</summary>
        public AtmosphereValues Values => values;

        /// <summary>
        /// Настроения локаций с долями (пустой пресет — <see cref="Preset"/> сцены); null или пусто — снова один пресет
        /// или профиль суток. Порядок держать постоянным: от него зависит, какой Volume базовый.
        /// </summary>
        public void SetMoods(IReadOnlyList<Mood> list)
        {
            moods.Clear();
            if (list != null)
                foreach (var m in list)
                {
                    var p = m.Preset != null ? m.Preset : preset;
                    if (p != null && m.Weight > 0f)
                        moods.Add(new Mood(p, m.Weight));
                }
        }

        /// <summary>Атмосфера сцены (последняя включённая).</summary>
        public static Atmosphere Current { get; private set; }

        /// <summary>Час суток от игровых часов (null — нет часов: в редакторе берётся час предпросмотра профиля).</summary>
        public static float? ClockHour { get; set; }

        public AtmospherePreset Preset
        {
            get => preset;
            set
            {
                preset = value;
                environmentDirty = true;
                Apply();
            }
        }

        public DayNightProfile DayNight
        {
            get => dayNight;
            set
            {
                dayNight = value;
                environmentDirty = true;
                Apply();
            }
        }

        /// <summary>Час, по которому сейчас смешан профиль суток.</summary>
        public float Hour => ClockHour ?? (dayNight != null ? dayNight.previewHour : 12f);

        public Light Sun => sun;
        public Volume Volume => volume;

        /// <summary>Рисовать ли атмосферный туман для этой камеры.</summary>
        public static bool FogEnabledFor(Camera cam)
        {
            var a = Current;
            if (a == null || !a.isActiveAndEnabled || !a.hasValues || cam == null)
                return false;
            if (a.values.DistanceMax <= 0f && a.values.HeightMax <= 0f)
                return false;
            return IsWorldCamera(a, cam);
        }

        private static bool IsWorldCamera(Atmosphere a, Camera cam)
        {
            if (cam.cameraType == CameraType.SceneView)
                return true;
            return cam.cameraType == CameraType.Game && cam == a.GameCamera;
        }

        private Camera GameCamera => gameCamera != null ? gameCamera : Camera.main;

        private void OnEnable()
        {
            Current = this;
            environmentDirty = true;
            if (volume == null)
                volume = GetComponent<Volume>();
            AtmospherePreset.Changed += OnPresetChanged;
            DayNightProfile.Changed += OnProfileChanged;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            Apply();
        }

        private void OnDisable()
        {
            AtmospherePreset.Changed -= OnPresetChanged;
            DayNightProfile.Changed -= OnProfileChanged;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            if (Current == this)
                Current = null;
            Shader.SetGlobalVector(ParamsId, Vector4.zero);
            foreach (var v in blendVolumes)
                if (v != null)
                    DestroyNow(v.gameObject);
            blendVolumes.Clear();
            moods.Clear();
            if (skyInstance != null)
            {
                if (RenderSettings.skybox == skyInstance)
                    RenderSettings.skybox = preset != null ? preset.skybox : null;
                DestroyNow(skyInstance);
            }
            skyInstance = null;
        }

        private static void DestroyNow(Object o)
        {
            if (Application.isPlaying)
                Destroy(o);
            else
                DestroyImmediate(o);
        }

        private void OnValidate()
        {
            environmentDirty = true;
            if (isActiveAndEnabled)
                Apply();
        }

        private void Update() => Apply();

        private void OnPresetChanged(AtmospherePreset changed)
        {
            if (!isActiveAndEnabled)
                return;
            environmentDirty = true;
            Apply();
        }

        private void OnProfileChanged(DayNightProfile changed)
        {
            if (changed == dayNight && isActiveAndEnabled)
                Apply();
        }

        /// <summary>Перенести атмосферу в сцену (свойства меняются только при отличии, чтобы не пачкать сцену).</summary>
        public void Apply()
        {
            if (moods.Count > 0)
            {
                ApplyMoods();
                return;
            }

            AtmospherePreset a = preset, b = preset;
            var t = 0f;
            var cycle = dayNight != null && dayNight.Evaluate(Hour, out a, out b, out t);
            if (!cycle)
            {
                a = b = preset;
                t = 0f;
            }
            if (a == null)
                return;

            values = t <= 0f ? AtmosphereValues.From(a) : AtmosphereValues.Lerp(AtmosphereValues.From(a), AtmosphereValues.From(b), t);
            hasValues = true;
            var lightScale = 1f;
            if (cycle)
            {
                dayNight.Light(Hour, out values.SunPitch, out values.SunYaw, out lightScale);
            }

            var sky = ApplySky(a, b, t, cycle);
            ApplyLighting(a, lightScale);
            ApplyCamera(sky);
            ApplyPostProcess(a, b, t);
            SetGlobals(sky);

            if (!cycle && environmentDirty)
            {
                // Один пресет: пересчитать окружение (отражения URP) — у цикла это делать каждый кадр дорого,
                // там цвет неба для тумана и воды идёт из градиента.
                environmentDirty = false;
                DynamicGI.UpdateEnvironment();
            }
        }

        private void ApplyMoods()
        {
            // Последовательно: к накопленной смеси подмешивается следующий с долей w / (сумма с ним) — итог равен
            // взвешенной сумме. То же у неба и у Volume.
            var main = moods[0];
            values = AtmosphereValues.From(main.Preset);
            var sum = main.Weight;
            for (int i = 1; i < moods.Count; i++)
            {
                sum += moods[i].Weight;
                values = AtmosphereValues.Lerp(values, AtmosphereValues.From(moods[i].Preset), moods[i].Weight / sum);
                if (moods[i].Weight > main.Weight)
                    main = moods[i];
            }

            if (Flash > 0.001f)
                values = AtmosphereValues.Lerp(values, Flashed(values), Mathf.Clamp01(Flash));
            hasValues = true;
            var sky = MoodSky(main.Preset);
            ApplyLighting(main.Preset, 1f);
            ApplyCamera(sky);
            MoodPostProcess();
            SetGlobals(sky);
        }

        private static AtmosphereValues Flashed(AtmosphereValues v)
        {
            var cold = new Color(0.86f, 0.9f, 1f);
            v.SunColor = cold;
            v.SunIntensity += 2.6f;
            v.AmbientSky = Color.Lerp(v.AmbientSky, cold, 0.6f);
            v.AmbientEquator = Color.Lerp(v.AmbientEquator, cold, 0.5f);
            v.AmbientGround = Color.Lerp(v.AmbientGround, cold, 0.3f);
            v.DistanceColor = Color.Lerp(v.DistanceColor, cold, 0.45f);
            v.HeightColor = Color.Lerp(v.HeightColor, cold, 0.45f);
            return v;
        }

        private Material MoodSky(AtmospherePreset main)
        {
            var first = moods[0].Preset.skybox;
            var same = true;
            var mixable = first != null;
            for (int i = 1; i < moods.Count; i++)
            {
                var s = moods[i].Preset.skybox;
                same &= s == first;
                mixable &= s != null && first != null && s.shader == first.shader;
            }

            var sky = main.skybox;
            if (!same && mixable)
            {
                EnsureSky(first);
                skyInstance.CopyPropertiesFromMaterial(first);
                var sum = moods[0].Weight;
                for (int i = 1; i < moods.Count; i++)
                {
                    sum += moods[i].Weight;
                    skyInstance.Lerp(skyInstance, moods[i].Preset.skybox, moods[i].Weight / sum);
                }

                sky = skyInstance;
            }

            if (RenderSettings.skybox != sky)
                RenderSettings.skybox = sky;
            return sky;
        }

        private void EnsureSky(Material like)
        {
            if (skyInstance != null && skyInstance.shader == like.shader)
                return;
            if (skyInstance != null)
                DestroyNow(skyInstance);
            skyInstance = new Material(like) { name = "Sky (blend)", hideFlags = HideFlags.DontSave };
        }

        private void MoodPostProcess()
        {
            var first = moods[0].Preset.ActivePostProcess;
            if (volume != null && volume.sharedProfile != first)
                volume.sharedProfile = first;
            var same = true;
            var sum = moods[0].Weight;
            for (int i = 1; i < moods.Count; i++)
            {
                var profile = moods[i].Preset.ActivePostProcess;
                sum += moods[i].Weight;
                same &= profile == first;
                SetBlendVolume(i - 1, profile, same || profile == null ? 0f : moods[i].Weight / sum);
            }

            for (int i = Mathf.Max(0, moods.Count - 1); i < blendVolumes.Count; i++)
                SetBlendVolume(i, null, 0f);
        }

        /// <summary>Глобальный Volume поверх базового: при большем приоритете итог = lerp(что под ним, профиль, вес).</summary>
        private void SetBlendVolume(int index, VolumeProfile profile, float weight)
        {
            while (blendVolumes.Count <= index)
            {
                var go = new GameObject("Atmosphere Blend") { hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(transform, false);
                var v = go.AddComponent<Volume>();
                v.isGlobal = true;
                v.weight = 0f;
                v.priority = (volume != null ? volume.priority : 0f) + 0.01f * (blendVolumes.Count + 1);
                blendVolumes.Add(v);
            }

            var target = blendVolumes[index];
            if (profile != null && target.sharedProfile != profile)
                target.sharedProfile = profile;
            if (target.weight != weight)
                target.weight = weight;
        }

        private Material ApplySky(AtmospherePreset a, AtmospherePreset b, float t, bool cycle)
        {
            Material sky;
            if (!cycle || a.skybox == null || b.skybox == null || a.skybox == b.skybox || a.skybox.shader != b.skybox.shader)
            {
                sky = t < 0.5f || b.skybox == null ? a.skybox : b.skybox;
            }
            else
            {
                EnsureSky(a.skybox);
                skyInstance.Lerp(a.skybox, b.skybox, t);
                sky = skyInstance;
            }

            if (RenderSettings.skybox != sky)
                RenderSettings.skybox = sky;
            if (appliedSkybox != sky && sky != skyInstance)
            {
                appliedSkybox = sky;
                environmentDirty = true;
            }
            return sky;
        }

        private void ApplyLighting(AtmospherePreset a, float lightScale)
        {
            var v = values;
            if (RenderSettings.fog)
                RenderSettings.fog = false; // свой туман вместо встроенного
            if (RenderSettings.ambientMode != a.ambientMode)
                RenderSettings.ambientMode = a.ambientMode;
            if (RenderSettings.ambientSkyColor != v.AmbientSky)
                RenderSettings.ambientSkyColor = v.AmbientSky;
            if (RenderSettings.ambientEquatorColor != v.AmbientEquator)
                RenderSettings.ambientEquatorColor = v.AmbientEquator;
            if (RenderSettings.ambientGroundColor != v.AmbientGround)
                RenderSettings.ambientGroundColor = v.AmbientGround;
            if (!Mathf.Approximately(RenderSettings.ambientIntensity, v.AmbientIntensity))
            {
                RenderSettings.ambientIntensity = v.AmbientIntensity;
                environmentDirty = true;
            }
            if (!Mathf.Approximately(RenderSettings.reflectionIntensity, v.ReflectionIntensity))
                RenderSettings.reflectionIntensity = v.ReflectionIntensity;

            if (sun == null)
                return;
            if (sun.color != v.SunColor)
                sun.color = v.SunColor;
            var intensity = v.SunIntensity * lightScale;
            if (!Mathf.Approximately(sun.intensity, intensity))
                sun.intensity = intensity;
            if (!Mathf.Approximately(sun.shadowStrength, v.ShadowStrength))
                sun.shadowStrength = v.ShadowStrength;
            var rotation = Quaternion.Euler(v.SunPitch, v.SunYaw, 0f);
            if (Quaternion.Angle(sun.transform.rotation, rotation) > 0.01f)
                sun.transform.rotation = rotation;
            if (RenderSettings.sun != sun)
                RenderSettings.sun = sun;
        }

        private void ApplyCamera(Material sky)
        {
            var cam = GameCamera;
            if (cam == null)
                return;
            var clear = sky != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            if (cam.clearFlags != clear)
                cam.clearFlags = clear;
            if (cam.backgroundColor != values.Background)
                cam.backgroundColor = values.Background;
        }

        private void ApplyPostProcess(AtmospherePreset a, AtmospherePreset b, float t)
        {
            var pa = a.ActivePostProcess;
            var pb = b != null ? b.ActivePostProcess : null;
            if (volume != null && volume.sharedProfile != pa)
                volume.sharedProfile = pa;

            for (int i = blendVolumes.Count - 1; i > 0; i--)
                SetBlendVolume(i, null, 0f);
            var blend = pb != null && pb != pa && t > 0f;
            if (blend || blendVolumes.Count > 0)
                SetBlendVolume(0, blend ? pb : null, blend ? t : 0f);
        }

        private void SetGlobals(Material sky)
        {
            var v = values;
            Shader.SetGlobalVector(FogColorId, ToVector(v.DistanceColor, v.DistanceSkyBlend));
            Shader.SetGlobalVector(HeightColorId, ToVector(v.HeightColor, v.HeightSkyBlend));
            Shader.SetGlobalVector(DistanceId, new Vector4(
                v.DistanceStart, Mathf.Max(v.DistanceStart + 0.01f, v.DistanceEnd), v.DistanceMax, v.DistanceCurve));
            Shader.SetGlobalVector(HeightId, new Vector4(v.HeightBase, v.HeightThickness, v.HeightMax, v.HorizonBend));

            // Цвет неба для тумана и отражений воды: из градиента неба (у другого Skybox — из цветов тумана).
            if (sky != null && sky.HasProperty(TopColorId) && sky.HasProperty(HorizonColorId))
            {
                Shader.SetGlobalVector(SkyTopId, ToVector(sky.GetColor(TopColorId) * v.SkyBrightness, sky.GetFloat(TopExponentId)));
                Shader.SetGlobalVector(SkyHorizonId, ToVector(sky.GetColor(HorizonColorId) * v.SkyBrightness, sky.GetFloat(HorizonOffsetId)));
                Shader.SetGlobalVector(SkyBottomId, ToVector(sky.GetColor(BottomColorId) * v.SkyBrightness, sky.GetFloat(BottomExponentId)));
            }
            else
            {
                Shader.SetGlobalVector(SkyTopId, ToVector(v.DistanceColor * v.SkyBrightness, 1f));
                Shader.SetGlobalVector(SkyHorizonId, ToVector(v.DistanceColor * v.SkyBrightness, 0f));
                Shader.SetGlobalVector(SkyBottomId, ToVector(v.HeightColor * v.SkyBrightness, 1f));
            }
        }

        private static Vector4 ToVector(Color c, float a)
        {
            var linear = c.linear;
            return new Vector4(linear.r, linear.g, linear.b, a);
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (!hasValues)
                return;
            var on = FogEnabledFor(cam);
            Shader.SetGlobalVector(ParamsId, new Vector4(on ? 1f : 0f, 0f, 1f, values.SkyLift));
            if (on)
                Shader.SetGlobalVector(CenterId, FogCenter(cam));
        }

        private Vector3 FogCenter(Camera cam)
        {
            if (Application.isPlaying && cam.cameraType == CameraType.Game && CurvedWorld.Center != Vector3.zero)
                return CurvedWorld.Center;
            // В редакторе — точка на земле, куда смотрит камера.
            var ray = new Ray(cam.transform.position, cam.transform.forward);
            var ground = new Plane(Vector3.up, new Vector3(0f, values.HeightBase, 0f));
            return ground.Raycast(ray, out var t) && t < 500f ? ray.GetPoint(t) : ray.GetPoint(20f);
        }
    }
}
