using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Применяет <see cref="AtmospherePreset"/> к сцене: небо и фон камеры, солнце, окружающий свет, профиль
    /// пост-процесса (Volume на том же объекте; на качестве Mobile — лёгкий) и параметры атмосферного тумана для
    /// шейдеров (Art/Shaders/AtmosphereFog.hlsl: его считают сами шейдеры мира, воды и частиц — без отдельного прохода). Работает и в редакторе без Play Mode — пресет можно крутить вживую.
    /// Туман рисуется только для игровой камеры и окна сцены; превью персонажа (камера в RenderTexture) — без него.
    /// Центр тумана по удалению — игрок (<see cref="CurvedWorld.Center"/>), в редакторе — точка, куда смотрит камера.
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

        [SerializeField] private AtmospherePreset preset;
        [SerializeField] private Light sun;
        [SerializeField] private Volume volume;
        [Tooltip("Игровая камера (пусто — Camera.main).")]
        [SerializeField] private Camera gameCamera;

        private Material appliedSkybox;
        private bool environmentDirty = true;

        /// <summary>Атмосфера сцены (последняя включённая).</summary>
        public static Atmosphere Current { get; private set; }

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

        public Light Sun => sun;
        public Volume Volume => volume;

        /// <summary>Рисовать ли атмосферный туман для этой камеры.</summary>
        public static bool FogEnabledFor(Camera cam)
        {
            var a = Current;
            if (a == null || !a.isActiveAndEnabled || a.preset == null || cam == null)
                return false;
            if (!a.preset.distanceFog && !a.preset.heightFog)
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
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            Apply();
        }

        private void OnDisable()
        {
            AtmospherePreset.Changed -= OnPresetChanged;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            if (Current == this)
                Current = null;
            Shader.SetGlobalVector(ParamsId, Vector4.zero);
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
            if (changed != preset || !isActiveAndEnabled)
                return;
            environmentDirty = true;
            Apply();
        }

        /// <summary>Перенести пресет в сцену (свойства меняются только при отличии, чтобы не пачкать сцену).</summary>
        public void Apply()
        {
            if (preset == null)
                return;

            if (RenderSettings.skybox != preset.skybox)
                RenderSettings.skybox = preset.skybox;
            if (RenderSettings.fog)
                RenderSettings.fog = false; // свой туман вместо встроенного
            if (RenderSettings.ambientMode != preset.ambientMode)
                RenderSettings.ambientMode = preset.ambientMode;
            if (RenderSettings.ambientSkyColor != preset.ambientSky)
                RenderSettings.ambientSkyColor = preset.ambientSky;
            if (RenderSettings.ambientEquatorColor != preset.ambientEquator)
                RenderSettings.ambientEquatorColor = preset.ambientEquator;
            if (RenderSettings.ambientGroundColor != preset.ambientGround)
                RenderSettings.ambientGroundColor = preset.ambientGround;
            if (!Mathf.Approximately(RenderSettings.ambientIntensity, preset.ambientIntensity))
            {
                RenderSettings.ambientIntensity = preset.ambientIntensity;
                environmentDirty = true;
            }
            if (!Mathf.Approximately(RenderSettings.reflectionIntensity, preset.reflectionIntensity))
                RenderSettings.reflectionIntensity = preset.reflectionIntensity;

            if (sun != null)
            {
                if (sun.color != preset.sunColor)
                    sun.color = preset.sunColor;
                if (!Mathf.Approximately(sun.intensity, preset.sunIntensity))
                    sun.intensity = preset.sunIntensity;
                if (!Mathf.Approximately(sun.shadowStrength, preset.shadowStrength))
                    sun.shadowStrength = preset.shadowStrength;
                var rotation = Quaternion.Euler(preset.sunPitch, preset.sunYaw, 0f);
                if (Quaternion.Angle(sun.transform.rotation, rotation) > 0.01f)
                    sun.transform.rotation = rotation;
                if (RenderSettings.sun != sun)
                    RenderSettings.sun = sun;
            }

            var cam = GameCamera;
            if (cam != null)
            {
                var clear = preset.skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                if (cam.clearFlags != clear)
                    cam.clearFlags = clear;
                if (cam.backgroundColor != preset.background)
                    cam.backgroundColor = preset.background;
            }

            var profile = preset.ActivePostProcess;
            if (volume != null && volume.sharedProfile != profile)
                volume.sharedProfile = profile;

            if (appliedSkybox != preset.skybox)
            {
                appliedSkybox = preset.skybox;
                environmentDirty = true;
            }
            if (environmentDirty)
            {
                environmentDirty = false;
                // Окружающий свет и кубмапа отражений (из неё же туман берёт цвет неба) пересчитываются из неба.
                DynamicGI.UpdateEnvironment();
            }

            SetFogGlobals();
        }

        private void SetFogGlobals()
        {
            var p = preset;
            Shader.SetGlobalVector(FogColorId, ToVector(p.distanceColor, p.distanceSkyBlend));
            Shader.SetGlobalVector(HeightColorId, ToVector(p.heightColor, p.heightSkyBlend));
            Shader.SetGlobalVector(DistanceId, new Vector4(
                p.distanceStart, Mathf.Max(p.distanceStart + 0.01f, p.distanceEnd),
                p.distanceFog ? p.distanceMax : 0f, p.distanceCurve));
            Shader.SetGlobalVector(HeightId, new Vector4(
                p.heightBase, p.heightThickness, p.heightFog ? p.heightMax : 0f, p.horizonBend));
        }

        private static Vector4 ToVector(Color c, float a)
        {
            var linear = c.linear;
            return new Vector4(linear.r, linear.g, linear.b, a);
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (preset == null)
                return;
            var on = FogEnabledFor(cam);
            Shader.SetGlobalVector(ParamsId, new Vector4(on ? 1f : 0f, preset.skyBlur, preset.skyBrightness, preset.skyLift));
            if (on)
                Shader.SetGlobalVector(CenterId, FogCenter(cam));
        }

        private Vector3 FogCenter(Camera cam)
        {
            if (Application.isPlaying && cam.cameraType == CameraType.Game && CurvedWorld.Center != Vector3.zero)
                return CurvedWorld.Center;
            // В редакторе — точка на земле, куда смотрит камера.
            var ray = new Ray(cam.transform.position, cam.transform.forward);
            var ground = new Plane(Vector3.up, new Vector3(0f, preset.heightBase, 0f));
            return ground.Raycast(ray, out var t) && t < 500f ? ray.GetPoint(t) : ray.GetPoint(20f);
        }
    }
}
