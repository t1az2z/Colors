using System.Collections.Generic;
using System.IO;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Progression;
using GameCore.Config;
using GameCore.Newtonsoft;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Окно «Параметры запуска»: какую карту грузить, у какого костра начать, стартовое оружие с уровнем апгрейда, полную прокачку
    /// всего оружия, лечилку со старта и опыт. Сохраняется в
    /// UserSettings/ColorsActionLaunch.json (<see cref="LaunchOptionsStore"/>), игра читает его при входе в Play Mode.
    /// </summary>
    public sealed class LaunchOptionsWindow : EditorWindow
    {
        private const string ScenePath = "Assets/Game/Scenes/Prototype.unity";

        private LaunchOptions options;
        private List<string> levels = new List<string>();
        private readonly List<(string id, string name)> weapons = new List<(string, string)>();
        private string defaultLevel;
        private List<string> bonfires = new List<string>();
        private string bonfiresLevel;
        private Vector2 scroll;

        [MenuItem("ColorsAction/Параметры запуска", priority = 1)]
        public static void Open()
        {
            var w = GetWindow<LaunchOptionsWindow>();
            w.titleContent = new GUIContent("Параметры запуска");
            w.minSize = new Vector2(340, 260);
            w.Show();
        }

        private void OnEnable()
        {
            options = LaunchOptionsStore.LoadFile();
            options.Weapons ??= new List<StartWeapon>();
            Refresh();
        }

        private void OnFocus() => Refresh();

        private void Refresh()
        {
            // Только воксельные карты (папка VoxelLevels); карты высот (Levels) здесь не показываются.
            levels = LevelImporter.ListLevels().Where(LevelKeys.IsVoxel)
                .OrderBy(IsTestLevel).ThenBy(LevelLabel, System.StringComparer.OrdinalIgnoreCase).ToList();
            // Миры из регионов (Configs/World/*.json, стриминг по кускам) — в конце списка.
            var worldDir = System.IO.Path.Combine(LevelImporter.ConfigsRoot, "World");
            if (System.IO.Directory.Exists(worldDir))
                levels.AddRange(System.IO.Directory.GetFiles(worldDir, "*.json")
                    .Select(f => "World/" + System.IO.Path.GetFileNameWithoutExtension(f)).OrderBy(k => k));
            bonfiresLevel = null;
            weapons.Clear();
            try
            {
                var configs = new ConfigService(new FileConfigSource(LevelImporter.ConfigsRoot), new NewtonsoftConfigSerializer());
                defaultLevel = configs.Load<GameConfig>(ConfigKeys.Game).BuildLevel;
                // Вторая рука оружия (offhand: щит меча, левый кинжал) отдельно на колесо не выдаётся.
                var table = configs.LoadTable<ItemConfig>(ConfigKeys.Items);
                var offhands = new HashSet<string>(table.Values.Where(i => !string.IsNullOrEmpty(i.Offhand)).Select(i => i.Offhand));
                foreach (var item in table.Values.Where(i => i.Kind == ItemKind.Weapon && !offhands.Contains(i.Id)))
                    weapons.Add((item.Id, string.IsNullOrEmpty(item.Name) ? item.Id : item.Name));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("Параметры запуска: конфиги не прочитаны — " + e.Message);
            }

            // Карта всегда выбрана из списка: иначе игра взяла бы Game.json (карту высот).
            if (levels.Count > 0 && !levels.Contains(options.Level))
            {
                options.Level = levels.Contains(defaultLevel) ? defaultLevel : levels[0];
                LaunchOptionsStore.Save(options);
            }

            Repaint();
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();

            options.SkipMainMenu = EditorGUILayout.ToggleLeft("Без главного меню — сразу в игру", options.SkipMainMenu);
            EditorGUILayout.Space(4);
            options.Enabled = EditorGUILayout.ToggleLeft("Применять при запуске (Play)", options.Enabled, EditorStyles.boldLabel);
            if (!options.Enabled)
                EditorGUILayout.HelpBox("Выключено: игра запускается по Game.json, без стартового оружия и опыта.", MessageType.None);

            using (new EditorGUI.DisabledScope(!options.Enabled))
            {
                DrawLevel();
                DrawBonfire();
                EditorGUILayout.Space(8);
                DrawWeapons();
                EditorGUILayout.Space(8);
                DrawExperience();
            }

            if (EditorGUI.EndChangeCheck())
                LaunchOptionsStore.Save(options);

            EditorGUILayout.Space(12);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("▶  Играть", GUILayout.Height(28)))
                    Play();
            }

            if (EditorApplication.isPlaying)
                EditorGUILayout.HelpBox("Изменения применятся при следующем запуске.", MessageType.Info);

            DrawSave();
            EditorGUILayout.EndScrollView();
        }

        /// <summary>Сохранение игрока: где лежит, сбросить. С «Без главного меню» оно не читается и не пишется.</summary>
        private void DrawSave()
        {
            EditorGUILayout.Space(12);
            EditorGUILayout.LabelField("Сохранение", EditorStyles.boldLabel);
            var exists = SaveFiles.AnyExists();
            EditorGUILayout.HelpBox(
                (exists ? "Есть сохранение: в меню «Продолжить»." : "Сохранения нет: в меню только «Новая игра».") +
                (options.SkipMainMenu ? "\nС «Без главного меню» сохранение не читается и не пишется." : "") +
                "\n" + SaveFiles.Folder, MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!exists || EditorApplication.isPlaying))
                {
                    if (GUILayout.Button("Сбросить сохранение") &&
                        EditorUtility.DisplayDialog("Сбросить сохранение", "Стереть сохранение игры? Это не отменить.", "Стереть", "Отмена"))
                        SaveFiles.DeleteAll();
                }

                if (GUILayout.Button("Открыть папку", GUILayout.Width(110)))
                    EditorUtility.RevealInFinder(SaveFiles.PathOf(exists ? ColorsAction.Save.SaveFile.FileName : ""));
            }
        }

        private void DrawLevel()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Карта", EditorStyles.boldLabel);
            if (levels.Count == 0)
                EditorGUILayout.HelpBox("В папке VoxelLevels нет карт — импортируйте карту.", MessageType.Warning);

            if (levels.Count > 0)
            {
                // Одноуровневое меню: только имя карты, без папки (слэш в пункте Popup делает подменю).
                var labels = levels.Select(LevelLabel).ToArray();
                var index = Mathf.Max(0, levels.IndexOf(options.Level));
                var picked = EditorGUILayout.Popup(index, labels);
                if (picked != index || options.Level != levels[picked])
                    options.Level = levels[picked];
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Импорт карты…"))
                {
                    var key = LevelImporter.ImportFileDialog();
                    Refresh();
                    if (key != null)
                    {
                        options.Level = key;
                        GUI.changed = true;
                    }

                    GUIUtility.ExitGUI();
                }

                if (GUILayout.Button("Импорт папки…"))
                {
                    LevelImporter.ImportFolderDialog();
                    Refresh();
                    GUIUtility.ExitGUI();
                }

                if (GUILayout.Button("Обновить", GUILayout.Width(80)))
                    Refresh();
            }
        }

        private static string LevelName(string key) => key.Substring(key.LastIndexOf('/') + 1);

        /// <summary>Тестовая карта — имя кончается на «Test» (BossTest, Test…).</summary>
        private static bool IsTestLevel(string key) => LevelName(key).EndsWith("Test", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>Подпись в меню: «Тест Boss» для BossTest, «Тест» для Test, остальные — имя файла.</summary>
        private static string LevelLabel(string key)
        {
            if (ColorsAction.Level.WorldManifest.IsWorldKey(key))
                return "Мир " + LevelName(key);
            var name = LevelName(key);
            if (!IsTestLevel(key))
                return name;
            var rest = name.Substring(0, name.Length - 4);
            return string.IsNullOrEmpty(rest) ? "Тест" : "Тест " + rest;
        }

        /// <summary>Костёр старта: список костров выбранной карты; «Точка старта карты» — как обычно.</summary>
        private void DrawBonfire()
        {
            var level = string.IsNullOrEmpty(options.Level) || !levels.Contains(options.Level) ? defaultLevel : options.Level;
            if (level != bonfiresLevel)
                LoadBonfires(level);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Старт", EditorStyles.boldLabel);
            var labels = new List<string> { "Точка старта карты" };
            labels.AddRange(bonfires.Select(id => "Костёр " + id));
            var index = string.IsNullOrEmpty(options.StartBonfire) ? 0 : bonfires.IndexOf(options.StartBonfire) + 1;
            if (index == 0 && !string.IsNullOrEmpty(options.StartBonfire))
                EditorGUILayout.HelpBox($"Костра {options.StartBonfire} на этой карте нет — старт с точки старта карты.", MessageType.Warning);

            var picked = EditorGUILayout.Popup(index, labels.ToArray());
            if (picked != index)
                options.StartBonfire = picked == 0 ? null : bonfires[picked - 1];
            if (bonfires.Count == 0)
                EditorGUILayout.HelpBox("На карте нет костров.", MessageType.None);
            else if (!options.SkipMainMenu)
                EditorGUILayout.HelpBox("«Продолжить» в главном меню берёт костёр из сохранения.", MessageType.None);
        }

        private void LoadBonfires(string level)
        {
            bonfiresLevel = level;
            bonfires = new List<string>();
            if (string.IsNullOrEmpty(level) || ColorsAction.Level.WorldManifest.IsWorldKey(level))
                return;
            try
            {
                var configs = new ConfigService(new FileConfigSource(LevelImporter.ConfigsRoot), new NewtonsoftConfigSerializer());
                var config = LevelKeys.IsVoxel(level)
                    ? ColorsAction.Level.VoxelPlayLayout.ToLevelConfig(configs.Load<ColorsAction.Level.VoxelLevelData>(level).ToLevel())
                    : configs.Load<LevelConfig>(level);
                bonfires = config.Bonfires
                    .Select(b => string.IsNullOrEmpty(b.Id) ? $"bonfire_{b.X}_{b.Z}" : b.Id)
                    .ToList();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Параметры запуска: костры карты {level} не прочитаны — " + e.Message);
            }
        }

        private void DrawWeapons()
        {
            EditorGUILayout.LabelField("Стартовое оружие", EditorStyles.boldLabel);
            options.FullWeaponUpgrades = EditorGUILayout.ToggleLeft(
                new GUIContent("Оружие с полной прокачкой",
                    $"Всё оружие — стартовое и подобранное в мире — сразу со всеми {WeaponUpgrades.MaxTier} ступенями. " +
                    "Выключено — оружие начинает с базового уровня."),
                options.FullWeaponUpgrades);
            if (weapons.Count == 0)
            {
                EditorGUILayout.HelpBox("В Items.json нет оружия.", MessageType.Warning);
                return;
            }

            var names = weapons.Select(w => $"{w.name} ({w.id})").ToArray();
            int remove = -1;
            for (int i = 0; i < options.Weapons.Count; i++)
            {
                var w = options.Weapons[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    var index = weapons.FindIndex(x => x.id == w.Item);
                    if (index < 0)
                    {
                        EditorGUILayout.LabelField($"нет в Items.json: {w.Item}", GUILayout.MinWidth(120));
                    }
                    else
                    {
                        var picked = EditorGUILayout.Popup(index, names, GUILayout.MinWidth(120));
                        if (picked != index)
                            w.Item = weapons[picked].id;
                    }

                    EditorGUILayout.LabelField("Апгрейд", GUILayout.Width(52));
                    using (new EditorGUI.DisabledScope(options.FullWeaponUpgrades))
                    {
                        var shown = options.FullWeaponUpgrades ? WeaponUpgrades.MaxTier : w.Upgrade;
                        var value = EditorGUILayout.IntSlider(shown, 0, WeaponUpgrades.MaxTier, GUILayout.MinWidth(110));
                        if (!options.FullWeaponUpgrades)
                            w.Upgrade = value;
                    }

                    if (GUILayout.Button("✕", GUILayout.Width(22)))
                        remove = i;
                }
            }

            if (remove >= 0)
            {
                options.Weapons.RemoveAt(remove);
                GUI.changed = true;
            }

            if (GUILayout.Button("+ Добавить оружие"))
            {
                var free = weapons.FirstOrDefault(x => options.Weapons.All(w => w.Item != x.id));
                options.Weapons.Add(new StartWeapon { Item = free.id ?? weapons[0].id });
                GUI.changed = true;
            }

            options.StartHeal = EditorGUILayout.ToggleLeft(
                new GUIContent("Лечилка со старта", "Фляга сразу в быстром слоте 1, искать её в мире не нужно."), options.StartHeal);

            EditorGUILayout.HelpBox("Всё оружие встаёт на колесо (TAB / Y), первое по списку — сразу в руках. " +
                                    "Апгрейд заменяет debugWeaponUpgrades из Game.json; «полная прокачка» ставит максимум всему оружию.",
                MessageType.None);
        }

        private void DrawExperience()
        {
            EditorGUILayout.LabelField("Опыт", EditorStyles.boldLabel);
            var set = options.Experience >= 0;
            using (new EditorGUILayout.HorizontalScope())
            {
                var newSet = EditorGUILayout.ToggleLeft("Задать опыт", set, GUILayout.Width(100));
                if (newSet != set)
                    options.Experience = newSet ? 0 : -1;
                using (new EditorGUI.DisabledScope(!newSet))
                {
                    var value = EditorGUILayout.IntField(Mathf.Max(0, options.Experience));
                    if (newSet)
                        options.Experience = Mathf.Max(0, value);
                }
            }
        }

        private void Play()
        {
            LaunchOptionsStore.Save(options);
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath && File.Exists(ScenePath))
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    return;
                EditorSceneManager.OpenScene(ScenePath);
            }

            EditorApplication.isPlaying = true;
        }
    }
}
