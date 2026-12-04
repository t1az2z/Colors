using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон выбора цели фиксации (<see cref="PlayerLockOn"/>) на карте VoxelLevels/BridgeTest (коридор вдоль +X,
    /// цепь разводного моста впереди). Игрок смотрит на мост, враги стоят без агро: A сзади вплотную, F впереди дальше A,
    /// B сзади дальше всех. Проверки: нажатие берёт ближайшего к игроку врага (A — за спиной, не цепь и не F впереди);
    /// после смерти A — ближайший к игроку (F), а не ближайший к месту гибели (B); дальше B; после смерти последнего
    /// фиксация снимается и на цепь сама не переходит; новое нажатие без врагов берёт цепь.
    /// Меню: ColorsAction → Debug → Run Lock-On Playtest (fresh). Итог — <c>Logs/lockon_playtest_result.txt</c>.
    /// </summary>
    public static class LockOnPlaytest
    {
        private const string Level = "VoxelLevels/BridgeTest";
        private const string MutedKey = "ColorsAction.LockOnPlaytest.WasMuted";

        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("LockOnPlaytest", "lockon_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Lock-On Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Lock-on playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "shotgun" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "LockOnPlaytestSave"))
            };
            LastReport = "starting";
            // Звук выключен на время прогона и возвращается как был (переживает перезагрузку домена).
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
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Lock-on playtest: enter Play Mode first");
                return;
            }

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
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"LOCK-ON PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"LOCK-ON PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
            // Выйти из Play Mode: звук вернёт OnPlayModeChanged (иначе редактор остаётся в игре с выключенным звуком).
            if (EditorApplication.isPlaying)
                EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static string Name(Component c) => c != null ? c.name : "none";

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            bootstrap.SkipMainMenu();
            yield return 0.5f;

            DrawBridge bridge = Object.FindAnyObjectByType<DrawBridge>();
            var chain = bridge != null ? bridge.Chain : null;
            Check(chain != null && chain.Lockable, $"bridge chain on the map and lockable: {Name(chain)}", "chain exists, lockable");
            if (chain == null)
                yield break;

            // Игрок у ближнего края моста лицом к нему (+X); враги без агро, чтобы стояли на местах.
            var playerPos = new Vector3(5.5f, 0f, 3.5f);
            player.Teleport(playerPos, 90f);
            input.ClearScripted();
            yield return 0.3f;

            var parent = Object.FindAnyObjectByType<LevelBuilder>()?.transform ?? bootstrap.transform;
            var deformer = player.Deformer;
            var mesh = deformer.SourceMesh != null ? deformer.SourceMesh : deformer.GetComponent<MeshFilter>().sharedMesh;
            var materials = deformer.GetComponent<Renderer>().sharedMaterials;
            EnemyController Spawn(string label, float x)
            {
                var e = EnemyController.Spawn("club_cube", new Vector3(x, 0f, 3.5f), 270f, parent, bootstrap, mesh, materials, null, 0.01f);
                e.name = "Enemy_" + label;
                return e;
            }

            var a = Spawn("A_behind_near", 3.8f); // 1.7 сзади
            var f = Spawn("F_front", 7.8f);       // 2.3 впереди, по пути к цепи
            var b = Spawn("B_behind_far", 2.0f);  // 3.5 сзади (ближе всех к A)
            yield return 0.5f;

            void Kill(EnemyController e) =>
                e.ReceiveHit(new HitInfo { Damage = 100000f, WeaponId = "sword", Direction = Vector3.right, Knockback = 0f });

            float Dist(Component c) => c == null ? -1f : Vector3.Distance(Flat(c.transform.position), Flat(player.transform.position));
            Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
            report.AppendLine($"  info distances: A {Dist(a):F2}, F {Dist(f):F2}, B {Dist(b):F2}, chain {Dist(chain):F2}");

            // 1. Нажатие — ближайший к игроку враг, даже за спиной (не F впереди и не цепь).
            var lockOn = player.LockOn;
            lockOn.Release();
            input.ScriptPress(GameAction.LockOn);
            yield return 0.2f;
            Check(lockOn.Target == a, $"press picks the nearest enemy behind the player: {Name(lockOn.Target)}", Name(a));

            // 1б. Смена цели стиком в любую сторону: ближайшая к ТЕКУЩЕЙ цель в направлении ввода (экран → земля по
            // повороту камеры). Все враги на одной линии вдоль X: от A вдоль +X — F, вдоль -X — B, поперёк — никого.
            Vector2 ScreenFor(Vector3 world)
            {
                var yaw = Camera.main != null ? Camera.main.transform.eulerAngles.y : 0f;
                var local = Quaternion.Euler(0f, -yaw, 0f) * world;
                return new Vector2(local.x, local.z).normalized;
            }

            IEnumerable<object> Flick(Vector3 world)
            {
                input.ScriptedAim = ScreenFor(world);
                yield return 0.1f;
                input.ScriptedAim = null;
                yield return 0.1f;
            }

            foreach (var step in Flick(Vector3.right))
                yield return step;
            Check(lockOn.Target == f, $"stick toward +X from A picks F (nearest that way from A): {Name(lockOn.Target)}", Name(f));
            foreach (var step in Flick(Vector3.left))
                yield return step;
            Check(lockOn.Target == a, $"stick toward -X from F picks A (nearest that way from F, not B): {Name(lockOn.Target)}", Name(a));
            foreach (var step in Flick(Vector3.left))
                yield return step;
            Check(lockOn.Target == b, $"stick toward -X again picks B: {Name(lockOn.Target)}", Name(b));
            foreach (var step in Flick(Vector3.forward))
                yield return step;
            Check(lockOn.Target == b, $"stick across the line (nobody that way) keeps the target: {Name(lockOn.Target)}", Name(b));

            // 1в. Цель вне кадра: камера смотрит в сторону (кадр сцены, управление у игрока). Миг за краем — фиксация
            // остаётся, дольше Combat.json lockOnOffScreenTime — снимается.
            var rig = Object.FindAnyObjectByType<CameraRig>();
            var away = player.transform.position + new Vector3(0f, 0f, 40f);
            // Камера уезжает к кадру не мгновенно: отсчёт — с момента, когда цель ушла за край (таймер фиксации пошёл).
            IEnumerable<object> LookAway(float seconds)
            {
                var gone = Time.time + 6f;
                while (Time.time < gone && lockOn.OffScreenSeconds <= 0f)
                {
                    rig.SetShot(0f, 30f, 8f, away);
                    yield return 1;
                }

                var until = Time.time + seconds;
                while (Time.time < until)
                {
                    rig.SetShot(0f, 30f, 8f, away);
                    yield return 1;
                }
            }

            var offTime = lockOn.Config.LockOnOffScreenTime;
            foreach (var step in LookAway(offTime * 0.4f))
                yield return step;
            Check(lockOn.Target == b, $"target off frame for a moment keeps the lock: {Name(lockOn.Target)}", Name(b));
            rig.ClearShot();
            yield return 3f;
            Check(lockOn.Target == b && lockOn.OffScreenSeconds == 0f, $"target back in frame (timer {lockOn.OffScreenSeconds:F2}): {Name(lockOn.Target)}", Name(b));
            foreach (var step in LookAway(offTime + 0.4f))
                yield return step;
            var vp = Camera.main != null ? Camera.main.WorldToViewportPoint(b.transform.position) : Vector3.zero;
            report.AppendLine($"  info B viewport while looking away: {vp}, camera {Camera.main?.name} at {Camera.main?.transform.position}, control {player.HasControl}, off-screen timer {lockOn.OffScreenSeconds:F2}, timeScale {Time.timeScale}, dt {Time.deltaTime:F3}");
            Check(!lockOn.Active, $"target off frame longer than {offTime}s releases the lock: {Name(lockOn.Target)}", "none");
            rig.ClearShot();
            yield return 3f;
            lockOn.Release();
            input.ScriptPress(GameAction.LockOn);
            yield return 0.2f;

            // 2. A погиб — фиксация на ближайшего к игроку (F), а не к месту гибели (B).
            Kill(a);
            yield return 0.3f;
            Check(a.Dead, "enemy A is dead", "dead");
            Check(lockOn.Target == f, $"after A dies the lock goes to the enemy nearest to the player: {Name(lockOn.Target)}", Name(f));

            // 3. F погиб — B (3.5 от игрока, в радиусе переноса).
            Kill(f);
            yield return 0.3f;
            Check(lockOn.Target == b, $"after F dies the lock goes to B: {Name(lockOn.Target)}", Name(b));

            // 4. Последний враг погиб — фиксация снимается, на цепь моста сама не переходит.
            Kill(b);
            yield return 0.3f;
            Check(!lockOn.Active, $"after the last enemy dies the lock is released, not moved to the bridge: {Name(lockOn.Target)}", "none");

            // 5. Отдельное нажатие без врагов рядом — цепь моста.
            input.ScriptPress(GameAction.LockOn);
            yield return 0.2f;
            Check(lockOn.Target == chain, $"a separate press with no enemies picks the bridge chain: {Name(lockOn.Target)}", Name(chain));
            lockOn.Release();
        }
    }
}
