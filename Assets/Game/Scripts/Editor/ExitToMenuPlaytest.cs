using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.States;
using ColorsAction.UI;
using GameCore.Fsm;
using UnityEditor;
using UnityEngine;
using PauseState = ColorsAction.States.PauseState;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Пауза → «Выход в главное меню» на VerticalSlice3 (сохранение — во временной папке Temp/ExitToMenuSave, файл игрока не
    /// трогается): новая игра с двумя оружиями (кадр HUD с кружком предыдущего оружия — рамка с толстым ободом), костёр 1 — последний; инвентарь и пауза прячут боевой интерфейс; в паузе вместо «Выход» —
    /// «Выход в главное меню»; после него мир перезапущен, главное меню с «Продолжить» первым, персонаж у костра 1.
    /// Меню: ColorsAction → Debug → Run Exit To Menu Playtest (вне Play Mode). Итог — <c>Logs/exit_to_menu_playtest_result.txt</c>,
    /// кадры — Temp/ExitToMenu_&lt;время&gt;. Звук на время прогона выключен; в конце Play Mode закрывается.
    /// </summary>
    public static class ExitToMenuPlaytest
    {
        private const string Level = "VoxelLevels/VerticalSlice3";
        private const string BonfireId = "bonfire_1";
        private const string MutedKey = "ColorsAction.ExitToMenuPlaytest.WasMuted";

        private static readonly PlaytestResultFile result = new PlaytestResultFile("ExitToMenuPlaytest", "exit_to_menu_playtest_result.txt");
        private static readonly StringBuilder report = new StringBuilder();
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static string shotDir;

        public static string LastReport { get; private set; } = "not run";

        public static string SaveFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ExitToMenuSave"));

        [MenuItem("ColorsAction/Debug/Run Exit To Menu Playtest")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Exit to menu playtest: Play Mode is already running — stop it first");
                return;
            }

            if (Directory.Exists(SaveFolder))
                Directory.Delete(SaveFolder, true);
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ExitToMenu_" + System.DateTime.Now.ToString("HHmmss")));
            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true, Level = Level, SaveFolder = SaveFolder,
                // Два оружия: в HUD виден и кружок предыдущего (кадр 0_hud).
                Weapons = new System.Collections.Generic.List<StartWeapon>
                {
                    new StartWeapon { Item = "sword" },
                    new StartWeapon { Item = "shotgun" }
                }
            };
            LastReport = "starting";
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
                if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                    PlayModeStepper.Enable();
                report.Clear();
                result.Begin();
                LastReport = "running";
                routine = Sequence();
                waitUntil = Time.frameCount + 10;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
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

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil)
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
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"EXIT TO MENU PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"EXIT TO MENU PLAYTEST FAILED ({failures}/{result.Total})\n")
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

        private static float HudAlpha()
        {
            var hud = Object.FindAnyObjectByType<Hud>();
            var group = hud != null ? hud.GetComponent<CanvasGroup>() : null;
            return group != null ? group.alpha : -1f;
        }

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var fsm = bootstrap.Resolver.Resolve<StateMachine>();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var stage = bootstrap.GetComponent<MainMenuStage>();
            yield return 60;
            if (!(fsm.Current is MainMenuState menu))
            {
                Check(false, $"starts in the main menu: {fsm.Current?.GetType().Name}", "MainMenuState");
                yield break;
            }

            menu.StartGame();
            var frames = 0;
            while ((stage != null && stage.Weight > 0f || !(fsm.Current is PlayState)) && frames < 900)
            {
                yield return 1;
                frames++;
            }

            yield return 30;
            Check(fsm.Current is PlayState, "new game: in game", fsm.Current?.GetType().Name);
            session.LastBonfire = BonfireId;
            Check(HudAlpha() > 0.99f, $"in game the combat HUD is shown (alpha {HudAlpha():0.00})", "1");
            var inv = session.Inventory;
            var other = inv.Weapons.FirstOrDefault(w => w != inv.Active);
            if (other != null)
                inv.SetActive(other);
            yield return 20;
            var hud = Object.FindAnyObjectByType<Hud>();
            Check(hud != null && hud.PreviousWeaponShown != null, $"HUD shows the previous-weapon circle: {hud?.PreviousWeaponShown ?? "hidden"}", "shown");
            var frame = hud != null && hud.PreviousWeaponRect != null ? hud.PreviousWeaponRect.GetComponent<UnityEngine.UI.Image>() : null;
            Check(frame != null && frame.sprite != null && frame.sprite.name.StartsWith("WeaponCircleSmall"),
                $"previous-weapon circle uses the thick-rim frame: {frame?.sprite?.name ?? "none"}", "WeaponCircleSmall");
            Shot("0_hud");

            // Инвентарь прячет HUD, после закрытия он возвращается.
            Check(fsm.SetState<InventoryState>(), "inventory opens");
            yield return 30;
            Check(HudAlpha() < 0.01f, $"inventory hides the combat HUD (alpha {HudAlpha():0.00})", "0");
            Check(fsm.SetState<PlayState>(), "inventory closes");
            yield return 30;
            Check(HudAlpha() > 0.99f, $"after the inventory the HUD is back (alpha {HudAlpha():0.00})", "1");

            Check(fsm.SetState<PauseState>(), "pause opens");
            yield return 30;
            Check(HudAlpha() < 0.01f, $"pause hides the combat HUD (alpha {HudAlpha():0.00})", "0");
            var pause = ((PauseState)fsm.Current).Screen;
            Check(pause.Items.SequenceEqual(new[] { MainMenuItem.Resume, MainMenuItem.Settings, MainMenuItem.ExitToMenu }),
                "pause: «Продолжить», «Настройки», «Выход в главное меню»", string.Join(",", pause.Items));
            Check(pause.Label(MainMenuItem.ExitToMenu) == "Выход в главное меню", "label from ru.json", pause.Label(MainMenuItem.ExitToMenu));
            pause.Hover(pause.Items.Count - 1);
            yield return 10;
            Shot("1_pause");
            pause.Confirm();

            // Шторка, перезапуск сцены: ждём новое главное меню.
            frames = 0;
            MainMenuState again = null;
            while (frames < 1200)
            {
                yield return 1;
                frames++;
                var b = Object.FindAnyObjectByType<GameBootstrap>();
                if (b != null && b != bootstrap && b.Host?.States.Current is MainMenuState m)
                {
                    bootstrap = b;
                    again = m;
                    break;
                }
            }

            Check(again != null, "the world reloads into the main menu", "MainMenuState");
            if (again == null)
                yield break;
            yield return 90;
            Check(again.Screen.Items.Count > 0 && again.Screen.Items[0] == MainMenuItem.Continue,
                "menu: «Продолжить» first", string.Join(",", again.Screen.Items));
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bonfire = Object.FindObjectsByType<Bonfire>().FirstOrDefault(b => b.Id == BonfireId);
            var near = bonfire != null && player != null ? Vector3.Distance(Flat(bonfire.transform.position), Flat(player.transform.position)) : 99f;
            Check(near < 2f, $"the save puts the player at {BonfireId} ({near:0.00} m)", "< 2 m");
            Check(!ScreenFade.Visible, "the fade is gone over the menu");
            Shot("2_main_menu");
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>Кадр камеры с интерфейсом: оверлейные холсты на кадр — в ScreenSpaceCamera.</summary>
        private static void Shot(string name)
        {
            Directory.CreateDirectory(shotDir);
            var cam = Camera.main;
            if (cam == null)
                return;
            var switched = new System.Collections.Generic.List<Canvas>();
            foreach (var c in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
            {
                if (!c.isRootCanvas || c.renderMode != RenderMode.ScreenSpaceOverlay)
                    continue;
                c.renderMode = RenderMode.ScreenSpaceCamera;
                c.worldCamera = cam;
                c.planeDistance = cam.nearClipPlane + 0.3f;
                switched.Add(c);
            }

            const int w = 1920, h = 1080;
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                Canvas.ForceUpdateCanvases();
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
                foreach (var c in switched)
                {
                    c.renderMode = RenderMode.ScreenSpaceOverlay;
                    c.worldCamera = null;
                }
            }
        }
    }
}
