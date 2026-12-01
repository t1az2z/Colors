using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.States;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Снимки всех экранов с текстом (главное меню, HUD, колесо оружия, инвентарь, костёр) и проверка, что в сцене не
    /// осталось legacy <c>UnityEngine.UI.Text</c> — всё на TextMeshPro. Запускает Play Mode с главным меню, своей папкой
    /// сохранения (сохранение игрока не трогается) и стартовым оружием.
    /// Меню: ColorsAction → Debug → Run Text Screens Playtest. Снимки — <c>Temp/TextScreens/&lt;метка&gt;/</c>,
    /// итог — <c>Logs/text_screens_playtest_result.txt</c>.
    /// </summary>
    public static class TextScreensPlaytest
    {
        private const string LabelKey = "ColorsAction.TextScreens.Label";
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("TextScreensPlaytest", "text_screens_playtest_result.txt");

        private const string MutedKey = "ColorsAction.TextScreens.WasMuted";

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Text Screens Playtest")]
        public static void RunMenu() => RunFresh("current");

        /// <param name="label">Подпапка снимков (например, before / after).</param>
        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Text screens playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            var saves = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "TextScreensSave"));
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
            LastReport = (failures == 0 ? $"TEXT SCREENS PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"TEXT SCREENS PLAYTEST FAILED ({failures}/{result.Total})\n")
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
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "TextScreens", SessionState.GetString(LabelKey, "current")));
            Directory.CreateDirectory(dir);
            // ScreenCapture ничего не пишет, пока окно Unity не в фокусе: рендерим камеру в текстуру, а оверлейные
            // холсты на время кадра переводим в ScreenSpaceCamera, чтобы интерфейс попал в снимок.
            var cam = Camera.main;
            if (cam == null)
                return;
            var canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude);
            var switched = new System.Collections.Generic.List<Canvas>();
            foreach (var c in canvases)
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

        private static void CountTexts(string screen)
        {
            var legacy = Object.FindObjectsByType<UnityEngine.UI.Text>(FindObjectsInactive.Include).Length;
            var tmp = Object.FindObjectsByType<TMPro.TMP_Text>(FindObjectsInactive.Include).Length;
            Check(legacy == 0, $"{screen}: legacy Text={legacy}, TMP={tmp}", "legacy Text 0");
        }

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var fsm = bootstrap.Host.States;
            var input = Object.FindAnyObjectByType<GameInput>();
            var stage = Object.FindAnyObjectByType<MainMenuStage>();
            yield return 60;

            var menu = fsm.Current as MainMenuState;
            Check(menu != null, $"starts in the main menu: {fsm.Current?.GetType().Name}", "MainMenuState");
            Shot("01_main_menu");
            yield return 2;
            CountTexts("main menu");
            if (menu == null)
                yield break;

            menu.StartGame();
            var frames = 0;
            while ((stage != null && stage.Weight > 0f || !(fsm.Current is PlayState)) && frames < 900)
            {
                yield return 1;
                frames++;
            }

            yield return 90;
            Check(fsm.Current is PlayState, $"in game: {fsm.Current?.GetType().Name}", "PlayState");
            Shot("02_hud");
            yield return 2;
            CountTexts("hud");
            // Плашка опыта видна всегда; под кружком оружия — глиф кнопки колеса, а не текст «Y/Tab».
            var hud = Object.FindAnyObjectByType<Hud>();
            var xpGroup = hud != null ? hud.GetComponentsInChildren<CanvasGroup>(true).FirstOrDefault(g => g.name.Contains("Experience") || g.name.Contains("Xp")) : null;
            Check(xpGroup == null || xpGroup.alpha > 0.99f, $"experience plate always shown: alpha {(xpGroup != null ? xpGroup.alpha : -1f):0.00} ({xpGroup?.name})", "1");
            var wheelKey = hud != null ? hud.GetComponentsInChildren<PromptLine>(false).FirstOrDefault(p => p.name == "Key_Prompt") : null;
            Check(wheelKey != null && wheelKey.Text == "{action:wheel}" && wheelKey.GetComponentsInChildren<UnityEngine.UI.Image>(false).Any(i => i.sprite != null),
                $"weapon circle shows the wheel button glyph: {(wheelKey != null ? wheelKey.Text : "none")}", "{action:wheel} glyph");
            var setHudPad = typeof(GameInput).GetMethod("SetGamepad", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            setHudPad?.Invoke(input, new object[] { true });
            yield return 20;
            Shot("02b_hud_gamepad");
            yield return 2;
            setHudPad?.Invoke(input, new object[] { false });
            yield return 10;

            input.ScriptHold(GameAction.Wheel, true);
            yield return 40;
            Shot("03_weapon_wheel");
            yield return 2;
            input.ScriptHold(GameAction.Wheel, false);
            yield return 30;

            Check(fsm.SetState<InventoryState>(), "inventory opens");
            yield return 40;
            Shot("04_inventory");
            yield return 2;
            CountTexts("inventory");
            // Те же подсказки под геймпад (без подключённого геймпада — переключаем режим ввода напрямую).
            var setPad = typeof(GameInput).GetMethod("SetGamepad", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            setPad?.Invoke(input, new object[] { true });
            yield return 20;
            Shot("04b_inventory_gamepad");
            yield return 2;
            setPad?.Invoke(input, new object[] { false });
            yield return 10;
            fsm.SetState<PlayState>();
            yield return 20;

            // Ресурсы прокачки — чтобы на костре была видна их плашка рядом с опытом.
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var items = bootstrap.Resolver.Resolve<ColorsAction.Inventory.ItemDatabase>();
            foreach (var res in new[] { "metal", "gears" })
                if (items.Exists(res))
                    session.Inventory.TryAddCount(items.Get(res), 2, () => items.Create(res));
                        Check(fsm.SetState<BonfireState>(), "bonfire opens");
            frames = 0;
            while (fsm.Current is BonfireState b && b.Screen == null && frames < 1200)
            {
                yield return 1;
                frames++;
            }

            yield return 150;
            Shot("05_bonfire");
            yield return 2;
            CountTexts("bonfire");
            fsm.SetState<PlayState>();
            yield return 10;
        }
    }
}
