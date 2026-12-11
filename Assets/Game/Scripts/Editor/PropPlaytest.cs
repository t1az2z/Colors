using System.Collections;
using System.IO;
using System.Text;
using ColorsAction.Combat;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон серых блоков реквизита на карте VoxelLevels/PropTest (<c>Tools/Level/make_prop_test_level.py</c>):
    /// плато и низина за обрывом в 1 блок, по краю обрыва ряд ограды, на плато большой камень и дерево, враг на плато.
    /// Проверки: блоки на местах и нужного размера, у блокирующих — коллайдер; ограда не пускает игрока к обрыву пешком,
    /// но перепрыгивается (ниже прыжка); камень не пускает пешком; враг не замечает игрока в низине за оградой
    /// (без ограды он бы к нему спрыгнул) и с плато не падает.
    /// Меню: ColorsAction → Debug → Run Prop Playtest (fresh) — сам запускает Play Mode на этой карте без меню.
    /// Итог — <c>Logs/prop_playtest_result.txt</c>, кадр — Temp/PropPlaytest_&lt;время&gt;.
    /// </summary>
    public static class PropPlaytest
    {
        private const string Level = "VoxelLevels/PropTest";

        /// <summary>Граница плато и низины по Z: ограда стоит на ней.</summary>
        private const float EdgeZ = 8f;

        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("PropPlaytest", "prop_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        /// <summary>Запуск из меню (fresh): после итога выйти из Play Mode и вернуть звук, как было.</summary>
        private static bool fresh;
        private static bool wasMuted;

        [MenuItem("ColorsAction/Debug/Run Prop Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Prop playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "PropPlaytestSave"))
            };
            LastReport = "starting";
            fresh = true;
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
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                if (fresh)
                {
                    fresh = false;
                    EditorUtility.audioMasterMute = wasMuted;
                }
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Prop playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "PropPlaytest_" + System.DateTime.Now.ToString("HHmmss")));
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
            LastReport = (failures == 0 ? $"PROP PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"PROP PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
            if (fresh)
            {
                // не оставлять Play Mode висеть после итога: следующий плейтест иначе откажется стартовать
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                EditorApplication.ExitPlaymode();
            }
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

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(input != null && player != null && bootstrap != null, "scene has input, player, bootstrap");
            if (input == null || player == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var cam = Camera.main.transform;

            Vector2 Dir(Vector3 world)
            {
                var local = Quaternion.Euler(0, -cam.eulerAngles.y, 0) * world;
                return new Vector2(local.x, local.z).normalized;
            }

            void Heal()
            {
                session.Vitals.Health.Restore();
                session.Stamina.Restore();
            }

            yield return 0.5f;

            // 1. Блоки на местах: 14 секций ограды и 15 столбов, угол (4 секции, 5 столбов), камень, дерево; у всех коллайдер
            // (все типы в Props.json блокирующие).
            var props = GameObject.Find("Props");
            Check(props != null, "'Props' group is built under the level", "Generated/Props");
            if (props == null)
                yield break;
            Check(props.transform.childCount == 40, $"one grey block per prop and fence post: {props.transform.childCount}", "40");
            var fence = props.transform.Find("Prop_fence_3");
            Check(fence != null && Vector3.Distance(fence.position, new Vector3(2.5f, 1.5f, EdgeZ - 0.125f)) < 0.01f &&
                  Vector3.Distance(fence.localScale, new Vector3(1f, 1f, 0.25f)) < 0.01f,
                $"fence_3 at the cliff edge: {(fence != null ? $"{fence.position} scale {fence.localScale}" : "missing")}", "(2.5, 1.5, 7.875) scale (1, 1, 0.25): at the edge of its cell, not on the cell border");
            var rock = props.transform.Find("Prop_rock_big_1");
            Check(rock != null && Vector3.Distance(rock.position, new Vector3(6f, 1.75f, 2f)) < 0.01f &&
                  Vector3.Distance(rock.localScale, new Vector3(2f, 1.5f, 2f)) < 0.01f,
                $"big rock: {(rock != null ? $"{rock.position} scale {rock.localScale}" : "missing")}", "(6, 1.75, 2) scale (2, 1.5, 2)");
            var tree = props.transform.Find("Prop_tree_1");
            // Дерево 1×1×4 (Props.json, кит природы): центр серого блока — пол 1 + 2.
            Check(tree != null && Vector3.Distance(tree.position, new Vector3(10.5f, 3f, 2.5f)) < 0.01f,
                $"tree: {(tree != null ? tree.position.ToString() : "missing")}", "(10.5, 3.0, 2.5)");
            var colliders = 0;
            foreach (Transform child in props.transform)
                if (child.GetComponent<BoxCollider>() != null)
                    colliders++;
            Check(colliders == 40, $"blocking props have colliders: {colliders}", "40");
            var corner = props.transform.Find("Prop_fence_post@12.125,4.125");
            Check(corner != null && Vector3.Distance(corner.position, new Vector3(12.125f, 1.5f, 4.125f)) < 0.01f &&
                  Vector3.Distance(corner.localScale, new Vector3(0.25f, 1f, 0.25f)) < 0.01f,
                $"shared post at the fence corner: {(corner != null ? $"{corner.position} scale {corner.localScale}" : "missing")}", "(12.125, 1.5, 4.125) scale (0.25, 1, 0.25)");

            EnemyController enemy = null;
            foreach (var e in EnemyController.All)
                if (e != null && !e.Dead)
                    enemy = e;
            Check(enemy != null, "enemy spawned on the plateau", "club_cube at (11, 1, 6)");

            // 2. Игрок в низине за оградой, в радиусе агро: враг его не замечает (пройти к нему нельзя) и с плато не падает.
            player.Teleport(new Vector3(11.5f, 0f, 10.5f), 180f);
            input.ClearScripted();
            var noticed = false;
            for (int i = 0; i < 30; i++)
            {
                Heal();
                if (enemy != null && enemy.Brain.State != EnemyState.Idle)
                    noticed = true;
                yield return 0.1f;
            }

            Shot("1_enemy_behind_fence");
            if (enemy != null)
            {
                var p = enemy.transform.position;
                var d = Vector3.Distance(p, player.transform.position);
                Check(!noticed, $"enemy ignores the player below the fence: state {enemy.Brain.State}, distance {d:F1}", "Idle all the time");
                Check(p.y > 0.7f && p.z < EdgeZ, $"enemy stays on the plateau: {p}", "y > 0.7, z < 8");
            }

            // 3. Пешком к обрыву — упор в ограду.
            var half = player.Config.ColliderWidth * 0.5f;
            player.Teleport(new Vector3(3.5f, 1f, 6.5f), 0f);
            yield return 0.3f;
            input.ScriptedMove = Dir(Vector3.forward);
            for (int i = 0; i < 15; i++)
            {
                Heal();
                yield return 0.1f;
            }

            input.ScriptedMove = null;
            yield return 0.2f;
            var at = player.transform.position;
            Check(at.z < EdgeZ - 0.25f - half + 0.05f && at.y > 0.9f, $"walking into the fence stops at it: {at}", $"z < {EdgeZ - 0.25f - half + 0.05f:F2}, still on the plateau");
            Shot("2_fence_stop");

            // 4. Прыжком через ограду (1 м, ниже прыжка игрока) — в низину.
            input.ScriptedMove = Dir(Vector3.forward);
            input.ScriptPress(GameAction.Jump);
            for (int i = 0; i < 15; i++)
            {
                Heal();
                yield return 0.1f;
            }

            input.ScriptedMove = null;
            yield return 0.3f;
            at = player.transform.position;
            Check(at.z > EdgeZ + 0.2f && at.y < 0.3f, $"jumping over the fence lands below the cliff: {at}", "z > 8.2, y ≈ 0");

            // 5. Камень 2×2: пешком не пройти.
            player.Teleport(new Vector3(3.5f, 1f, 2f), 90f);
            yield return 0.3f;
            input.ScriptedMove = Dir(Vector3.right);
            for (int i = 0; i < 12; i++)
            {
                Heal();
                yield return 0.1f;
            }

            input.ScriptedMove = null;
            yield return 0.2f;
            at = player.transform.position;
            Check(at.x < 5f - half + 0.05f && at.y < 1.3f, $"walking into the big rock stops at it: {at}", $"x < {5f - half + 0.05f:F2}, not on top");
            input.ClearScripted();

            // 6. Угол из двух оград (общий столб в (12.125, 4.125)) — кадр.
            player.Teleport(new Vector3(13.5f, 1f, 2.5f), 0f);
            yield return 0.6f;
            Shot("3_fence_corner");
            yield return 2;
        }
    }
}
