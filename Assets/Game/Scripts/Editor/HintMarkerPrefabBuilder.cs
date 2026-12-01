using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Префаб точки подсказки на полу (Resources/Level/HintMarker, компонент <see cref="HintWisp"/>): островок травы
    /// из кустиков Resources/Nature (Grass_Common_Short/Tall, Grass_Wispy_Short — вложенные префабы) и над ним белый
    /// огонёк — ядро и ореол (одна частица-билборд с материалами Art/Fx/FxMote и FxSoft), искорки, точечный свет.
    /// Меню: ColorsAction → Level → Rebuild Hint Marker (перезаписывает префаб, GUID сохраняется).
    /// </summary>
    public static class HintMarkerPrefabBuilder
    {
        private const string Folder = "Assets/Game/Resources/Level";
        private const string PrefabPath = Folder + "/HintMarker.prefab";
        private const string Fx = "Assets/Game/Art/Fx/";

        /// <summary>Высота огонька над полом, м.</summary>
        private const float WispHeight = 0.62f;

        [MenuItem("ColorsAction/Level/Rebuild Hint Marker")]
        public static void Rebuild()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder("Assets/Game/Resources", "Level");
            var root = new GameObject("HintMarker");
            var wispComponent = root.AddComponent<HintWisp>();

            // ---------------- островок травы: кустики по кругу и один в середине, повёрнуты как попало
            var grass = new GameObject("Grass").transform;
            grass.SetParent(root.transform, false);
            // Под кустиками — неровное пятно мха: зелёное на белом полу видно издалека и днём.
            var moss = new GameObject("Moss");
            moss.transform.SetParent(grass, false);
            moss.AddComponent<MeshFilter>().sharedMesh = MossMesh();
            var mossRenderer = moss.AddComponent<MeshRenderer>();
            mossRenderer.sharedMaterial = LitMaterial(MossPath, new Color(0.56f, 0.63f, 0.22f), Color.black, 0.15f);
            mossRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var rnd = new System.Random(7);
            (string name, float r, float a, float s)[] tufts =
            {
                ("Grass_Common_Short", 0.12f, 300f, 0.42f),
                ("Grass_Common_Short", 0.3f, 20f, 0.36f),
                ("Grass_Wispy_Short", 0.32f, 95f, 0.4f),
                ("Grass_Common_Short", 0.3f, 170f, 0.32f),
                ("Grass_Wispy_Short", 0.28f, 240f, 0.38f),
                ("Grass_Common_Short", 0.3f, 310f, 0.34f),
                ("Grass_Wispy_Short", 0.16f, 130f, 0.3f),
            };
            foreach (var (name, r, a, s) in tufts)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Game/Resources/Nature/{name}.prefab");
                if (prefab == null)
                {
                    Debug.LogError("Hint marker: grass prefab not found: " + name);
                    continue;
                }

                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, grass);
                var rad = a * Mathf.Deg2Rad;
                go.transform.localPosition = new Vector3(Mathf.Cos(rad) * r, 0f, Mathf.Sin(rad) * r);
                go.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                go.transform.localScale = Vector3.one * s;
            }

            // ---------------- огонёк
            var wisp = new GameObject("Wisp").transform;
            wisp.SetParent(root.transform, false);
            wisp.localPosition = new Vector3(0f, WispHeight, 0f);
            // Огонёк из трёх билбордов (шейдер ColorsAction/Particle — без освещения): сзади белый ореол (ночью светится),
            // перед ним тёмная мягкая тень (днём белое ядро на белом полу читается только на ней) и чёткое белое ядро.
            var coreTex = WispTexture();
            var shade = Single(wisp, "Shade", ParticleMat("FxWispShade", coreTex, new Color(0.14f, 0.13f, 0.18f, 0.75f)), 0.62f, Color.white);
            shade.GetComponent<ParticleSystemRenderer>().sortingFudge = 10f;
            var halo = Single(wisp, "Halo", Load("FxSoft"), 1.1f, new Color(1f, 1f, 1f, 0.45f));
            halo.GetComponent<ParticleSystemRenderer>().sortingFudge = 20f;
            Single(wisp, "Core", ParticleMat("FxWispCore", coreTex, new Color(1.6f, 1.6f, 1.55f, 1f)), 0.42f, Color.white);
            var light = new GameObject("Glow").AddComponent<Light>();
            light.transform.SetParent(wisp, false);
            light.type = LightType.Point;
            light.color = new Color(1f, 0.98f, 0.94f);
            light.range = 3f;
            light.intensity = 0.9f;
            light.shadows = LightShadows.None;
            var motes = Motes(root.transform, Load("FxMote"));

            var so = new SerializedObject(wispComponent);
            so.FindProperty("wisp").objectReferenceValue = wisp;
            so.FindProperty("halo").objectReferenceValue = halo.transform;
            so.FindProperty("motes").objectReferenceValue = motes;
            so.FindProperty("glow").objectReferenceValue = light;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            Debug.Log("Hint marker prefab rebuilt: " + PrefabPath);
        }

        /// <summary>Текстура огонька: чёткий белый диск (радиус 0.42) с мягким ореолом до края.</summary>
        private static Texture2D WispTexture()
        {
            var path = Fx + "WispCore.png";
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                var core = Mathf.Clamp01((0.42f - r) / 0.04f);
                var glow = Mathf.Pow(Mathf.Clamp01(1f - r), 2f) * 0.6f;
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Max(core, glow)));
            }

            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Material ParticleMat(string name, Texture2D texture, Color color)
        {
            var path = Fx + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("ColorsAction/Particle")) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.SetTexture("_MainTex", texture);
            mat.SetColor("_Color", color);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private const string MossPath = "Assets/Game/Art/Materials/HintMoss.mat";
        private const string MossMeshPath = "Assets/Game/Art/Models/HintMoss.asset";

        /// <summary>Материал CurvedLit (изгибается вместе с миром); emission чёрный — без свечения.</summary>
        private static Material LitMaterial(string path, Color color, Color emission, float smoothness)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(CurvedWorld.FindLit());
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", color);
            mat.SetColor("_EmissionColor", emission);
            if (emission.maxColorComponent > 0f)
                mat.EnableKeyword("_EMISSION");
            else
                mat.DisableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            mat.SetFloat("_Smoothness", smoothness);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Плоское пятно неровной формы радиусом ~0.45 м и толщиной 3 см (верх и бортик).</summary>
        private static Mesh MossMesh()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MossMeshPath);
            if (mesh == null)
            {
                mesh = new Mesh { name = "HintMoss" };
                AssetDatabase.CreateAsset(mesh, MossMeshPath);
            }

            const int n = 28;
            const float h = 0.03f;
            var rnd = new System.Random(3);
            var radii = new float[n];
            for (int i = 0; i < n; i++)
                radii[i] = 0.42f * (1f + 0.14f * Mathf.Sin(i * 0.9f) + 0.08f * (float)(rnd.NextDouble() - 0.5));
            var verts = new System.Collections.Generic.List<Vector3> { new Vector3(0f, h, 0f) };
            var tris = new System.Collections.Generic.List<int>();
            for (int i = 0; i < n; i++)
            {
                var a = i * Mathf.PI * 2f / n;
                verts.Add(new Vector3(Mathf.Cos(a) * radii[i], h, Mathf.Sin(a) * radii[i]));
            }

            for (int i = 0; i < n; i++)
                tris.AddRange(new[] { 0, 1 + (i + 1) % n, 1 + i });
            // Бортик: отдельные вершины (свои нормали), сверху чуть внутрь — мягкий скос.
            var side = verts.Count;
            for (int i = 0; i < n; i++)
            {
                var a = i * Mathf.PI * 2f / n;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                verts.Add(d * radii[i] + Vector3.up * h);
                verts.Add(d * (radii[i] + 0.03f));
            }

            for (int i = 0; i < n; i++)
            {
                int t0 = side + i * 2, b0 = t0 + 1, t1 = side + (i + 1) % n * 2, b1 = t1 + 1;
                tris.AddRange(new[] { t0, t1, b0, b0, t1, b1 });
            }

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static Material Load(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(Fx + name + ".mat");
            if (m == null)
                Debug.LogError("Hint marker: material not found: " + name);
            return m;
        }

        /// <summary>Одна вечная частица-билборд (ядро или ореол огонька).</summary>
        private static ParticleSystem Single(Transform parent, string name, Material material, float size, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 1f;
            main.loop = false;
            main.startLifetime = 100000f;
            main.startSpeed = 0f;
            main.startSize = size;
            main.startColor = color;
            main.maxParticles = 1;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.playOnAwake = true;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            var shape = ps.shape;
            shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        /// <summary>Искорки, медленно поднимающиеся из травы к огоньку и выше.</summary>
        private static ParticleSystem Motes(Transform parent, Material material)
        {
            var go = new GameObject("Motes");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.2f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 2f;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.4f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.06f);
            main.maxParticles = 12;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var emission = ps.emission;
            emission.rateOverTime = 3f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.3f;
            shape.rotation = new Vector3(90f, 0f, 0f);
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            velocity.x = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);
            velocity.y = new ParticleSystem.MinMaxCurve(0.15f, 0.3f);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0f), new Keyframe(0.25f, 1f), new Keyframe(0.7f, 1f), new Keyframe(1f, 0f)));
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }
    }
}
