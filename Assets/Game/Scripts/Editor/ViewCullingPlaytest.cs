using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Level;
using ColorsAction.States;
using ColorsAction.Unity.Voxel;
using GameCore.Config;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кулинг с высоты: не пропадает ли что-то из кадра, когда игрок стоит высоко. Игрок — на самых высоких и на обычных
    /// местах каждого региона мира, 4 угла камеры, время стоит. Каждый кадр снимается трижды: как в игре; без отсечения
    /// по кадру (<see cref="CurvedWorld.CullNothing"/>); без отсечения и со всем миром, построенным полностью (эталон).
    /// Доля отличающихся пикселей: 1↔2 — виновато отсечение камеры, 2↔3 — кольца стриминга. Звук выключен.
    /// Меню: ColorsAction → Debug → Run View Culling Playtest. Снимки мест с потерями — Temp/ViewCulling/&lt;метка&gt;,
    /// итог — Logs/view_culling_playtest_result.txt.
    /// </summary>
    public static class ViewCullingPlaytest
    {
        private const string Level = "World/World";
        private const string LabelKey = "ColorsAction.ViewCulling.Label";
        private const string MutedKey = "ColorsAction.ViewCulling.WasMuted";
        private const int W = 960, H = 540;
        /// <summary>Отличие канала, с которого пиксель считается другим (мельче — тени и сглаживание).</summary>
        private const int PixelDelta = 8;
        /// <summary>Допустимая доля пикселей в отличающихся пятнах.</summary>
        private const float Allowed = 0.0005f;

        /// <summary>Сохранять снимки всех мест, а не только с потерями.</summary>
        public static bool SaveAll { get; set; }

        /// <summary>Метка прогона, при которой кольца не учитывают вид с высоты (прежнее поведение) — для сравнения.</summary>
        private const string BaseLabel = "base";

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("ViewCullingPlaytest", "view_culling_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run View Culling Playtest")]
        public static void RunMenu() => RunFresh("current");

        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("View culling playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            var saves = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ViewCullingSave"));
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true, SkipMainMenu = true, Level = Level, SaveFolder = saves
            };
            LastReport = "starting";
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
            EditorUtility.audioMasterMute = true;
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
                result.Begin();
                LastReport = "running";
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

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil)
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
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            Restore();
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            File.WriteAllText(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "view_culling_details.txt")), report.ToString());
            LastReport = (failures == 0 ? $"VIEW CULLING PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"VIEW CULLING PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static void Restore()
        {
            CurvedWorld.CullNothing = false;
            ShaderUtil.allowAsyncCompilation = true;
            Time.timeScale = 1f;
        }

        private static Color32[] Grab(Camera cam)
        {
            var rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            var pixels = tex.GetPixels32();
            Object.DestroyImmediate(tex);
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);
            return pixels;
        }

        private static float Differs(Color32[] a, Color32[] b)
        {
            bool Other(int i) => Mathf.Abs(a[i].r - b[i].r) > PixelDelta || Mathf.Abs(a[i].g - b[i].g) > PixelDelta || Mathf.Abs(a[i].b - b[i].b) > PixelDelta;
            var n = 0;
            // отдельные пиксели — рябь травы и сглаживание; пропавший объект отличается пятном
            for (int y = 1; y < H - 1; y++)
            for (int x = 1; x < W - 1; x++)
            {
                var i = y * W + x;
                if (Other(i) && Other(i - 1) && Other(i + 1) && Other(i - W) && Other(i + W))
                    n++;
            }

            return n / (float)a.Length;
        }

        private static void Save(string name, params Color32[][] frames)
        {
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ViewCulling", SessionState.GetString(LabelKey, "current")));
            Directory.CreateDirectory(dir);
            var tex = new Texture2D(W * frames.Length, H, TextureFormat.RGB24, false);
            for (int i = 0; i < frames.Length; i++)
                tex.SetPixels32(W * i, 0, W, H, frames[i]);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        /// <summary>
        /// Места для кадров: в каждом регионе для каждого из 4 углов камеры — площадка 2×2, самая открытая вперёд по взгляду
        /// (край стены или утёса: отсюда виднее всего), и обычное место (медиана высот).
        /// </summary>
        private static List<(string name, Vector3 at, int yaw)> Spots(VoxelLevel level)
        {
            var tops = new Dictionary<(int x, int z), int>();
            foreach (var cell in level.Blocks.Keys)
                if (!tops.TryGetValue((cell.X, cell.Z), out var y) || cell.Y > y)
                    tops[(cell.X, cell.Z)] = cell.Y;
            var spots = new List<(string, Vector3, int)>();
            foreach (var region in level.Objects.Where(o => o.Id.Contains('/')).GroupBy(o => o.Id.Split('/')[0]))
            {
                int x0 = region.Min(o => o.Cell.X), x1 = region.Max(o => o.Cell.X), z0 = region.Min(o => o.Cell.Z), z1 = region.Max(o => o.Cell.Z);
                var flat = tops.Where(t => t.Key.x >= x0 && t.Key.x <= x1 && t.Key.z >= z0 && t.Key.z <= z1
                                           && Enumerable.Range(0, 4).All(i => tops.TryGetValue((t.Key.x + i % 2, t.Key.z + i / 2), out var n) && n == t.Value))
                    .OrderBy(t => t.Value).ThenBy(t => t.Key.x).ThenBy(t => t.Key.z).ToList();
                if (flat.Count == 0)
                    continue;
                for (int yaw = 45; yaw < 360; yaw += 90)
                {
                    // на сколько место выше земли впереди (сектор ±20°, 4–60 м)
                    float Open(KeyValuePair<(int x, int z), int> t)
                    {
                        var sum = 0f;
                        for (int d = -20; d <= 20; d += 10)
                        for (int r = 4; r <= 60; r += 7)
                        {
                            var a = (yaw + d) * Mathf.Deg2Rad;
                            sum += t.Value - (tops.TryGetValue((t.Key.x + Mathf.RoundToInt(r * Mathf.Sin(a)), t.Key.z + Mathf.RoundToInt(r * Mathf.Cos(a))), out var y) ? y : 0);
                        }

                        return sum;
                    }

                    foreach (var (kind, t) in new[] { ("edge", flat.OrderBy(Open).Last()), ("mid", flat[flat.Count / 2]) })
                        spots.Add(($"{region.Key}_{kind}_y{t.Value + 1}_{yaw}", new Vector3(t.Key.x + 1f, t.Value + 1f, t.Key.z + 1f), yaw));
                }
            }

            return spots;
        }

        private static IEnumerator Sequence()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            PlayerController player = null;
            GameBootstrap bootstrap = null;
            VoxelLevelView view = null;
            while (watch.Elapsed.TotalSeconds < 120 &&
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
            Check(player != null && stream != null && rig != null && cam != null, $"world built in {watch.Elapsed.TotalSeconds:F1}s", "built");
            if (player == null || stream == null || rig == null || cam == null)
                yield break;
            yield return 30;
            if (bootstrap.Resolver.TryResolve<ColorsAction.WorldTime.WorldClock>(out var clock))
                clock.SetHour(11f);
            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();
            yield return 60;
            ShaderUtil.allowAsyncCompilation = false;
            Time.timeScale = 0f;
            // солнце между проходами успевает сдвинуться: без теней кадры отличаются только пропавшими объектами
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
                if (light.type == LightType.Directional)
                    light.shadows = LightShadows.None;

            var config = Configs(bootstrap);
            // места далеко друг от друга, а время стоит: грузим быстрее, чем в игре
            stream.Streamer.Config.BudgetMs = 60f;
            if (SessionState.GetString(LabelKey, "") == BaseLabel)
                stream.Streamer.Config.ViewRadius = 0f;
            var spots = Spots(view.Level);
            var game = new Dictionary<string, Color32[]>();
            var wide = new Dictionary<string, Color32[]>();
            var chunks = new Dictionary<string, string>();
            foreach (var pass in new[] { "game", "whole" })
            {
                if (pass == "whole")
                {
                    stream.Streamer.Config.FullRadius = 2000f;
                    stream.Streamer.Config.MiddleRadius = 2100f;
                    stream.Prime(player.transform.position);
                }

                foreach (var (key, at, yaw) in spots)
                {
                    clock?.SetHour(11f);
                    player.Teleport(at, 0f);
                    // первые кадры ставят камеру и точку стримера, затем кольца догружаются
                    for (int f = 0; f < 3 || (f < 600 && !stream.Idle); f++)
                    {
                        rig.SetShot(yaw, config.Pitch, config.Distance, at + Vector3.up * 0.5f, centerWorld: true);
                        yield return 1;
                    }

                    if (pass == "game")
                    {
                        game[key] = Grab(cam);
                        var full = stream.Streamer.BuiltChunks.Values.Count(r => r == ChunkRing.Full);
                        chunks[key] = $"chunks {stream.Streamer.BuiltChunks.Count} (full {full}), draws {UnityStats.drawCalls}, tris {UnityStats.triangles / 1000}k, mesh memory {UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver() >> 20} MB";
                        CurvedWorld.CullNothing = true;
                        wide[key] = Grab(cam);
                        CurvedWorld.CullNothing = false;
                        continue;
                    }

                    CurvedWorld.CullNothing = true;
                    var whole = Grab(cam);
                    CurvedWorld.CullNothing = false;
                    var byCamera = Differs(game[key], wide[key]);
                    var byStream = Differs(wide[key], whole);
                    var ok = byCamera <= Allowed && byStream <= Allowed;
                    Check(ok, $"{key}: camera culling {byCamera * 100f:F2}%, streaming {byStream * 100f:F2}%, {chunks[key]}", $"<= {Allowed * 100f:F2}%");
                    if (!ok || SaveAll)
                        Save(key, game[key], whole);
                }
            }

            rig.ClearShot();
            Restore();
        }

        private static ColorsAction.Configs.CameraConfig Configs(GameBootstrap bootstrap) =>
            bootstrap.Resolver.Resolve<ConfigService>().Load<ColorsAction.Configs.CameraConfig>(ColorsAction.Configs.ConfigKeys.Camera);
    }
}
