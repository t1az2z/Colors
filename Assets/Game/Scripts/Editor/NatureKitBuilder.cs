using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кит Stylized Nature MegaKit (Quaternius, CC0) — Assets/Game/Art/External/Stylized Nature MegaKit[Standard].
    /// Меню ColorsAction → Art → Build Nature Kit:
    /// <list type="bullet">
    /// <item>импорт моделей «FBX (Unity)»: Read/Write (россыпь и реквизит запекаются в меши кусков), без анимаций;
    /// текстуры — не больше 512 (веб на телефоне);</item>
    /// <item>материалы на ColorsAction/Foliage в Assets/Game/Art/Nature/Materials: кора и камни — серые до раскрытия,
    /// листва, кусты, трава и галька — растут с кольцом; ветер по высоте;</item>
    /// <item>префабы россыпи Resources/Nature/&lt;модель&gt; (ключи в Surfaces.json) и вариантов реквизита
    /// Resources/Props/Nature/&lt;тип&gt;_&lt;i&gt; (ключи в Props.json).</item>
    /// </list>
    /// Перезапуск безопасен: материалы и префабы перезаписываются.
    /// </summary>
    public static class NatureKitBuilder
    {
        private const string Kit = "Assets/Game/Art/External/Stylized Nature MegaKit[Standard]";
        private const string Models = Kit + "/FBX (Unity)";
        private const string Textures = Kit + "/Textures";
        private const string MaterialDir = "Assets/Game/Art/Nature/Materials";
        private const string ScatterDir = "Assets/Game/Resources/Nature";
        private const string PropDir = "Assets/Game/Resources/Props/Nature";
        private const int MaxTexture = 512;

        /// <summary>Материал: текстура кита, режим раскрытия (0 — растёт, 1 — серое), вырезание, ветер (м), высота ветра (м), дрожание (м).</summary>
        private sealed class Mat
        {
            public string Texture;
            public int Mode;
            public float Cutoff;
            public float Wind;
            public float WindHeight = 1f;
            public float Flutter;
            public bool TwoSided = true;
            public float Smoothness = 0.05f;
            public Color Tint = Color.white;

            /// <summary>Листва под палитру Configs/Foliage.json (если там kitLeaves): цвет — палитра, свет — яркость текстуры.</summary>
            public bool Palette;

            /// <summary>Только палитра локации (без неё — своя текстура) и насколько темнее палитры: хвоя.</summary>
            public float RegionShade;
        }

        // Текстуры камней кита тёмные (их осветляет фирменный шейдер кита) — поднимаем до светлого мшистого камня.
        private static readonly Color StoneTint = new Color(1.75f, 1.7f, 1.7f, 1f);

        private static readonly Dictionary<string, Mat> Materials = new Dictionary<string, Mat>
        {
            ["Nature_Bark_Normal"] = new Mat { Texture = "Bark_NormalTree", Mode = 1, TwoSided = false },
            ["Nature_Bark_Dead"] = new Mat { Texture = "Bark_DeadTree", Mode = 1, TwoSided = false },
            ["Nature_Bark_Twisted"] = new Mat { Texture = "Bark_TwistedTree", Mode = 1, TwoSided = false },
            ["Nature_Leaves_Tree"] = new Mat { Texture = "Leaves_NormalTree_C", Cutoff = 0.5f, Wind = 0.1f, WindHeight = 4f, Flutter = 0.02f, Palette = true },
            ["Nature_Leaves_Pine"] = new Mat { Texture = "Leaf_Pine_C", Cutoff = 0.5f, Wind = 0.08f, WindHeight = 4.5f, Flutter = 0.015f, RegionShade = 0.4f },
            ["Nature_Leaves_Twisted"] = new Mat { Texture = "Leaves_TwistedTree_C", Cutoff = 0.5f, Wind = 0.12f, WindHeight = 6f, Flutter = 0.02f, Palette = true },
            ["Nature_Leaves_Bush"] = new Mat { Texture = "Leaves_TwistedTree", Tint = new Color(0.36f, 0.55f, 0.16f, 1f), Cutoff = 0.5f, Wind = 0.04f, WindHeight = 0.9f, Flutter = 0.01f, Palette = true },
            ["Nature_Leaves_BushFlowers"] = new Mat { Texture = "Leaves_NormalTree_C", Cutoff = 0.5f, Wind = 0.04f, WindHeight = 0.9f, Flutter = 0.01f, Palette = true },
            ["Nature_Plants"] = new Mat { Texture = "Leaves", Cutoff = 0.5f, Wind = 0.05f, WindHeight = 0.6f, Flutter = 0.01f },
            ["Nature_Flowers"] = new Mat { Texture = "Flowers", Cutoff = 0.5f, Wind = 0.05f, WindHeight = 0.6f, Flutter = 0.01f },
            ["Nature_Grass"] = new Mat { Texture = "Grass", Wind = 0.06f, WindHeight = 0.35f },
            ["Nature_Rocks"] = new Mat { Texture = "Rocks_Diffuse", Mode = 1, TwoSided = false, Tint = StoneTint },
            ["Nature_PathRocks"] = new Mat { Texture = "PathRocks_Diffuse", Mode = 1, TwoSided = false, Tint = StoneTint },
            ["Nature_Pebbles"] = new Mat { Texture = "PathRocks_Diffuse", TwoSided = false, Tint = new Color(1.35f, 1.3f, 1.3f, 1f) },
            ["Nature_Mushrooms"] = new Mat { Texture = "Mushrooms", TwoSided = false, Smoothness = 0.2f },
        };

        /// <summary>Материал по имени исходного материала модели; для кустов — свои (ветер ниже).</summary>
        private static string MaterialFor(string model, string source)
        {
            var bush = model.StartsWith("Bush_");
            switch (source)
            {
                case "Bark_NormalTree": return "Nature_Bark_Normal";
                case "Bark_DeadTree": return "Nature_Bark_Dead";
                case "Bark_TwistedTree": return "Nature_Bark_Twisted";
                case "Leaves_NormalTree": return bush ? "Nature_Leaves_BushFlowers" : "Nature_Leaves_Tree";
                case "Leaves_Pine": return "Nature_Leaves_Pine";
                case "Leaves_TwistedTree": return bush ? "Nature_Leaves_Bush" : "Nature_Leaves_Twisted";
                case "Leaves": return "Nature_Plants";
                case "Flowers": return "Nature_Flowers";
                case "Grass": return "Nature_Grass";
                case "Rocks": return "Nature_Rocks";
                case "PathRocks": return model.StartsWith("Pebble_") ? "Nature_Pebbles" : "Nature_PathRocks";
                case "Mushrooms": return "Nature_Mushrooms";
                default: return null;
            }
        }

        /// <summary>Россыпь: модели кита → Resources/Nature/&lt;модель&gt;.</summary>
        private static readonly string[] ScatterModels =
        {
            "Grass_Common_Short", "Grass_Common_Tall", "Grass_Wispy_Short", "Clover_1", "Flower_3_Single", "Pebble_Round_1", "Pebble_Round_2", "Pebble_Round_3", "Pebble_Square_1",
            "Pebble_Square_2", "Pebble_Square_3", "Mushroom_Common"
        };

        /// <summary>Реквизит: тип из Props.json → модели вариантов по порядку.</summary>
        private static readonly Dictionary<string, string[]> PropModels = new Dictionary<string, string[]>
        {
            ["tree"] = new[] { "CommonTree_1", "CommonTree_2", "CommonTree_3", "CommonTree_4", "CommonTree_5" },
            ["pine"] = new[] { "Pine_1", "Pine_2", "Pine_3", "Pine_4", "Pine_5" },
            ["twisted_tree"] = new[] { "TwistedTree_1", "TwistedTree_2", "TwistedTree_3", "TwistedTree_4", "TwistedTree_5" },
            ["dead_tree"] = new[] { "DeadTree_1", "DeadTree_2", "DeadTree_3", "DeadTree_4", "DeadTree_5" },
            ["rock_big"] = new[] { "Rock_Medium_1", "Rock_Medium_2", "Rock_Medium_3" },
            ["bush"] = new[] { "Bush_Common", "Bush_Common_Flowers" },
            ["fern"] = new[] { "Fern_1" },
            ["plant"] = new[] { "Plant_1", "Plant_1_Big", "Plant_7_Big" },
            ["flowers"] = new[] { "Flower_3_Group", "Flower_4_Group" },
            ["mushroom"] = new[] { "Mushroom_Common", "Mushroom_Laetiporus" },
            ["path_stones"] = new[] { "RockPath_Round_Small_1", "RockPath_Round_Small_2", "RockPath_Round_Small_3", "RockPath_Square_Small_1", "RockPath_Square_Small_2", "RockPath_Square_Small_3" },
        };

        [MenuItem("ColorsAction/Art/Build Nature Kit")]
        public static void Build()
        {
            var log = new System.Text.StringBuilder();
            ImportSettings(log);
            var materials = BuildMaterials();
            Directory.CreateDirectory(ScatterDir);
            Directory.CreateDirectory(PropDir);
            foreach (var model in ScatterModels)
                MakePrefab(model, $"{ScatterDir}/{model}.prefab", materials, log);
            foreach (var kv in PropModels)
            {
                for (int i = 0; i < kv.Value.Length; i++)
                    MakePrefab(kv.Value[i], $"{PropDir}/{kv.Key}_{i}.prefab", materials, log);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("Nature kit built.\n" + log);
        }

        private static void ImportSettings(System.Text.StringBuilder log)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { Models }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!(AssetImporter.GetAtPath(path) is ModelImporter mi))
                        continue;
                    // стволы деревьев тяжелее листвы: запекание берёт у них упрощённый Mesh LOD (RevealMeshBatch.WoodLod)
                    var tree = System.IO.Path.GetFileName(path).Contains("Tree_") || System.IO.Path.GetFileName(path).StartsWith("Pine_");
                    if (mi.generateMeshLods == tree && mi.isReadable && !mi.importAnimation && mi.animationType == ModelImporterAnimationType.None && !mi.importCameras && !mi.importLights)
                        continue;
                    mi.isReadable = true;
                    mi.generateMeshLods = tree;
                    mi.importAnimation = false;
                    mi.animationType = ModelImporterAnimationType.None;
                    mi.importCameras = false;
                    mi.importLights = false;
                    mi.SaveAndReimport();
                }

                foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Textures }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!(AssetImporter.GetAtPath(path) is TextureImporter ti) || ti.maxTextureSize <= MaxTexture)
                        continue;
                    ti.maxTextureSize = MaxTexture;
                    ti.mipmapEnabled = true;
                    ti.SaveAndReimport();
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        private static Dictionary<string, Material> BuildMaterials()
        {
            Directory.CreateDirectory(MaterialDir);
            var shader = Shader.Find("ColorsAction/Foliage");
            var result = new Dictionary<string, Material>();
            foreach (var kv in Materials)
            {
                var path = $"{MaterialDir}/{kv.Key}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                {
                    m = new Material(shader) { name = kv.Key };
                    AssetDatabase.CreateAsset(m, path);
                }

                m.shader = shader;
                var d = kv.Value;
                var tex = FindTexture(d.Texture);
                m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", d.Tint);
                m.SetFloat("_Cutoff", d.Cutoff);
                m.SetFloat("_Smoothness", d.Smoothness);
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_RevealMode", d.Mode);
                m.SetFloat("_Wind", d.Wind);
                m.SetFloat("_WindHeight", d.WindHeight);
                m.SetFloat("_WindFlutter", d.Flutter);
                m.SetFloat("_Cull", d.TwoSided ? 0f : 2f);
                // палитра листвы: средний свет непрозрачной части текстуры → 1 (лист ни темнее, ни светлее палитры)
                m.SetFloat("_Recolor", d.Palette ? 1f : d.RegionShade > 0f ? 3f : 0f);
                m.SetFloat("_RecolorGain", d.Palette || d.RegionShade > 0f ? (d.Palette ? 1f : d.RegionShade) / Mathf.Max(0.05f, MeanLuminance(tex)) : 1f);
                m.enableInstancing = false;
                EditorUtility.SetDirty(m);
                result[kv.Key] = m;
            }

            return result;
        }

        /// <summary>Средняя яркость (линейная) по пикселям с альфой больше половины; читает файл, не импорт.</summary>
        private static float MeanLuminance(Texture2D texture)
        {
            if (texture == null)
                return 1f;
            var copy = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!copy.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(texture))))
                    return 1f;
                double sum = 0;
                long n = 0;
                var px = copy.GetPixels32();
                for (int i = 0; i < px.Length; i += 7)
                {
                    var c = px[i];
                    if (c.a < 128)
                        continue;
                    var lin = new Color(c.r / 255f, c.g / 255f, c.b / 255f).linear;
                    sum += lin.r * 0.299 + lin.g * 0.587 + lin.b * 0.114;
                    n++;
                }

                return n > 0 ? (float)(sum / n) : 1f;
            }
            finally
            {
                Object.DestroyImmediate(copy);
            }
        }

        private static Texture2D FindTexture(string name)
        {
            foreach (var ext in new[] { ".png", ".jpg" })
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Textures}/{name}{ext}");
                if (t != null)
                    return t;
            }

            Debug.LogWarning("Nature kit: no texture " + name);
            return null;
        }

        private static void MakePrefab(string model, string path, Dictionary<string, Material> materials, System.Text.StringBuilder log)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/{model}.fbx");
            if (source == null)
            {
                log.AppendLine("missing model " + model);
                return;
            }

            var mf = source.GetComponentInChildren<MeshFilter>();
            var mr = source.GetComponentInChildren<MeshRenderer>();
            if (mf == null || mr == null)
            {
                log.AppendLine("no mesh in " + model);
                return;
            }

            var mats = new Material[mr.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++)
            {
                var src = mr.sharedMaterials[i] != null ? mr.sharedMaterials[i].name : "";
                var key = MaterialFor(model, src);
                mats[i] = key != null && materials.TryGetValue(key, out var m) ? m : null;
                if (mats[i] == null)
                    log.AppendLine($"{model}: no material for '{src}'");
            }

            var go = new GameObject(Path.GetFileNameWithoutExtension(path));
            try
            {
                // Меш — в осях модели: дочерний поворот/масштаб FBX переносится в корень префаба нельзя (запекание
                // берёт только sharedMesh), поэтому у моделей «FBX (Unity)» он единичный — проверяем.
                var t = mf.transform;
                if (t != source.transform && ((t.localScale - Vector3.one).sqrMagnitude > 1e-4f || Quaternion.Angle(t.localRotation, Quaternion.identity) > 0.1f))
                    log.AppendLine($"{model}: mesh node has rotation/scale {t.localRotation.eulerAngles} {t.localScale}");
                go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = mats;
                PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
