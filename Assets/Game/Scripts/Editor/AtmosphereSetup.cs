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
        public const string DayNightPath = Folder + "/DayNight_Default.asset";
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
            return gradient;
        }

        // ------------------------------------------------------------------ день и ночь

        /// <summary>
        /// Профиль суток по умолчанию: день — пресет референса, к нему рассвет, закат и ночь (свои небо и свет; ночь —
        /// холодная луна и звёзды, читаемая, не чёрная; свой пост-процесс). Существующие ассеты не трогает.
        /// </summary>
        public static DayNightProfile EnsureDayNight(AtmospherePreset day)
        {
            var profile = AssetDatabase.LoadAssetAtPath<DayNightProfile>(DayNightPath);
            if (profile != null)
                return profile;

            var nightPost = EnsurePostVariant(day.postProcess, "PostProcess_Night.asset", exposure: -0.15f, temperature: -18f, saturation: 5f);
            var nightPostLight = EnsurePostVariant(day.postProcessLight, "PostProcess_Night_Mobile.asset", exposure: -0.15f, temperature: -18f, saturation: 5f);

            var dawn = EnsureVariant(day, "Atmosphere_Dawn", null, p =>
            {
                p.sunColor = new Color(1f, 0.72f, 0.52f);
                p.sunIntensity = 1.05f;
                p.ambientSky = new Color(0.48f, 0.46f, 0.66f);
                p.ambientEquator = new Color(0.62f, 0.48f, 0.56f);
                p.ambientGround = new Color(0.30f, 0.26f, 0.34f);
                p.distanceColor = new Color(0.94f, 0.74f, 0.78f);
                p.heightColor = new Color(0.78f, 0.62f, 0.80f);
            }, m =>
            {
                m.SetColor("_TopColor", new Color(0.40f, 0.46f, 0.82f));
                m.SetColor("_HorizonColor", new Color(1f, 0.74f, 0.66f));
                m.SetColor("_BottomColor", new Color(0.72f, 0.56f, 0.74f));
                m.SetColor("_GlowColor", new Color(1f, 0.70f, 0.55f));
                m.SetColor("_SunColor", new Color(2.2f, 1.4f, 0.9f));
            });
            var dusk = EnsureVariant(day, "Atmosphere_Dusk", null, p =>
            {
                p.sunColor = new Color(1f, 0.58f, 0.40f);
                p.sunIntensity = 1.0f;
                p.ambientSky = new Color(0.42f, 0.36f, 0.60f);
                p.ambientEquator = new Color(0.62f, 0.40f, 0.48f);
                p.ambientGround = new Color(0.26f, 0.20f, 0.30f);
                p.distanceColor = new Color(0.86f, 0.56f, 0.64f);
                p.heightColor = new Color(0.62f, 0.44f, 0.70f);
            }, m =>
            {
                m.SetColor("_TopColor", new Color(0.26f, 0.24f, 0.58f));
                m.SetColor("_HorizonColor", new Color(1f, 0.56f, 0.44f));
                m.SetColor("_BottomColor", new Color(0.52f, 0.34f, 0.56f));
                m.SetColor("_GlowColor", new Color(1f, 0.52f, 0.36f));
                m.SetColor("_SunColor", new Color(2.4f, 1.1f, 0.6f));
            });
            var night = EnsureVariant(day, "Atmosphere_Night", p =>
            {
                p.postProcess = nightPost;
                p.postProcessLight = nightPostLight;
            }, p =>
            {
                // Луна: холодный свет, тени мягче; ночь читаемая — цвета врагов должны различаться.
                p.sunColor = new Color(0.62f, 0.72f, 1f);
                p.sunIntensity = 0.55f;
                p.shadowStrength = 0.6f;
                p.ambientSky = new Color(0.26f, 0.32f, 0.56f);
                p.ambientEquator = new Color(0.22f, 0.24f, 0.42f);
                p.ambientGround = new Color(0.12f, 0.12f, 0.22f);
                p.distanceColor = new Color(0.20f, 0.24f, 0.44f);
                p.heightColor = new Color(0.14f, 0.16f, 0.34f);
            }, m =>
            {
                m.SetColor("_TopColor", new Color(0.04f, 0.06f, 0.18f));
                m.SetColor("_HorizonColor", new Color(0.18f, 0.22f, 0.42f));
                m.SetColor("_BottomColor", new Color(0.10f, 0.11f, 0.26f));
                m.SetColor("_GlowColor", new Color(0.30f, 0.36f, 0.62f));
                m.SetColor("_SunColor", new Color(1.1f, 1.2f, 1.4f));
                m.SetFloat("_SunSize", 0.02f);
                m.SetFloat("_SunHalo", 0.15f);
                m.SetFloat("_StarsIntensity", 1.6f);
            });

            profile = ScriptableObject.CreateInstance<DayNightProfile>();
            profile.keys.Add(new DayNightProfile.Key { hour = 0f, preset = night });
            profile.keys.Add(new DayNightProfile.Key { hour = 4.5f, preset = night });
            profile.keys.Add(new DayNightProfile.Key { hour = 6.5f, preset = dawn });
            profile.keys.Add(new DayNightProfile.Key { hour = 9f, preset = day });
            profile.keys.Add(new DayNightProfile.Key { hour = 16f, preset = day });
            profile.keys.Add(new DayNightProfile.Key { hour = 18.5f, preset = dusk });
            profile.keys.Add(new DayNightProfile.Key { hour = 20.5f, preset = night });
            profile.yaw = day.sunYaw;
            AssetDatabase.CreateAsset(profile, DayNightPath);
            return profile;
        }

        /// <summary>Копия пресета дня со своим небом (копия материала) и правками.</summary>
        private static AtmospherePreset EnsureVariant(AtmospherePreset day, string name, System.Action<AtmospherePreset> links,
            System.Action<AtmospherePreset> edit, System.Action<Material> sky)
        {
            var path = $"{Folder}/{name}.asset";
            var preset = AssetDatabase.LoadAssetAtPath<AtmospherePreset>(path);
            if (preset != null)
                return preset;
            preset = Object.Instantiate(day);
            preset.name = name;
            links?.Invoke(preset);
            edit(preset);
            if (day.skybox != null)
            {
                var skyPath = $"{Folder}/SkyGradient_{name.Replace("Atmosphere_", "")}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
                if (mat == null)
                {
                    mat = new Material(day.skybox) { name = System.IO.Path.GetFileNameWithoutExtension(skyPath) };
                    sky(mat);
                    AssetDatabase.CreateAsset(mat, skyPath);
                }
                preset.skybox = mat;
            }
            AssetDatabase.CreateAsset(preset, path);
            return preset;
        }

        /// <summary>Копия профиля пост-процесса с другой экспозицией, балансом белого и насыщенностью (ночь).</summary>
        private static VolumeProfile EnsurePostVariant(VolumeProfile source, string file, float exposure, float temperature, float saturation)
        {
            var path = $"{Folder}/{file}";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile != null || source == null)
                return profile ?? source;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            foreach (var c in source.components)
            {
                var copy = Object.Instantiate(c);
                copy.name = c.GetType().Name;
                copy.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                profile.components.Add(copy);
                AssetDatabase.AddObjectToAsset(copy, profile);
                if (copy is ColorAdjustments ca)
                {
                    ca.postExposure.Override(ca.postExposure.value + exposure);
                    ca.saturation.Override(saturation);
                }
                if (copy is WhiteBalance wb)
                    wb.temperature.Override(temperature);
                if (copy is Vignette v)
                    v.intensity.Override(v.intensity.value + 0.06f);
            }
            EditorUtility.SetDirty(profile);
            return profile;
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
            if (so.FindProperty("dayNight").objectReferenceValue == null && atmosphere.Preset != null)
                so.FindProperty("dayNight").objectReferenceValue = EnsureDayNight(atmosphere.Preset);
            so.ApplyModifiedPropertiesWithoutUndo();

            atmosphere.Apply();
            return atmosphere;
        }
    }
}
