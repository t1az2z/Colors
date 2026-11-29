using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Шрифты TextMeshPro для интерфейса (меню ColorsAction → UI → Rebuild Fonts). Источники — Assets/Game/Art/Fonts
    /// (их готовит Tools/UI/make_ui_fonts.py), результат — Resources/Fonts (грузит <see cref="UiFonts"/>).
    /// <para>Под мобильный веб: основной атлас Rubik статичный (512×512 Alpha8, набор — Charset.txt: латиница, кириллица,
    /// цифры, пунктуация), в рантайме не перестраивается и шрифт-файл в сборку не идёт. Фолбэки по порядку: статичные
    /// значки UiSymbols/UiSymbols2 (кнопки геймпада, стрелки), затем маленький динамический Rubik 256×256 — только для
    /// случайных символов вне набора. Шейдер — TextMeshPro/Mobile/Distance Field; обводка — пресет материала
    /// (<see cref="UiFonts.Outline"/>), а не компонент uGUI Outline, который учетверяет вершины.</para>
    /// </summary>
    public static class FontAssetBuilder
    {
        private const string SourceDir = "Assets/Game/Art/Fonts";
        private const string OutDir = "Assets/Game/Resources/" + UiFonts.Folder;
        private const string MobileShader = "TextMeshPro/Mobile/Distance Field";

        [MenuItem("ColorsAction/UI/Rebuild Fonts")]
        public static void Rebuild()
        {
            Directory.CreateDirectory(OutDir);
            var charset = File.ReadAllText(Path.Combine(SourceDir, "Charset.txt")).Replace("\n", string.Empty);

            var main = BuildStatic(SourceDir + "/Rubik-Regular.ttf", UiFonts.MainName, charset, 512, 6);
            var symbols = BuildStatic(SourceDir + "/UiSymbols.ttf", "UiSymbols SDF", "□■△▲○●◇◆▷▶◁◀←↑→↓↔↕", 256, 6);
            var symbols2 = BuildStatic(SourceDir + "/UiSymbols2.ttf", "UiSymbols2 SDF", "✕✖", 128, 6);
            var dynamic = BuildDynamic(SourceDir + "/Rubik-Regular.ttf", "Rubik Dynamic SDF", 256, 5);

            main.fallbackFontAssetTable = new List<TMP_FontAsset> { symbols, symbols2, dynamic };
            // Жирный — только толщиной SDF; разрядка по умолчанию (7) растягивала заголовки «в разбивку».
            foreach (var f in new[] { main, symbols, symbols2, dynamic })
            {
                f.boldSpacing = 1.5f;
                f.boldStyle = 0.6f;
                EditorUtility.SetDirty(f);
            }

            EditorUtility.SetDirty(main);

            BuildPresets(main);
            ApplySettings(main);
            AssetDatabase.SaveAssets();
            Debug.Log($"Fonts rebuilt: {main.name} {main.characterTable.Count} chars at {main.faceInfo.pointSize}pt, " +
                      $"{symbols.name} {symbols.characterTable.Count}, {symbols2.name} {symbols2.characterTable.Count}, dynamic fallback {dynamic.name}");
        }

        /// <summary>Статичный атлас: самый крупный кегль, при котором весь набор влезает в одну текстуру.</summary>
        private static TMP_FontAsset BuildStatic(string fontPath, string name, string chars, int atlas, int padding)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(fontPath);
            if (font == null)
                throw new System.Exception("no font " + fontPath);

            TMP_FontAsset asset = null;
            for (var size = 90; size >= 16; size -= 2)
            {
                if (asset != null)
                    Object.DestroyImmediate(asset);
                var pad = Mathf.Max(padding, Mathf.RoundToInt(size * 0.12f));
                asset = TMP_FontAsset.CreateFontAsset(font, size, pad, GlyphRenderMode.SDFAA, atlas, atlas, AtlasPopulationMode.Dynamic, false);
                if (asset.TryAddCharacters(chars, out var missing) || string.IsNullOrEmpty(missing))
                    break;
            }

            return Save(asset, name, AtlasPopulationMode.Static);
        }

        private static TMP_FontAsset BuildDynamic(string fontPath, string name, int atlas, int padding)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(fontPath);
            var asset = TMP_FontAsset.CreateFontAsset(font, 36, padding, GlyphRenderMode.SDFAA, atlas, atlas, AtlasPopulationMode.Dynamic, false);
            var saved = Save(asset, name, AtlasPopulationMode.Dynamic);
            // Глифы, набранные в редакторе, в сборку не идут: атлас фолбэка начинается пустым.
            var so = new SerializedObject(saved);
            var clear = so.FindProperty("m_ClearDynamicDataOnBuild");
            if (clear != null)
            {
                clear.boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            return saved;
        }

        private static TMP_FontAsset Save(TMP_FontAsset asset, string name, AtlasPopulationMode mode)
        {
            var path = OutDir + "/" + name + ".asset";
            AssetDatabase.DeleteAsset(path);
            asset.name = name;
            var texture = asset.atlasTexture;
            texture.name = name + " Atlas";
            var material = asset.material;
            material.name = name + " Material";
            material.shader = Shader.Find(MobileShader);
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.AddObjectToAsset(texture, asset);
            AssetDatabase.AddObjectToAsset(material, asset);
            asset.atlasPopulationMode = mode;
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
        }

        /// <summary>Пресеты материала: с тёмной обводкой (прежний uGUI Outline на заголовках, цифрах HUD) и тенью.</summary>
        private static void BuildPresets(TMP_FontAsset main)
        {
            var outline = new Material(main.material) { name = UiFonts.MainName + " - Outline" };
            outline.EnableKeyword("OUTLINE_ON");
            outline.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0f, 0f, 0f, 0.8f));
            outline.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.22f);
            outline.SetFloat(ShaderUtilities.ID_FaceDilate, 0.1f);
            SaveMaterial(outline);

            var shadow = new Material(main.material) { name = UiFonts.MainName + " - Shadow" };
            shadow.EnableKeyword("UNDERLAY_ON");
            shadow.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0f, 0f, 0f, 0.6f));
            shadow.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0.6f);
            shadow.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.6f);
            shadow.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.2f);
            SaveMaterial(shadow);
        }

        private static void SaveMaterial(Material material)
        {
            var path = OutDir + "/" + material.name + ".mat";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(material, path);
        }

        /// <summary>
        /// TMP Settings: шрифт по умолчанию — Rubik, без LiberationSans (лежит в Resources и иначе попал бы в сборку),
        /// без предупреждений о пропущенных символах в рантайме.
        /// </summary>
        private static void ApplySettings(TMP_FontAsset main)
        {
            var settings = Resources.Load<TMP_Settings>("TMP Settings");
            if (settings == null)
            {
                Debug.LogWarning("TMP Settings not found — import TMP Essential Resources first");
                return;
            }

            var so = new SerializedObject(settings);
            so.FindProperty("m_defaultFontAsset").objectReferenceValue = main;
            var fallbacks = so.FindProperty("m_fallbackFontAssets");
            fallbacks.ClearArray();
            var warn = so.FindProperty("m_warningsDisabled");
            if (warn != null)
                warn.boolValue = true;
            var path = so.FindProperty("m_defaultFontAssetPath");
            if (path != null)
                path.stringValue = UiFonts.Folder + "/";
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);

            foreach (var guid in AssetDatabase.FindAssets("LiberationSans", new[] { "Assets/TextMesh Pro" }).ToArray())
                AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
        }
    }
}
