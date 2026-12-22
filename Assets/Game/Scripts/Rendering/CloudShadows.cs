using ColorsAction.Configs;
using ColorsAction.Unity.Voxel;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Тени облаков (Configs/RegionMoods.json clouds): каждый кадр рисует маленькую бесшовную карту облаков
    /// (Art/Shaders/CloudShadow.shader) и вешает её солнцу как cookie. Сила — смесь по локациям; где она нулевая (ночь,
    /// пасмурно), cookie снят и ничего не стоит. Ведёт <see cref="RegionMoodDriver"/>.
    /// </summary>
    public sealed class CloudShadows
    {
        private static readonly int PeriodId = Shader.PropertyToID("_Period");
        private static readonly int CoverId = Shader.PropertyToID("_Cover");
        private static readonly int SoftnessId = Shader.PropertyToID("_Softness");
        private static readonly int StrengthId = Shader.PropertyToID("_Strength");
        private static readonly int ScrollId = Shader.PropertyToID("_Scroll");
        private const int Size = 256;
        private const int Cells = 5; // крупных облаков на сторону карты

        private readonly CloudsConfig config;
        private readonly Material material;
        private RenderTexture map;
        private Light sun;
        private float time;

        /// <summary>Сила тени сейчас, 0..1.</summary>
        public float Strength { get; private set; }

        public CloudShadows(CloudsConfig cloudsConfig)
        {
            config = cloudsConfig;
            var source = ArtAssets.Load<Material>("Fx/CloudShadow");
            if (source == null)
                Debug.LogWarning("Тени облаков: нет материала Resources/Fx/CloudShadow");
            else
                material = new Material(source);
        }

        public void Tick(Light light, float strength, float dt)
        {
            time += dt;
            if (light != sun)
            {
                Detach();
                sun = light;
            }

            Strength = material != null && sun != null ? Mathf.Clamp01(strength) : 0f;
            if (Strength < 0.005f)
            {
                Detach();
                return;
            }

            if (map == null)
            {
                map = new RenderTexture(Size, Size, 0, RenderTextureFormat.R8, RenderTextureReadWrite.Linear)
                {
                    name = "Cloud Shadows", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave
                };
            }

            var tile = config.CloudSize * Cells;
            var shift = config.Speed * time / tile;
            material.SetFloat(PeriodId, Cells);
            material.SetFloat(CoverId, config.Cover);
            material.SetFloat(SoftnessId, config.Softness);
            material.SetFloat(StrengthId, Strength);
            // остаток от целого: у бесшовной карты он не виден, а точность за долгую игру не теряется
            material.SetVector(ScrollId, new Vector4(
                Mathf.Repeat(shift, 1f), Mathf.Repeat(shift * 0.35f, 1f), Mathf.Repeat(shift * 1.4f, 1f), Mathf.Repeat(shift * 0.1f, 1f)));
            Graphics.Blit(null, map, material);

            if (sun.cookie == map)
                return;
            sun.cookie = map;
            sun.GetUniversalAdditionalLightData().lightCookieSize = new Vector2(tile, tile);
        }

        private void Detach()
        {
            if (sun != null && map != null && sun.cookie == map)
                sun.cookie = null;
        }

        public void Dispose()
        {
            Detach();
            sun = null;
            if (map != null)
            {
                map.Release();
                Object.Destroy(map);
            }

            if (material != null)
                Object.Destroy(material);
        }
    }
}
