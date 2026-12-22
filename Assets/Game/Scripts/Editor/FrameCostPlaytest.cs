using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Level;
using ColorsAction.States;
using ColorsAction.Unity.Voxel;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// На что уходит кадр. В нескольких местах мира (высокие края и костры) один и тот же кадр рисуется с отключённой по
    /// очереди частью: разница с обычным кадром — цена этой части (части перекрываются, сумма не обязана сходиться).
    /// Режимы идут по кругу — частота видеокарты плывёт. Затем — самые дорогие метки процессора за обычные игровые кадры.
    /// Меню: ColorsAction → Debug → Run Frame Cost. Итог — Logs/frame_cost.txt.
    /// </summary>
    public static class FrameCostPlaytest
    {
        private const int W = 2560, H = 1440, Renders = 8, Rounds = 4;
        private const string MutedKey = "ColorsAction.FrameCost.WasMuted";
        private const string GroundKey = "ColorsAction.FrameCost.Kind";
        private static readonly string[] TreeMaterials = { "Nature_Bark_", "Nature_Leaves_Tree", "Nature_Leaves_Pine", "Nature_Leaves_Twisted" };

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static Action undo;
        private static readonly StringBuilder report = new StringBuilder();

        private static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        private static string ResultPath => Path.Combine(Root, "Logs", Priming ? "priming_check.txt" : Trees ? "tree_shots.txt" : Ground ? "frame_cost_ground.txt" : "frame_cost.txt");

        [MenuItem("ColorsAction/Debug/Run Frame Cost")]
        public static void RunFrame() => Run(0);

        /// <summary>Подробно: из чего складывается цена шейдера земли, и что занимает память.</summary>
        [MenuItem("ColorsAction/Debug/Run Frame Cost (Ground)")]
        public static void RunGround() => Run(1);

        /// <summary>Деревья вблизи: кадры как в игре и без SSAO, размытия глубины, LOD — Temp/FrameCost/tree_*.</summary>
        [MenuItem("ColorsAction/Debug/Run Tree Shots")]
        public static void RunTrees() => Run(2);

        /// <summary>Depth priming (непрозрачное красится только там, где видно): тот же кадр без него и с ним попиксельно —
        /// костры всех регионов и по врагу каждого вида с фиксацией. Кадры с отличиями — Temp/FrameCost/priming_*.</summary>
        [MenuItem("ColorsAction/Debug/Run Depth Priming Check")]
        public static void RunPriming() => Run(3);

        private static bool Priming => SessionState.GetInt(GroundKey, 0) == 3;
        private static bool Ground => SessionState.GetInt(GroundKey, 0) == 1;
        private static bool Trees => SessionState.GetInt(GroundKey, 0) == 2;

        private static void Run(int kind)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Frame cost: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetInt(GroundKey, kind);
            var saves = Path.Combine(Root, "Temp", "FrameCostSave");
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            LaunchOptionsStore.NextRunOverride = new LaunchOptions { Enabled = true, SkipMainMenu = true, Level = WorldManifest.Key, SaveFolder = saves };
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
            EditorUtility.audioMasterMute = true;
            File.WriteAllText(ResultPath, $"RUNNING — FrameCost, {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                    PlayModeStepper.Enable();
                report.Clear();
                routine = Sequence();
                waitUntil = Time.frameCount + 10;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.ExitingPlayMode)
                Undo(); // настройки рендера — ассеты: вернуть, даже если прогон оборвали
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            }
        }

        private static void Undo()
        {
            undo?.Invoke();
            undo = null;
        }

        private static void Tick()
        {
            if (routine != null && EditorApplication.isPlaying && (Time.frameCount == lastFrame || Time.frameCount < waitUntil))
                return;
            var verdict = "ABORTED";
            if (routine != null && EditorApplication.isPlaying)
            {
                lastFrame = Time.frameCount;
                try
                {
                    if (routine.MoveNext())
                    {
                        waitUntil = Time.frameCount + (routine.Current is int frames ? frames : 1);
                        return;
                    }

                    verdict = "DONE";
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    report.AppendLine("EXCEPTION: " + e);
                }
            }

            EditorApplication.update -= Tick;
            Undo();
            if (routine != null)
                File.WriteAllText(ResultPath, $"{verdict} — FrameCost, {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{report}");
            routine = null;
            ShaderUtil.allowAsyncCompilation = true;
            Time.timeScale = 1f;
            if (EditorApplication.isPlaying)
                EditorApplication.ExitPlaymode();
        }

        private static double Measure(Camera cam, RenderTexture rt)
        {
            var previous = cam.targetTexture;
            cam.targetTexture = rt;
            var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            void Wait()
            {
                var active = RenderTexture.active;
                RenderTexture.active = rt;
                pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                RenderTexture.active = active;
            }

            cam.Render();
            Wait();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < Renders; i++)
                cam.Render();
            Wait();
            var ms = watch.Elapsed.TotalMilliseconds / Renders;
            cam.targetTexture = previous;
            Object.DestroyImmediate(pixel);
            return ms;
        }

        private static double Median(List<double> v) => v.OrderBy(x => x).ElementAt(v.Count / 2);

        /// <summary>Выключить рендереры; возвращает отмену.</summary>
        private static Action Hide(IEnumerable<Renderer> renderers)
        {
            var list = renderers.Where(r => r.enabled).ToList();
            foreach (var r in list)
                r.enabled = false;
            return () =>
            {
                foreach (var r in list)
                    if (r != null)
                        r.enabled = true;
            };
        }

        private static Action SunShadows(LightShadows mode)
        {
            var suns = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude)
                .Where(l => l.type == LightType.Directional && l.shadows != LightShadows.None).Select(l => (l, l.shadows)).ToList();
            foreach (var (l, _) in suns)
                l.shadows = mode;
            return () => suns.ForEach(s => s.l.shadows = s.shadows);
        }

        private static Action NoVolume<T>() where T : VolumeComponent
        {
            var list = new List<VolumeComponent>();
            foreach (var v in Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude))
                if (v.sharedProfile != null && v.sharedProfile.TryGet<T>(out var c) && c.active)
                {
                    c.active = false;
                    list.Add(c);
                }

            return () => list.ForEach(c => c.active = true);
        }

        private static Action Keyword(IEnumerable<Renderer> renderers, string keyword)
        {
            var mats = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null && m.IsKeywordEnabled(keyword)).Distinct().ToList();
            mats.ForEach(m => m.DisableKeyword(keyword));
            return () => mats.ForEach(m => m.EnableKeyword(keyword));
        }

        /// <summary>SSAO в половинном разрешении (настройка рендер-фичи, на время кадра).</summary>
        private static Action HalfSsao(ScriptableRendererFeature ssao)
        {
            var settings = ssao.GetType().GetField("m_Settings", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(ssao);
            var field = settings?.GetType().GetField("Downsample", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (field == null)
                throw new InvalidOperationException("SSAO settings not found");
            var was = field.GetValue(settings);
            field.SetValue(settings, true);
            return () => field.SetValue(settings, was);
        }

        private static Action GlobalZero(string name)
        {
            var array = Shader.GetGlobalVectorArray(name);
            if (array != null && array.Length > 0)
            {
                Shader.SetGlobalVectorArray(name, new Vector4[array.Length]);
                return () => Shader.SetGlobalVectorArray(name, array);
            }

            var value = Shader.GetGlobalVector(name);
            Shader.SetGlobalVector(name, Vector4.zero);
            return () => Shader.SetGlobalVector(name, value);
        }

        private static Action MaterialZero(IEnumerable<Renderer> renderers, string name)
        {
            var mats = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null && m.HasProperty(name)).Distinct()
                .Select(m => (m, value: m.GetVector(name))).ToList();
            foreach (var (m, _) in mats)
                m.SetVector(name, Vector4.zero);
            return () => mats.ForEach(x => x.m.SetVector(name, x.value));
        }

        private static Action Materials(List<Renderer> renderers, Material material)
        {
            var old = renderers.Select(r => (r, r.sharedMaterials)).ToList();
            foreach (var (r, m) in old)
                r.sharedMaterials = Enumerable.Repeat(material, m.Length).ToArray();
            return () => old.ForEach(o => o.r.sharedMaterials = o.sharedMaterials);
        }

        private static void Shot(RenderTexture rt, string name)
        {
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = active;
            var dir = Path.Combine(Root, "Temp", "FrameCost");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name.Trim().Replace(' ', '_').Replace(',', '_') + ".jpg"), tex.EncodeToJPG(88));
            Object.DestroyImmediate(tex);
        }

        private static Color32[] Pixels(Camera cam, RenderTexture rt, out double ms)
        {
            ms = Measure(cam, rt);
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = active;
            var pixels = tex.GetPixels32();
            Object.DestroyImmediate(tex);
            return pixels;
        }

        private static int Delta(Color32 a, Color32 b) => Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b));

        /// <summary>Доля пикселей, отличающихся заметно (больше 12 из 255).</summary>
        private static double Differ(Color32[] a, Color32[] b)
        {
            var n = 0;
            for (int i = 0; i < a.Length; i++)
                if (Delta(a[i], b[i]) > 12)
                    n++;
            return (double)n / a.Length;
        }

        /// <summary>Без режима | с ним | отличия — вдвое мельче кадра.</summary>
        private static void Triptych(Color32[] a, Color32[] b, string name)
        {
            int w = W / 2, h = H / 2;
            var tex = new Texture2D(w * 3, h, TextureFormat.RGB24, false);
            var o = new Color32[w * 3 * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var i = y * 2 * W + x * 2;
                var d = (byte)Mathf.Min(255, Delta(a[i], b[i]) * 6);
                o[y * w * 3 + x] = a[i];
                o[y * w * 3 + w + x] = b[i];
                o[y * w * 3 + w * 2 + x] = new Color32(d, d, d, 255);
            }

            tex.SetPixels32(o);
            var dir = Path.Combine(Root, "Temp", "FrameCost");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name.Replace(' ', '_').Replace('/', '_').Replace(':', '_') + ".jpg"), tex.EncodeToJPG(88));
            Object.DestroyImmediate(tex);
        }

        private static void ReportMemory()
        {
            string Mb(long b) => $"{b / 1048576.0:F0} MB";
            report.AppendLine($"\nmemory: graphics driver {Mb(UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver())}, total {Mb(UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong())}, managed {Mb(GC.GetTotalMemory(false))}, video card {SystemInfo.graphicsMemorySize} MB");
            foreach (var g in Resources.FindObjectsOfTypeAll<Mesh>().GroupBy(m => m.name.Split('_')[0]).Select(g => (g.Key, n: g.Count(), readable: g.Count(m => m.isReadable),
                         verts: g.Sum(m => (long)m.vertexCount), gpu: g.Sum(m => { long b = 0; for (int s = 0; s < m.vertexBufferCount; s++) b += (long)m.GetVertexBufferStride(s) * m.vertexCount;
                             for (int s = 0; s < m.subMeshCount; s++) b += (long)m.GetIndexCount(s) * (m.indexFormat == IndexFormat.UInt16 ? 2 : 4); return b; }), stride: g.Max(m => m.vertexBufferCount > 0 ? m.GetVertexBufferStride(0) : 0),
                         size: g.Sum(m => UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(m)))).OrderByDescending(x => x.size).Take(8))
                report.AppendLine($"  mesh group {g.Key}: {g.n} ({g.readable} readable), {g.verts / 1000}k vertices x {g.stride} B, buffers {Mb(g.gpu)}, total {Mb(g.size)}");
            foreach (var group in Resources.FindObjectsOfTypeAll<Object>().Where(o => o is Texture || o is Mesh || o is ComputeShader || o is AudioClip)
                         .Select(o => (o, size: UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(o))).GroupBy(x => x.o.GetType().Name)
                         .OrderByDescending(g => g.Sum(x => x.size)).Take(6))
            {
                report.AppendLine($"  {group.Key}: {group.Count()} objects, {Mb(group.Sum(x => x.size))}");
                foreach (var (o, size) in group.OrderByDescending(x => x.size).Take(8))
                    report.AppendLine($"    {Mb(size),8}  {o.name} {(o is Texture t ? $"{t.width}x{t.height} {t.graphicsFormat}" : "")} {AssetDatabase.GetAssetPath(o)}");
            }
        }

        private static IEnumerator Sequence()
        {
            var clockWatch = Stopwatch.StartNew();
            PlayerController player = null;
            GameBootstrap bootstrap = null;
            VoxelLevelView view = null;
            while (clockWatch.Elapsed.TotalSeconds < 90 &&
                   ((player = Object.FindAnyObjectByType<PlayerController>()) == null ||
                    (bootstrap = Object.FindAnyObjectByType<GameBootstrap>()) == null ||
                    (view = Object.FindAnyObjectByType<VoxelLevelView>()) == null || view.Level == null ||
                    !(bootstrap.Host?.States.Current is PlayState)))
            {
                bootstrap?.SkipMainMenu();
                yield return 5;
            }

            var stream = WorldStreamView.Current;
            var rig = Object.FindAnyObjectByType<CameraRig>();
            var cam = Camera.main;
            if (player == null || view?.Level == null || stream == null || rig == null || cam == null)
                throw new InvalidOperationException("world is not built");
            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();
            ShaderUtil.allowAsyncCompilation = false;
            yield return 30;
            var budget = stream.Streamer.Config.BudgetMs;
            stream.Streamer.Config.BudgetMs = 60f;
            var urp = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var data = urp.rendererDataList[0] as UniversalRendererData;
            var ssao = data.rendererFeatures.FirstOrDefault(f => f != null && f.name == "ScreenSpaceAmbientOcclusion");
            var camData = cam.GetUniversalAdditionalCameraData();
            var plain = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.DontSave };
            var lit = new Material(Shader.Find("Universal Render Pipeline/Lit")) { hideFlags = HideFlags.DontSave };
            var big = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            var half = new RenderTexture(W / 2, H / 2, 24, RenderTextureFormat.ARGB32);
            report.AppendLine($"  {SystemInfo.graphicsDeviceName}, {urp.name}, {W}x{H}, median of {Rounds} x {Renders} renders, ms per camera render; cost = first line − mode");

            var spots = new List<(string name, Vector3 at, int yaw)>
            {
                ("high colliseum wall", new Vector3(-71, 31, 105), 225),
                ("high newcastle tower", new Vector3(173, 42, 89), 135),
            };
            foreach (var region in new[] { "hub", "river", "church" })
            {
                var fire = view.Level.Objects.FirstOrDefault(o => o.Kind.ToString() == "Bonfire" && o.Id.StartsWith(region + "/"));
                if (fire != null)
                    spots.Add(($"bonfire {region}", new Vector3(fire.Cell.X + 2.5f, fire.Cell.Y + 0.2f, fire.Cell.Z + 0.5f), 45));
            }

            if (Priming)
            {
                var was = data.depthPrimingMode;
                data.depthPrimingMode = DepthPrimingMode.Disabled;
                undo = () => data.depthPrimingMode = was;
                foreach (var m in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }).Select(g => AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g)))
                             .Where(m => m != null && m.shader != null && m.renderQueue <= 2500 && m.FindPass("DepthNormals") < 0 && m.FindPass("DepthNormalsOnly") < 0).GroupBy(m => m.shader.name))
                    report.AppendLine($"  opaque without DepthNormals: {m.Key} ({string.Join(", ", m.Select(x => x.name).Distinct().Take(5))})");

                var deformer = player.GetComponentInChildren<CubeDeformer>();
                var body = deformer.SourceMesh != null ? deformer.SourceMesh : deformer.GetComponent<MeshFilter>().sharedMesh;
                var skins = deformer.GetComponent<Renderer>().sharedMaterials;
                var bad = 0;
                foreach (var fire in view.Level.Objects.Where(o => o.Kind.ToString() == "Bonfire").GroupBy(o => o.Id.Split('/')[0]).Select(g => g.First()).ToList())
                {
                    var region = fire.Id.Split('/')[0];
                    var at = new Vector3(fire.Cell.X + 2.5f, fire.Cell.Y + 0.2f, fire.Cell.Z + 0.5f);
                    // в хабе и на реке (3 — вода у берега): 1 — враги с фиксацией, 2 — они же и игрок за стенкой (контур и силуэт сквозь неё)
                    foreach (var act in region == "river" ? new[] { 0, 1, 2, 3 } : region == "hub" ? new[] { 0, 1, 2 } : new[] { 0 })
                    foreach (var yaw in new[] { 45, 225 })
                    {
                        Time.timeScale = 1f;
                        var look = act == 3 ? new Vector3(-27.5f, 3f, -45.5f) : at + Vector3.up * 0.5f;
                        player.Teleport(at, 0f);
                        for (int f = 0; f < 20 || (f < 600 && !stream.Idle); f++)
                        {
                            rig.SetShot(yaw, rig.Pitch, act == 1 || act == 2 ? 9f : 18f, look, centerWorld: true);
                            yield return 1;
                        }

                        var extra = new List<GameObject>();
                        if (act == 1 || act == 2)
                        {
                            extra.Add(EnemyController.Spawn("club_cube", at + new Vector3(1.6f, 0f, 0f), 270f, null, bootstrap, body, skins, null, 0.01f).gameObject);
                            extra.Add(EnemyController.Spawn("elite_sword", at + new Vector3(0f, 0f, 1.8f), 180f, null, bootstrap, body, skins, null, 0.01f).gameObject);
                            yield return 5;
                            player.LockOn.Release();
                            player.LockOn.Toggle();
                        }

                        if (act == 2)
                        {
                            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                            Object.DestroyImmediate(wall.GetComponent<Collider>());
                            wall.GetComponent<Renderer>().sharedMaterial = lit;
                            wall.transform.SetPositionAndRotation(at + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0.3f, -2.2f), Quaternion.Euler(0f, yaw, 0f));
                            wall.transform.localScale = new Vector3(6f, 6f, 0.4f);
                            extra.Add(wall);
                        }

                        yield return 25;
                        var target = player.LockOn.Target;
                        Time.timeScale = 0f;
                        yield return 2;
                        var off = Pixels(cam, big, out var msOff);
                        var again = Pixels(cam, big, out _);
                        data.depthPrimingMode = DepthPrimingMode.Forced;
                        var on = Pixels(cam, big, out var msOn);
                        data.depthPrimingMode = DepthPrimingMode.Disabled;
                        double noise = Differ(off, again), diff = Differ(off, on);
                        var ok = diff <= noise + 0.0002;
                        if (!ok)
                            bad++;
                        report.AppendLine($"  {(ok ? "same" : "DIFFERS")} {region} yaw {yaw} {new[] { "", "enemies", "enemies behind wall", "water" }[act]}: {diff:P3} of pixels (noise {noise:P3}), {msOff:F1} -> {msOn:F1} ms, locked {(target != null ? target.name : "-")}");
                        if (!ok || act > 0)
                            Triptych(off, on, $"priming_{region}_{yaw}_{act}");
                        extra.ForEach(Object.DestroyImmediate);
                        Time.timeScale = 1f;
                    }
                }

                report.AppendLine(bad == 0 ? "PASS" : $"FAIL: {bad}");
                Undo();
                yield break;
            }

            if (Trees)
            {
                var fires = view.Level.Objects.Where(o => o.Kind.ToString() == "Bonfire").GroupBy(o => o.Id.Split('/')[0]).Select(g => g.First()).ToList();
                foreach (var fire in fires)
                {
                    var region = fire.Id.Split('/')[0];
                    var tree = view.Level.Props.Where(p => p.Type == "tree" || p.Type == "twisted_tree" || p.Type == "pine")
                        .OrderBy(p => (new Vector2(p.Cell.X - fire.Cell.X, p.Cell.Z - fire.Cell.Z)).sqrMagnitude).FirstOrDefault();
                    if (tree == null)
                        continue;
                    player.Teleport(new Vector3(fire.Cell.X + 2.5f, fire.Cell.Y + 0.2f, fire.Cell.Z + 0.5f), 0f);
                    var look = new Vector3(tree.Cell.X + 0.5f, tree.Cell.Y + 2f, tree.Cell.Z + 0.5f);
                    for (int f = 0; f < 20 || (f < 600 && !stream.Idle); f++)
                    {
                        rig.SetShot(45, rig.Pitch, 14f, look, centerWorld: true);
                        yield return 1;
                    }

                    var leaves = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude)
                        .Where(x => x.sharedMaterial != null && TreeMaterials.Any(m => x.sharedMaterial.name.StartsWith(m))).ToList();
                    foreach (var (mode, apply) in new (string, Func<Action>)[]
                             {
                                 ("game", () => null),
                                 ("priming", () =>
                                 {
                                     var was = data.depthPrimingMode;
                                     data.depthPrimingMode = DepthPrimingMode.Forced;
                                     return () => data.depthPrimingMode = was;
                                 }),
                                 ("ssaohalf", () => HalfSsao(ssao)),
                                 ("nossao", () => { ssao?.SetActive(false); return () => ssao?.SetActive(true); }),
                                 ("nodof", NoVolume<DepthOfField>),
                                 ("nolod", () =>
                                 {
                                     var was = leaves.Select(x => (x, x.forceMeshLod)).ToList();
                                     leaves.ForEach(x => x.forceMeshLod = 0);
                                     return () => was.ForEach(w => w.x.forceMeshLod = w.forceMeshLod);
                                 }),
                             })
                    {
                        undo = apply();
                        yield return 1;
                        Measure(cam, big);
                        Shot(big, $"tree_{region}_{mode}");
                        Undo();
                    }

                    report.AppendLine($"  {region}: {tree.Id} at {tree.Cell}");
                }

                yield break;
            }

            foreach (var (name, at, yaw) in spots)
            {
                Time.timeScale = 0f;
                player.Teleport(at, 0f);
                for (int f = 0; f < 20 || (f < 600 && !stream.Idle); f++)
                {
                    rig.SetShot(yaw, player != null ? rig.Pitch : 35f, 22f, at + Vector3.up * 0.5f, centerWorld: true);
                    yield return 1;
                }

                var all = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude).Where(r => r.enabled && r.sharedMaterial != null).ToList();
                bool Uses(Renderer r, string shader) => r.sharedMaterial.shader.name == "ColorsAction/" + shader;
                var ground = all.Where(r => Uses(r, "Terrain")).ToList();
                var foliage = all.Where(r => Uses(r, "Foliage")).ToList();
                var trees = foliage.Where(r => TreeMaterials.Any(m => r.sharedMaterial.name.StartsWith(m))).ToList();
                var props = foliage.Except(trees).ToList();
                var other = all.Except(ground).Except(foliage).ToList();
                var grass = Object.FindAnyObjectByType<GrassField>();
                Action NoGrass()
                {
                    if (grass == null || !grass.enabled)
                        return () => { };
                    grass.enabled = false;
                    return () => grass.enabled = true;
                }

                var modes = new (string name, Func<Action> apply)[]
                {
                    ("game", () => null),
                    ("half resolution", () => null),
                    ("no post-processing", () => { camData.renderPostProcessing = false; return () => camData.renderPostProcessing = true; }),
                    ("  no depth of field", NoVolume<DepthOfField>),
                    ("  no bloom", NoVolume<Bloom>),
                    ("  no SMAA", () => { var aa = camData.antialiasing; camData.antialiasing = AntialiasingMode.None; return () => camData.antialiasing = aa; }),
                    ("no SSAO", () => { ssao?.SetActive(false); return () => ssao?.SetActive(true); }),
                    ("no sun shadows", () => SunShadows(LightShadows.None)),
                    ("  hard sun shadows", () => SunShadows(LightShadows.Hard)),
                    ("no point lights", () =>
                    {
                        var l = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude).Where(x => x.enabled && x.type != LightType.Directional).ToList();
                        l.ForEach(x => x.enabled = false);
                        return () => l.ForEach(x => x.enabled = true);
                    }),
                    ("no opaque texture copy", () => { urp.supportsCameraOpaqueTexture = false; return () => urp.supportsCameraOpaqueTexture = true; }),
                    ("SSAO half resolution", () => HalfSsao(ssao)),
                    ("no depth priming", () =>
                    {
                        var was = data.depthPrimingMode;
                        data.depthPrimingMode = DepthPrimingMode.Disabled;
                        return () => data.depthPrimingMode = was;
                    }),
                    ("no ground", () => Hide(ground)),
                    ("  ground with plain shader", () => Materials(ground, plain)),
                    ("no trees", () => Hide(trees)),
                    ("no props and scatter", () => Hide(props)),
                    ("no grass", NoGrass),
                    ("no other objects", () => Hide(other)),
                    ("ground only", () => Hide(foliage.Concat(other)) + NoGrass()),
                    ("ground only, depth priming", () =>
                    {
                        var back = Hide(foliage.Concat(other)) + NoGrass();
                        var was = data.depthPrimingMode;
                        data.depthPrimingMode = DepthPrimingMode.Forced;
                        return back + (() => data.depthPrimingMode = was);
                    }),
                    ("empty scene", () => Hide(all) + NoGrass()),
                };
                if (Ground)
                    modes = new (string name, Func<Action> apply)[]
                    {
                        ("ground only", () => Hide(foliage.Concat(other)) + NoGrass()),
                        ("half resolution", () => Hide(foliage.Concat(other)) + NoGrass()),
                        ("depth priming", () =>
                        {
                            var was = data.depthPrimingMode;
                            data.depthPrimingMode = DepthPrimingMode.Forced;
                            return Hide(foliage.Concat(other)) + NoGrass() + (() => data.depthPrimingMode = was);
                        }),
                        ("no stochastic", () => Hide(foliage.Concat(other)) + NoGrass() + Keyword(ground, "_TERRAIN_STOCHASTIC")),
                        ("no moss", () => Hide(foliage.Concat(other)) + NoGrass() + GlobalZero("_SurfaceMossA")),
                        ("no neighbour blending", () => Hide(foliage.Concat(other)) + NoGrass() + MaterialZero(ground, "_SurfaceMapInfo")),
                        ("no reveal border", () => Hide(foliage.Concat(other)) + NoGrass() + GlobalZero("_RevealBorder")),
                        ("no bonfire glow", () => Hide(foliage.Concat(other)) + NoGrass() + GlobalZero("_GroundGlowParams")),
                        ("URP Lit", () => Hide(foliage.Concat(other)) + NoGrass() + Materials(ground, lit)),
                        ("URP Unlit", () => Hide(foliage.Concat(other)) + NoGrass() + Materials(ground, plain)),
                        ("empty scene", () => Hide(all) + NoGrass()),
                    };
                var times = modes.Select(_ => new List<double>()).ToArray();
                var tris = new int[modes.Length];
                var draws = new int[modes.Length];
                for (int round = 0; round < Rounds; round++)
                for (int i = 0; i < modes.Length; i++)
                {
                    var m = (i + round * 5) % modes.Length;
                    undo = modes[m].apply();
                    yield return 3; // статистика — за прошлый кадр
                    tris[m] = UnityStats.triangles / 1000;
                    draws[m] = UnityStats.drawCalls;
                    times[m].Add(Measure(cam, m == 1 ? half : big));
                    if (Ground && round == 0 && m < 3 && m != 1)
                        Shot(big, name + " " + modes[m].name);
                    Undo();
                }

                var game = Median(times[0]);
                report.AppendLine($"\n{name} ({at.x:F0},{at.y:F0},{at.z:F0}) yaw {yaw}: ground {ground.Count}, trees {trees.Count}, props {props.Count}, other {other.Count} renderers");
                for (int m = 0; m < modes.Length; m++)
                    report.AppendLine($"  {modes[m].name,-28} {Median(times[m]),6:F2} ms ({times[m].Min():F1}..{times[m].Max():F1})  cost {game - Median(times[m]),6:F2}  tris {tris[m]}k draws {draws[m]}");
            }

            ReportMemory();
            if (Ground)
                yield break;

            // процессор: обычные кадры игры у последнего костра
            rig.ClearShot();
            Time.timeScale = 1f;
            stream.Streamer.Config.BudgetMs = budget;
            yield return 60;
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            var recorders = new List<(string name, string category, ProfilerRecorder rec)>();
            foreach (var h in handles)
            {
                var d = ProfilerRecorderHandle.GetDescription(h);
                if (d.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds)
                    recorders.Add((d.Name, d.Category.Name, new ProfilerRecorder(h, 60, ProfilerRecorderOptions.StartImmediately | ProfilerRecorderOptions.WrapAroundWhenCapacityReached | ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.Default)));
            }

            yield return 90;
            report.AppendLine($"\nCPU markers, average ms per frame over 60 game frames near the last bonfire (editor, nested markers overlap), recorders {recorders.Count}");
            foreach (var r in recorders.Select(r =>
                     {
                         double sum = 0, max = 0;
                         for (int i = 0; i < r.rec.Count; i++)
                         {
                             var v = r.rec.GetSample(i).Value / 1e6;
                             sum += v;
                             max = Math.Max(max, v);
                         }

                         return (r.name, r.category, avg: r.rec.Count > 0 ? sum / r.rec.Count : 0, max);
                     }).Where(r => r.avg > 0.03).OrderByDescending(r => r.avg).Take(90))
                report.AppendLine($"  {r.avg,7:F2} max {r.max,7:F2}  {r.category}: {r.name}");
            foreach (var r in recorders)
                r.rec.Dispose();
            big.Release();
            half.Release();
            Object.Destroy(plain);
        }
    }
}
