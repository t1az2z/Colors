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
    /// Отладка мира (<see cref="WorldDebugView"/>): имя локации вверху экрана, имена костров, карта на M. Игрок
    /// переносится к нескольким кострам: надпись локации — имя региона костра, над костром — его имя из
    /// Configs/World/Names.json; карта открывается и показывает координаты игрока. Кадры с интерфейсом — в
    /// Logs/world_debug_shots. Звук выключен. Меню: ColorsAction → Debug → Run World Debug. Итог — <c>Logs/world_debug_result.txt</c>.
    /// </summary>
    public static class WorldDebugPlaytest
    {
        private const string Level = "World/World";
        private const string ResultFile = "world_debug_result.txt";
        private static readonly string[] Visit = { "hub/bonfire_1", "river/bonfire_1", "cemetery/bonfire_2", "newcastle/bonfire_2" };

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static bool wasMuted;
        private static int failures;
        private static readonly StringBuilder report = new StringBuilder();

        private static string LogsDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
        private static string ResultPath => Path.Combine(LogsDir, ResultFile);
        private static string ShotDir => Path.Combine(LogsDir, "world_debug_shots");

        [MenuItem("ColorsAction/Debug/Run World Debug")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("World debug: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "WorldDebugSave"))
            };
            var save = LaunchOptionsStore.NextRunOverride.SaveFolder;
            if (Directory.Exists(save))
                Directory.Delete(save, true);
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            Directory.CreateDirectory(LogsDir);
            File.WriteAllText(ResultPath, "RUNNING — WorldDebug, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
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
                    File.WriteAllText(ResultPath, "ABORTED — WorldDebug\n" + report);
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
            File.WriteAllText(ResultPath, $"DONE {verdict} — WorldDebug, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + report);
            Debug.Log($"WORLD DEBUG {verdict}\n" + report + $"result file: {ResultPath}");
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

        /// <summary>Кадр окна Game вместе с экранным интерфейсом (пишется в конце кадра — после него ждать пару кадров).</summary>
        private static void Shot(string name)
        {
            Directory.CreateDirectory(ShotDir);
            ScreenCapture.CaptureScreenshot(Path.Combine(ShotDir, name.Replace('/', '_') + ".png"));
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
            Check(player != null && voxelView?.Level != null && bootstrap != null, $"world built in {watch.Elapsed.TotalSeconds:F1}s");
            if (player == null || voxelView?.Level == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 60;

            var view = Object.FindAnyObjectByType<WorldDebugView>();
            Check(view != null, "WorldDebugView created for the world");
            if (view == null)
                yield break;
            var names = bootstrap.Resolver.Resolve<GameCore.Config.ConfigService>().Load<WorldNames>(WorldNames.Key);
            Check(view.LocationText == names.Region("tutor"), $"start location label: «{view.LocationText}» (want «{names.Region("tutor")}»)");
            Shot("00_start");
            yield return 3;

            var level = voxelView.Level;
            var stream = WorldStreamView.Current;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            foreach (var id in Visit)
            {
                var b = level.FindObject(id);
                if (b == null)
                {
                    Check(false, $"{id} exists");
                    continue;
                }

                var at = new Vector3(b.Cell.X + 0.5f + 3f, b.Cell.Y + 0.05f, b.Cell.Z + 0.5f - 2f);
                var t0 = Time.realtimeSinceStartup;
                while (stream != null && !stream.Streamer.Ready(at.x, at.z, 24f, ChunkRing.Full) && Time.realtimeSinceStartup - t0 < 15f)
                {
                    if (session?.Vitals != null && !session.Vitals.Health.IsDead)
                        session.Vitals.Health.Restore();
                    player.Teleport(at, 0f);
                    yield return 2;
                }

                player.Teleport(at, 0f);
                yield return 40;
                var region = WorldIds.Region(id);
                Check(view.LocationText == names.Region(region), $"{id}: location «{view.LocationText}» (want «{names.Region(region)}»)");
                Check(view.BonfireLabel(id) == names.Bonfire(id), $"{id}: bonfire label «{view.BonfireLabel(id)}» (want «{names.Bonfire(id)}»)");
                Shot(id);
                yield return 3;
            }

            view.SetMapOpen(true);
            yield return 10;
            var p = player.transform.position;
            Check(WorldDebugView.MapOpen && view.MapInfo != null && view.MapInfo.Contains($"x {p.x:F1}"), $"map open, info: {view.MapInfo?.Replace("\n", " | ")}");
            Shot("map");
            yield return 3;
            if (view.MapTexture != null)
                File.WriteAllBytes(Path.Combine(ShotDir, "map_texture.png"), view.MapTexture.EncodeToPNG());
            view.SetMapOpen(false);
            Check(!WorldDebugView.MapOpen, "map closes");

            // Вкладка «Карта» в экране инвентаря (геймпад: Select → RB).
            var events = bootstrap.Resolver.Resolve<GameCore.Events.IEventBus>();
            events.Publish(new InventoryToggleRequested());
            yield return 20;
            var inventory = Object.FindAnyObjectByType<InventoryView>();
            Check(inventory != null, "inventory opens");
            if (inventory != null)
            {
                inventory.SetMapTab(true);
                yield return 10;
                Check(inventory.MapTab && WorldDebugView.MapOpen && view.MapInfo.Contains("LB/RB"), "inventory map tab shows the map");
                Shot("inventory_map_tab");
                yield return 3;
                inventory.SetMapTab(false);
                yield return 5;
                Check(!WorldDebugView.MapOpen, "back to the inventory tab hides the map");
                Shot("inventory_tab");
                yield return 3;
                inventory.SetMapTab(true);
                yield return 5;
                events.Publish(new InventoryToggleRequested());
                yield return 20;
                Check(Object.FindAnyObjectByType<InventoryView>() == null && !WorldDebugView.MapOpen, "closing the inventory closes the map tab");
            }
            report.AppendLine($"  shots: {ShotDir}");
        }
    }
}
