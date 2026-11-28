using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Окно ColorsAction → Атмосфера → Окно атмосферы: выбор пресета (кнопки всех пресетов проекта — сравнить
    /// в один клик), его настройки (небо, солнце, окружающий свет, туман), материал неба и профиль пост-процесса —
    /// всё в одном месте. Правки сразу видны в Scene/Game, в том числе в Play Mode, и сохраняются в ассетах.
    /// </summary>
    public sealed class AtmosphereWindow : EditorWindow
    {
        private UnityEditor.Editor presetEditor;
        private UnityEditor.Editor skyEditor;
        private UnityEditor.Editor postEditor;
        private Vector2 scroll;
        private bool showPreset = true;
        private bool showSky = true;
        private bool showPost = true;

        [MenuItem("ColorsAction/Атмосфера/Окно атмосферы", priority = 0)]
        public static void Open() => GetWindow<AtmosphereWindow>("Атмосфера");

        private void OnDisable()
        {
            DestroyImmediate(presetEditor);
            DestroyImmediate(skyEditor);
            DestroyImmediate(postEditor);
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            var atmosphere = Atmosphere.Current != null ? Atmosphere.Current : FindFirstObjectByType<Atmosphere>();
            if (atmosphere == null)
            {
                EditorGUILayout.HelpBox("В открытой сцене нет компонента Atmosphere.", MessageType.Info);
                if (GUILayout.Button("Настроить атмосферу в этой сцене"))
                    AtmosphereSetup.SetupProject();
                return;
            }

            DrawPresetBar(atmosphere);
            var preset = atmosphere.Preset;
            if (preset == null)
                return;

            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();

            showPreset = EditorGUILayout.BeginFoldoutHeaderGroup(showPreset, "Небо, свет, туман");
            if (showPreset)
            {
                UnityEditor.Editor.CreateCachedEditor(preset, null, ref presetEditor);
                presetEditor.OnInspectorGUI();
            }
            EditorGUILayout.EndFoldoutHeaderGroup();

            if (preset.skybox != null)
            {
                showSky = EditorGUILayout.BeginFoldoutHeaderGroup(showSky, "Материал неба: " + preset.skybox.name);
                if (showSky)
                {
                    UnityEditor.Editor.CreateCachedEditor(preset.skybox, null, ref skyEditor);
                    // Редактор материала рисует свойства только развёрнутым — заголовок это и делает.
                    skyEditor.DrawHeader();
                    skyEditor.OnInspectorGUI();
                }
                EditorGUILayout.EndFoldoutHeaderGroup();
            }

            if (preset.postProcess != null)
            {
                showPost = EditorGUILayout.BeginFoldoutHeaderGroup(showPost, "Пост-процесс: " + preset.postProcess.name);
                if (showPost)
                {
                    UnityEditor.Editor.CreateCachedEditor(preset.postProcess, null, ref postEditor);
                    postEditor.OnInspectorGUI();
                }
                EditorGUILayout.EndFoldoutHeaderGroup();
            }

            if (EditorGUI.EndChangeCheck())
            {
                atmosphere.Apply();
                InternalEditorUtility.RepaintAllViews();
            }
            EditorGUILayout.EndScrollView();
        }

        private static void DrawPresetBar(Atmosphere atmosphere)
        {
            var presets = AssetDatabase.FindAssets("t:" + nameof(AtmospherePreset))
                .Select(g => AssetDatabase.LoadAssetAtPath<AtmospherePreset>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(p => p != null)
                .OrderBy(p => p.name)
                .ToList();

            EditorGUILayout.LabelField("Пресет", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            foreach (var p in presets)
            {
                var label = p.name.StartsWith("Atmosphere_") ? p.name.Substring("Atmosphere_".Length) : p.name;
                var on = GUILayout.Toggle(atmosphere.Preset == p, label, EditorStyles.miniButton);
                if (on && atmosphere.Preset != p)
                    Defer(() => SetPreset(atmosphere, p));
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            var current = (AtmospherePreset)EditorGUILayout.ObjectField(atmosphere.Preset, typeof(AtmospherePreset), false);
            if (current != atmosphere.Preset)
                Defer(() => SetPreset(atmosphere, current));
            using (new EditorGUI.DisabledScope(atmosphere.Preset == null))
            {
                if (GUILayout.Button("Дублировать", GUILayout.Width(100)))
                    Defer(() => Duplicate(atmosphere));
                if (GUILayout.Button("В проекте", GUILayout.Width(80)))
                    EditorGUIUtility.PingObject(atmosphere.Preset);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space();
        }

        /// <summary>
        /// Смена пресета меняет набор редакторов в окне — делаем её после кадра GUI, иначе Layout и Repaint
        /// расходятся («Invalid GUILayout state»).
        /// </summary>
        private static void Defer(System.Action action)
        {
            EditorApplication.delayCall += () => action();
        }

        private static void SetPreset(Atmosphere atmosphere, AtmospherePreset preset)
        {
            Undo.RecordObject(atmosphere, "Пресет атмосферы");
            atmosphere.Preset = preset;
            EditorUtility.SetDirty(atmosphere);
            if (!Application.isPlaying)
                EditorSceneManager.MarkSceneDirty(atmosphere.gameObject.scene);
            InternalEditorUtility.RepaintAllViews();
        }

        private static void Duplicate(Atmosphere atmosphere)
        {
            var source = AssetDatabase.GetAssetPath(atmosphere.Preset);
            var target = AssetDatabase.GenerateUniqueAssetPath(Path.Combine(Path.GetDirectoryName(source)!, atmosphere.Preset.name + ".asset"));
            if (!AssetDatabase.CopyAsset(source, target))
                return;
            SetPreset(atmosphere, AssetDatabase.LoadAssetAtPath<AtmospherePreset>(target));
        }
    }
}
