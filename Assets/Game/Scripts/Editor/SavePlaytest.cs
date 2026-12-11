using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Inventory;
using ColorsAction.Save;
using ColorsAction.States;
using ColorsAction.UI;
using ColorsAction.WorldTime;
using GameCore.Fsm;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон сохранений на VerticalSlice3 в несколько запусков Play Mode (сохранение — во временной папке
    /// Temp/SavePlaytest, файл игрока не трогается):
    /// 1) новая игра: в меню только «Новая игра», персонаж сидит; подобрать меч, открыть срезку, отдохнуть у костра 1,
    ///    поставить ночь, записать; 2) «Продолжить» первым, персонаж у костра и спит, меч на земле, подобранного меча нет на
    ///    постаменте, срезка открыта; после старта меч в руках; поставить день; 3) днём опирается на меч, кадр подбора;
    ///    4) «Новая игра» с подтверждением: мир перезапущен, сохранение новое, без меча.
    /// Меню: ColorsAction → Debug → Run Save Playtest (вне Play Mode). Итог — <c>Logs/save_playtest_result.txt</c>,
    /// кадры — Temp/SavePlaytest_&lt;время&gt;.
    /// </summary>
    public static class SavePlaytest
    {
        private const string Level = "VoxelLevels/VerticalSlice3";
        private const string Pedestal = "weaponpedestal_1";
        private const string Door = "shortcutdoor_1";
        private const string BonfireId = "bonfire_1";

        private static readonly PlaytestResultFile result = new PlaytestResultFile("SavePlaytest", "save_playtest_result.txt");
        private static readonly StringBuilder report = new StringBuilder();
        private static IEnumerator routine;
        private static int stage;
        private static float waitUntilReal;
        private static int waitUntilFrame;
        private static string shotDir;
        private static float savedHour;

        public static string LastReport { get; private set; } = "not run";

        private const string MutedKey = "ColorsAction.SavePlaytest.WasMuted";

        public static string SaveFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "SavePlaytest"));

        [MenuItem("ColorsAction/Debug/Run Save Playtest")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Save playtest: Play Mode is already running — stop it first");
                return;
            }

            if (Directory.Exists(SaveFolder))
                Directory.Delete(SaveFolder, true);
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "SavePlaytest_" + System.DateTime.Now.ToString("HHmmss")));
            report.Clear();
            result.Begin();
            LastReport = "running";
            // Звук выключен на время прогона и возвращается как был.
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
            EditorUtility.audioMasterMute = true;
            stage = 1;
            Enter();
        }

        private static void Enter()
        {
            LaunchOptionsStore.NextRunOverride = new LaunchOptions { Enabled = true, Level = Level, SaveFolder = SaveFolder };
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
                routine = Stage(stage);
                waitUntilFrame = Time.frameCount + 10;
                waitUntilReal = 0f;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                LaunchOptionsStore.NextRunOverride = null;
                if (routine != null)
                {
                    routine = null;
                    EditorApplication.update -= Tick;
                    EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                    result.Abort($"play mode exited during stage {stage}");
                    LastReport = "aborted";
                    EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
                    return;
                }

                if (stage > 0 && stage <= 4)
                {
                    // Следующий запуск — новой сессией с тем же сохранением.
                    EditorApplication.delayCall += Enter;
                    return;
                }

                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                Finish();
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
                return;
            if (Time.frameCount < waitUntilFrame || Time.realtimeSinceStartup < waitUntilReal)
                return;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                Check(false, $"stage {stage}: exception {e.Message}", "no exception");
                more = false;
                stage = 99;
            }

            if (more && routine.Current is int frames)
                waitUntilFrame = Time.frameCount + frames;
            if (more && routine.Current is float seconds)
                waitUntilReal = Time.realtimeSinceStartup + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            stage = stage >= 4 ? 0 : stage + 1;
            EditorApplication.ExitPlaymode();
        }

        private static void Finish()
        {
            EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"SAVE PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"SAVE PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        // ------------------------------------------------------------------ стадии

        private static IEnumerator Stage(int n)
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var r = bootstrap.Resolver;
            var fsm = r.Resolve<StateMachine>();
            var session = r.Resolve<GameSession>();
            var saves = r.Resolve<SaveService>();
            var clock = r.Resolve<WorldClock>();
            var stageView = bootstrap.GetComponent<MainMenuStage>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var combat = player.GetComponent<PlayerCombat>();
            yield return 0.5f;
            var menu = fsm.Current as MainMenuState;
            Check(menu != null, $"stage {n}: starts in the main menu", "MainMenuState");
            if (menu == null)
                yield break;
            Check(saves.Enabled, $"stage {n}: saves are on (test folder)");

            switch (n)
            {
                case 1:
                {
                    Check(menu.Screen.Items.SequenceEqual(new[] { MainMenuItem.NewGame, MainMenuItem.Settings, MainMenuItem.Quit }),
                        "no save: only «Новая игра»", string.Join(",", menu.Screen.Items));
                    Check(stageView.Posture == MainMenuStage.MenuPose.Sit, "no save: sits at the spawn", stageView.Posture.ToString());
                    menu.Screen.Confirm();
                    yield return 2f;
                    Check(fsm.Current is PlayState, "new game: in game");
                    Check(File.Exists(Path.Combine(SaveFolder, SaveFile.FileName)), "new game is saved at once");
                    var pedestal = Pickup.All.FirstOrDefault(p => p.SaveId == Pedestal);
                    Check(pedestal != null, $"sword pedestal {Pedestal} is there");
                    if (pedestal != null)
                        Check(pedestal.TryTake(), "sword picked up");
                    session.OpenedShortcuts.Add(Door);
                    session.LastBonfire = BonfireId;
                    clock.Restore(22f, 2);
                    // меч раскрывает зону: на отлёт камеры время стоит (он начинается не сразу), автосейв пишет после него
                    var cinematicSeen = false;
                    for (var w = 0; w < 100 && saves.Writes < 2; w++)
                    {
                        cinematicSeen |= GameTimeScale.Cinematic;
                        yield return 0.2f;
                    }

                    Check(saves.Writes >= 2, $"autosave wrote the changes ({saves.Writes} writes, fly-out {cinematicSeen}, cinematic now {GameTimeScale.Cinematic}, paused {GameTimeScale.Paused}, scale {Time.timeScale}, state {fsm.Current?.GetType().Name})");
                    saves.SaveNow();
                    savedHour = clock.Hour;
                    break;
                }
                case 2:
                {
                    Check(menu.Screen.Items.Count == 4 && menu.Screen.Items[0] == MainMenuItem.Continue && menu.Screen.Items[1] == MainMenuItem.NewGame,
                        "save: «Продолжить» first, «Новая игра» second", string.Join(",", menu.Screen.Items));
                    Check(ButtonsInsidePanel(out var fit), "menu window grows to fit 4 buttons", fit);
                    // Кадр с интерфейсом (пишется, только если окно Game рисуется).
                    Directory.CreateDirectory(shotDir);
                    ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, "0_menu_ui.png"));
                    var bonfire = Object.FindObjectsByType<Bonfire>().FirstOrDefault(b => b.Id == BonfireId);
                    var near = bonfire != null ? Vector3.Distance(Flat(bonfire.transform.position), Flat(player.transform.position)) : 99f;
                    Check(near < 2f, $"wakes at {BonfireId} ({near:0.00} m)", "< 2 m");
                    Check(session.Inventory.HasWeapon("sword") && session.Inventory.Active?.Id == "sword", "sword restored in hands");
                    Check(Pickup.All.All(p => p.SaveId != Pedestal), "the picked sword is gone from its pedestal");
                    var door = Object.FindObjectsByType<ShortcutDoor>().FirstOrDefault(d => d.Ids.Contains(Door));
                    Check(door != null && door.IsOpen, "shortcut stays open");
                    Check(Mathf.Abs(clock.Hour - savedHour) < 0.01f && clock.Day == 2, $"time restored ({clock.Hour:0.00} of {savedHour:0.00}, day {clock.Day})");
                    Check(stageView.Posture == MainMenuStage.MenuPose.Sleep, "night: sleeps", stageView.Posture.ToString());
                    yield return 1.5f;
                    Check(combat.GroundWeight > 0.99f, "night: weapons lie on the ground", combat.GroundWeight.ToString("0.00"));
                    var zs = stageView.GetComponentInChildren<SleepZs>();
                    Check(zs != null && zs.Visible > 0, "night: Z letters rise over the sleeper", zs != null ? zs.Visible + " letters" : "no SleepZs");
                    Shot("1_night_sleep");
                    // Кадры для гифки с буквами Z.
                    for (var i = 0; i < 30; i++)
                    {
                        Shot($"zz_{i:00}");
                        yield return 0.1f;
                    }

                    menu.StartGame();
                    yield return 0.55f;
                    Shot("2_night_wakeup");
                    yield return 1.5f;
                    yield return 1.5f;
                    Check(zs == null || zs.Visible == 0, "after waking no Z letters are left", zs != null ? zs.Visible + " letters" : "-");
                    Check(combat.GroundWeight <= 0f && combat.HeldId(Hand.Right) == "sword", "after the pull-back the sword is in hands",
                        $"ground {combat.GroundWeight:0.00}, held {combat.HeldId(Hand.Right)}");
                    clock.Restore(12f, 3);
                    saves.SaveNow();
                    break;
                }
                case 3:
                {
                    Check(stageView.Posture == MainMenuStage.MenuPose.Lean, "day: leans on the sword", stageView.Posture.ToString());
                    yield return 1.5f;
                    Shot("3_day_lean");
                    menu.StartGame();
                    yield return 0.5f;
                    Shot("4_day_pickup");
                    yield return 1.5f;
                    Check(combat.GroundWeight <= 0f && combat.HeldId(Hand.Right) == "sword", "day: sword back in hands");
                    break;
                }
                case 4:
                {
                    var vm = menu.Screen;
                    vm.Hover(1);
                    vm.Confirm();
                    Check(vm.Page.Value == MainMenuPage.ConfirmNewGame, "new game over a save asks first");
                    yield return 0.3f;
                    Shot("5_confirm");
                    vm.Hover(1);
                    Check(vm.Selected == MainMenuItem.ConfirmYes, "«Да» selected");
                    vm.Confirm();
                    yield return 2.5f;
                    // Сцена перезапущена: всё — заново.
                    bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
                    r = bootstrap.Resolver;
                    fsm = r.Resolve<StateMachine>();
                    session = r.Resolve<GameSession>();
                    Check(fsm.Current is PlayState, "restarted straight into the game", fsm.Current?.GetType().Name);
                    Check(!session.Inventory.HasWeapon("sword"), "fresh world: no sword");
                    Check(Pickup.All.Any(p => p.SaveId == Pedestal), "fresh world: the sword is back on its pedestal");
                    Check(session.OpenedShortcuts.Count == 0, "fresh world: shortcuts closed");
                    var text = File.Exists(Path.Combine(SaveFolder, SaveFile.FileName)) ? File.ReadAllText(Path.Combine(SaveFolder, SaveFile.FileName)) : "";
                    Check(text.Length > 0 && !text.Contains("\"sword\""), "the new save has no sword");
                    break;
                }
            }
        }

        /// <summary>Все кнопки главной страницы меню внутри окна (по низу последней кнопки).</summary>
        private static bool ButtonsInsidePanel(out string detail)
        {
            detail = "no menu";
            var view = Object.FindAnyObjectByType<MainMenuView>();
            var page = view != null ? view.transform.Find("MainPage") as RectTransform : null;
            var buttons = page != null ? page.Find("Buttons") : null;
            if (buttons == null)
                return false;
            var corners = new Vector3[4];
            page.GetWorldCorners(corners);
            var panelBottom = corners[0].y;
            var lowest = float.MaxValue;
            foreach (RectTransform b in buttons)
            {
                if (!b.gameObject.activeSelf)
                    continue;
                b.GetWorldCorners(corners);
                lowest = Mathf.Min(lowest, corners[0].y);
            }

            detail = $"panel bottom {panelBottom:0}, lowest button bottom {lowest:0}";
            return lowest > panelBottom;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>Кадр игровой камеры в PNG (без интерфейса): рендер в свою текстуру — ScreenCapture не пишет без фокуса.</summary>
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
    }
}
