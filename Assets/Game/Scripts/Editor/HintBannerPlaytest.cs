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
    /// Подсказки: на полу только маркер (без текста), текст — плашкой внизу экрана, когда игрок рядом; снимки днём и ночью.
    /// Меню: ColorsAction → Debug → Run Hint Banner Playtest. Снимки — <c>Temp/HintBanner/&lt;метка&gt;/</c>,
    /// итог — <c>Logs/hint_banner_playtest_result.txt</c>. Звук на время прогона выключен.
    /// </summary>
    public static class HintBannerPlaytest
    {
        private const string LabelKey = "ColorsAction.HintBanner.Label";
        private const string MutedKey = "ColorsAction.HintBanner.WasMuted";
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("HintBannerPlaytest", "hint_banner_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Hint Banner Playtest")]
        public static void RunMenu() => RunFresh("current");

        /// <param name="label">Подпапка снимков (например, before / after).</param>
        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Hint banner playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            var saves = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "HintBannerSave"));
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
            LastReport = (failures == 0 ? $"HINT BANNER PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"HINT BANNER PLAYTEST FAILED ({failures}/{result.Total})\n")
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
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "HintBanner", SessionState.GetString(LabelKey, "current")));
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

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var fsm = bootstrap.Host.States;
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
            var clock = bootstrap.Resolver.Resolve<WorldClock>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var markers = Object.FindObjectsByType<HintMarker>(FindObjectsInactive.Exclude);
            Check(markers.Length > 0, $"level has hint markers: {markers.Length}", "> 0");
            if (markers.Length == 0)
                yield break;
            var withText = 0;
            foreach (var m in markers)
                if (m.GetComponentInChildren<TMPro.TMP_Text>(true) != null)
                    withText++;
            Check(withText == 0, $"no text on the floor: {withText} markers with text", "0");

            var banner = GameObject.Find("HintBanner");
            var group = banner != null ? banner.GetComponent<CanvasGroup>() : null;
            Check(group != null, "HUD has a hint banner", "found");
            if (group == null)
                yield break;
            Check(group.alpha < 0.05f || HintMarker.Strongest() != null, $"banner hidden away from hints: {group.alpha:0.00}", "hidden");

            // Самая близкая к старту подсказка.
            var hint = markers.OrderBy(m => Vector3.Distance(m.transform.position, player.transform.position)).First();
            var at = hint.transform.position;
            var start = player.transform.position;
            player.Teleport(new Vector3(at.x, at.y - 0.02f, at.z - 1.2f), 0f);
            clock.SetHour(13f);
            yield return 120;
            Check(group.alpha > 0.9f, $"banner shown near '{hint.name}': {group.alpha:0.00}", "> 0.9");
            Check(HintMarker.Strongest() == hint && !string.IsNullOrEmpty(hint.Text), $"banner text: '{hint.Text}'", "hint text");
            Shot("01_day");

            clock.SetHour(0.5f);
            yield return 60;
            Shot("02_night");
            clock.SetHour(13f);

            // Боевая подсказка — одна на весь бой, в две строки.
            var combat = markers.FirstOrDefault(m => m.name == "Hint_combat");
            if (combat != null)
            {
                var c = combat.transform.position;
                player.Teleport(new Vector3(c.x, c.y, c.z - 1.2f), 0f);
                yield return 120;
                Check(HintMarker.Strongest() == combat && combat.Text.Contains((char)10), $"combat hint has two lines: '{combat.Text}'", "two lines");
                Shot("03_combat");
                // В траве островка — она расступается вокруг героя.
                player.Teleport(new Vector3(c.x + 0.3f, c.y, c.z - 0.2f), 0f);
                yield return 40;
                Shot("04_in_grass");
            }

            // Под предметами уровня — островки травы, у самих предметов плит больше нет.
            var itemGrass = Object.FindObjectsByType<ColorsAction.Unity.Voxel.GrassPatch>(FindObjectsInactive.Exclude).Count(p => p.name.StartsWith("ItemGrass_"));
            var pickups = Object.FindObjectsByType<Pickup>(FindObjectsInactive.Exclude);
            Check(itemGrass > 0, $"items lie on grass patches: {itemGrass}", "> 0");
            Check(pickups.All(pk => pk.GetComponentsInChildren<Transform>().All(t => t.name != "Base")), "no stone plates under pickups", "none");

            var patches = markers.Select(m => m.GetComponentInChildren<ColorsAction.Unity.Voxel.GrassPatch>()).ToArray();
            Check(patches.All(p => p != null && p.Clumps > 30), $"every hint point has a grass patch: {string.Join(", ", patches.Select(p => p != null ? p.Clumps : -1))}", "> 30 clumps");

            Check(markers.All(m => m.GetComponentInChildren<HintWisp>() != null), "every hint point has the grass and wisp prefab", "HintWisp");

            // Вернулся на старт — плашка гаснет, если рядом нет другой подсказки.
            player.Teleport(start, 0f);
            yield return 90;
            if (HintMarker.Strongest() == null)
                Check(group.alpha < 0.05f, $"banner fades away from hints: {group.alpha:0.00}", "hidden");
            fsm.SetState<PlayState>();
            yield return 5;
        }
    }
}
