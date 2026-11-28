using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Настройка атмосферы проекта (меню ColorsAction/Атмосфера/Настроить проект): ассеты в Art/Rendering
    /// (небо-градиент, профили пост-процесса — полный для PC и лёгкий для Mobile/веба, пресеты), HDR-цветокоррекция, компонент
    /// <see cref="Atmosphere"/> в открытой сцене. Повторный запуск ничего не пересоздаёт — только дописывает недостающее,
    /// ручные правки ассетов сохраняются.
    /// </summary>
    public static class AtmosphereSetup
    {
        public const string Folder = "Assets/Game/Art/Rendering";
        public const string SkyMaterialPath = Folder + "/SkyGradient.mat";
        public const string PostProcessPath = Folder + "/PostProcess_Reference.asset";
        public const string PostProcessLightPath = Folder + "/PostProcess_Reference_Mobile.asset";
        public const string GradientPresetPath = Folder + "/Atmosphere_Reference_Gradient.asset";
        public const string FantasyPresetPath = Folder + "/Atmosphere_Reference_FantasySky.asset";
        private const string FantasySkyPath = "Assets/Fantasy Skybox FREE/Panoramics/FS002/FS002_Day.mat";
        private static readonly string[] PipelinePaths = { "Assets/Settings/PC_RPAsset.asset", "Assets/Settings/Mobile_RPAsset.asset" };

        [MenuItem("ColorsAction/Атмосфера/Настроить проект", priority = 20)]
        public static void SetupProject()
        {
            var preset = EnsureAssets();
            EnsurePipeline();
            var scene = EditorSceneManager.GetActiveScene();
            AttachToScene(preset);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[Atmosphere] Проект настроен: " + AssetDatabase.GetAssetPath(preset));
        }

        // ------------------------------------------------------------------ ассеты

        /// <summary>Создаёт недостающие ассеты атмосферы, возвращает пресет по умолчанию.</summary>
        public static AtmospherePreset EnsureAssets()
        {
            Directory.CreateDirectory(Folder);
            var sky = EnsureSkyMaterial();
            var post = EnsurePostProcess();
            var light = EnsurePostProcessLight(post);
            var gradient = EnsurePreset(GradientPresetPath, sky, post, light);
            var fantasySky = AssetDatabase.LoadAssetAtPath<Material>(FantasySkyPath);
            if (fantasySky != null)
                EnsurePreset(FantasyPresetPath, fantasySky, post, light);
            return gradient;
        }

        private static Material EnsureSkyMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(SkyMaterialPath);
            if (mat != null)
                return mat;
            mat = new Material(Shader.Find("ColorsAction/SkyGradient")) { name = "SkyGradient" };
            // Голубой верх, лавандовый горизонт и низ — по референсу.
            mat.SetColor("_TopColor", new Color(0.36f, 0.52f, 0.95f));
            mat.SetColor("_HorizonColor", new Color(0.84f, 0.80f, 0.98f));
            mat.SetColor("_BottomColor", new Color(0.66f, 0.58f, 0.86f));
            mat.SetColor("_GlowColor", new Color(1f, 0.90f, 0.96f));
            AssetDatabase.CreateAsset(mat, SkyMaterialPath);
            return mat;
        }

        private static VolumeProfile EnsurePostProcess()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProcessPath);
            if (profile != null)
                return profile;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, PostProcessPath);

            var tonemap = Add<Tonemapping>(profile);
            tonemap.mode.Override(TonemappingMode.Neutral);

            var color = Add<ColorAdjustments>(profile);
            color.postExposure.Override(0.1f);
            color.contrast.Override(10f);
            color.saturation.Override(20f);

            var white = Add<WhiteBalance>(profile);
            white.temperature.Override(4f);
            white.tint.Override(6f);

            // Тени — в холодный лавандовый, света — чуть тёплые, как на референсе.
            var smh = Add<ShadowsMidtonesHighlights>(profile);
            smh.shadows.Override(new Vector4(0.94f, 0.92f, 1.12f, 0f));
            smh.highlights.Override(new Vector4(1.05f, 1.01f, 0.95f, 0f));

            var lgg = Add<LiftGammaGain>(profile);
            lgg.active = false;

            var bloom = Add<Bloom>(profile);
            bloom.threshold.Override(0.9f);
            bloom.intensity.Override(0.5f);
            bloom.scatter.Override(0.7f);
            bloom.tint.Override(new Color(1f, 0.94f, 0.92f));
            bloom.highQualityFiltering.Override(true);

            var vignette = Add<Vignette>(profile);
            vignette.color.Override(new Color(0.18f, 0.12f, 0.28f));
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.5f);

            // Мягкое размытие дальнего плана (камера ~22 м от игрока): к горизонту — эффект «диорамы».
            var dof = Add<DepthOfField>(profile);
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(32f);
            dof.gaussianEnd.Override(70f);
            dof.gaussianMaxRadius.Override(1f);
            dof.highQualitySampling.Override(true);

            var aberration = Add<ChromaticAberration>(profile);
            aberration.intensity.Override(0.1f);
            aberration.active = false;

            var grain = Add<FilmGrain>(profile);
            grain.intensity.Override(0.15f);
            grain.active = false;

            EditorUtility.SetDirty(profile);
            return profile;
        }

        /// <summary>
        /// Лёгкий профиль для качества Mobile (веб-билд на телефоне/планшете, 60 fps): та же цветокоррекция (она вся
        /// сводится в одну LUT — почти бесплатно), bloom в четверть разрешения без HQ-фильтра, без DOF, аберрации и зерна.
        /// </summary>
        private static VolumeProfile EnsurePostProcessLight(VolumeProfile full)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProcessLightPath);
            if (profile != null)
                return profile;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, PostProcessLightPath);
            foreach (var source in full.components)
            {
                if (source is DepthOfField || source is ChromaticAberration || source is FilmGrain || source is MotionBlur)
                    continue;
                var copy = Object.Instantiate(source);
                copy.name = source.GetType().Name;
                copy.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                profile.components.Add(copy);
                AssetDatabase.AddObjectToAsset(copy, profile);
                if (copy is Bloom bloom)
                {
                    bloom.highQualityFiltering.Override(false);
                    bloom.downscale.Override(BloomDownscaleMode.Quarter);
                    bloom.maxIterations.Override(4);
                }
            }
            EditorUtility.SetDirty(profile);
            return profile;
        }

        /// <summary>Компонент профиля обязательно кладём под-ассетом — иначе после перезагрузки ссылки пустые.</summary>
        private static T Add<T>(VolumeProfile profile) where T : VolumeComponent
        {
            var c = profile.Add<T>();
            c.name = typeof(T).Name;
            c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(c, profile);
            return c;
        }

        private static AtmospherePreset EnsurePreset(string path, Material sky, VolumeProfile post, VolumeProfile light)
        {
            var preset = AssetDatabase.LoadAssetAtPath<AtmospherePreset>(path);
            if (preset != null)
            {
                if (preset.postProcessLight == null)
                {
                    preset.postProcessLight = light;
                    EditorUtility.SetDirty(preset);
                }
                return preset;
            }
            preset = ScriptableObject.CreateInstance<AtmospherePreset>();
            preset.skybox = sky;
            preset.postProcess = post;
            preset.postProcessLight = light;
            AssetDatabase.CreateAsset(preset, path);
            return preset;
        }

        // ------------------------------------------------------------------ URP

        /// <summary>HDR-цветокоррекция, без шаблонного профиля в ассетах URP (всё — в профилях пресета).</summary>
        public static void EnsurePipeline()
        {
            foreach (var path in PipelinePaths)
            {
                var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                if (asset == null)
                    continue;
                // Шаблонный SampleSceneProfile под всеми сценами мешал: всё — в профиле пресета.
                asset.volumeProfile = null;
                asset.colorGradingMode = ColorGradingMode.HighDynamicRange;
                EditorUtility.SetDirty(asset);
            }
        }

        // ------------------------------------------------------------------ сцена

        /// <summary>Объект Atmosphere (+ глобальный Volume) в открытой сцене; бывший PostProcess переиспользуется.</summary>
        public static Atmosphere AttachToScene(AtmospherePreset preset)
        {
            var atmosphere = Object.FindFirstObjectByType<Atmosphere>();
            if (atmosphere == null)
            {
                var volume = Object.FindObjectsByType<Volume>(FindObjectsSortMode.None).FirstOrDefault(v => v.isGlobal);
                var go = volume != null ? volume.gameObject : new GameObject();
                go.name = "Atmosphere";
                if (volume == null)
                {
                    volume = go.AddComponent<Volume>();
                    volume.isGlobal = true;
                }
                atmosphere = go.AddComponent<Atmosphere>();
            }

            var sun = Object.FindObjectsByType<Light>(FindObjectsSortMode.None)
                .Where(l => l.type == LightType.Directional)
                .OrderByDescending(l => l.name == "Sun")
                .FirstOrDefault();
            var so = new SerializedObject(atmosphere);
            if (so.FindProperty("preset").objectReferenceValue == null)
                so.FindProperty("preset").objectReferenceValue = preset;
            so.FindProperty("sun").objectReferenceValue = sun;
            so.FindProperty("volume").objectReferenceValue = atmosphere.GetComponent<Volume>();
            so.ApplyModifiedPropertiesWithoutUndo();

            atmosphere.Apply();
            return atmosphere;
        }
    }
}
