using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using ColorsAction.Combat;
using ColorsAction.Level.Navigation;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон пути большого врага на карте VoxelLevels/CastleTest: ряд колонн (x = 14, 16, 18, 20 при z = 17)
    /// со щелями в одну клетку. Элитный мечник (1.17 м) стоит с одной стороны ряда, игрок — с другой, прямо за щелью.
    /// Проверки: враг замечает игрока, обходит ряд (в щель уже себя не лезет), доходит до игрока, не застревает и ни разу
    /// не заходит телом в колонну. Меню: ColorsAction → Debug → Run Enemy Path Playtest (fresh).
    /// Итог — <c>Logs/enemy_path_playtest_result.txt</c>, кадры — Temp/EnemyPathPlaytest_&lt;время&gt;.
    /// </summary>
    public static class EnemyPathPlaytest
    {
        private const string Level = "VoxelLevels/CastleTest";
        private static readonly int[] ColumnsX = { 14, 16, 18, 20 };
        private const int ColumnsZ = 17;

        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static bool wasMuted;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("EnemyPathPlaytest", "enemy_path_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Enemy Path Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Enemy path playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "EnemyPathPlaytestSave"))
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
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp",
                "EnemyPathPlaytest_" + System.DateTime.Now.ToString("HHmmss")));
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
                             ? $"ENEMY PATH PLAYTEST PASSED {result.Total}/{result.Total}\n"
                             : $"ENEMY PATH PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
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

        private static void Shot(string name)
        {
            var camera = Camera.main;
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

        /// <summary>Наименьшее расстояние Чебышёва от центра врага до клеток колонн.</summary>
        private static float ColumnClearance(Vector3 p)
        {
            var best = float.PositiveInfinity;
            foreach (var x in ColumnsX)
                best = Mathf.Min(best, new NavRect(x, x + 1, ColumnsZ, ColumnsZ + 1).Distance(p.x, p.z));
            return best;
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

            var reach = (EnemyReach)typeof(LevelBuilder).GetField("reach", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(builder);
            var level = (ColorsAction.Level.VoxelLevel)typeof(LevelBuilder).GetField("voxel", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(builder);
            if (reach == null && level != null)
            {
                // На CastleTest врагов нет — карту пути строим так же, как LevelBuilder (с каталогом реквизита).
                var catalog = (System.Collections.Generic.IReadOnlyDictionary<string, Configs.PropConfig>)typeof(LevelBuilder)
                    .GetField("props", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(builder);
                reach = new EnemyReach(level, _ => false, () => 0, catalog);
            }

            Check(reach != null, "enemy reach map is built");
            if (reach == null)
                yield break;

            var floorY = 1f;
            var playerPos = new Vector3(17.5f, floorY, 19.5f);
            var enemyStart = new Vector3(17.5f, floorY, 15.4f);
            player.Teleport(playerPos, 180f);
            var deformer = player.Deformer;
            var mesh = deformer.SourceMesh != null ? deformer.SourceMesh : deformer.GetComponent<MeshFilter>().sharedMesh;
            var enemy = EnemyController.Spawn("elite_sword", enemyStart, 0f, builder.transform, bootstrap, mesh,
                deformer.GetComponent<Renderer>().sharedMaterials, null, 8f, reach);
            yield return 2;
            Check(enemy != null && enemy.Size > 1.2f, $"elite spawned south of the columns, size {(enemy != null ? enemy.Size : 0f):0.00}");
            if (enemy == null)
                yield break;
            Shot("start");

            var minClear = float.PositiveInfinity;
            var noticed = false;
            var arrived = false;
            var stuckFor = 0f;
            var maxStuck = 0f;
            var last = enemy.transform.position;
            var start = Time.time;
            var shotMid = false;
            var trace = new StringBuilder();
            var startFrame = Time.frameCount;
            while (Time.time - start < 30f)
            {
                session.Vitals.Health.Restore();
                player.Teleport(playerPos, 180f);
                var p = enemy.transform.position;
                minClear = Mathf.Min(minClear, ColumnClearance(p));
                noticed |= enemy.Brain.State != EnemyState.Idle;
                var flat = new Vector3(p.x - playerPos.x, 0f, p.z - playerPos.z);
                if (flat.magnitude < 2.6f && p.z > ColumnsZ + 1f)
                {
                    arrived = true;
                    break;
                }

                // Застрял: в погоне почти не сдвинулся за кадр.
                var moved = new Vector3(p.x - last.x, 0f, p.z - last.z).magnitude;
                stuckFor = enemy.Brain.State == EnemyState.Chase && moved < 0.002f ? stuckFor + Time.deltaTime : 0f;
                maxStuck = Mathf.Max(maxStuck, stuckFor);
                last = p;
                if (Time.frameCount % 20 == 0)
                    trace.Append($"{Time.time - start:0.0}s {enemy.Brain.State} ({p.x:0.00},{p.z:0.00}); ");
                if (!shotMid && Time.time - start > 1.5f)
                {
                    shotMid = true;
                    Shot("detour");
                }

                yield return 1;
            }

            var body = 0.45f * enemy.Size;
            Check(noticed, "elite noticed the player behind the columns");
            Check(arrived, $"elite went around the column row to the player: at ({enemy.transform.position.x:0.00}, {enemy.transform.position.z:0.00}) after {Time.time - start:0.0}s",
                "within 2.6 m of the player north of the columns in 30 s");
            if (!arrived)
                report.AppendLine($"  trace ({(Time.frameCount - startFrame) / Mathf.Max(0.01f, Time.time - start):0} fps): " + trace);
            Check(maxStuck < 0.6f, $"elite never stuck while chasing: longest stop {maxStuck:0.00}s", "< 0.6 s");
            Check(minClear >= body - 0.06f, $"elite body never entered a column: min clearance {minClear:0.000} for half-width {body:0.000}",
                $">= {body - 0.06f:0.000}");
            Shot("end");
            Object.Destroy(enemy.gameObject);
        }
    }
}
