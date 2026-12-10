using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ColorsAction.Inventory;
using ColorsAction.Level;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Лазание на кинжалах (<see cref="ClimbWall"/>, <see cref="PlayerClimb"/>) на карте VoxelLevels/ClimbTest.
    /// Звук выключен на время прогона.
    /// <para>1. Без кинжалов у дорожки подсказка «Нечем зацепиться за стену», F не запускает лазание.</para>
    /// <para>2. Кинжалы с постамента: сцена подбора, кинжалы в руках (правая — daggers, левая — dagger_off), выбираются
    /// с колеса наравне с мечом.</para>
    /// <para>3. climb_1: вверх на уступ плато и обратно вниз; climb_2: вдоль стены над ямой на платформу с другой стороны
    /// и обратно. Куб сам доходит до другого конца, быстро, стоит на ногах, управление возвращается, оружие снова в руках.</para>
    /// Кадры — Temp/ClimbShots/&lt;метка&gt;. Меню: ColorsAction → Debug → Run Climb Playtest (fresh); из CLI —
    /// <c>RunFresh("метка")</c>. Итог — Logs/climb_playtest_result.txt.
    /// </summary>
    public static class ClimbPlaytest
    {
        private const string Level = "VoxelLevels/ClimbTest";

        private static IEnumerator routine;
        private static float waitUntil;
        private static int lastFrame;
        private static string shotDir;
        private static bool muted, wasMuted;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("ClimbPlaytest", "climb_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Climb Playtest (fresh)")]
        public static void RunFreshMenu() => RunFresh(System.DateTime.Now.ToString("HHmmss"));

        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Climb playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "sword" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ClimbPlaytestSave"))
            };
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ClimbShots", label));
            LastReport = "starting";
            muted = true;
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
                LastReport = "running";
                routine = Sequence();
                waitUntil = Time.realtimeSinceStartup + 0.5f;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                if (muted)
                    EditorUtility.audioMasterMute = wasMuted;
                muted = false;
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

            if (Time.frameCount == lastFrame || Time.realtimeSinceStartup < waitUntil)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                result.Add(false, "exception: " + e, null);
                more = false;
            }

            if (more)
            {
                if (routine.Current is float seconds)
                    waitUntil = Time.realtimeSinceStartup + seconds;
                return;
            }

            EditorApplication.update -= Tick;
            routine = null;
            result.Finish();
            LastReport = (result.Failures == 0 ? "PASS" : "FAIL") + " → " + shotDir;
            Debug.Log("Climb playtest: " + LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what, string expected = null) => result.Add(ok, what, expected);

        /// <summary>Кадр игровой камеры в PNG (рендер в свою текстуру: ScreenCapture не пишет без фокуса).</summary>
        private static void Shot(string name)
        {
            Directory.CreateDirectory(shotDir);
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
            File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static IEnumerator Settle(PlayerController player)
        {
            for (int i = 0; i < 120 && !player.Grounded; i++)
                yield return null;
            yield return 0.2f;
        }

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var input = Object.FindAnyObjectByType<GameInput>();
            Check(player != null && bootstrap != null && input != null, "scene has player, bootstrap and input");
            if (player == null || bootstrap == null || input == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 1f;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            if (bootstrap.Resolver.TryResolve<ColorsAction.WorldTime.WorldClock>(out var clock))
                clock.SetHour(12f);
            var interactor = player.GetComponent<PlayerInteractor>();
            var combat = player.GetComponent<PlayerCombat>();

            var walls = Object.FindObjectsByType<ClimbWall>(FindObjectsSortMode.None).ToList();
            Check(walls.Count == 2, "2 climb tracks on the map", "2, actual " + walls.Count);
            var up = walls.FirstOrDefault(w => w.Id == "climb_1");
            var across = walls.FirstOrDefault(w => w.Id == "climb_2");
            Check(up != null && up.Path != null && across != null && across.Path != null, "climb_1 and climb_2 built",
                "both with a path");
            if (up?.Path == null || across?.Path == null)
                yield break;
            Check(up.transform.Find("Nubs") != null || up.GetComponentsInChildren<MeshRenderer>().Length > 0,
                "climb_1 has visible holds", "a mesh under the track");

            // 1. Без кинжалов.
            Check(!session.Inventory.HasWeapon("daggers"), "fresh save: no daggers yet");
            player.Teleport(new Vector3(5.5f, 1.05f, 9.5f), 0f);
            for (var s = Settle(player); s.MoveNext();)
                yield return s.Current;
            Check(interactor.Target != null && !interactor.TargetUsable && interactor.Target.BlockedPrompt.Key == "prompt.climb.locked",
                "without daggers: «Нечем зацепиться за стену»",
                "blocked prompt.climb.locked, actual " + (interactor.Target == null ? "no target" :
                    $"usable={interactor.TargetUsable} blocked={interactor.Target.BlockedPrompt.Key}"));
            Shot("0_locked");
            input.ScriptPress(GameAction.Interact);
            yield return 0.3f;
            Check(!player.Climbing, "without daggers F does not start climbing");

            // 2. Кинжалы с постамента.
            var pedestal = Interactables.All.OfType<Pickup>().FirstOrDefault(p => p.Available);
            Check(pedestal != null, "daggers lie on the pedestal");
            if (pedestal == null)
                yield break;
            var pp = pedestal.InteractPoint;
            player.Teleport(new Vector3(pp.x, 1.05f, pp.z - 1f), 0f);
            for (var s = Settle(player); s.MoveNext();)
                yield return s.Current;
            input.ScriptPress(GameAction.Interact);
            yield return 0.3f;
            for (int i = 0; i < 1200 && PickupSequence.Playing; i++)
                yield return null;
            yield return 0.5f;
            // За сценой подбора может идти отлёт камеры (RevealDirector) — ждём, пока игроку вернут управление.
            var waitControl = Time.realtimeSinceStartup;
            while (!player.HasControl && Time.realtimeSinceStartup - waitControl < 20f)
                yield return null;
            Check(player.HasControl, "control is back after the pickup scene",
                $"within 20 s, waited {Time.realtimeSinceStartup - waitControl:F1} s, frozen={player.Frozen}");
            Check(session.Inventory.HasWeapon("daggers"), "daggers picked up from the pedestal");
            Check(session.Inventory.Active?.Id == "daggers", "daggers are put on after pickup", "daggers, actual " + session.Inventory.Active?.Id);
            Check(combat != null && combat.HeldId(Hand.Right) == "daggers" && combat.HeldId(Hand.Left) == "dagger_off",
                "a dagger in each hand", $"right daggers / left dagger_off, actual {combat?.HeldId(Hand.Right)} / {combat?.HeldId(Hand.Left)}");
            Shot("1_daggers_in_hands");
            Check(session.Inventory.SetActive("sword") && session.Inventory.Active?.Id == "sword", "wheel: switch to the sword");
            yield return 0.2f;
            Check(session.Inventory.SetActive("daggers") && session.Inventory.Active?.Id == "daggers", "wheel: switch back to the daggers");
            yield return 0.2f;
            // Для лазания кинжалы в руках не нужны: держим меч.
            session.Inventory.SetActive("sword");
            yield return 0.2f;

            // 3. Дорожки.
            var runs = new[]
            {
                ("up", new Vector3(5.5f, 1.05f, 9.5f), 0f, "prompt.climb.up", new Vector3(5.5f, 5f, 10.5f)),
                ("down", new Vector3(5.5f, 5.05f, 10.5f), 180f, "prompt.climb.down", new Vector3(5.5f, 1f, 9.5f)),
                ("across", new Vector3(11.5f, 1.05f, 11.5f), 90f, "prompt.climb.across", new Vector3(17.5f, 1f, 11.5f)),
                ("back", new Vector3(17.5f, 1.05f, 11.5f), 270f, "prompt.climb.across", new Vector3(11.5f, 1f, 11.5f)),
            };
            foreach (var (name, from, yaw, prompt, to) in runs)
            {
                for (var r = Run(player, input, interactor, combat, name, from, yaw, prompt, to); r.MoveNext();)
                    yield return r.Current;
            }
        }

        private static bool SwordVisible(PlayerController player) =>
            player.GetComponentsInChildren<Renderer>(false).Any(r => r.enabled && r.transform.root == player.transform.root &&
                                                                  HasAncestorNamed(r.transform, "Sword"));

        private static bool HasAncestorNamed(Transform t, string part)
        {
            for (; t != null; t = t.parent)
                if (t.name.Contains(part))
                    return true;
            return false;
        }

        private static IEnumerator Run(PlayerController player, GameInput input, PlayerInteractor interactor,
            PlayerCombat combat, string name, Vector3 from, float yaw, string prompt, Vector3 to)
        {
            player.Teleport(from, yaw);
            for (var s = Settle(player); s.MoveNext();)
                yield return s.Current;
            var target = interactor.Target;
            Check(target != null && interactor.TargetUsable && target.Prompt.Key == prompt, $"{name}: prompt «{prompt}»",
                prompt + ", actual " + (target == null ? "no target" : $"usable={interactor.TargetUsable} {target.Prompt.Key}"));
            if (target == null || !interactor.TargetUsable)
                yield break;

            Check(player.HasControl, $"{name}: player has control before F", $"frozen={player.Frozen} grounded={player.Grounded}");
            input.ScriptPress(GameAction.Interact);
            var start = Time.time;
            for (int i = 0; i < 10 && !player.Climbing; i++)
                yield return null;
            Check(player.Climbing, $"{name}: F starts climbing");
            Check(!player.HasControl, $"{name}: no control while climbing");
            bool? heldHidden = null;
            var shot = 0;
            var top = player.transform.position.y;
            var low = top;
            while (player.Climbing && Time.time - start < 8f)
            {
                var y = player.transform.position.y;
                top = Mathf.Max(top, y);
                low = Mathf.Min(low, y);
                if (shot < 3 && Time.time - start > 0.15f + shot * 0.3f)
                {
                    Shot($"{name}_{shot}");
                    if (shot == 1)
                        heldHidden = !SwordVisible(player);
                    shot++;
                }

                yield return null;
            }

            var took = Time.time - start;
            Check(!player.Climbing, $"{name}: climb ends", $"< 8 s, took {took:F2}");
            Check(took < 3.5f, $"{name}: quick: {took:F2} s", "< 3.5 s");
            Check(heldHidden != false, $"{name}: sword is hidden while climbing");
            Check(SwordVisible(player), $"{name}: sword is visible again after climbing");
            for (int i = 0; i < 60 && !player.Grounded; i++)
                yield return null;
            yield return 0.3f;
            var p = player.transform.position;
            var flat = new Vector2(p.x - to.x, p.z - to.z).magnitude;
            Check(flat < 0.45f && Mathf.Abs(p.y - to.y) < 0.3f, $"{name}: ends at {to}", $"actual {p}");
            Check(player.Grounded && player.HasControl, $"{name}: on its feet with control back");
            if (name == "across" || name == "back")
                Check(low > 0.5f, $"{name}: never drops into the pit", $"min y > 0.5, actual {low:F2}");
            Shot($"{name}_end");
            Check(combat == null || combat.HeldId(Hand.Right) == "sword", $"{name}: sword back in hands", "sword, actual " + combat?.HeldId(Hand.Right));
        }
    }
}
