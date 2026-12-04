using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.States;
using ColorsAction.UI;
using ColorsAction.WorldTime;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Меню паузы: кнопки у левого края, справа схема управления — клавиатура с мышью, после переключения на геймпад — геймпад Xbox,
    /// с виртуальным DualShock 4 — геймпад PlayStation.
    /// Меню: ColorsAction → Debug → Run Pause Controls Playtest. Снимки — <c>Temp/PauseControls/&lt;метка&gt;/</c>,
    /// итог — <c>Logs/pause_controls_playtest_result.txt</c>. Звук на время прогона выключен.
    /// </summary>
    public static class PauseControlsPlaytest
    {
        private const string LabelKey = "ColorsAction.PauseControls.Label";
        private const string MutedKey = "ColorsAction.PauseControls.WasMuted";
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("PauseControlsPlaytest", "pause_controls_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Pause Controls Playtest")]
        public static void RunMenu() => RunFresh("current");

        /// <param name="label">Подпапка снимков (например, before / after).</param>
        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Pause controls playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            var saves = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "PauseControlsSave"));
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            var options = new LaunchOptions { Enabled = true, SaveFolder = saves, Experience = 0 };
            LaunchOptionsStore.NextRunOverride = options;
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
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"PAUSE CONTROLS PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"PAUSE CONTROLS PLAYTEST FAILED ({failures}/{result.Total})\n")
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

        private static void Shot(string name)
        {
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "PauseControls", SessionState.GetString(LabelKey, "current")));
            Directory.CreateDirectory(dir);
            // Как в TextScreensPlaytest: камера в текстуру, оверлейные холсты на кадр — в ScreenSpaceCamera.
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
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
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

        /// <summary>Подписи выносок целиком внутри окна (с отступом под рамку).</summary>
        private static void CheckInside(ControlsScheme scheme, Transform device, string what)
        {
            Canvas.ForceUpdateCanvases();
            var panel = (RectTransform)scheme.transform;
            const float border = 26f;
            var r = panel.rect;
            var inner = new Rect(r.xMin + border, r.yMin + border, r.width - 2 * border, r.height - 2 * border);
            var corners = new Vector3[4];
            var outside = new System.Collections.Generic.List<string>();
            foreach (RectTransform t in device.GetComponentsInChildren<RectTransform>())
            {
                if (!t.name.StartsWith("Callout_"))
                    continue;
                t.GetWorldCorners(corners);
                foreach (var c in corners)
                {
                    var local = panel.InverseTransformPoint(c);
                    if (!inner.Contains(new Vector2(local.x, local.y)))
                    {
                        outside.Add(t.name);
                        break;
                    }
                }
            }

            Check(outside.Count == 0, $"{what}: callouts inside the panel, outside: {string.Join(", ", outside)}", "none");
        }

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var fsm = bootstrap.Host.States;
            var stage = Object.FindAnyObjectByType<MainMenuStage>();
            var input = Object.FindAnyObjectByType<GameInput>();
            yield return 60;
            if (!(fsm.Current is MainMenuState menu))
            {
                Check(false, $"starts in the main menu: {fsm.Current?.GetType().Name}", "MainMenuState");
                yield break;
            }

            var mainMenuControls = Object.FindAnyObjectByType<ControlsScheme>(FindObjectsInactive.Include);
            Check(mainMenuControls == null || !mainMenuControls.gameObject.activeInHierarchy, "main menu has no controls scheme", "hidden");
            menu.StartGame();
            var frames = 0;
            while ((stage != null && stage.Weight > 0f || !(fsm.Current is PlayState)) && frames < 900)
            {
                yield return 1;
                frames++;
            }

            yield return 60;
            Check(fsm.SetState<ColorsAction.States.PauseState>(), "pause opens");
            yield return 60;
            var scheme = Object.FindAnyObjectByType<ControlsScheme>(FindObjectsInactive.Exclude);
            Check(scheme != null, "pause shows the controls scheme", "visible");
            if (scheme == null)
                yield break;
            var keyboard = scheme.transform.Find("KeyboardMouse");
            var gamepad = scheme.transform.Find("Gamepad");
            Check(keyboard != null && keyboard.gameObject.activeSelf && gamepad != null && !gamepad.gameObject.activeSelf, "keyboard scheme shown", "keyboard");
            var main = GameObject.Find("MainPage");
            if (main != null)
            {
                var r = (RectTransform)main.transform;
                Check(r.anchorMin.x == 0f && r.anchoredPosition.x <= 80f, $"menu buttons at the left edge: x={r.anchoredPosition.x}", "<= 80");
            }

            Shot("01_keyboard");
            CheckInside(scheme, keyboard, "keyboard");

            var set = typeof(GameInput).GetMethod("SetGamepad", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            set?.Invoke(input, new object[] { true });
            // Виртуальный обычный геймпад (не DualShock) — текущий, даже если к ПК подключён настоящий DualSense: схема Xbox.
            var xboxPad = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>();
            xboxPad.MakeCurrent();
            yield return 30;
            Check(gamepad.gameObject.activeSelf && !keyboard.gameObject.activeSelf, "gamepad scheme after switching device", "gamepad");
            Shot("02_gamepad");
            CheckInside(scheme, gamepad, "gamepad");

            // Геймпад PlayStation: виртуальный DualShock 4 становится текущим — GameInput.GamepadFamily = "ps".
            var ps = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.DualShock.DualShock4GamepadHID>();
            ps.MakeCurrent();
            yield return 30;
            var gamepadPs = scheme.transform.Find("GamepadPS");
            Check(input.GamepadFamily == "ps", $"gamepad family after DualShock: {input.GamepadFamily}", "ps");
            Check(gamepadPs != null && gamepadPs.gameObject.activeSelf && !gamepad.gameObject.activeSelf && !keyboard.gameObject.activeSelf,
                "PlayStation scheme for DualShock", "GamepadPS");
            Shot("03_gamepad_ps");
            if (gamepadPs != null)
                CheckInside(scheme, gamepadPs, "gamepad PS");
            UnityEngine.InputSystem.InputSystem.RemoveDevice(ps);
            xboxPad.MakeCurrent();
            yield return 10;
            Check(gamepad.gameObject.activeSelf && (gamepadPs == null || !gamepadPs.gameObject.activeSelf), "Xbox scheme again after DualShock removed", "Gamepad");

            // Альтернативная схема геймпада (настройки): другие выноски и кнопки в подсказках, файл настроек не пишется.
            var platform = new GamePlatform();
            // Настройки игрока могут быть любыми (вторая схема, свободная камера): проверки идут от явной основной схемы,
            // в конце настройки возвращаются как были.
            var before = GamePlatform.Current.Clone();
            var mainSettings = before.Clone();
            mainSettings.PadScheme = ColorsAction.Settings.PadScheme.Main;
            mainSettings.FreeCamera = false;
            var altSettings = mainSettings.Clone();
            altSettings.PadScheme = ColorsAction.Settings.PadScheme.Alternative;
            platform.ApplySettings(altSettings, false);
            yield return 10;
            var altGroup = gamepad.Find("Callouts_Alt");
            var mainGroup = gamepad.Find("Callouts_Main");
            Check(altGroup != null && altGroup.gameObject.activeSelf && mainGroup != null && !mainGroup.gameObject.activeSelf,
                "alternative scheme callouts shown", "Callouts_Alt");
            string Pad(UnityEngine.InputSystem.InputAction a) => string.Join(",", input.ControlPaths(a, true));
            Check(Pad(input.Run) == "<Gamepad>/leftTrigger" && Pad(input.Interact) == "<Gamepad>/leftShoulder"
                  && Pad(input.Secondary) == "<Gamepad>/rightShoulder" && Pad(input.UseItem) == "<Gamepad>/buttonWest"
                  && Pad(input.CameraLeft) == "<Gamepad>/rightStick",
                $"alt bindings: run={Pad(input.Run)} interact={Pad(input.Interact)} block={Pad(input.Secondary)} use={Pad(input.UseItem)} cam={Pad(input.CameraLeft)}",
                "LT, LB, RB, X, right stick");
            Shot("04_gamepad_alt");
            CheckInside(scheme, gamepad, "gamepad alt");
            var ps2 = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.DualShock.DualShock4GamepadHID>();
            ps2.MakeCurrent();
            yield return 30;
            Shot("05_gamepad_ps_alt");
            if (gamepadPs != null)
                CheckInside(scheme, gamepadPs, "gamepad PS alt");
            UnityEngine.InputSystem.InputSystem.RemoveDevice(ps2);
            xboxPad.MakeCurrent();
            // «Тип 3»: кнопки как у «Тип 2», D-pad влево-вправо — камера, у слотов 2 и 4 кнопки нет, свои выноски.
            var thirdSettings = mainSettings.Clone();
            thirdSettings.PadScheme = ColorsAction.Settings.PadScheme.Third;
            platform.ApplySettings(thirdSettings, false);
            yield return 10;
            Check(Pad(input.CameraLeft) == "<Gamepad>/dpad/left" && Pad(input.CameraRight) == "<Gamepad>/dpad/right"
                  && Pad(input.QuickItems[0]) == "<Gamepad>/dpad/up" && Pad(input.QuickItems[1]) == "" && Pad(input.QuickItems[2]) == "<Gamepad>/dpad/down"
                  && Pad(input.QuickItems[3]) == "" && Pad(input.Secondary) == "<Gamepad>/rightShoulder" && Pad(input.UseItem) == "<Gamepad>/buttonWest",
                $"type 3 bindings: cam={Pad(input.CameraLeft)}/{Pad(input.CameraRight)} items={Pad(input.QuickItems[0])},{Pad(input.QuickItems[1])},{Pad(input.QuickItems[2])},{Pad(input.QuickItems[3])} block={Pad(input.Secondary)} use={Pad(input.UseItem)}",
                "dpad left/right, up+down only, RB, X");
            Check(!input.StickTurnsCamera && input.AltPadScheme && input.DpadCameraScheme, "type 3 flags: stick aims, type 2 buttons", "flags");
            var thirdGroup = gamepad.Find("Callouts_Third");
            Check(thirdGroup != null && thirdGroup.gameObject.activeSelf && !gamepad.Find("Callouts_Alt").gameObject.activeSelf
                  && !gamepad.Find("Callouts_Main").gameObject.activeSelf, "type 3 callouts shown", "Callouts_Third");
            Shot("05b_gamepad_type3");
            CheckInside(scheme, gamepad, "gamepad type 3");
            var ps3 = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.DualShock.DualShock4GamepadHID>();
            ps3.MakeCurrent();
            yield return 30;
            Shot("05c_gamepad_ps_type3");
            if (gamepadPs != null)
                CheckInside(scheme, gamepadPs, "gamepad PS type 3");
            UnityEngine.InputSystem.InputSystem.RemoveDevice(ps3);
            xboxPad.MakeCurrent();
            yield return 10;

            platform.ApplySettings(mainSettings, false);
            yield return 10;
            Check(Pad(input.Run) == "<Gamepad>/leftStickPress" && Pad(input.UseItem) == "" && Pad(input.Interact) == "<Gamepad>/buttonWest",
                $"main bindings back: run={Pad(input.Run)} use='{Pad(input.UseItem)}' interact={Pad(input.Interact)}", "L3, none, X");
            Check(Pad(input.QuickItems[1]) == "<Gamepad>/dpad/right" && Pad(input.CameraLeft) == "<Gamepad>/rightShoulder",
                $"main: slot 2 on dpad right again, camera on RB: {Pad(input.QuickItems[1])}, {Pad(input.CameraLeft)}", "dpad right, RB");
            UnityEngine.InputSystem.InputSystem.RemoveDevice(xboxPad);
            set?.Invoke(input, new object[] { false });
            yield return 5;

            // Клавиатура во второй схеме: перекат на Shift (удержание — бег), Alt и отдельного бега нет; выноски Alt.
            string Keys(UnityEngine.InputSystem.InputAction a) => string.Join(",", input.ControlPaths(a, false));
            platform.ApplySettings(mainSettings, false);
            yield return 10;
            Check(Keys(input.Roll) == "<Keyboard>/leftAlt" && Keys(input.Run) == "<Keyboard>/leftShift",
                $"keyboard main: roll={Keys(input.Roll)} run={Keys(input.Run)}", "LeftAlt, LeftShift");
            platform.ApplySettings(altSettings, false);
            yield return 10;
            Check(Keys(input.Roll) == "<Keyboard>/leftShift" && Keys(input.Run) == "",
                $"keyboard alt: roll={Keys(input.Roll)} run='{Keys(input.Run)}'", "LeftShift, none");
            var kbAlt = keyboard.Find("Callouts_Alt");
            var kbMain = keyboard.Find("Callouts_Main");
            Check(kbAlt != null && kbAlt.gameObject.activeSelf && kbMain != null && !kbMain.gameObject.activeSelf,
                "keyboard alt callouts shown", "Callouts_Alt");
            Shot("06_keyboard_alt");
            CheckInside(scheme, keyboard, "keyboard alt");

            // Свободная камера: выноска Q/E скрыта, выноска мыши видна.
            var freeSettings = mainSettings.Clone();
            freeSettings.FreeCamera = true;
            platform.ApplySettings(freeSettings, false);
            yield return 10;
            var kbFixed = keyboard.Find("Callouts_FixedCamera");
            var kbFree = keyboard.Find("Callouts_FreeCamera");
            Check(Keys(input.Roll) == "<Keyboard>/leftAlt" && Keys(input.Run) == "<Keyboard>/leftShift",
                $"keyboard main back: roll={Keys(input.Roll)} run={Keys(input.Run)}", "LeftAlt, LeftShift");
            Check(kbFixed != null && !kbFixed.gameObject.activeSelf && kbFree != null && kbFree.gameObject.activeSelf,
                "free camera: Q/E callout hidden, mouse shown", "FreeCamera only");
            Shot("07_keyboard_free");
            platform.ApplySettings(mainSettings, false);
            yield return 10;
            Check(kbFixed != null && kbFixed.gameObject.activeSelf, "Q/E callout back without free camera", "FixedCamera");
            platform.ApplySettings(before, false);
            yield return 5;
            fsm.SetState<PlayState>();
            yield return 10;
        }
    }
}
