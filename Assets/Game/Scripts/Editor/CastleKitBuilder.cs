using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кит руин замка (модели — Tools/Blender/make_castle_models.py, текстуры — make_castle_textures.py).
    /// Меню ColorsAction → Art → Build Castle Kit:
    /// <list type="bullet">
    /// <item>импорт моделей Assets/Game/Art/Models/Castle — общий (ModelImportSettings: Read/Write, без материалов);
    /// текстуры — не больше 512, листья без sRGB (в каналах данные: R — свет, G — сдвиг палитры);</item>
    /// <item>материалы на ColorsAction/Foliage в Assets/Game/Art/Castle/Materials: Castle_Stone — серый до раскрытия
    /// (камень, мох, дерево бочек), Castle_Leaves — растёт с кольцом, цвет — палитра листвы (Configs/Foliage.json);</item>
    /// <item>префабы вариантов реквизита Resources/Props/Castle/&lt;тип&gt;_&lt;i&gt; (типы — Props.json, asset Props/Castle/…).</item>
    /// </list>
    /// Перезапуск безопасен: материалы и префабы перезаписываются.
    /// </summary>
    public static class CastleKitBuilder
    {
        private const string Models = "Assets/Game/Art/Models/Castle";
        private const string Textures = "Assets/Game/Art/Castle/Textures";
        private const string MaterialDir = "Assets/Game/Art/Castle/Materials";
        private const string PropDir = "Assets/Game/Resources/Props/Castle";
        private const int MaxTexture = 512;

        /// <summary>Тип реквизита из Props.json → модели вариантов по порядку.</summary>
        private static readonly Dictionary<string, string[]> PropModels = new Dictionary<string, string[]>
        {
            ["castle_arch"] = new[] { "CastleArch_0" },
            ["castle_arch_broken"] = new[] { "CastleArch_1" },
            ["castle_arch_double"] = new[] { "CastleArch_2" },
            ["castle_portal"] = new[] { "CastleArch_3" },
            ["castle_column"] = new[] { "CastleColumn_0", "CastleColumn_2" },
            ["castle_column_broken"] = new[] { "CastleColumn_1", "CastleColumn_3" },
            ["castle_column_fallen"] = new[] { "CastleColumnFallen_0" },
            ["castle_pedestal"] = new[] { "CastlePedestal_0" },
            ["castle_stairs"] = new[] { "CastleStairs_0" },
            ["castle_stairs_rail"] = new[] { "CastleStairs_1" },
            ["castle_wall"] = new[] { "CastleWall_0", "CastleWall_1" },
            ["castle_wall_broken"] = new[] { "CastleWall_2" },
            ["castle_wall_corner"] = new[] { "CastleWallCorner_0" },
            ["castle_barrel"] = new[] { "CastleBarrel_0", "CastleBarrel_1" },
            ["castle_barrel_side"] = new[] { "CastleBarrelSide_0" },
            ["castle_crate_small"] = new[] { "CastleCrateSmall_0" },
            ["fence"] = new[] { "CastleFence_0", "CastleFence_1" },
            ["fence_post"] = new[] { "CastleFencePost_0", "CastleFencePost_1" },
            ["castle_ivy"] = new[] { "CastleIvy_0" },
            ["castle_ivy_wide"] = new[] { "CastleIvy_2" },
            ["castle_vines"] = new[] { "CastleIvy_1" },
        };

        [MenuItem("ColorsAction/Art/Build Castle Kit")]
        public static void Build()
        {
            var log = new System.Text.StringBuilder();
            ImportSettings();
            var stone = Material("Castle_Stone", "Castle_Atlas", mode: 1, cutoff: 0f, twoSided: false, smoothness: 0.05f);
            var leaves = Material("Castle_Leaves", "Castle_Leaves", mode: 0, cutoff: 0.5f, twoSided: true, smoothness: 0.1f);
            leaves.SetFloat("_Wind", 0.03f);
            leaves.SetFloat("_WindHeight", 3f);
            leaves.SetFloat("_WindFlutter", 0.012f);
            leaves.SetFloat("_Recolor", 2f);
            leaves.SetFloat("_RecolorGain", 1.15f);
            EditorUtility.SetDirty(leaves);
            var materials = new Dictionary<string, Material> { ["Castle_Stone"] = stone, ["Castle_Leaves"] = leaves };
            Directory.CreateDirectory(PropDir);
            foreach (var kv in PropModels)
            {
                for (int i = 0; i < kv.Value.Length; i++)
                    MakePrefab(kv.Value[i], $"{PropDir}/{kv.Key}_{i}.prefab", materials, log);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("Castle kit built.\n" + log);
        }

        private static void ImportSettings()
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Textures }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!(AssetImporter.GetAtPath(path) is TextureImporter ti))
                        continue;
                    var leaves = Path.GetFileNameWithoutExtension(path) == "Castle_Leaves";
                    if (ti.maxTextureSize == MaxTexture && ti.sRGBTexture == !leaves && ti.wrapMode == TextureWrapMode.Clamp &&
                        ti.alphaIsTransparency == leaves)
                        continue;
                    ti.maxTextureSize = MaxTexture;
                    ti.mipmapEnabled = true;
                    ti.sRGBTexture = !leaves;
                    ti.alphaIsTransparency = leaves;
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.SaveAndReimport();
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        private static Material Material(string name, string texture, int mode, float cutoff, bool twoSided, float smoothness)
        {
            Directory.CreateDirectory(MaterialDir);
            var shader = Shader.Find("ColorsAction/Foliage");
            var path = $"{MaterialDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }

            m.shader = shader;
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{Textures}/{texture}.png"));
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Cutoff", cutoff);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_RevealMode", mode);
            m.SetFloat("_Wind", 0f);
            m.SetFloat("_WindFlutter", 0f);
            m.SetFloat("_Cull", twoSided ? 0f : 2f);
            m.SetFloat("_Recolor", 0f);
            m.enableInstancing = false;
            EditorUtility.SetDirty(m);
            return m;
        }

        private static void MakePrefab(string model, string path, Dictionary<string, Material> materials, System.Text.StringBuilder log)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/{model}.fbx");
            var mf = source != null ? source.GetComponentInChildren<MeshFilter>() : null;
            var mr = source != null ? source.GetComponentInChildren<MeshRenderer>() : null;
            if (mf == null || mr == null)
            {
                log.AppendLine("missing model " + model);
                return;
            }

            // Модели импортируются без материалов (ModelImportSettings), имён слотов нет — по номеру сабмеша:
            // 0 камень, 1 листья. Пустой слот FBX не пишет: у плюща и лиан единственный сабмеш — листья.
            var count = mf.sharedMesh.subMeshCount;
            var leavesOnly = model.StartsWith("CastleIvy");
            var mats = new Material[count];
            for (int i = 0; i < count; i++)
                mats[i] = i == 1 || leavesOnly ? materials["Castle_Leaves"] : materials["Castle_Stone"];

            var t = mf.transform;
            if (t != source.transform && ((t.localScale - Vector3.one).sqrMagnitude > 1e-4f || Quaternion.Angle(t.localRotation, Quaternion.identity) > 0.1f))
                log.AppendLine($"{model}: mesh node has rotation/scale {t.localRotation.eulerAngles} {t.localScale}");
            var go = new GameObject(Path.GetFileNameWithoutExtension(path));
            try
            {
                go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = mats;
                PrefabUtility.SaveAsPrefabAsset(go, path);
                var b = mf.sharedMesh.bounds;
                log.AppendLine($"{model}: {mf.sharedMesh.triangles.Length / 3} tris, materials {string.Join("+", System.Array.ConvertAll(mats, m => m.name))}, bounds min {b.min} max {b.max}");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
