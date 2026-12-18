using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Рывки подгрузки мира (<c>World/World</c>): игрок без бюджета ставится у первого костра маршрута, потом едет по
    /// маршруту от костра к костру со скоростью бега ×<see cref="SpeedFactor"/> (перенос каждый кадр, высота — по полу);
    /// стример строит куски «по ходу» в пределах бюджета. Замер: худший кадр постройки, кадры дольше <see cref="SlowMs"/>,
    /// постройки без бюджета (не успел), 8 худших шагов слоёв (<see cref="WorldStreamView.SlowSteps"/>) и худшие
    /// шаги внутри слоёв (<see cref="StreamProbe"/>). Звук выключен, сохранение — во временной папке.
    /// Меню: ColorsAction → Debug → Run Stream Hitches. Итог — <c>Logs/stream_hitch_result.txt</c>.
    /// PASS — худший кадр постройки не дольше <see cref="LimitMs"/> и ни одной постройки без бюджета в пути.
    /// </summary>
    public static class StreamHitchPlaytest
    {
        private const string Level = "World/World";
        private const string ResultFile = "stream_hitch_result.txt";
        private const float SpeedFactor = 1.5f;
        private const float SlowMs = 6f;
        private const float LimitMs = 10f;
        private const float MaxSeconds = 150f;

        /// <summary>Маршрут: костры по порядку прохождения (первый — старт без бюджета).</summary>
        private static readonly string[] Route =
        {
            "tutor/bonfire_1", "hub/bonfire_1", "river/bonfire_1", "oldcastle/bonfire_1", "belltower/bonfire_1",
            "newcastle/bonfire_1", "newcastle/bonfire_2", "belltower/bonfire_2", "cemetery/bonfire_2", "cemetery/bonfire_1",
            "colliseum/bonfire_1", "church/bonfire_1"
        };

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static bool wasMuted;
        private static int failures;
        private static readonly StringBuilder report = new StringBuilder();

        private static string LogsDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        private static string ResultPath => Path.Combine(LogsDir, ResultFile);

        [MenuItem("ColorsAction/Debug/Run Stream Hitches")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Stream hitches: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "StreamHitchSave"))
            };
            var save = LaunchOptionsStore.NextRunOverride.SaveFolder;
            if (Directory.Exists(save))
                Directory.Delete(save, true);
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            Directory.CreateDirectory(LogsDir);
            File.WriteAllText(ResultPath, "RUNNING — StreamHitches, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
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
                failures = 0;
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
                EditorUtility.audioMasterMute = wasMuted;
                StreamProbe.Enabled = false;
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                    File.WriteAllText(ResultPath, "ABORTED — StreamHitches\n" + report);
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
            catch (Exception e)
            {
                Debug.LogException(e);
                report.AppendLine("EXCEPTION: " + e);
                failures++;
                more = false;
            }

            if (more && routine.Current is int frames)
                waitUntil = Time.frameCount + frames;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            var verdict = failures == 0 ? "PASS" : $"FAIL ({failures})";
            File.WriteAllText(ResultPath, $"DONE {verdict} — StreamHitches, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + report);
            Debug.Log($"STREAM HITCHES {verdict}\n" + report + $"result file: {ResultPath}");
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what)
        {
            if (!ok)
                failures++;
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static IEnumerator Sequence()
        {
            var watch = Stopwatch.StartNew();
            PlayerController player = null;
            VoxelLevelView voxelView = null;
            while (watch.Elapsed.TotalSeconds < 120 &&
                   ((player = Object.FindAnyObjectByType<PlayerController>()) == null ||
                    (voxelView = Object.FindAnyObjectByType<VoxelLevelView>()) == null || voxelView.Level == null))
                yield return 5;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var stream = WorldStreamView.Current;
            Check(player != null && voxelView?.Level != null && bootstrap != null && stream != null,
                $"world built in {watch.Elapsed.TotalSeconds:F1}s (streaming {stream != null})");
            if (player == null || voxelView?.Level == null || bootstrap == null || stream == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 60;

            var level = voxelView.Level;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var points = new List<Vector3>();
            foreach (var id in Route)
            {
                var b = level.FindObject(id);
                if (b == null)
                {
                    report.AppendLine($"  (no {id} — skipped)");
                    continue;
                }

                points.Add(new Vector3(b.Cell.X + 2.5f, b.Cell.Y + 0.05f, b.Cell.Z + 0.5f));
            }

            // старт маршрута: перенос, постройка без бюджета, дождаться тишины
            player.Teleport(points[0], 0f);
            var t0 = Time.realtimeSinceStartup;
            while (!stream.Idle && Time.realtimeSinceStartup - t0 < 20f)
            {
                player.Teleport(points[0], 0f);
                yield return 2;
            }

            var primes0 = stream.Primes;
            var jobs0 = stream.JobsDone;
            stream.SlowSteps.Clear();
            StreamProbe.Reset();
            StreamProbe.Enabled = true;
            var speed = 6.2f * SpeedFactor;
            var worst = 0f;
            var worstFrame = 0f;
            var slowFrames = 0;
            var frames = 0;
            var buildFrames = new List<float>();
            var start = Time.realtimeSinceStartup;
            var travelled = 0f;
            var y = points[0].y;
            for (int leg = 1; leg < points.Count && Time.realtimeSinceStartup - start < MaxSeconds; leg++)
            {
                var from = points[leg - 1];
                var to = points[leg];
                var flat = new Vector3(to.x - from.x, 0f, to.z - from.z);
                var length = flat.magnitude;
                var dir = length > 0.01f ? flat / length : Vector3.forward;
                var yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                var along = 0f;
                while (along < length && Time.realtimeSinceStartup - start < MaxSeconds)
                {
                    // шаг по реальному времени кадра (в редакторе кадр плавает), не больше 0.1 с
                    along += speed * Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                    var p = from + dir * Mathf.Min(along, length);
                    if (Physics.Raycast(new Vector3(p.x, 200f, p.z), Vector3.down, out var hit, 400f, ~0, QueryTriggerInteraction.Ignore) &&
                        !hit.collider.transform.IsChildOf(player.transform))
                        y = hit.point.y;
                    player.Teleport(new Vector3(p.x, y + 0.05f, p.z), yaw);
                    if (session?.Vitals != null && !session.Vitals.Health.IsDead)
                        session.Vitals.Health.Restore();
                    yield return 1;
                    frames++;
                    var ms = stream.LastFrameMs;
                    buildFrames.Add(ms);
                    worst = Mathf.Max(worst, ms);
                    worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime * 1000f);
                    if (ms > SlowMs)
                        slowFrames++;
                }

                travelled += Mathf.Min(along, length);
            }

            StreamProbe.Enabled = false;
            buildFrames.Sort();
            float Pct(float q) => buildFrames.Count == 0 ? 0f : buildFrames[Mathf.Clamp((int)(buildFrames.Count * q), 0, buildFrames.Count - 1)];
            var primes = stream.Primes - primes0;
            report.AppendLine($"  route {travelled:F0} m in {Time.realtimeSinceStartup - start:F1}s at {speed:F1} m/s, {frames} frames, " +
                              $"jobs {stream.JobsDone - jobs0}, built now {stream.Streamer.BuiltChunks.Count}");
            report.AppendLine($"  build ms per frame: p50 {Pct(0.5f):F2}, p95 {Pct(0.95f):F2}, p99 {Pct(0.99f):F2}, max {worst:F1}; " +
                              $"frames over {SlowMs} ms: {slowFrames}; worst whole frame {worstFrame:F0} ms (editor)");
            for (int i = stream.SlowSteps.Count - 1; i >= 0; i--)
                report.AppendLine($"    slow step {stream.SlowSteps.Keys[i]:F1} ms: {stream.SlowSteps.Values[i]}");
            foreach (var line in StreamProbe.Report())
                report.AppendLine("    " + line);
            Check(primes == 0, $"no unbudgeted builds on the way ({primes})");
            Check(worst <= LimitMs, $"worst build frame {worst:F1} ms ≤ {LimitMs} ms (budget {stream.Streamer.Config.BudgetMs} ms)");
        }
    }
}
