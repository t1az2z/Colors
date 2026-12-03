using System.IO;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Осыпь у краёв раскрытых блоков (шаг 4б раскрытия мира). Модели — Tools/Blender/make_rubble.py
    /// (Assets/Game/Art/Models/Rubble/Rubble_&lt;i&gt;.fbx, импорт — ModelImportSettings: Read/Write).
    /// Меню ColorsAction → Art → Build Rubble Kit: материал Rubble_Stone (копия шаблона россыпи Resources/Surfaces/Scatter,
    /// ColorsAction/Foliage — панч с кольцом раскрытия) и префабы Resources/Rubble/Rubble_&lt;i&gt;. Раскладка в мире —
    /// Logic <c>EdgeRubble</c> (Reveal.json edges.rubble), рисует <see cref="Voxel.ScatterView"/>. Перезапуск безопасен.
    /// </summary>
    public static class RubbleKitBuilder
    {
        private const string Models = "Assets/Game/Art/Models/Rubble";
        private const string MaterialPath = "Assets/Game/Art/Materials/Rubble_Stone.mat";
        private const string PrefabDir = "Assets/Game/Resources/Rubble";
        private const string Template = "Assets/Game/Resources/Surfaces/Scatter.mat";

        /// <summary>Тон камня (sRGB): светлый нейтральный, как камень поверхностей, чуть темнее.</summary>
        private static readonly Color StoneColor = new Color(0.72f, 0.70f, 0.67f, 1f);

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Art/Build Rubble Kit")]
        public static void Build()
        {
            var log = new System.Text.StringBuilder();
            var material = StoneMaterial();
            Directory.CreateDirectory(PrefabDir);
            var made = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { Models }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var name = Path.GetFileNameWithoutExtension(path);
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var mf = source != null ? source.GetComponentInChildren<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null)
                {
                    log.AppendLine("missing mesh " + path);
                    continue;
                }

                var go = new GameObject(name);
                try
                {
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    go.AddComponent<MeshRenderer>().sharedMaterial = material;
                    PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/{name}.prefab");
                    made++;
                    log.AppendLine($"{name}: {mf.sharedMesh.triangles.Length / 3} tris, bounds {mf.sharedMesh.bounds.size}, readable {mf.sharedMesh.isReadable}");
                }
                finally
                {
                    Object.DestroyImmediate(go);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            LastReport = $"{made} prefabs\n{log}";
            Debug.Log("Rubble kit built: " + LastReport);
        }

        private static Material StoneMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var template = AssetDatabase.LoadAssetAtPath<Material>(Template);
            if (m == null)
            {
                m = template != null ? new Material(template) : new Material(Shader.Find("ColorsAction/Foliage"));
                m.name = "Rubble_Stone";
                AssetDatabase.CreateAsset(m, MaterialPath);
            }
            else if (template != null)
            {
                m.shader = template.shader;
                m.CopyPropertiesFromMaterial(template);
            }

            m.SetTexture("_BaseMap", null);
            m.SetColor("_BaseColor", StoneColor);
            if (m.HasProperty("_Wind"))
                m.SetFloat("_Wind", 0f);
            if (m.HasProperty("_WindFlutter"))
                m.SetFloat("_WindFlutter", 0f);
            if (m.HasProperty("_RevealMode"))
                m.SetFloat("_RevealMode", 0f); // растёт с кольцом раскрытия (панч)
            if (m.HasProperty("_Cull"))
                m.SetFloat("_Cull", 2f); // камень замкнутый — задние грани не нужны
            if (m.HasProperty("_Smoothness"))
                m.SetFloat("_Smoothness", 0.05f);
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
