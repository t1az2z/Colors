using System;
using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Единственная точка загрузки арт-ассетов мира (текстуры поверхностей, россыпь, позже — реквизит) по ключу
    /// из каталогов. Сейчас — Resources; переезд на Addressables (группы по биомам, вместе с раскрытием мира) меняет
    /// только этот класс.
    /// </summary>
    public static class ArtAssets
    {
        public static T Load<T>(string key) where T : UnityEngine.Object =>
            string.IsNullOrEmpty(key) ? null : Resources.Load<T>(key);
    }

    /// <summary>
    /// Раскраска воксельного мира для <see cref="VoxelLevelView"/>: массив текстур поверхностей
    /// (Resources/Surfaces/SurfaceArray — Texture2DArray, порядок кадров — SurfaceArrayKeys.json), слои по каталогу
    /// Configs/Surfaces.json (<see cref="SurfaceLayers"/>) и материал-шаблон на шейдере ColorsAction/Terrain
    /// (Resources/Surfaces/Terrain.mat — держит шейдер в сборке).
    /// </summary>
    public sealed class SurfaceArt
    {
        public const string ArrayKey = "Surfaces/SurfaceArray";
        public const string KeysKey = "Surfaces/SurfaceArrayKeys";
        public const string MaterialKey = "Surfaces/Terrain";
        public const string ShaderName = "ColorsAction/Terrain";

        public SurfaceLayers Layers { get; private set; }
        public Texture2DArray Array { get; private set; }
        public Material Template { get; private set; }

        [Serializable]
        private sealed class KeysFile
        {
            public int size;
            public string[] keys;
        }

        /// <summary>Загружает раскраску; null — ассетов нет (тогда мир остаётся серым, в лог — предупреждение).</summary>
        public static SurfaceArt Load(IReadOnlyDictionary<string, SurfaceConfig> catalog)
        {
            var array = ArtAssets.Load<Texture2DArray>(ArrayKey);
            var keysAsset = ArtAssets.Load<TextAsset>(KeysKey);
            var template = ArtAssets.Load<Material>(MaterialKey);
            if (template == null)
            {
                var shader = Shader.Find(ShaderName);
                if (shader != null)
                    template = new Material(shader) { hideFlags = HideFlags.DontSave };
            }

            if (array == null || keysAsset == null || template == null)
            {
                Debug.LogWarning($"Раскраска: нет {ArrayKey}, {KeysKey} или шейдера {ShaderName} — мир остаётся серым " +
                                 "(python Tools/Art/make_surface_textures.py)");
                return null;
            }

            var keys = JsonUtility.FromJson<KeysFile>(keysAsset.text)?.keys ?? System.Array.Empty<string>();
            if (keys.Length != array.depth)
                Debug.LogWarning($"Раскраска: в {KeysKey} {keys.Length} ключей, в массиве {array.depth} кадров");
            var layers = new SurfaceLayers(catalog, keys);
            if (layers.Missing.Count > 0)
                Debug.LogWarning("Раскраска: нет текстур для\n" + string.Join("\n", layers.Missing));
            SetLookGlobals(layers, array.depth);
            return new SurfaceArt { Layers = layers, Array = array, Template = template };
        }

        /// <summary>Сколько слоёв описывают массивы вида в шейдере (TerrainInput.hlsl, SURFACE_LOOK_LAYERS).</summary>
        public const int MaxLookLayers = 32;

        public const string StochasticKeyword = "_TERRAIN_STOCHASTIC";

        /// <summary>
        /// Стохастический тайлинг — 3 выборки вместо одной на верх; на телефоне (в том числе мобильный браузер)
        /// выключен ради 60 FPS.
        /// </summary>
        public static bool StochasticEnabled => !Application.isMobilePlatform;

        private static readonly int LookAId = Shader.PropertyToID("_SurfaceLookA");
        private static readonly int LookBId = Shader.PropertyToID("_SurfaceLookB");
        private static readonly int LookCId = Shader.PropertyToID("_SurfaceLookC");
        private static readonly int LookDId = Shader.PropertyToID("_SurfaceLookD");
        private static readonly int SideLookId = Shader.PropertyToID("_SurfaceSideLook");
        private static readonly int MossAId = Shader.PropertyToID("_SurfaceMossA");
        private static readonly int MossBId = Shader.PropertyToID("_SurfaceMossB");

        /// <summary>
        /// Вид слоёв (Surfaces.json "look") — глобальные массивы шейдера: A — размер текстуры (м), слой варианта,
        /// флаги, крупный шум; B — разброс оттенка, яркости, размер пятен варианта, множитель яркости; C — оттенок верха
        /// (линейный) и насыщенность; D — оттенок клеток варианта; SideLook — оттенок × яркость и насыщенность слоя на
        /// боках. Индекс — номер слоя (0 — грейбокс).
        /// </summary>
        private static void SetLookGlobals(SurfaceLayers layers, int depth)
        {
            if (depth + 1 > MaxLookLayers)
                Debug.LogWarning($"Раскраска: {depth} кадров, вид задаётся только первым {MaxLookLayers - 1}");
            var a = new Vector4[MaxLookLayers];
            var b = new Vector4[MaxLookLayers];
            var c = new Vector4[MaxLookLayers];
            var d = new Vector4[MaxLookLayers];
            var side = new Vector4[MaxLookLayers];
            var mossA = new Vector4[MaxLookLayers];
            var mossB = new Vector4[MaxLookLayers];
            var white = new Vector4(1f, 1f, 1f, 1f);
            for (int i = 0; i < MaxLookLayers; i++)
            {
                c[i] = d[i] = side[i] = white;
                if (i == 0)
                    continue;
                var look = layers.Look(i);
                a[i] = new Vector4(look.Size, look.Variant, look.Flags, look.Macro);
                b[i] = new Vector4(look.Hue, look.Value, look.VariantScale, look.Brightness);
                if (layers.HasLook(i))
                {
                    c[i] = new Vector4(look.Tint.R, look.Tint.G, look.Tint.B, look.Saturation);
                    d[i] = new Vector4(look.VariantTint.R, look.VariantTint.G, look.VariantTint.B, 1f);
                    mossA[i] = new Vector4(look.MossColor.R, look.MossColor.G, look.MossColor.B, look.MossAmount);
                    mossB[i] = new Vector4(look.MossHeight, look.MossSoftness, look.MossScale, look.MossStrength);
                }

                var s = layers.SideLook(i);
                side[i] = new Vector4(s.Tint.R, s.Tint.G, s.Tint.B, s.Saturation);
            }

            Shader.SetGlobalVectorArray(LookAId, a);
            Shader.SetGlobalVectorArray(LookBId, b);
            Shader.SetGlobalVectorArray(LookCId, c);
            Shader.SetGlobalVectorArray(LookDId, d);
            Shader.SetGlobalVectorArray(SideLookId, side);
            Shader.SetGlobalVectorArray(MossAId, mossA);
            Shader.SetGlobalVectorArray(MossBId, mossB);
        }

        /// <summary>Текстура карты поверхностей этажа (point, clamp, без мипов).</summary>
        public static Texture2D CreateMapTexture(SurfaceMap map, Texture2D reuse = null)
        {
            var tex = reuse;
            if (tex == null || tex.width != map.Width || tex.height != map.Height)
            {
                if (reuse != null)
                    DestroySafe(reuse);
                tex = new Texture2D(map.Width, map.Height, TextureFormat.RGBA32, false, true)
                {
                    name = "SurfaceMap",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.DontSave
                };
            }

            tex.SetPixelData(map.Pixels, 0);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>Материал раскраски: грейбокс (_BaseMap, _BaseColor, гладкость) — из материала мира.</summary>
        public Material CreateMaterial(Material world, Color baseColor, Texture2D map, SurfaceMap info, string name)
        {
            var m = new Material(Template) { name = name, hideFlags = HideFlags.DontSave };
            if (world != null)
            {
                if (world.HasProperty("_BaseMap"))
                {
                    m.SetTexture("_BaseMap", world.GetTexture("_BaseMap"));
                    m.SetTextureScale("_BaseMap", world.GetTextureScale("_BaseMap"));
                    m.SetTextureOffset("_BaseMap", world.GetTextureOffset("_BaseMap"));
                }

                if (world.HasProperty("_Smoothness"))
                    m.SetFloat("_Smoothness", world.GetFloat("_Smoothness"));
                if (world.HasProperty("_Metallic"))
                    m.SetFloat("_Metallic", world.GetFloat("_Metallic"));
            }

            m.SetColor("_BaseColor", baseColor);
            m.SetTexture("_SurfaceArray", Array);
            m.SetTexture("_SurfaceMap", map);
            m.SetVector("_SurfaceMapInfo", new Vector4(info.MinX, info.MinZ, info.Width, info.Height));
            if (StochasticEnabled)
                m.EnableKeyword(StochasticKeyword);
            else
                m.DisableKeyword(StochasticKeyword);
            return m;
        }

        private static void DestroySafe(UnityEngine.Object o)
        {
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(o);
            else
                UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
