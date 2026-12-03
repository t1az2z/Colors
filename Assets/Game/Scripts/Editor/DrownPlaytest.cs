using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон «враг тонет»: на карте VoxelLevels/CastleTest враг (куб с дубиной) появляется за краем карты над водой,
    /// падает, уходит под воду и погибает ниже высоты смерти игрока (<see cref="PlayerController.KillHeight"/>), как игрок;
    /// <see cref="EnemyController.FellOut"/> поднят, опыт за него игрок получает. Меню: ColorsAction → Debug → Run Drown Playtest (fresh).
    /// Итог — <c>Logs/drown_playtest_result.txt</c>.
    /// </summary>
    public static class DrownPlaytest
    {
        private const string Level = "VoxelLevels/CastleTest";

        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static bool wasMuted;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("DrownPlaytest", "drown_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Drown Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Drown playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DrownPlaytestSave"))
            };
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            LastReport = "starting";
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = wasMuted;
            }
        }

        private static void Run()
        {
            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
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
            LastReport = (failures == 0
                             ? $"DROWN PLAYTEST PASSED {result.Total}/{result.Total}\n"
                             : $"DROWN PLAYTEST FAILED ({failures}/{result.Total})\n")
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

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var builder = Object.FindAnyObjectByType<LevelBuilder>();
            Check(player != null && bootstrap != null && builder != null, "scene has player, bootstrap, level builder");
            if (player == null || bootstrap == null || builder == null)
                yield break;
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            yield return 0.5f;

            var water = Water.Active;
            Check(water != null, "level has water (Water.Active)");
            var level = (ColorsAction.Level.VoxelLevel)typeof(LevelBuilder).GetField("voxel", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(builder);
            Check(level != null, "level is a voxel map");
            if (water == null || level == null)
                yield break;
            var surface = water.Layout.Surface;
            Check(player.KillHeight > float.NegativeInfinity && player.KillHeight < surface,
                $"kill height {player.KillHeight:0.00} is under the water surface {surface:0.00}");

            // Враг за западным краем карты (за невидимыми стенами) над водой, игрок стоит на суше.
            var (min, max) = level.Bounds();
            var start = new Vector3(min.X - 3f, max.Y + 2f, (min.Z + max.Z + 1) * 0.5f);
            var deformer = player.Deformer;
            var mesh = deformer.SourceMesh != null ? deformer.SourceMesh : deformer.GetComponent<MeshFilter>().sharedMesh;
            var enemy = EnemyController.Spawn("club_cube", start, 0f, builder.transform, bootstrap, mesh,
                deformer.GetComponent<Renderer>().sharedMaterials, null, 0.1f);
            Check(enemy != null, "enemy spawned over the water");
            if (enemy == null)
                yield break;

            var experienceBefore = session.Experience.Value;
            var died = false;
            var deathY = float.NaN;
            var fellOut = false;
            enemy.Died += e =>
            {
                died = true;
                deathY = e.transform.position.y;
                fellOut = e.FellOut;
            };
            var t0 = Time.time;
            var minY = start.y;
            while (!died && enemy != null && Time.time - t0 < 6f)
            {
                minY = Mathf.Min(minY, enemy.transform.position.y);
                yield return 1;
            }

            Check(died, $"enemy died after falling into the water: died={died}, lowest y {minY:0.00}", "Died within 6 s");
            Check(fellOut, $"death counted as falling out (FellOut={fellOut})");
            Check(!float.IsNaN(deathY) && deathY < surface && deathY <= player.KillHeight + 0.01f,
                $"died under the water at y {deathY:0.00} (surface {surface:0.00}, kill height {player.KillHeight:0.00})");
            yield return 0.2f;
            Check(enemy == null, "drowned enemy object is gone");

            // Осколки опыта долетают до игрока.
            t0 = Time.time;
            while (session.Experience.Value == experienceBefore && Time.time - t0 < 6f)
                yield return 1;
            var gained = session.Experience.Value - experienceBefore;
            Check(gained > 0, $"player got experience for the drowned enemy: +{gained}", "> 0 within 6 s");
        }
    }
}
