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
        private Volume blendVolume;
        private AtmosphereValues values;
        private bool hasValues;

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
            if (blendVolume != null)
                DestroyNow(blendVolume.gameObject);
            blendVolume = null;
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

        private Material ApplySky(AtmospherePreset a, AtmospherePreset b, float t, bool cycle)
        {
            Material sky;
            if (!cycle || a.skybox == null || b.skybox == null || a.skybox == b.skybox || a.skybox.shader != b.skybox.shader)
            {
                sky = t < 0.5f || b.skybox == null ? a.skybox : b.skybox;
            }
            else
            {
                if (skyInstance == null || skyInstance.shader != a.skybox.shader)
                {
                    if (skyInstance != null)
                        DestroyNow(skyInstance);
                    skyInstance = new Material(a.skybox) { name = "Sky (day/night)", hideFlags = HideFlags.DontSave };
                }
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

            var blend = pb != null && pb != pa && t > 0f;
            if (!blend)
            {
                if (blendVolume != null && blendVolume.weight != 0f)
                    blendVolume.weight = 0f;
                return;
            }

            if (blendVolume == null)
            {
                // Второй глобальный Volume поверх первого: при равном приоритете итог = lerp(A, B, вес).
                var go = new GameObject("Atmosphere Blend") { hideFlags = HideFlags.HideAndDontSave };
                go.transform.SetParent(transform, false);
                blendVolume = go.AddComponent<Volume>();
                blendVolume.isGlobal = true;
                blendVolume.priority = volume != null ? volume.priority + 0.01f : 0.01f;
            }
            if (blendVolume.sharedProfile != pb)
                blendVolume.sharedProfile = pb;
            blendVolume.weight = t;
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
