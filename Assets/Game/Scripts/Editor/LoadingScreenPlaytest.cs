using System.Collections;
using System.IO;
using ColorsAction.Settings;
using ColorsAction.States;
using ColorsAction.Unity.Voxel;
using GameCore.Fsm;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Экран загрузки (<see cref="LoadingScreen"/>): мир строится под ним по кадрам, игра ждёт в BootState, картинки
    /// сменяются, полоска доходит до конца, экран уходит, дальше — игра (мир из 9 копий среза) или главное меню (срез).
    /// Меню: ColorsAction → Debug → Run Loading Screen Playtest (world / slice menu). Итог — Logs/loading_screen_result.txt,
    /// кадр экрана — Temp/LoadingScreen_&lt;время&gt;.png.
    /// </summary>
    public static class LoadingScreenPlaytest
    {
        private static IEnumerator routine;
        private static float waitUntilReal;
        private static int lastFrame;
        private static bool wasMuted;
        private static bool menu;
        private static string level;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("LoadingScreen", "loading_screen_result.txt");

        [MenuItem("ColorsAction/Debug/Run Loading Screen Playtest (world)")]
        public static void RunWorld() => Run("World/SliceCopies", false);

        [MenuItem("ColorsAction/Debug/Run Loading Screen Playtest (slice menu)")]
        public static void RunSliceMenu() => Run("VoxelLevels/VerticalSlice3", true);

        private static void Run(string levelKey, bool withMenu)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Loading screen playtest: Play Mode is already running — stop it first");
                return;
            }

            level = levelKey;
            menu = withMenu;
            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = !withMenu,
                Level = levelKey,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "LoadingScreenSave"))
            };
            LaunchOptionsStore.ForceLoadingScreen = true;
            wasMuted = EditorUtility.audioMasterMute;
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
                result.Begin();
                routine = Sequence();
                waitUntilReal = 0f;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                LaunchOptionsStore.ForceLoadingScreen = false;
                EditorUtility.audioMasterMute = wasMuted;
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                    result.Abort("play mode exited before the playtest finished");
                EditorApplication.update -= Tick;
                routine = null;
                return;
            }

            // время реальное: под экраном загрузки игровое стоит
            if (Time.frameCount == lastFrame || Time.realtimeSinceStartup < waitUntilReal)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                result.Add(false, "exception: " + e.Message, null);
                more = false;
            }

            if (more)
            {
                if (routine.Current is float seconds)
                    waitUntilReal = Time.realtimeSinceStartup + seconds;
                return;
            }

            EditorApplication.update -= Tick;
            routine = null;
            result.Finish();
            Debug.Log("Loading screen playtest: " + (result.Failures == 0 ? "PASS" : "FAIL"));
            EditorApplication.ExitPlaymode();
        }

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            result.Add(bootstrap != null, "scene has a bootstrap", null);
            if (bootstrap == null)
                yield break;
            var fsm = bootstrap.Resolver.Resolve<StateMachine>();
            var loading = bootstrap.Resolver.Resolve<LevelLoading>();
            result.Add(LoadingScreen.Visible, $"loading screen is shown on start ({level})", null);
            result.Add(loading.Active, "level loading is in progress at start", null);

            var heldInBoot = true;
            var shot = false;
            var start = Time.realtimeSinceStartup;
            var progressSeen = 0f;
            while (loading.Active && Time.realtimeSinceStartup - start < 60f)
            {
                heldInBoot &= fsm.Current is BootState;
                progressSeen = Mathf.Max(progressSeen, loading.Progress);
                if (!shot && loading.Progress > 0.35f)
                {
                    shot = true;
                    var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp",
                        $"LoadingScreen_{System.DateTime.Now:HHmmss}_{(menu ? "slice" : "world")}.png"));
                    ScreenCapture.CaptureScreenshot(path);
                }

                yield return null;
            }

            var seconds = Time.realtimeSinceStartup - start;
            result.Add(!loading.Active, $"loading finishes ({seconds:F1} s, last stage {loading.Stage})", "< 60 s");
            result.Add(heldInBoot, "the game waits in BootState while loading", null);
            result.Add(progressSeen >= 0.3f, $"progress moves ({progressSeen:F2})", null);

            // экран уходит
            var t0 = Time.realtimeSinceStartup;
            while (LoadingScreen.Visible && Time.realtimeSinceStartup - t0 < 3f)
                yield return null;
            result.Add(!LoadingScreen.Visible, "the loading screen fades away", null);
            var stats = LoadingScreen.LastStats;
            Debug.Log($"Loading screen: {stats.Frames} frames in {stats.Seconds:F1} s, long frames {stats.LongFrames}, " +
                      $"max {stats.MaxFrameMs:F0} ms, picture swaps {stats.Swaps}");
            result.Add(stats.Frames > 20, $"the screen animates ({stats.Frames} frames, {stats.LongFrames} longer than 100 ms, max {stats.MaxFrameMs:F0} ms, swaps {stats.Swaps})", null);
            result.Add(stats.LongFrames <= 4, "only a few frames under the screen are long (geometry, objects)", "≤ 4");

            yield return 0.5f;
            if (menu)
                result.Add(fsm.Current is MainMenuState, $"then the main menu opens ({fsm.Current?.GetType().Name})", null);
            else
                result.Add(fsm.Current is PlayState, $"then the game starts ({fsm.Current?.GetType().Name})", null);
            result.Add(Time.timeScale > 0f, $"time runs after loading ({Time.timeScale})", null);

            var player = Object.FindAnyObjectByType<PlayerController>();
            if (player != null)
            {
                var y0 = player.transform.position.y;
                yield return 1f;
                result.Add(player.transform.position.y > y0 - 1f, $"the player stands on the ground (y {y0:F1} → {player.transform.position.y:F1})", null);
            }

            var stream = WorldStreamView.Current;
            if (stream != null)
                result.Add(stream.Primes == 0, $"no blocking builds under the loading screen (primes {stream.Primes})", null);
            if (shot)
                result.Add(true, "loading screen frame captured to Temp", null);

            if (!menu)
                yield break;
            // выход в главное меню перезапускает сцену: экран загрузки снова, потом снова меню
            var platform = bootstrap.Resolver.Resolve<IGamePlatform>();
            platform.ReturnToMainMenu();
            var t1 = Time.realtimeSinceStartup;
            var seenAgain = false;
            while (Time.realtimeSinceStartup - t1 < 20f)
            {
                var b = Object.FindAnyObjectByType<GameBootstrap>();
                if (b != null && b != bootstrap)
                {
                    seenAgain |= LoadingScreen.Visible;
                    var f = b.Resolver.Resolve<StateMachine>();
                    if (f.Current is MainMenuState && !LoadingScreen.Visible)
                        break;
                }

                yield return null;
            }

            var again = Object.FindAnyObjectByType<GameBootstrap>();
            result.Add(seenAgain, "after «exit to menu» the scene reloads under the loading screen", null);
            result.Add(again != null && again != bootstrap && again.Resolver.Resolve<StateMachine>().Current is MainMenuState,
                "and the main menu opens again", null);
        }
    }
}
