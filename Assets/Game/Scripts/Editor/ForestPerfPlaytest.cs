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
using GameCore.Config;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Сколько стоит отрисовка леса. Игрок — на высоких местах, откуда в кадре больше всего деревьев (настоящий мир), или на
    /// башне тестового мира (<c>World/ForestStress</c>, Tools/Level/make_forest_stress.py). В каждом месте один и тот же
    /// кадр камеры рисуется <see cref="Renders"/> раз подряд в текстуру <see cref="W"/>×<see cref="H"/> и ждётся видеокарта:
    /// время на кадр — без vsync и окон редактора. Режимы: как в игре, деревья без LOD, без теней деревьев, без деревьев.
    /// Меню: ColorsAction → Debug → Run Forest Perf (World | Stress). Итог — Logs/forest_perf_&lt;мир&gt;.txt, кадры — Temp/ForestPerf.
    /// </summary>
    public static class ForestPerfPlaytest
    {
        private const int W = 2560, H = 1440, Renders = 12, Rounds = 7;
        private const string LevelKey = "ColorsAction.ForestPerf.Level";
        private const string MutedKey = "ColorsAction.ForestPerf.WasMuted";
        private static readonly string[] TreeTypes = { "tree", "pine", "dead_tree", "twisted_tree" };
        private static readonly string[] TreeMaterials = { "Nature_Bark_", "Nature_Leaves_Tree", "Nature_Leaves_Pine", "Nature_Leaves_Twisted" };

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();

        private static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        private static string Level => SessionState.GetString(LevelKey, WorldManifest.Key);
        private static string ResultPath => Path.Combine(Root, "Logs", "forest_perf_" + Path.GetFileName(Level) + ".txt");

        [MenuItem("ColorsAction/Debug/Run Forest Perf (World)")]
        public static void RunWorld() => Run(WorldManifest.Key);

        [MenuItem("ColorsAction/Debug/Run Forest Perf (Stress)")]
        public static void RunStress() => Run("World/ForestStress");

        private static void Run(string level)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Forest perf: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LevelKey, level);
            var saves = Path.Combine(Root, "Temp", "ForestPerfSave");
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            LaunchOptionsStore.NextRunOverride = new LaunchOptions { Enabled = true, SkipMainMenu = true, Level = level, SaveFolder = saves };
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
            EditorUtility.audioMasterMute = true;
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath)!);
            File.WriteAllText(ResultPath, $"RUNNING — ForestPerf {level}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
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
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            }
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
            if (routine != null)
                File.WriteAllText(ResultPath, $"{verdict} — ForestPerf {Level}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{report}");
            routine = null;
            ShaderUtil.allowAsyncCompilation = true;
            Time.timeScale = 1f;
            if (EditorApplication.isPlaying)
                EditorApplication.ExitPlaymode();
        }

        /// <summary>Кадр камеры в мс: процессор (отдать команды) и целиком (дождаться видеокарту).</summary>
        private static (double cpu, double all) Measure(Camera cam, RenderTexture rt)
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
            var cpu = watch.Elapsed.TotalMilliseconds / Renders;
            Wait();
            var all = watch.Elapsed.TotalMilliseconds / Renders;
            cam.targetTexture = previous;
            Object.DestroyImmediate(pixel);
            return (cpu, all);
        }

        private static void Shot(RenderTexture rt, string name)
        {
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = active;
            var dir = Path.Combine(Root, "Temp", "ForestPerf");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".jpg"), tex.EncodeToJPG(88));
            Object.DestroyImmediate(tex);
        }

        /// <summary>Высокие площадки, с которых в секторе камеры больше всего деревьев; не ближе 25 м друг к другу.</summary>
        private static List<(Vector3 at, int yaw, int trees)> Spots(VoxelLevel level, float reach, int count)
        {
            var trees = level.Props.Where(p => TreeTypes.Contains(p.Type)).Select(p => p.Cell).ToList();
            var tops = new Dictionary<(int x, int z), int>();
            foreach (var cell in level.Blocks.Keys)
                if (!tops.TryGetValue((cell.X, cell.Z), out var y) || cell.Y > y)
                    tops[(cell.X, cell.Z)] = cell.Y;
            var all = new List<(Vector3 at, int yaw, int trees)>();
            foreach (var t in tops.Where(t => t.Key.x % 4 == 0 && t.Key.z % 4 == 0 && t.Value >= 12))
            {
                if (!Enumerable.Range(0, 4).All(i => tops.TryGetValue((t.Key.x + i % 2, t.Key.z + i / 2), out var n) && n == t.Value))
                    continue;
                for (int yaw = 45; yaw < 360; yaw += 90)
                {
                    var forward = new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad));
                    // у края: впереди обрыв, стены не закрывают лес
                    if (Level == WorldManifest.Key && !Enumerable.Range(1, 4).All(i =>
                            !tops.TryGetValue((t.Key.x + Mathf.RoundToInt(forward.x * i * 5f), t.Key.z + Mathf.RoundToInt(forward.y * i * 5f)), out var y) || y < t.Value - 4))
                        continue;
                    var seen = 0;
                    foreach (var c in trees)
                    {
                        var d = new Vector2(c.X - t.Key.x, c.Z - t.Key.z);
                        if (c.Y < t.Value && d.sqrMagnitude < reach * reach && Vector2.Dot(d.normalized, forward) > 0.92f)
                            seen++;
                    }

                    all.Add((new Vector3(t.Key.x + 1f, t.Value + 1f, t.Key.z + 1f), yaw, seen));
                }
            }

            var best = new List<(Vector3 at, int yaw, int trees)>();
            foreach (var s in all.OrderByDescending(s => s.trees))
            {
                if (best.All(b => (b.at - s.at).magnitude > 25f || (Level != WorldManifest.Key && b.yaw != s.yaw)))
                    best.Add(s);
                if (best.Count == count)
                    break;
            }

            return best;
        }

        private static IEnumerator Sequence()
        {
            var watch = Stopwatch.StartNew();
            PlayerController player = null;
            GameBootstrap bootstrap = null;
            VoxelLevelView view = null;
            while (watch.Elapsed.TotalSeconds < 90 &&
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
            Time.timeScale = 0f;
            var config = bootstrap.Resolver.Resolve<ConfigService>().Load<ColorsAction.Configs.CameraConfig>(ColorsAction.Configs.ConfigKeys.Camera);
            stream.Streamer.Config.BudgetMs = 60f;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            report.AppendLine($"  {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}, {W}x{H}, trees in the world " +
                              $"{view.Level.Props.Count(p => TreeTypes.Contains(p.Type))}, median of {Rounds} x {Renders} renders, ms per camera render (cpu / whole)");
            var number = 0;
            foreach (var (at, yaw, count) in Spots(view.Level, stream.Streamer.Config.ViewRadius, 4))
            {
                number++;
                player.Teleport(at, 0f);
                for (int f = 0; f < 5 || (f < 600 && !stream.Idle); f++)
                {
                    rig.SetShot(yaw, config.Pitch, config.Distance, at + Vector3.up * 0.5f, centerWorld: true);
                    yield return 1;
                }

                var trees = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude)
                    .Where(r => r.enabled && r.sharedMaterial != null && TreeMaterials.Any(m => r.sharedMaterial.name.StartsWith(m))).ToList();
                var shadows = trees.ToDictionary(r => r, r => r.shadowCastingMode);
                // режимы по кругу, а не подряд: частота видеокарты плывёт и иначе попала бы в разницу
                var modes = new[] { "game", "trees without LOD", "no tree shadows", "no trees" };
                var times = modes.Select(_ => new List<double>()).ToArray();
                var cpus = modes.Select(_ => new List<double>()).ToArray();
                var tris = new int[modes.Length];
                var draws = new int[modes.Length];
                var lods = Object.FindObjectsByType<MeshLodByDistance>(FindObjectsInactive.Exclude);
                var levels = trees.ToDictionary(r => r, r => r.forceMeshLod);
                for (int round = 0; round < Rounds; round++)
                for (int i = 0; i < modes.Length; i++)
                {
                    var m = (i + round) % modes.Length;
                    foreach (var l in lods)
                        l.enabled = false;
                    foreach (var r in trees)
                    {
                        r.shadowCastingMode = m < 2 ? shadows[r] : ShadowCastingMode.Off;
                        r.forceMeshLod = m == 1 ? (short)0 : levels[r];
                        r.enabled = m < 3;
                    }

                    yield return 3;
                    tris[m] = UnityStats.triangles / 1000;
                    draws[m] = UnityStats.drawCalls;
                    var (cpu, all) = Measure(cam, rt);
                    times[m].Add(all);
                    cpus[m].Add(cpu);
                    if (round == 0 && m < 2)
                        Shot(rt, $"{Path.GetFileName(Level)}_{number}{(m == 1 ? "_full" : "")}");
                }

                foreach (var l in lods)
                    l.enabled = true;
                double Median(List<double> v) => v.OrderBy(x => x).ElementAt(v.Count / 2);
                var line = $"  spot {number} ({at.x:F0},{at.y:F0},{at.z:F0}) yaw {yaw}, trees ahead {count}, tree meshes {trees.Count} " +
                           $"(LOD 0/1/2: {levels.Values.Count(l => l == 0)}/{levels.Values.Count(l => l == 1)}/{levels.Values.Count(l => l == 2)}):";
                for (int m = 0; m < modes.Length; m++)
                    line += $"\n    {modes[m],-18} {Median(cpus[m]):F2} / {Median(times[m]):F2} ms ({times[m].Min():F1}..{times[m].Max():F1}), tris {tris[m]}k, draws {draws[m]}";

                foreach (var r in trees)
                {
                    r.enabled = true;
                    r.shadowCastingMode = shadows[r];
                    r.forceMeshLod = levels[r];
                }

                report.AppendLine(line);
            }

            rig.ClearShot();
            rt.Release();
        }
    }
}
