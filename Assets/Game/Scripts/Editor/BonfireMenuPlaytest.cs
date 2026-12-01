using System.Collections;
using System.IO;
using System.Text;
using ColorsAction.States;
using ColorsAction.UI;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Меню костра: покупка апгрейда (A / Enter) не оставляет сообщения под описанием, а самое длинное описание
    /// («Комбо щитом» меча) помещается в свою панель. Play Mode с главным меню, своей папкой сохранения, мечом и дробовиком;
    /// звук на время прогона выключен. Меню: ColorsAction → Debug → Run Bonfire Menu Playtest.
    /// Снимки — <c>Temp/BonfireMenu/&lt;метка&gt;/</c>, итог — <c>Logs/bonfire_menu_playtest_result.txt</c>.
    /// </summary>
    public static class BonfireMenuPlaytest
    {
        private const string LabelKey = "ColorsAction.BonfireMenu.Label";
        private const string MutedKey = "ColorsAction.BonfireMenu.WasMuted";
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("BonfireMenuPlaytest", "bonfire_menu_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Bonfire Menu Playtest")]
        public static void RunMenu() => RunFresh("current");

        /// <param name="label">Подпапка снимков (например, before / after).</param>
        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Bonfire menu playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            var saves = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BonfireMenuSave"));
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            var options = new LaunchOptions { Enabled = true, SaveFolder = saves, Experience = 1200 };
            options.Weapons.Add(new StartWeapon { Item = "sword" });
            options.Weapons.Add(new StartWeapon { Item = "shotgun" });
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
            LastReport = (failures == 0 ? $"BONFIRE MENU PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"BONFIRE MENU PLAYTEST FAILED ({failures}/{result.Total})\n")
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
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BonfireMenu", SessionState.GetString(LabelKey, "current")));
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

        /// <summary>
        /// Описание (строка подсказки Description_Prompt) целиком внутри своей панели; <paramref name="glyphs"/> — сколько
        /// в нём должно быть кнопок-глифов ({action:attack}/{action:block}), -1 — не проверять.
        /// </summary>
        private static void CheckDescriptionFits(string what, int glyphs = -1)
        {
            var view = Object.FindAnyObjectByType<BonfireView>();
            RectTransform line = null;
            if (view != null)
                foreach (var t in view.GetComponentsInChildren<RectTransform>(false))
                    if (t.name == "Description_Prompt")
                        line = t;
            if (line == null)
            {
                Check(false, what + ": description prompt line not found", "found");
                return;
            }

            Canvas.ForceUpdateCanvases();
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(line);
            // Рамка — прежний текст описания (рамка панели минус поля), он остался в префабе выключенным.
            var panel = line.parent != null ? line.parent.Find("Description") as RectTransform : null;
            if (panel == null)
                panel = line.parent as RectTransform;
            var corners = new Vector3[4];
            line.GetWorldCorners(corners);
            var inside = true;
            foreach (var c in corners)
            {
                var local = panel.InverseTransformPoint(c);
                var r = panel.rect;
                if (local.x < r.xMin - 1f || local.x > r.xMax + 1f || local.y < r.yMin - 1f || local.y > r.yMax + 1f)
                    inside = false;
            }

            Check(inside, $"{what}: description {line.rect.width:0}×{line.rect.height:0} inside panel {panel.rect.width:0}×{panel.rect.height:0}", "inside");
            if (glyphs >= 0)
            {
                // Глиф кнопки — картинка со спрайтом в строке (клавиша/кнопка мыши/геймпада).
                var count = 0;
                foreach (var image in line.GetComponentsInChildren<UnityEngine.UI.Image>(false))
                    if (image.sprite != null && image.transform.parent != line)
                        count++;
                Check(count >= glyphs, $"{what}: {count} button glyphs in the description", $">= {glyphs}");
            }
        }

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var fsm = bootstrap.Host.States;
            var input = Object.FindAnyObjectByType<GameInput>();
            var stage = Object.FindAnyObjectByType<MainMenuStage>();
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

            yield return 60;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var items = bootstrap.Resolver.Resolve<ColorsAction.Inventory.ItemDatabase>();
            foreach (var res in new[] { "metal", "gears" })
                if (items.Exists(res))
                    session.Inventory.TryAddCount(items.Get(res), 5, () => items.Create(res));
            session.Upgrades.Set("sword", 0);
            session.Upgrades.Set("shotgun", 0);
            // В руках дробовик — строки всё равно в постоянном порядке Upgrades.json: меч, потом дробовик.
            session.Inventory.SetActive("shotgun");

            Check(fsm.SetState<BonfireState>(), "bonfire opens");
            frames = 0;
            while (fsm.Current is BonfireState b && b.Screen == null && frames < 1200)
            {
                yield return 1;
                frames++;
            }

            yield return 120;
            var vm = (fsm.Current as BonfireState)?.Screen;
            Check(vm != null && !vm.IsEmpty, "bonfire screen has weapons", "rows");
            if (vm == null || vm.IsEmpty)
                yield break;
            var order = string.Join(",", System.Linq.Enumerable.Select(vm.Rows, r => r.ItemId));
            Check(order == "sword,shotgun", $"rows in fixed order: {order}", "sword,shotgun");
            var shown = System.Linq.Enumerable.Count(Object.FindObjectsByType<BonfireCell>(FindObjectsInactive.Include), c => c.gameObject.activeInHierarchy);
            Check(shown == vm.Rows.Count * ColorsAction.Progression.WeaponUpgrades.MaxTier, $"all tiers shown: {shown} cards", (vm.Rows.Count * ColorsAction.Progression.WeaponUpgrades.MaxTier).ToString());
            Check(vm.Cursor.Value.Equals(new UpgradeCell(0, 1)), $"cursor on sword tier 1: {vm.Cursor.Value}", "0:1");
            Shot("01_open");
            CheckDescriptionFits("sword tier 1", 4);

            // Покупка с клавиатуры / геймпада (A / Enter).
            input.ScriptPress(GameAction.Submit);
            yield return 20;
            Check(session.Upgrades.Level("sword") == 1, "sword tier 1 bought", "level 1");
            Check(vm.Cursor.Value.Equals(new UpgradeCell(0, 2)), $"cursor moved to tier 2: {vm.Cursor.Value}", "0:2");
            Check(string.IsNullOrEmpty(vm.Message.Value), $"no message right after a purchase: '{vm.Message.Value}'", "empty");
            // Ступень 2 — «Комбо щита», самое длинное описание: 4 глифа блока и вторая строка.
            CheckDescriptionFits("sword tier 2 (shield combo)", 4);
            Shot("02_after_buy_shield_combo");
            // Те же глифы под геймпад (без подключённого геймпада — режим ввода напрямую).
            var setPad = typeof(GameInput).GetMethod("SetGamepad", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            setPad?.Invoke(input, new object[] { true });
            yield return 20;
            CheckDescriptionFits("sword tier 2 (gamepad)", 4);
            Shot("02b_shield_combo_gamepad");
            setPad?.Invoke(input, new object[] { false });
            yield return 10;

            // Мышью: щелчок по купленной ступени — честное «уже изучено» (это не покупка).
            vm.Select(new UpgradeCell(0, 1));
            yield return 5;
            Check(!string.IsNullOrEmpty(vm.Message.Value), $"click on an owned tier explains why: '{vm.Message.Value}'", "message");
            vm.Navigate(0, 1);
            yield return 5;
            Check(string.IsNullOrEmpty(vm.Message.Value), "moving the cursor clears the message", "empty");

            // Мышь: покупка щелчком тоже без сообщения.
            var exp = session.Experience.Value;
            Check(vm.Select(new UpgradeCell(1, 1)), "mouse click buys shotgun tier 1", "bought");
            yield return 5;
            Check(session.Experience.Value < exp, "experience spent", "less");
            Check(string.IsNullOrEmpty(vm.Message.Value), $"no message after a mouse purchase: '{vm.Message.Value}'", "empty");
            Shot("03_after_mouse_buy");
            CheckDescriptionFits("shotgun tier 2");

            fsm.SetState<PlayState>();
            yield return 10;
        }
    }
}
