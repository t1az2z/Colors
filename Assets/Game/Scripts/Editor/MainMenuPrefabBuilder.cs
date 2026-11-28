using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Префаб главного меню Resources/UI/MainMenu: раскладка — <see cref="MainMenuView.Build"/>, спрайты — атлас
    /// Art/UI/Atlas (Tools/UI/make_ui_sprites.py), в стиле меню костра: окно Panel с ромбами, кнопки на TitlePlate,
    /// строки настроек на карточках BonfireCard / BonfireCardSelected, значение на CaptionPlate, полоса громкости
    /// из StaminaFrame/StaminaFill, подсказка на LongPlate.
    /// </summary>
    public static class MainMenuPrefabBuilder
    {
        private const string Folder = "Assets/Game/Art/UI/Atlas";
        private const string PrefabPath = "Assets/Game/Resources/UI/MainMenu.prefab";

        [MenuItem("ColorsAction/UI/Rebuild Main Menu (overwrite)")]
        public static void Build()
        {
            var view = MainMenuView.Build(Load);
            PrefabUtility.SaveAsPrefabAsset(view.gameObject, PrefabPath);
            Object.DestroyImmediate(view.gameObject);
            AssetDatabase.SaveAssets();
            Debug.Log("Main menu prefab rebuilt: " + PrefabPath);
        }

        private static Sprite Load(string name)
        {
            // Просто имя — атлас; с папкой (Icons/Sword) — путь от Art/UI.
            var path = name.Contains("/") ? $"Assets/Game/Art/UI/{name}.png" : $"{Folder}/{name}.png";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
                Debug.LogError($"Main menu sprite {name} not found (Tools/UI/make_ui_sprites.py)");
            return sprite;
        }
    }
}
