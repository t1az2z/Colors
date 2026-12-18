using System;
using System.Collections.Generic;
using System.IO;
using ColorsAction.Configs;
using ColorsAction.UI;
using GameCore.Unity;
using GameCore.Config;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>Список карт для выбора в главном меню (Configs/MapList.json; пишет <c>MapListWriter</c> перед сборкой).</summary>
    public sealed class MapListConfig
    {
        public const string Key = "MapList";

        public List<string> Maps { get; set; } = new List<string>();

        /// <summary>
        /// Все карты из папки конфигов: мир (World/World), воксельные карты (VoxelLevels/*) и карты высот (Levels/*).
        /// Нужен доступ к файлам — редактор и сборка перед упаковкой.
        /// </summary>
        public static List<string> Scan(string configsRoot)
        {
            var maps = new List<string>();
            if (File.Exists(Path.Combine(configsRoot, ColorsAction.Level.WorldManifest.Key + ".json")))
                maps.Add(ColorsAction.Level.WorldManifest.Key);
            foreach (var folder in new[] { LevelKeys.VoxelFolder, LevelKeys.HeightmapFolder })
            {
                var dir = Path.Combine(configsRoot, folder);
                if (!Directory.Exists(dir))
                    continue;
                var files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                    maps.Add(folder + "/" + Path.GetFileNameWithoutExtension(file));
            }

            return maps;
        }
    }

    /// <summary>
    /// Выпадающий список «Карта» в правом верхнем углу главного меню (не в паузе): выбор перезапускает сцену с этой картой
    /// (<see cref="LaunchOptions.MapOverride"/>). В сборке выбор запоминается в PlayerPrefs, в редакторе — только до
    /// конца Play Mode. Мышь и касание; виден только на главной странице меню.
    /// </summary>
    public sealed class MapPicker : MonoBehaviour
    {
        private static readonly Color Panel = new Color(0.08f, 0.08f, 0.1f, 0.85f);
        private static readonly Color TextColor = new Color(0.94f, 0.93f, 0.9f);

        private GamePlatform platform;
        private List<string> maps;
        private TMP_Dropdown dropdown;

        public static void Attach(Transform menuRoot, MainMenuScreenViewModel vm, GamePlatform platform, ConfigService configs, string current)
        {
            var maps = Load(configs);
            if (maps.Count == 0)
                return;
            if (!maps.Contains(current))
                maps.Insert(0, current);

            var resources = new TMP_DefaultControls.Resources();
            var go = TMP_DefaultControls.CreateDropdown(resources);
            go.name = "MapPicker";
            go.transform.SetParent(menuRoot, false);
            var picker = go.AddComponent<MapPicker>();
            picker.platform = platform;
            picker.maps = maps;
            picker.dropdown = go.GetComponent<TMP_Dropdown>();
            picker.Style(go);
            picker.Fill(current, vm);
            vm.Page.Subscribe(page => go.SetActive(page == MainMenuPage.Main)).DisposeWith(go);
        }

        private static List<string> Load(ConfigService configs)
        {
#if UNITY_EDITOR
            return MapListConfig.Scan(Path.Combine(Application.streamingAssetsPath, "Configs"));
#else
            return configs.Exists(MapListConfig.Key) ? new List<string>(configs.Load<MapListConfig>(MapListConfig.Key).Maps) : new List<string>();
#endif
        }

        private void Style(GameObject go)
        {
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-24f, -24f);
            rect.sizeDelta = new Vector2(420f, 56f);
            go.GetComponent<Image>().color = Panel;
            foreach (var text in go.GetComponentsInChildren<TMP_Text>(true))
            {
                text.font = UiFactory.Font;
                text.fontSize = 26;
                text.color = TextColor;
            }

            // Без спрайтов TMP рисует квадраты вместо стрелки и галочки: стрелка — символом в подписи, галочки нет.
            var arrow = go.transform.Find("Arrow");
            if (arrow != null)
            {
                arrow.GetComponent<Image>().enabled = false;
                // В шрифте нет «▼»: повёрнутая «>».
                var glyph = UiFactory.Text(arrow, "Glyph", ">", 28, TextAnchor.MiddleCenter, TextColor);
                UiFactory.Stretch(glyph.rectTransform, 0f);
                glyph.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -90f);
            }

            var title = UiFactory.Text(go.transform, "Title", "Карта", 26, TextAnchor.MiddleRight, TextColor);
            UiFactory.Outline(title);
            var titleRect = title.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 0f);
            titleRect.anchorMax = new Vector2(0f, 1f);
            titleRect.pivot = new Vector2(1f, 0.5f);
            titleRect.anchoredPosition = new Vector2(-14f, 0f);
            titleRect.sizeDelta = new Vector2(160f, 0f);
            foreach (var image in dropdown.template.GetComponentsInChildren<Image>(true))
            {
                var name = image.gameObject.name;
                if (name == "Item Checkmark")
                    image.enabled = false;
                else if (name == "Viewport")
                    image.GetComponent<Mask>().showMaskGraphic = false;
                else if (name == "Item Background")
                    image.color = Color.white;
                else if (name == "Handle")
                    image.color = new Color(0.55f, 0.55f, 0.6f, 1f);
                else
                    image.color = Panel;
            }

            var toggle = dropdown.template.GetComponentInChildren<Toggle>(true);
            var colors = toggle.colors;
            colors.normalColor = new Color(0.12f, 0.12f, 0.15f, 1f);
            colors.highlightedColor = new Color(0.3f, 0.28f, 0.4f, 1f);
            colors.selectedColor = new Color(0.3f, 0.28f, 0.4f, 1f);
            colors.pressedColor = new Color(0.4f, 0.36f, 0.55f, 1f);
            toggle.colors = colors;
            // Длинный список (два десятка карт): окно выше и строки крупнее под палец.
            dropdown.template.sizeDelta = new Vector2(0f, 640f);
            var item = (RectTransform)dropdown.itemText.transform.parent;
            item.sizeDelta = new Vector2(item.sizeDelta.x, 52f);
            var content = (RectTransform)item.parent;
            content.sizeDelta = new Vector2(content.sizeDelta.x, 56f);
        }

        private void Fill(string current, MainMenuScreenViewModel vm)
        {
            var options = new List<TMP_Dropdown.OptionData>();
            foreach (var key in maps)
                options.Add(new TMP_Dropdown.OptionData(Caption(key, vm)));
            dropdown.options = options;
            dropdown.SetValueWithoutNotify(Mathf.Max(0, maps.IndexOf(current)));
            dropdown.onValueChanged.AddListener(Pick);
        }

        private static string Caption(string key, MainMenuScreenViewModel vm)
        {
            if (key == ColorsAction.Level.WorldManifest.Key)
                return "Мир (драфт)";
            var slash = key.LastIndexOf('/');
            var name = slash >= 0 ? key.Substring(slash + 1) : key;
            return key.StartsWith(LevelKeys.HeightmapFolder + "/", StringComparison.OrdinalIgnoreCase) ? $"{name} (высоты)" : name;
        }

        private void Pick(int index)
        {
            if (index < 0 || index >= maps.Count || platform == null)
                return;
            var key = maps[index];
#if !UNITY_EDITOR
            PlayerPrefs.SetString(LaunchOptionsStore.MapPrefsKey, key);
            PlayerPrefs.Save();
#endif
            var launch = platform.Launch ?? LaunchOptionsStore.LoadFile();
            launch.MapOverride = key;
            platform.Launch = launch;
            dropdown.interactable = false;
            platform.ReturnToMainMenu();
        }
    }
}
