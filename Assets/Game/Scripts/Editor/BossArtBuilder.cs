using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Вид босса «Chroma A» (этап 2): материалы в Art/Boss/Materials, ассет Resources/Boss/BossArt (меши из
    /// Art/Models/Boss — Tools/Blender/make_boss_models.py, текстуры Art/Boss/Textures — Tools/Art/make_boss_textures.py),
    /// награда «зелёный осколок»: модель Resources/Items/GreenShard, предмет на земле Resources/Items/Pickups/GreenShard
    /// (по образцу фляги), иконка Art/UI/Icons/GreenShard (Tools/Blender/render_boss_icon.py) в ItemIcons.
    /// Меню: ColorsAction/Art/Build Boss Art. Пересборка не меняет GUID материалов и ассета.
    /// </summary>
    public static class BossArtBuilder
    {
        private const string Models = "Assets/Game/Art/Models/Boss";
        private const string Textures = "Assets/Game/Art/Boss/Textures";
        private const string Materials = "Assets/Game/Art/Boss/Materials";
        private const string ArtAsset = "Assets/Game/Resources/Boss/BossArt.asset";
        private const string Items = "Assets/Game/Resources/Items";
        private const string IconPath = "Assets/Game/Art/UI/Icons/GreenShard.png";
        private const string IconsAsset = "Assets/Game/Art/UI/ItemIcons.asset";

        [MenuItem("ColorsAction/Art/Build Boss Art")]
        public static void Build()
        {
            EnsureFolder("Assets/Game/Art/Boss");
            EnsureFolder(Materials);
            EnsureFolder("Assets/Game/Resources/Boss");
            ImportTextures();

            var art = AssetDatabase.LoadAssetAtPath<BossArt>(ArtAsset);
            if (art == null)
            {
                art = ScriptableObject.CreateInstance<BossArt>();
                AssetDatabase.CreateAsset(art, ArtAsset);
            }

            art.Body = Mesh("BossBody", "BossBody");
            art.Fist = Mesh("BossFist", "BossFist");
            art.CrystalCore = Mesh("BossCrystal", "CrystalCore");
            art.CrystalTips = Enumerable.Range(0, 6).Select(i => Mesh("BossCrystal", "CrystalTip" + i)).ToArray();
            art.CrystalCracks = new[] { Mesh("BossCrystal", "CrystalCracks1"), Mesh("BossCrystal", "CrystalCracks2") };
            art.Shards = Enumerable.Range(0, 3).Select(i => Mesh("BossShards", "BossShard" + i)).ToArray();
            art.Rocks = Enumerable.Range(0, 3).Select(i => Mesh("BossRocks", "BossRock" + i)).ToArray();

            art.StoneStages = Enumerable.Range(0, 3).Select(i => Tex($"BossStone_{i}")).ToArray();
            art.GlowStages = Enumerable.Range(0, 3).Select(i => Tex($"BossStoneGlow_{i}")).ToArray();
            art.EyesNormal = Tex("BossEyes");
            art.EyesStun = Tex("BossEyesStun");

            // Камень: светлая основа (цвет даёт палитра: тело серое, кулаки оранжевые), свечение трещин — карта по стадиям.
            art.Stone = Lit("BossStone", Color.white, 0.15f, art.StoneStages[0]);
            EnableEmission(art.Stone, Color.black, art.GlowStages[0]);
            art.Core = Lit("BossCore", Hex("#62E035"), 0.6f, null);
            EnableEmission(art.Core, Hex("#62E035") * 1.4f, null);
            art.Brow = Lit("BossBrow", Hex("#1C1822"), 0.2f, null);
            art.Eyes = Unlit("BossEyes", Color.white, art.EyesNormal);

            art.Crystal = Lit("BossCrystal", Hex("#2F7A35"), 0.7f, null);
            EnableEmission(art.Crystal, Hex("#1E5A1E") * 0.6f, null);
            art.CrystalGlow = Unlit("BossCrystalGlow", Hex("#7CFF3A") * 1.25f, null);
            art.CrystalCap = Unlit("BossCrystalCap", Hex("#D8FF9A") * 1.4f, null);
            art.Shard = Lit("BossShard", Hex("#F2B33C"), 0.3f, null);
            art.Shard.SetTexture("_BaseMap", null);
            art.Swoosh = Particle("BossSwoosh", Tex("BossSwoosh"), new Color(0.55f, 1.8f, 0.35f, 1f));
            art.Beam = Unlit("BossBeam", Hex("#B8FF6A") * 1.8f, null);
            art.BeamTrail = Particle("BossBeamTrail", Tex("BossSwoosh"), new Color(0.5f, 1.6f, 0.3f, 0.9f));
            EditorUtility.SetDirty(art);

            BuildGreenShard(art);
            AssetDatabase.SaveAssets();
            Debug.Log($"ColorsAction: boss art built ({ArtAsset}); body {(art.HasBody ? "ok" : "MISSING")}, crystal {(art.HasCrystal ? "ok" : "MISSING")}");
        }

        // ------------------------------------------------------------------ награда

        private static void BuildGreenShard(BossArt art)
        {
            var mesh = Mesh("GreenShard", "GreenShard");
            if (mesh == null)
                return;
            var materials = new[] { art.Crystal, art.CrystalGlow };

            // Модель «в руках» (её же берёт предмет на земле): кристалл стоит на остром конце.
            var held = new GameObject("GreenShard");
            var model = new GameObject("Mesh");
            model.transform.SetParent(held.transform, false);
            model.transform.localScale = Vector3.one * 0.42f;
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = model.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            var visual = held.AddComponent<ItemVisual>();
            var so = new SerializedObject(visual);
            var list = so.FindProperty("renderers");
            if (list != null)
            {
                list.arraySize = 1;
                list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            var heldPrefab = PrefabUtility.SaveAsPrefabAsset(held, $"{Items}/GreenShard.prefab");
            Object.DestroyImmediate(held);

            // Предмет на земле: та же плита, луч и искры, что у фляги; в середине — осколок.
            var flask = AssetDatabase.LoadAssetAtPath<GameObject>($"{Items}/Pickups/Flask.prefab");
            if (flask == null)
            {
                Debug.LogWarning("Boss art: no Pickups/Flask.prefab to copy the pickup plate from — run ColorsAction/Items/Rebuild Concept Prefabs");
                return;
            }

            var pickup = (GameObject)PrefabUtility.InstantiatePrefab(flask);
            PrefabUtility.UnpackPrefabInstance(pickup, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            pickup.name = "GreenShardPickup";
            var slot = pickup.transform.Find("Model");
            if (slot != null)
            {
                for (int i = slot.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(slot.GetChild(i).gameObject);
                var shard = (GameObject)PrefabUtility.InstantiatePrefab(heldPrefab, slot);
                shard.transform.localPosition = new Vector3(0f, 0.12f, 0f);
                shard.transform.localRotation = Quaternion.Euler(0f, 20f, 8f);
            }

            PrefabUtility.SaveAsPrefabAsset(pickup, $"{Items}/Pickups/GreenShard.prefab");
            Object.DestroyImmediate(pickup);

            // Иконка в инвентаре.
            var importer = AssetImporter.GetAtPath(IconPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(IconPath);
            var icons = AssetDatabase.LoadAssetAtPath<ItemIcons>(IconsAsset);
            if (sprite == null || icons == null)
                return;
            var iconsSo = new SerializedObject(icons);
            var entries = iconsSo.FindProperty("icons");
            var index = -1;
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).FindPropertyRelative("itemId").stringValue == "green_shard")
                    index = i;
            if (index < 0)
            {
                index = entries.arraySize;
                entries.arraySize++;
            }

            var entry = entries.GetArrayElementAtIndex(index);
            entry.FindPropertyRelative("itemId").stringValue = "green_shard";
            entry.FindPropertyRelative("sprite").objectReferenceValue = sprite;
            iconsSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(icons);
        }

        // ------------------------------------------------------------------ ассеты

        private static void ImportTextures()
        {
            foreach (var path in Directory.GetFiles(Textures, "*.png"))
            {
                var p = path.Replace('\\', '/');
                if (!(AssetImporter.GetAtPath(p) is TextureImporter importer))
                    continue;
                var name = Path.GetFileNameWithoutExtension(p);
                var clamp = name.StartsWith("BossEyes") || name == "BossSwoosh";
                var changed = false;
                if (importer.textureType != TextureImporterType.Default)
                {
                    importer.textureType = TextureImporterType.Default;
                    changed = true;
                }

                var wrap = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                if (importer.wrapMode != wrap)
                {
                    importer.wrapMode = wrap;
                    changed = true;
                }

                if (name == "BossSwoosh" && !importer.alphaIsTransparency)
                {
                    importer.alphaIsTransparency = true;
                    changed = true;
                }

                if (importer.maxTextureSize != 512)
                {
                    importer.maxTextureSize = 512;
                    changed = true;
                }

                if (changed)
                    importer.SaveAndReimport();
            }
        }

        private static Mesh Mesh(string file, string name)
        {
            var mesh = AssetDatabase.LoadAllAssetsAtPath($"{Models}/{file}.fbx").OfType<Mesh>().FirstOrDefault(m => m.name == name);
            if (mesh == null)
                Debug.LogError($"Boss art: no mesh {name} in {Models}/{file}.fbx — run Tools/Blender/make_boss_models.py");
            return mesh;
        }

        private static Texture2D Tex(string name)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Textures}/{name}.png");
            if (tex == null)
                Debug.LogError($"Boss art: no texture {Textures}/{name}.png — run Tools/Art/make_boss_textures.py");
            return tex;
        }

        private static Material Lit(string name, Color color, float smoothness, Texture2D baseMap)
        {
            var mat = LoadOrCreate(name, CurvedWorld.FindLit());
            mat.SetColor("_BaseColor", color);
            mat.color = color;
            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", smoothness);
            if (baseMap != null)
            {
                mat.SetTexture("_BaseMap", baseMap);
                mat.mainTexture = baseMap;
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void EnableEmission(Material mat, Color color, Texture2D map)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color);
            mat.SetTexture("_EmissionMap", map != null ? map : Texture2D.whiteTexture);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(mat);
        }

        private static Material Unlit(string name, Color color, Texture2D baseMap)
        {
            var mat = LoadOrCreate(name, CurvedWorld.FindUnlit());
            mat.SetColor("_BaseColor", color);
            mat.color = color;
            if (baseMap != null)
            {
                mat.SetTexture("_BaseMap", baseMap);
                mat.mainTexture = baseMap;
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material Particle(string name, Texture2D texture, Color color)
        {
            var mat = LoadOrCreate(name, Shader.Find("ColorsAction/Particle"));
            mat.SetTexture("_MainTex", texture);
            mat.SetColor("_Color", color);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material LoadOrCreate(string name, Shader shader)
        {
            var path = $"{Materials}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader && shader != null)
                mat.shader = shader;

            return mat;
        }

        private static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
