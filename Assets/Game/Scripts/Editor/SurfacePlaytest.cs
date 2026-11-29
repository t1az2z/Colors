using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using GameCore.Config;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон раскраски на карте VoxelLevels/PaintTest (<c>Tools/Level/make_paint_test_level.py</c>): трава с дорожкой
    /// земли, камень с поднятой частью, песок полублоками, непокрашенная полоса, красный блок с травой, объекты и реквизит.
    /// Проверки: куски мира на шейдере ColorsAction/Terrain с массивом текстур и картой этажа, у меша есть UV1;
    /// россыпь построена, теней не отбрасывает, лежит только на поверхностях с правилом, не лежит при плотности «нет»,
    /// под реквизитом и в радиусе расчистки объектов; «густо» гуще «обычно».
    /// Меню: ColorsAction → Debug → Run Surface Playtest (fresh) — сам запускает Play Mode на этой карте без меню.
    /// Итог — <c>Logs/surface_playtest_result.txt</c>, кадры — Temp/SurfacePlaytest_&lt;время&gt;.
    /// </summary>
    public static class SurfacePlaytest
    {
        private const string Level = "VoxelLevels/PaintTest";

        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("SurfacePlaytest", "surface_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Surface Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Surface playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "SurfacePlaytestSave"))
            };
            LastReport = "starting";
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Surface playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "SurfacePlaytest_" + System.DateTime.Now.ToString("HHmmss")));
            routine = Sequence();
            waitUntil = 0;
            waitUntilTime = 0f;
            lastFrame = -1;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                {
                    result.Abort("play mode exited before the playtest finished");
                    LastReport = "aborted";
                }

                EditorApplication.update -= Tick;
                routine = null;
                return;
            }

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil || Time.time < waitUntilTime)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                Check(false, "exception: " + e.Message, "no exception");
                more = false;
            }

            if (more && routine.Current is int frames)
                waitUntil = Time.frameCount + frames;
            if (more && routine.Current is float seconds)
                waitUntilTime = Time.time + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"SURFACE PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"SURFACE PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static void Shot(Camera camera, string name)
        {
            Directory.CreateDirectory(shotDir);
            if (camera == null)
                return;
            const int width = 1280, height = 720;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previousTarget = camera.targetTexture;
            camera.targetTexture = rt;
            camera.Render();
            camera.targetTexture = previousTarget;
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(player != null && bootstrap != null, "scene has player and bootstrap");
            if (player == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 0.5f;

            // 1. Куски мира — на раскраске.
            var view = Object.FindAnyObjectByType<VoxelLevelView>();
            Check(view != null && view.Painted, "voxel view is painted", "VoxelLevelView.Painted");
            if (view == null)
                yield break;
            var renderers = view.GetComponentsInChildren<MeshRenderer>();
            var terrain = 0;
            var withUv1 = 0;
            Material sample = null;
            foreach (var r in renderers)
            {
                var all = true;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || m.shader.name != SurfaceArt.ShaderName)
                        all = false;
                    else
                        sample = m;
                }

                if (all)
                    terrain++;
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                if (mesh != null && mesh.HasVertexAttribute(VertexAttribute.TexCoord1))
                    withUv1++;
            }

            Check(renderers.Length > 0 && terrain == renderers.Length, $"all world chunks use {SurfaceArt.ShaderName}: {terrain}/{renderers.Length}", "all");
            Check(withUv1 == renderers.Length, $"chunk meshes carry surface layers in UV1: {withUv1}/{renderers.Length}", "all");
            var array = sample != null ? sample.GetTexture("_SurfaceArray") as Texture2DArray : null;
            Check(array != null && array.depth >= 7, $"surface array bound: {(array != null ? array.depth + " slices" : "none")}", ">= 7 slices");
            var map = sample != null ? sample.GetTexture("_SurfaceMap") : null;
            Check(map != null && map.width == 34 && map.height == 26, $"floor surface map: {(map != null ? map.width + "x" + map.height : "none")}", "34x26 (32x24 + border)");

            // 2. Россыпь: та же раскладка, что строит игра.
            var configs = bootstrap.Resolver.Resolve<ConfigService>();
            var level = configs.Load<VoxelLevelData>(Level).ToLevel();
            var surfaces = configs.LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            var scatterConfig = configs.Load<ScatterConfig>(ConfigKeys.Scatter);
            var props = PropBoxes.Build(level, configs.LoadTable<PropConfig>(ConfigKeys.Props));
            var items = ScatterLayout.Build(level, surfaces, props, scatterConfig);
            var root = GameObject.Find(ScatterView.RootName);
            Check(root != null && root.transform.childCount > 0, $"scatter is built: {(root != null ? root.transform.childCount : 0)} renderers", "> 0");
            var vertices = 0;
            var shadows = 0;
            if (root != null)
            {
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
                {
                    vertices += r.GetComponent<MeshFilter>().sharedMesh.vertexCount;
                    if (r.shadowCastingMode != ShadowCastingMode.Off)
                        shadows++;
                }
            }

            Check(items.Count > 300, $"scatter instances: {items.Count}, vertices {vertices}", "> 300");
            Check(shadows == 0, $"scatter casts no shadows: {shadows} renderers do", "0");

            var wrongSurface = 0;
            var none = 0;
            var underProp = 0;
            var cleared = 0;
            int dense = 0, normal = 0;
            var denseCells = new HashSet<Int3>();
            var normalCells = new HashSet<Int3>();
            foreach (var it in items)
            {
                level.TryGet(it.Cell, out var b);
                if (b.Surface != "grass" && b.Surface != "stone")
                    wrongSurface++;
                if (b.Scatter == ScatterDensity.None)
                    none++;
                foreach (var p in props)
                {
                    if (it.X > p.MinX && it.X < p.MaxX && it.Z > p.MinZ && it.Z < p.MaxZ)
                        underProp++;
                }

                foreach (var o in level.Objects)
                {
                    var r = scatterConfig.ClearanceOf(o.Kind);
                    var dx = o.Cell.X + 0.5f - it.X;
                    var dz = o.Cell.Z + 0.5f - it.Z;
                    if (dx * dx + dz * dz < r * r)
                        cleared++;
                }

                if (b.Surface == "grass")
                {
                    if (b.Scatter == ScatterDensity.Dense)
                    {
                        dense++;
                        denseCells.Add(it.Cell);
                    }
                    else
                    {
                        normal++;
                        normalCells.Add(it.Cell);
                    }
                }
            }

            Check(wrongSurface == 0, $"scatter only on surfaces with a rule (grass, stone): {wrongSurface} elsewhere", "0");
            Check(none == 0, $"no scatter on 'none' cells: {none}", "0");
            Check(underProp == 0, $"no scatter under props: {underProp}", "0");
            Check(cleared == 0, $"no scatter around bonfire, chest, hint, door, item, spawn: {cleared}", "0");
            var densePer = denseCells.Count > 0 ? (float)dense / denseCells.Count : 0f;
            var normalPer = normalCells.Count > 0 ? (float)normal / normalCells.Count : 0f;
            Check(densePer > normalPer * 1.8f, $"dense grass is denser: {densePer:F1} vs {normalPer:F1} per cell", "dense ≥ 1.8× normal");

            // 3. Кадры игровой камерой в разных местах и общий вид сверху.
            // В редакторе шейдеры компилируются асинхронно: первые кадры рисуются заглушкой.
            ShaderUtil.allowAsyncCompilation = false;
            var cam = Camera.main;
            player.Teleport(new Vector3(3.5f, 1f, 8.5f), 45f);
            yield return 0.3f;
            Shot(cam, "0_warmup");
            yield return 1f;
            var spots = new (string name, Vector3 at, float yaw)[]
            {
                ("1_spawn_red_blocks", new Vector3(3.5f, 1f, 8.5f), 45f),
                ("2_bonfire_clearing", new Vector3(6.5f, 1f, 13.5f), 45f),
                ("3_stone_cliff", new Vector3(16.5f, 1f, 6.5f), 90f),
                ("4_sand_and_grey", new Vector3(23.5f, 1f, 17.5f), 0f),
                ("5_dirt_path", new Vector3(10.5f, 1f, 11.5f), 45f)
            };
            foreach (var spot in spots)
            {
                player.Teleport(spot.at, spot.yaw);
                yield return 0.6f;
                Shot(cam, spot.name);
            }

            var overview = new GameObject("SurfacePlaytestOverview").AddComponent<Camera>();
            overview.CopyFrom(cam);
            overview.ResetCullingMatrix();
            overview.transform.SetPositionAndRotation(new Vector3(16f, 30f, -8f), Quaternion.Euler(55f, 0f, 0f));
            overview.fieldOfView = 50f;
            overview.farClipPlane = 200f;
            Shot(overview, "6_overview");
            Object.Destroy(overview.gameObject);
            ShaderUtil.allowAsyncCompilation = true;
            yield return 2;
        }
    }
}
