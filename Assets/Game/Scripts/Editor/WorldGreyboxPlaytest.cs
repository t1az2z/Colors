using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    /// Грейбокс мира (Configs/World/World.json, регионы VoxelLevels/World_*): игра грузит <c>World/World</c>. Проверяется:
    /// мир собран, игрок стоит в Tutor; игрок по очереди переносится ко всем кострам — вокруг строятся куски, под ногами
    /// земля, через полсекунды он на месте (не провалился), кадр стрима в бюджете. Кадры камеры у нескольких костров —
    /// в Logs/world_greybox_shots. Звук выключен, сохранение — во временной папке.
    /// Меню: ColorsAction → Debug → Run World Greybox. Итог — <c>Logs/world_greybox_result.txt</c>.
    /// </summary>
    public static class WorldGreyboxPlaytest
    {
        private const string Level = "World/World";
        private const string ResultFile = "world_greybox_result.txt";
        private static readonly string[] ShotsAt = { "tutor/bonfire_1", "hub/bonfire_1", "river/bonfire_1", "oldcastle/bonfire_1", "belltower/bonfire_2", "newcastle/bonfire_2" };

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static bool wasMuted;
        private static int failures;
        private static readonly StringBuilder report = new StringBuilder();

        private static string LogsDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        private static string ResultPath => Path.Combine(LogsDir, ResultFile);
        private static string ShotDir => Path.Combine(LogsDir, "world_greybox_shots");

        [MenuItem("ColorsAction/Debug/Run World Greybox")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("World greybox: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "WorldGreyboxSave"))
            };
            var save = LaunchOptionsStore.NextRunOverride.SaveFolder;
            if (Directory.Exists(save))
                Directory.Delete(save, true);
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            Directory.CreateDirectory(LogsDir);
            File.WriteAllText(ResultPath, "RUNNING — WorldGreybox, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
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
                routine = Flatten(Sequence());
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
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                    File.WriteAllText(ResultPath, "ABORTED — WorldGreybox\n" + report);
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
            File.WriteAllText(ResultPath, $"DONE {verdict} — WorldGreybox, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + report);
            Debug.Log($"WORLD GREYBOX {verdict}\n" + report + $"result file: {ResultPath}");
            EditorApplication.ExitPlaymode();
        }

        private static IEnumerator Flatten(IEnumerator root)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var top = stack.Peek();
                if (!top.MoveNext())
                {
                    stack.Pop();
                    continue;
                }

                if (top.Current is IEnumerator nested)
                    stack.Push(nested);
                else
                    yield return top.Current;
            }
        }

        private static void Check(bool ok, string what)
        {
            if (!ok)
                failures++;
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        /// <summary>Верх ближайшего коллайдера под точкой (не игрок, не триггер); null — пусто.</summary>
        private static float? Ground(PlayerController player, float x, float z, float from)
        {
            float? best = null;
            foreach (var h in Physics.RaycastAll(new Vector3(x, from, z), Vector3.down, from + 20f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform.IsChildOf(player.transform))
                    continue;
                if (best == null || h.point.y > best.Value)
                    best = h.point.y;
            }

            return best;
        }

        /// <summary>Кадр игровой камеры в PNG (рендер в свою текстуру: ScreenCapture не пишет без фокуса).</summary>
        private static void Shot(string name)
        {
            Directory.CreateDirectory(ShotDir);
            var camera = Camera.main;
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
            File.WriteAllBytes(Path.Combine(ShotDir, name.Replace('/', '_') + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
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
            Check(player != null && voxelView?.Level != null && bootstrap != null,
                $"world built in {watch.Elapsed.TotalSeconds:F1}s (player {player != null}, level {voxelView?.Level?.BlockCount} blocks)");
            if (player == null || voxelView?.Level == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 60;

            var level = voxelView.Level;
            var stream = WorldStreamView.Current;
            report.AppendLine($"  blocks {level.BlockCount}, objects {level.Objects.Count}, points {level.Points.Count}, " +
                              $"streaming {(stream != null ? "on" : "off")}, {Time.realtimeSinceStartup:F1}s since start");
            Check(level.FindObject("tutor/bonfire_1") != null && level.FindObject("cemetery/keydoor_1") != null, "region ids are prefixed (tutor/bonfire_1, cemetery/keydoor_1)");
            var p0 = player.transform.position;
            Check(p0.x < -200f && p0.x > -260f && p0.z > -50f && p0.z < -20f, $"player starts in the Tutor cave ({p0})");
            Check(player.Grounded, "player stands on the ground at the start");
            Shot("00_start");

            var session = bootstrap.Resolver.Resolve<GameSession>();
            var bonfires = new List<LevelObject>();
            foreach (var o in level.Objects)
                if (o.Kind == LevelObjectKind.Bonfire)
                    bonfires.Add(o);
            Check(bonfires.Count == 12, $"12 bonfires in the world ({bonfires.Count})");
            var maxFrame = 0f;
            var index = 0;
            foreach (var b in bonfires)
            {
                index++;
                // рядом с костром, на клетку в сторону, чтобы не стоять в нём
                // пол клетки рядом с костром (может быть на ступень ниже/выше самого костра)
                var floor = VoxelPlayLayout.TryStandNear(level, b.Cell.X + 2, b.Cell.Z, b.Cell.Y, 1.01f, out var near) ? near : b.Cell.Y;
                var at = new Vector3(b.Cell.X + 0.5f + 2f, floor + 0.05f, b.Cell.Z + 0.5f);
                player.Teleport(at, 0f);
                var t0 = Time.realtimeSinceStartup;
                var ready = stream == null;
                while (!ready && Time.realtimeSinceStartup - t0 < 15f)
                {
                    ready = stream.Streamer.Ready(at.x, at.z, 24f, ChunkRing.Full);
                    if (stream != null)
                        maxFrame = Mathf.Max(maxFrame, stream.LastFrameMs);
                    if (session?.Vitals != null && !session.Vitals.Health.IsDead)
                        session.Vitals.Health.Restore();
                    player.Teleport(at, 0f);
                    yield return 2;
                }

                var ground = Ground(player, at.x, at.z, at.y + 3f);
                yield return 30;
                var p = player.transform.position;
                var stays = Mathf.Abs(p.y - at.y) < 0.6f && Vector2.Distance(new Vector2(p.x, p.z), new Vector2(at.x, at.z)) < 1.5f;
                Check(ready && ground.HasValue && Mathf.Abs(ground.Value - floor) < 0.6f && stays,
                    $"{b.Id}: chunks ready {ready} in {Time.realtimeSinceStartup - t0:F1}s, ground {(ground.HasValue ? ground.Value.ToString("F2") : "none")} " +
                    $"(floor {floor}), player at {p.x:F1},{p.y:F2},{p.z:F1}");
                if (Array.IndexOf(ShotsAt, b.Id) >= 0)
                {
                    yield return 20;
                    Shot($"{index:00}_{b.Id}");
                }
            }

            if (stream != null)
                report.AppendLine($"  streaming: max step {maxFrame:F1} ms (budget {stream.Streamer.Config.BudgetMs} ms), whole run max {stream.MaxFrameMs:F1} ms, " +
                                  $"built {stream.Streamer.BuiltChunks.Count} chunks, mesh pieces {voxelView.MeshChunkCount}");
            report.AppendLine($"  shots: {ShotDir}");
        }
    }
}
