using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using ColorsAction.Combat;
using ColorsAction.Configs;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон «удары не сквозь стены и не через 2+ блока по высоте» (<see cref="MeleeLine"/>, <see cref="MeleeReach"/>).
    /// Своя площадка из примитивов высоко над картой Levels/Test (никого рядом), меч в руках. Игрок бьёт врага: без стены —
    /// попадает, через тонкую стену — нет, на ступень (1 блок) выше — попадает, на 2 блока выше — нет. Зона удара врага
    /// (<c>EnemyController.InStrikeZone</c>) — те же случаи в обратную сторону; бэкстаб (<c>PlayerCombat.FindRiposteTarget</c>)
    /// не берёт врага за стеной. Меню: ColorsAction → Debug → Run Melee Reach Playtest (fresh).
    /// Итог — <c>Logs/melee_reach_playtest_result.txt</c>.
    /// </summary>
    public static class MeleeReachPlaytest
    {
        private const float Height = 40f;

        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("MeleeReachPlaytest", "melee_reach_playtest_result.txt");
        private static readonly List<GameObject> props = new List<GameObject>();
        private const string MutedKey = "ColorsAction.MeleeReachPlaytest.WasMuted";

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Melee Reach Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Melee reach playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "sword" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "MeleeReachPlaytestSave"))
            };
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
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
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            }
        }

        private static void Run()
        {
            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            props.Clear();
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
            LastReport = (failures == 0
                             ? $"MELEE REACH PLAYTEST PASSED {result.Total}/{result.Total}\n"
                             : $"MELEE REACH PLAYTEST FAILED ({failures}/{result.Total})\n")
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

        private static bool Attacking(PlayerCombat combat) =>
            typeof(PlayerCombat).GetField("attacking", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combat) != null;

        private static GameObject Block(Vector3 center, Vector3 size, string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "MeleeReach_" + name;
            go.transform.position = center;
            go.transform.localScale = size;
            props.Add(go);
            return go;
        }

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var combat = player != null ? player.GetComponent<PlayerCombat>() : null;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var builder = Object.FindAnyObjectByType<LevelBuilder>();
            Check(input != null && combat != null && bootstrap != null && builder != null, "scene has input, player combat, bootstrap, level builder");
            if (input == null || combat == null || bootstrap == null || builder == null)
                yield break;
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            yield return 0.5f;
            if (session.Inventory.Active?.Id != "sword")
                session.Inventory.SetActive("sword");
            yield return 5;
            Check(session.Inventory.Active?.Id == "sword", $"sword in hands: {session.Inventory.Active?.Id}", "sword");

            // Площадка 12×12 высоко над картой: верх — на Height.
            var origin = new Vector3(Mathf.Round(player.transform.position.x), Height, Mathf.Round(player.transform.position.z));
            Block(origin + new Vector3(0f, -0.5f, 0f), new Vector3(12f, 1f, 12f), "Floor");
            var deformer = player.Deformer;
            var mesh = deformer.SourceMesh != null ? deformer.SourceMesh : deformer.GetComponent<MeshFilter>().sharedMesh;
            var materials = deformer.GetComponent<Renderer>().sharedMaterials;
            var playerSpot = origin + new Vector3(0f, 0f, -2f);
            var dmg = player.GetComponent<PlayerDamageReceiver>();

            // --- Игрок бьёт врага: (без стены / стена / +1 блок / +2 блока) → попал?
            var cases = new (string name, bool wall, float rise, bool expectHit)[]
            {
                ("open ground", false, 0f, true),
                ("thin wall between", true, 0f, false),
                ("enemy one block higher", false, 1f, true),
                ("enemy two blocks higher", false, 2f, false),
                ("enemy three blocks higher", false, 3f, false)
            };
            foreach (var c in cases)
            {
                var enemySpot = playerSpot + new Vector3(0f, c.rise, 1.4f);
                GameObject wall = null, step = null;
                if (c.wall)
                    wall = Block(playerSpot + new Vector3(0f, 1.5f, 0.75f), new Vector3(3f, 3f, 0.2f), "Wall");
                if (c.rise > 0f)
                    step = Block(new Vector3(enemySpot.x, origin.y + c.rise * 0.5f, enemySpot.z + 0.5f), new Vector3(3f, c.rise, 2f), "Step");
                var enemy = EnemyController.Spawn("club_cube", enemySpot, 180f, builder.transform, bootstrap, mesh, materials, null, 0.1f);
                player.Teleport(playerSpot, 0f);
                yield return 5;
                if (enemy == null)
                {
                    Check(false, $"{c.name}: enemy spawned", "enemy");
                    continue;
                }

                // Удар с начала серии: ждём конца прошлого удара и сброса серии, ставим игрока на место и бьём.
                for (int f = 0; f < 300 && Attacking(combat); f++)
                    yield return 1;
                yield return 1.2f;
                player.Teleport(playerSpot, 0f);
                yield return 1;
                var hp = enemy.Brain.Health.Current.Value;
                var minHp = hp;
                var swung = false;
                input.ScriptPress(GameAction.Primary);
                var t0 = Time.time;
                while (Time.time - t0 < 2.5f && !(swung && !Attacking(combat)))
                {
                    yield return 1;
                    if (enemy != null)
                        minHp = Mathf.Min(minHp, enemy.Brain.Health.Current.Value);
                    swung |= Attacking(combat);
                }

                var hit = minHp < hp;
                Check(swung && hit == c.expectHit,
                    $"player swing, {c.name}: swung={swung}, hit={hit} (hp {hp:0} -> {minHp:0})",
                    c.expectHit ? "hit" : "no hit");

                // Зона удара врага по игроку в той же расстановке.
                if (enemy != null && !enemy.Dead)
                {
                    var toPlayer = player.transform.position - enemy.transform.position;
                    toPlayer.y = 0f;
                    // Враг смотрит на игрока.
                    typeof(EnemyController).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?.SetValue(enemy, Mathf.Atan2(toPlayer.x, toPlayer.z) * Mathf.Rad2Deg);
                    var attack = enemy.Brain.Config.Attacks[0];
                    var inZone = (bool)typeof(EnemyController).GetMethod("InStrikeZone", BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(enemy, new object[] { attack, toPlayer.magnitude, toPlayer.normalized });
                    Check(inZone == c.expectHit, $"enemy strike zone, {c.name}: player in zone={inZone}", c.expectHit ? "in zone" : "out of zone");
                }

                if (enemy != null)
                    Object.Destroy(enemy.gameObject);
                if (wall != null)
                    Object.Destroy(wall);
                if (step != null)
                    Object.Destroy(step);
                yield return 5;
            }

            // --- Враг ниже игрока на 2 блока: игрок стоит на уступе.
            {
                var ledge = Block(playerSpot + new Vector3(0f, 1f, -0.5f), new Vector3(3f, 2f, 2f), "Ledge");
                var high = playerSpot + new Vector3(0f, 2f, 0f);
                var enemy = EnemyController.Spawn("club_cube", playerSpot + new Vector3(0f, 0f, 1.4f), 180f, builder.transform, bootstrap, mesh, materials, null, 0.1f);
                player.Teleport(high, 0f);
                yield return 5;
                if (enemy != null)
                {
                    for (int f = 0; f < 300 && Attacking(combat); f++)
                        yield return 1;
                    yield return 1.2f;
                    player.Teleport(high, 0f);
                    yield return 1;
                    var hp = enemy.Brain.Health.Current.Value;
                    var minHp = hp;
                    input.ScriptPress(GameAction.Primary);
                    var swung = false;
                    var t0 = Time.time;
                    while (Time.time - t0 < 2.5f && !(swung && !Attacking(combat)))
                    {
                        yield return 1;
                        swung |= Attacking(combat);
                        if (enemy != null)
                            minHp = Mathf.Min(minHp, enemy.Brain.Health.Current.Value);
                    }

                    var hit = minHp < hp;
                    Check(swung, "player swung on the ledge");
                    Check(!hit, $"player swing at an enemy two blocks below: hit={hit}", "no hit");
                    if (enemy != null)
                        Object.Destroy(enemy.gameObject);
                }
                else
                    Check(false, "enemy below spawned", "enemy");

                Object.Destroy(ledge);
                yield return 5;
            }

            // --- Бэкстаб (он только у кинжалов — их правила): враг спиной к игроку; без стены — берётся, через стену — нет.
            var riposte = bootstrap.Resolver.Resolve<ColorsAction.Inventory.ItemDatabase>().Get("daggers").Riposte;
            var find = typeof(PlayerCombat).GetMethod("FindRiposteTarget", BindingFlags.NonPublic | BindingFlags.Instance);
            Check(riposte != null && riposte.AllowsUnstunned && find != null, "daggers have a backstab, FindRiposteTarget exists");
            if (riposte != null && find != null)
            {
                foreach (var walled in new[] { false, true })
                {
                    // Враг смотрит от игрока (yaw 0 = +Z), игрок за спиной.
                    var enemy = EnemyController.Spawn("club_cube", playerSpot + new Vector3(0f, 0f, 1.3f), 0f, builder.transform, bootstrap, mesh, materials, null, 0.1f);
                    var wall = walled ? Block(playerSpot + new Vector3(0f, 1.5f, 0.65f), new Vector3(3f, 3f, 0.2f), "Wall") : null;
                    player.Teleport(playerSpot, 0f);
                    yield return 5;
                    var args = new object[] { riposte, null, null };
                    var target = find.Invoke(combat, args) as EnemyController;
                    var expect = !walled;
                    Check((target == enemy) == expect, $"backstab target {(walled ? "behind a wall" : "in the open")}: found={target == enemy}",
                        expect ? "found" : "none");
                    if (enemy != null)
                        Object.Destroy(enemy.gameObject);
                    if (wall != null)
                        Object.Destroy(wall);
                    yield return 5;
                }
            }

            Check(dmg == null || !dmg.Dead, "player alive at the end");
            foreach (var p in props)
                if (p != null)
                    Object.Destroy(p);
        }
    }
}
