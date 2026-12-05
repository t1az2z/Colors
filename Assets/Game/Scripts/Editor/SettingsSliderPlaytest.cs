using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.States;
using ColorsAction.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Меню настроек мышью: щелчок по полосе громкости ставит значение, перетаскивание двигает его, щелчок по полосе
    /// не листает значение ещё и как щелчок по строке; стрелки ‹ › попадают под мышь в своих местах; стрелки клавиатуры
    /// / геймпада по-прежнему листают значение. События мыши — через лучи EventSystem в настоящие точки экрана.
    /// Меню: ColorsAction → Debug → Run Settings Slider Playtest. Снимки — <c>Temp/SettingsSlider/&lt;метка&gt;/</c>,
    /// итог — <c>Logs/settings_slider_playtest_result.txt</c>. Звук выключен; settings.json игрока сохраняется и возвращается.
    /// </summary>
    public static class SettingsSliderPlaytest
    {
        private const string LabelKey = "ColorsAction.SettingsSlider.Label";
        private const string MutedKey = "ColorsAction.SettingsSlider.WasMuted";
        private const string BackupKey = "ColorsAction.SettingsSlider.Backup";
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("SettingsSliderPlaytest", "settings_slider_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        private static string SettingsFile => Path.Combine(Application.persistentDataPath, "settings.json");

        [MenuItem("ColorsAction/Debug/Run Settings Slider Playtest")]
        public static void RunMenu() => RunFresh("current");

        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Settings slider playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            // Настройки игрока не должны пострадать: копия файла, вернётся при выходе из Play Mode.
            SessionState.SetString(BackupKey, File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile) : "\u0000none");
            var saves = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "SettingsSliderSave"));
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            LaunchOptionsStore.NextRunOverride = new LaunchOptions { Enabled = true, SaveFolder = saves, Experience = 0 };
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
                var backup = SessionState.GetString(BackupKey, null);
                if (backup == "\u0000none")
                {
                    if (File.Exists(SettingsFile))
                        File.Delete(SettingsFile);
                }
                else if (backup != null)
                {
                    File.WriteAllText(SettingsFile, backup);
                }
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
            LastReport = (failures == 0 ? $"SETTINGS SLIDER PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"SETTINGS SLIDER PLAYTEST FAILED ({failures}/{result.Total})\n")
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
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "SettingsSlider", SessionState.GetString(LabelKey, "current")));
            Directory.CreateDirectory(dir);
            var cam = Camera.main;
            if (cam == null)
                return;
            var switched = new List<Canvas>();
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

        /// <summary>Точка экрана внутри прямоугольника (u, v — доли 0..1 по ширине и высоте).</summary>
        private static Vector2 ScreenPoint(RectTransform rect, float u, float v)
        {
            var r = rect.rect;
            var world = rect.TransformPoint(new Vector3(r.xMin + r.width * u, r.yMin + r.height * v, 0f));
            return RectTransformUtility.WorldToScreenPoint(null, world);
        }

        /// <summary>Верхний объект под мышью в точке экрана (как у настоящего курсора).</summary>
        private static GameObject HitAt(Vector2 screen)
        {
            var events = EventSystem.current;
            if (events == null)
                return null;
            var hits = new List<RaycastResult>();
            events.RaycastAll(new PointerEventData(events) { position = screen }, hits);
            return hits.Count > 0 ? hits[0].gameObject : null;
        }

        private static PointerEventData Pointer(Vector2 screen, GameObject hit) =>
            new PointerEventData(EventSystem.current)
            {
                position = screen,
                button = PointerEventData.InputButton.Left,
                pointerCurrentRaycast = new RaycastResult { gameObject = hit, screenPosition = screen },
                pointerPressRaycast = new RaycastResult { gameObject = hit, screenPosition = screen },
            };

        /// <summary>Щелчок как у StandaloneInputModule: нажатие, отпускание и щелчок по обработчикам над объектом под мышью.</summary>
        private static void Click(Vector2 screen)
        {
            var hit = HitAt(screen);
            if (hit == null)
                return;
            var data = Pointer(screen, hit);
            var down = ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            var clickTarget = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
            var up = down != null ? down : clickTarget;
            if (up != null)
                ExecuteEvents.Execute(up, data, ExecuteEvents.pointerUpHandler);
            if (clickTarget != null && (down == null || down == clickTarget))
                ExecuteEvents.Execute(clickTarget, data, ExecuteEvents.pointerClickHandler);
        }

        /// <summary>Нажать в точке и протащить до другой точки (событиями перетаскивания).</summary>
        private static void Drag(Vector2 from, Vector2 to)
        {
            var hit = HitAt(from);
            if (hit == null)
                return;
            var data = Pointer(from, hit);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            var dragTarget = ExecuteEvents.GetEventHandler<IDragHandler>(hit);
            if (dragTarget == null)
                return;
            data.pointerDrag = dragTarget;
            ExecuteEvents.Execute(dragTarget, data, ExecuteEvents.initializePotentialDrag);
            ExecuteEvents.Execute(dragTarget, data, ExecuteEvents.beginDragHandler);
            for (int i = 1; i <= 4; i++)
            {
                data.position = Vector2.Lerp(from, to, i / 4f);
                ExecuteEvents.Execute(dragTarget, data, ExecuteEvents.dragHandler);
            }

            ExecuteEvents.Execute(dragTarget, data, ExecuteEvents.endDragHandler);
            ExecuteEvents.Execute(dragTarget, data, ExecuteEvents.pointerUpHandler);
        }

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var fsm = bootstrap.Host.States;
            yield return 60;
            if (!(fsm.Current is MainMenuState menu) || menu.Screen == null)
            {
                Check(false, $"starts in the main menu: {fsm.Current?.GetType().Name}", "MainMenuState");
                yield break;
            }

            var vm = menu.Screen;
            vm.Click(vm.Items.ToList().IndexOf(MainMenuItem.Settings));
            yield return 40;
            Check(vm.Page.Value == MainMenuPage.Settings, "settings page opens", "Settings");
            Check(vm.Tab.Value == SettingsTab.Game, $"opens on the Game tab: {vm.Tab.Value}", "Game");
            Shot("00_tab_game");

            // Превью схемы геймпада справа от окна на вкладке «Игра»: не налезает на окно, тип меняется сразу.
            {
                var menuView = Object.FindAnyObjectByType<MainMenuView>();
                var scheme = menuView != null ? menuView.GetComponentInChildren<ControlsScheme>(false) : null;
                var page = menuView != null ? menuView.transform.Find("SettingsPage") as RectTransform : null;
                Check(scheme != null, "controls preview shown on the Game tab", "ControlsScheme");
                if (scheme != null && page != null)
                {
                    var preview = (RectTransform)scheme.transform;
                    var pageRight = ScreenPoint(page, 1f, 0.5f).x;
                    var panelLeft = ScreenPoint(preview, 0f, 0.5f).x;
                    Check(panelLeft > pageRight, $"preview right of the settings window: window right {pageRight:0}, preview left {panelLeft:0}", "no overlap");
                    Check(ScreenPoint(preview, 1f, 0.5f).x <= Screen.width && ScreenPoint(preview, 0.5f, 1f).y <= Screen.height && ScreenPoint(preview, 0.5f, 0f).y >= 0f,
                        "preview inside the screen", "on screen");
                    var gamepadArt = scheme.transform.Find("Gamepad");
                    var psArt = scheme.transform.Find("GamepadPS");
                    var padShown = (gamepadArt != null && gamepadArt.gameObject.activeInHierarchy) || (psArt != null && psArt.gameObject.activeInHierarchy);
                    var usingPad = Object.FindAnyObjectByType<GameInput>() is GameInput gi && gi.UsingGamepad;
                    Check(padShown == usingPad, $"preview shows the current device: {(padShown ? "gamepad" : "keyboard")}", usingPad ? "gamepad" : "keyboard");

                    Shot(usingPad ? "00a_preview_gamepad" : "00a_preview_keyboard");

                    // Геймпад: превью — его схема, тип меняется сразу при выборе.
                    var gameInput = Object.FindAnyObjectByType<GameInput>();
                    var setPad = typeof(GameInput).GetMethod("SetGamepad", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    setPad?.Invoke(gameInput, new object[] { true });
                    yield return 5;
                    usingPad = gameInput != null && gameInput.UsingGamepad;
                    padShown = (gamepadArt != null && gamepadArt.gameObject.activeInHierarchy) || (psArt != null && psArt.gameObject.activeInHierarchy);
                    Check(padShown, "on gamepad the preview shows the gamepad", "gamepad");
                    var scheme0 = vm.Settings.PadScheme;
                    vm.Change(SettingsRow.PadScheme, 1);
                    yield return 10;
                    var alt = vm.Settings.PadScheme == ColorsAction.Settings.PadScheme.Alternative;
                    var altGroup = scheme.GetComponentsInChildren<Transform>(false).Any(t => t.name == "Callouts_Alt");
                    Check(!usingPad || altGroup == alt, $"preview follows the choice: {vm.Settings.PadScheme}, alt callouts {(altGroup ? "shown" : "hidden")}", alt ? "Alt" : "Main");
                    Shot(alt ? "00b_scheme_type2" : "00b_scheme_type1");
                    vm.Change(SettingsRow.PadScheme, -1);
                    yield return 10;
                    Check(vm.Settings.PadScheme == scheme0, "scheme back to the saved one", scheme0.ToString());
                    Shot(scheme0 == ColorsAction.Settings.PadScheme.Alternative ? "00b_scheme_type2" : "00b_scheme_type1");
                    setPad?.Invoke(gameInput, new object[] { false });
                    yield return 5;
                    vm.SelectTab(SettingsTab.Video);
                    yield return 5;
                    Check(!scheme.gameObject.activeInHierarchy, "preview hidden on the Video tab", "hidden");
                    vm.SelectTab(SettingsTab.Game);
                    yield return 5;
                }
            }

            // V-Sync: включённый делает строку ограничения FPS серой (без стрелок), Unity — vSyncCount 1 и без targetFrameRate.
            {
                vm.SelectTab(SettingsTab.Video);
                yield return 10;
                var videoView = Object.FindAnyObjectByType<MainMenuView>();
                var videoRows = videoView.GetComponentsInChildren<MenuButton>(false).Where(b => b.name.StartsWith("Row")).ToList();
                var fpsIndex = vm.SettingsRows.ToList().IndexOf(SettingsRow.FrameRate);
                var fpsRow = fpsIndex >= 0 && fpsIndex < videoRows.Count ? videoRows[fpsIndex] : null;
                Check(vm.SettingsRows.Contains(SettingsRow.VSync), "V-Sync row on the Video tab", "VSync");
                Check(fpsRow != null, "FPS limit row found", "row");
                var vsync0 = vm.Settings.VSync;
                if (vsync0)
                    vm.Change(SettingsRow.VSync, 1);
                yield return 5;
                Check(QualitySettings.vSyncCount == 0 && Application.targetFrameRate == (vm.Settings.FrameRateLimit > 0 ? vm.Settings.FrameRateLimit : -1),
                    $"V-Sync off: vSyncCount {QualitySettings.vSyncCount}, targetFrameRate {Application.targetFrameRate}", $"0, {vm.Settings.FrameRateLimit}");
                Check(fpsRow != null && fpsRow.GetComponentsInChildren<MenuArrow>(false).Length == 2, "FPS row has arrows without V-Sync", "2");
                vm.Hover(vm.SettingsRows.ToList().IndexOf(SettingsRow.VSync));
                yield return 10;
                Shot("00c_vsync_off");

                vm.Change(SettingsRow.VSync, 1);
                yield return 10;
                Check(vm.Settings.VSync && QualitySettings.vSyncCount == 1 && Application.targetFrameRate == -1,
                    $"V-Sync on: vSyncCount {QualitySettings.vSyncCount}, targetFrameRate {Application.targetFrameRate}", "1, -1");
                Check(fpsRow != null && fpsRow.GetComponentsInChildren<MenuArrow>(false).Length == 0, "FPS row greyed: no arrows under V-Sync", "0");
                var limit = vm.Settings.FrameRateLimit;
                vm.Change(SettingsRow.FrameRate, 1);
                Check(vm.Settings.FrameRateLimit == limit, $"FPS limit does not change under V-Sync: {limit} → {vm.Settings.FrameRateLimit}", "unchanged");
                Shot("00d_vsync_on");

                vm.Change(SettingsRow.VSync, 1);
                yield return 5;
                Check(!vm.Settings.VSync && QualitySettings.vSyncCount == 0, "V-Sync back off", "off");
                Check(fpsRow != null && fpsRow.GetComponentsInChildren<MenuArrow>(false).Length == 2, "FPS row arrows back", "2");
                if (vsync0)
                    vm.Change(SettingsRow.VSync, 1);
                yield return 5;
            }

            vm.SelectTab(SettingsTab.Sound);
            yield return 10;
            var row = vm.SettingsRows.ToList().IndexOf(SettingsRow.MusicVolume);
            var view = Object.FindAnyObjectByType<MainMenuView>();
            var rows = view.GetComponentsInChildren<MenuButton>(false).Where(b => b.name.StartsWith("Row")).ToList();
            var rowButton = rows.FirstOrDefault(b => b.name.EndsWith("_" + row)) ?? (row < rows.Count ? rows[row] : null);
            Check(rowButton != null, $"music row found ({rows.Count} rows: {string.Join(",", rows.Select(r => r.name))})", "row");
            if (rowButton == null)
                yield break;

            vm.Hover(row);
            yield return 20;
            Shot("01_settings");
            var bar = (RectTransform)rowButton.transform.Find("Bar");
            Check(bar != null, "music row has a volume bar", "Bar");
            if (bar == null)
                yield break;

            // Щелчок по полосе на 30 %: значение ставится туда, и только туда (без лишнего шага от щелчка по строке).
            var at30 = ScreenPoint(bar, 0.3f, 0.5f);
            var hit = HitAt(at30);
            Check(hit != null && hit.transform.IsChildOf(bar) || hit == bar.gameObject, $"mouse over the bar hits the bar: {Describe(hit)}", "Bar");
            Click(at30);
            yield return 5;
            Check(Mathf.Abs(vm.Settings.MusicVolume - 0.3f) < 0.051f, $"click at 30% of the bar: music {vm.Settings.MusicVolume:0.00}", "0.30");

            // Щелчок по краю полосы (над рамкой, а не по заливке) — тоже полоса.
            Click(ScreenPoint(bar, 0.98f, 0.9f));
            yield return 5;
            Check(vm.Settings.MusicVolume > 0.94f, $"click near the right end: music {vm.Settings.MusicVolume:0.00}", "1.00");
            Click(ScreenPoint(bar, 0.01f, 0.5f));
            yield return 5;
            Check(vm.Settings.MusicVolume < 0.051f, $"click near the left end: music {vm.Settings.MusicVolume:0.00}", "0.00");

            // Перетаскивание от 20 % до 80 %.
            Drag(ScreenPoint(bar, 0.2f, 0.5f), ScreenPoint(bar, 0.8f, 0.5f));
            yield return 5;
            Check(Mathf.Abs(vm.Settings.MusicVolume - 0.8f) < 0.051f, $"drag 20% → 80%: music {vm.Settings.MusicVolume:0.00}", "0.80");
            Shot("02_after_drag");

            // Щелчок по подписи строки громкости только выбирает строку — значение не меняется.
            var label = (RectTransform)rowButton.transform.Find("Label");
            if (label != null)
            {
                var kept = vm.Settings.MusicVolume;
                Click(ScreenPoint(label, 0.2f, 0.5f));
                yield return 5;
                Check(Mathf.Abs(vm.Settings.MusicVolume - kept) < 0.001f, $"click on the row label keeps the volume: {kept:0.00} → {vm.Settings.MusicVolume:0.00}", "unchanged");
            }

            // Стрелки ‹ ›: под мышью в своём месте, щелчок листает значение на шаг.
            var arrows = rowButton.GetComponentsInChildren<MenuArrow>(false);
            Check(arrows.Length == 2, $"two arrows on the row: {arrows.Length}", "2");
            foreach (var arrow in arrows)
            {
                var rect = (RectTransform)arrow.transform;
                var center = ScreenPoint(rect, 0.5f, 0.5f);
                var arrowHit = HitAt(center);
                Check(arrowHit != null && (arrowHit == arrow.gameObject || arrowHit.transform.IsChildOf(arrow.transform)),
                    $"{arrow.name} arrow under the mouse at its centre: {Describe(arrowHit)}", arrow.name);
                Check(rect.rect.width >= 48f && rect.rect.height >= 48f, $"{arrow.name} arrow hit area {rect.rect.width:0}×{rect.rect.height:0}", "≥ 48×48");
            }

            var before = vm.Settings.MusicVolume;
            var right = arrows.FirstOrDefault(a => a.name == "Right");
            if (right != null)
            {
                Click(ScreenPoint((RectTransform)right.transform, 0.5f, 0.5f));
                yield return 5;
                Check(vm.Settings.MusicVolume > before + 0.05f, $"right arrow: music {before:0.00} → {vm.Settings.MusicVolume:0.00}", "+0.1");
            }

            // Клавиатура / геймпад: влево — шаг вниз.
            before = vm.Settings.MusicVolume;
            vm.Navigate(-1, 0);
            yield return 5;
            Check(vm.Settings.MusicVolume < before - 0.05f, $"navigate left: music {before:0.00} → {vm.Settings.MusicVolume:0.00}", "-0.1");

            // Строка без полосы (вибрация, вкладка «Игра»): щелчок по стрелке листает значение.
            vm.SwitchTab(1);
            yield return 10;
            Check(vm.Tab.Value == SettingsTab.Game, $"RB from Sound wraps to Game: {vm.Tab.Value}", "Game");
            var listed = vm.SettingsRows.Count(r => !MainMenuScreenViewModel.IsButton(r));
            // Строки, спрятанные на короткой вкладке «Звук», здесь снова видны — ищем и неактивные (кроме шаблона).
            var allRows = view.GetComponentsInChildren<MenuButton>(true).Where(m => m.name.StartsWith("Row") && !m.name.Contains("Template")).ToList();
            Check(allRows.Count(r => r.gameObject.activeSelf) == listed, "row count follows the tab (buttons are not rows)", listed.ToString());
            var modeRow = vm.SettingsRows.ToList().IndexOf(SettingsRow.Vibration);
            var modeButton = modeRow >= 0 && modeRow < rows.Count ? rows[modeRow] : null;
            if (modeButton != null)
            {
                var level = vm.Settings.VibrationLevel;
                var modeRight = modeButton.GetComponentsInChildren<MenuArrow>(false).FirstOrDefault(a => a.name == "Right");
                if (modeRight != null)
                    Click(ScreenPoint((RectTransform)modeRight.transform, 0.5f, 0.5f));
                yield return 5;
                Check(vm.Settings.VibrationLevel != level, $"vibration right arrow: {level} → {vm.Settings.VibrationLevel}", "changed");
            }

            // Кнопки — отдельной панелью под окном: «Назад» слева, «По умолчанию» и «Применить» справа.
            var bars = view.GetComponentsInChildren<MenuButton>(false).Where(b => b.name.StartsWith("BarButton_")).ToList();
            Check(bars.Count == 3, $"three buttons in the bottom bar: {string.Join(",", bars.Select(b => b.name))}", "3");
            var panel = view.transform.Find("SettingsPage") as RectTransform;
            if (bars.Count == 3 && panel != null)
            {
                var panelBottom = ScreenPoint(panel, 0.5f, 0f).y;
                var back = (RectTransform)bars.First(b => b.name.EndsWith("Back")).transform;
                var apply = (RectTransform)bars.First(b => b.name.EndsWith("Apply")).transform;
                Check(ScreenPoint(back, 0.5f, 1f).y < panelBottom && ScreenPoint(apply, 0.5f, 1f).y < panelBottom,
                    $"buttons are below the settings window: panel bottom {panelBottom:0}, back top {ScreenPoint(back, 0.5f, 1f).y:0}", "below");
                Check(ScreenPoint(back, 0.5f, 0.5f).x < ScreenPoint(panel, 0.5f, 0.5f).x && ScreenPoint(apply, 0.5f, 0.5f).x > ScreenPoint(panel, 0.5f, 0.5f).x,
                    "Back on the left, Apply on the right", "left/right");
                Check(ScreenPoint(back, 0.5f, 0f).y > 0f, $"bar on screen: bottom {ScreenPoint(back, 0.5f, 0f).y:0}", "> 0");

                // Клавиатура / геймпад: вниз с последней строки — «Применить», влево — «По умолчанию», «Назад».
                vm.Hover(vm.SettingsRows.Count(r => !MainMenuScreenViewModel.IsButton(r)) - 1);
                vm.Navigate(0, 1);
                Check(vm.SelectedRow == SettingsRow.Apply, $"down from the last row: {vm.SelectedRow}", "Apply");
                vm.Navigate(-1, 0);
                vm.Navigate(-1, 0);
                Check(vm.SelectedRow == SettingsRow.Back, $"left twice along the bar: {vm.SelectedRow}", "Back");
                vm.Navigate(1, 0);
                yield return 10;
                Shot("03_button_bar");
                Check(vm.SelectedRow == SettingsRow.Defaults, $"right: {vm.SelectedRow}", "Defaults");

                // Мышь: щелчок по «Применить» сохраняет.
                Click(ScreenPoint(apply, 0.5f, 0.5f));
                yield return 5;
                Check(!vm.HasChanges, "mouse click on Apply applies the changes", "applied");
                vm.SelectTab(SettingsTab.Sound);
                vm.Change(SettingsRow.MusicVolume, -1);
            }

            vm.SelectTab(SettingsTab.Sound);
            vm.Hover(row);
            yield return 20;
            Shot("03_final");

            // Выход с изменениями — вопрос «Применить изменения?»; «Не сохранять» возвращает как было.
            vm.Cancel();
            yield return 20;
            Check(vm.Page.Value == MainMenuPage.ConfirmSettings, $"leaving with changes asks: {vm.Page.Value}", "ConfirmSettings");
            Shot("04_confirm");
            vm.Navigate(0, 1);
            vm.Confirm();
            yield return 10;
            Check(vm.Page.Value == MainMenuPage.Main && !vm.HasChanges, "discard returns to the main page without changes", "Main");
        }

        private static string Describe(GameObject go)
        {
            if (go == null)
                return "nothing";
            var t = go.transform;
            var parts = new List<string>();
            for (int i = 0; i < 4 && t != null; i++, t = t.parent)
                parts.Insert(0, t.name);
            return string.Join("/", parts);
        }
    }
}
