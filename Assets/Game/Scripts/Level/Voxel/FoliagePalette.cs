using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Палитра листвы (<see cref="FoliageConfig"/>, Configs/Foliage.json) — в глобалы шейдера ColorsAction/Foliage:
    /// _LeafPalette0..2 (линейные цвета) и _LeafPaletteParams (x — задана, y — красить листву кита, z — разброс).
    /// Без конфига — <see cref="Clear"/>: кит замка красится осенью по умолчанию, листва кита остаётся своей.
    /// <para>Палитры локаций (<see cref="FoliageConfig.Regions"/>) — <see cref="ApplyRegions"/>: карта сверху «столбец →
    /// номер палитры» (_LeafRegionMap, клетка = тексель, R8; 0 — общая палитра) и цвета _LeafPalettes[3 × номер].
    /// Тем же номером — цвета травы локаций (Grass.json <c>regions</c>, _GrassRegions).
    /// Пустые столбцы (вода, провалы) берут палитру ближайшего непустого, чтобы дерево на краю не меняло цвет.</para>
    /// </summary>
    public static class FoliagePalette
    {
        /// <summary>Сколько палитр локаций различает шейдер (размер массива _LeafPalettes — втрое больше).</summary>
        public const int MaxRegions = 15;

        private static readonly int Palette0 = Shader.PropertyToID("_LeafPalette0");
        private static readonly int Palette1 = Shader.PropertyToID("_LeafPalette1");
        private static readonly int Palette2 = Shader.PropertyToID("_LeafPalette2");
        private static readonly int Params = Shader.PropertyToID("_LeafPaletteParams");
        private static readonly int Palettes = Shader.PropertyToID("_LeafPalettes");
        private static readonly int RegionMap = Shader.PropertyToID("_LeafRegionMap");
        private static readonly int RegionParams = Shader.PropertyToID("_LeafRegionParams");

        private static readonly int GrassRegions = Shader.PropertyToID("_GrassRegions");

        private static Texture2D regionTexture;

        public static void Apply(FoliageConfig config)
        {
            if (config == null)
            {
                Clear();
                return;
            }

            Shader.SetGlobalVector(Palette0, Linear(config.Palette[0]));
            Shader.SetGlobalVector(Palette1, Linear(config.Palette[1]));
            Shader.SetGlobalVector(Palette2, Linear(config.Palette[2]));
            Shader.SetGlobalVector(Params, new Vector4(1f, config.KitLeaves ? 1f : 0f, config.Spread, 0f));
        }

        public static void Clear()
        {
            Shader.SetGlobalVector(Params, Vector4.zero);
            ClearRegions();
        }

        /// <summary>
        /// Палитры по локациям мира: <paramref name="map"/> — карта мира сверху (<see cref="WorldBuild.Map"/>).
        /// Нет карты или палитр локаций — у всей листвы общая палитра (<see cref="ClearRegions"/>).
        /// </summary>
        public static void ApplyRegions(FoliageConfig config, WorldMap map, GrassConfig grass = null)
        {
            if (config?.Regions == null || config.Regions.Count == 0 || map == null || map.Width == 0 || map.Depth == 0)
            {
                ClearRegions();
                return;
            }

            // номер палитры региона: 1..MaxRegions по порядку регионов карты, 0 — общая
            var slotOf = new Dictionary<string, byte>();
            var colors = new Vector4[MaxRegions * 3];
            var grassColors = new Vector4[MaxRegions * 3];
            foreach (var id in map.RegionIds)
            {
                if (slotOf.Count >= MaxRegions || !config.Regions.TryGetValue(id, out var palette) || palette == null || palette.Count < 3)
                    continue;
                var slot = (byte)(slotOf.Count + 1);
                slotOf[id] = slot;
                for (int k = 0; k < 3; k++)
                    colors[(slot - 1) * 3 + k] = Linear(palette[k]);
                if (grass == null || !grass.Regions.TryGetValue(id, out var g) || g == null)
                    continue;
                grassColors[(slot - 1) * 3] = Linear(g.Root); // a = 1 — цвета заданы
                grassColors[(slot - 1) * 3 + 1] = Linear(g.Tip);
                var dry = Linear(g.Dry);
                dry.w = g.DryShare;
                grassColors[(slot - 1) * 3 + 2] = dry;
            }

            if (slotOf.Count == 0)
            {
                ClearRegions();
                return;
            }

            int w = map.Width, d = map.Depth;
            var cells = new byte[w * d];
            var known = new bool[w * d];
            var queue = new Queue<int>();
            for (int z = 0; z < d; z++)
            for (int x = 0; x < w; x++)
            {
                var region = map.RegionAt(map.MinX + x, map.MinZ + z);
                if (region == null)
                    continue;
                var i = z * w + x;
                known[i] = true;
                cells[i] = slotOf.TryGetValue(region, out var s) ? s : (byte)0;
                queue.Enqueue(i);
            }

            // пустые столбцы — палитра ближайшего столбца с регионом (заливка от всех краёв разом)
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                int x = i % w, z = i / w;
                Spread(x - 1, z);
                Spread(x + 1, z);
                Spread(x, z - 1);
                Spread(x, z + 1);

                void Spread(int nx, int nz)
                {
                    if (nx < 0 || nz < 0 || nx >= w || nz >= d)
                        return;
                    var n = nz * w + nx;
                    if (known[n])
                        return;
                    known[n] = true;
                    cells[n] = cells[i];
                    queue.Enqueue(n);
                }
            }

            if (regionTexture == null || regionTexture.width != w || regionTexture.height != d)
            {
                if (regionTexture != null && Application.isPlaying)
                    Object.Destroy(regionTexture);
                else if (regionTexture != null)
                    Object.DestroyImmediate(regionTexture);
                regionTexture = new Texture2D(w, d, TextureFormat.R8, false, true)
                {
                    name = "LeafRegionMap",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.DontSave
                };
            }

            regionTexture.SetPixelData(cells, 0);
            regionTexture.Apply(false, false);
            Shader.SetGlobalVectorArray(Palettes, colors);
            Shader.SetGlobalVectorArray(GrassRegions, grassColors);
            Shader.SetGlobalTexture(RegionMap, regionTexture);
            Shader.SetGlobalVector(RegionParams, new Vector4(map.MinX, map.MinZ, 1f / w, 1f / d));
        }

        /// <summary>Палитры локаций выключены: у всей листвы общая палитра.</summary>
        public static void ClearRegions()
        {
            Shader.SetGlobalVectorArray(Palettes, new Vector4[MaxRegions * 3]);
            Shader.SetGlobalVectorArray(GrassRegions, new Vector4[MaxRegions * 3]);
            Shader.SetGlobalVector(RegionParams, Vector4.zero);
        }

        private static Vector4 Linear(string hex)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out var c))
                c = Color.magenta;
            return QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;
        }
    }
}
