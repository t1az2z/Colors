using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Progression;
using ColorsAction.States;
using ColorsAction.UI;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Путешествие между кострами на мире World/World: старт у костра хаба, зажжены костры реки и крепости; у костра —
    /// вкладка «Путешествие» (Q/E · LB/RB) со списком и картой, перенос к дальнему костру под шторкой: игрок у костра,
    /// тот — точка возрождения, мир под ним построен, игрок не падает; назад в хаб — тоже. Звук выключен.
    /// Меню: ColorsAction → Debug → Run Bonfire Travel Playtest. Снимки — <c>Temp/BonfireTravel/&lt;метка&gt;/</c>,
    /// итог — <c>Logs/bonfire_travel_playtest_result.txt</c>.
    /// </summary>
    public static class BonfireTravelPlaytest
    {
        private const string Level = "World/World";
        private const string Start = "hub/bonfire_1";
        private const string Far = "newcastle/bonfire_2";
        private static readonly string[] Lit = { "hub/bonfire_1", "river/bonfire_1", Far };
        private const string LabelKey = "ColorsAction.BonfireTravel.Label";
        private const string MutedKey = "ColorsAction.BonfireTravel.WasMuted";
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("BonfireTravelPlaytest", "bonfire_travel_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Bonfire Travel Playtest")]
        public static void RunMenu() => RunFresh("current");

        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Bonfire travel playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            var saves = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BonfireTravelSave"));
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true, SkipMainMenu = true, Level = Level, SaveFolder = saves, StartBonfire = Start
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
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"BONFIRE TRAVEL PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"BONFIRE TRAVEL PLAYTEST FAILED ({failures}/{result.Total})\n")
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
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BonfireTravel", SessionState.GetString(LabelKey, "current")));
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
            var watch = System.Diagnostics.Stopwatch.StartNew();
            PlayerController player = null;
            GameBootstrap bootstrap = null;
            while (watch.Elapsed.TotalSeconds < 120 &&
                   ((player = Object.FindAnyObjectByType<PlayerController>()) == null ||
                    (bootstrap = Object.FindAnyObjectByType<GameBootstrap>()) == null || Bonfire.Find(Far) == null ||
                    !(bootstrap.Host?.States.Current is PlayState)))
            {
                bootstrap?.SkipMainMenu();
                yield return 5;
            }

            Check(player != null && bootstrap != null && Bonfire.Find(Far) != null, $"world built in {watch.Elapsed.TotalSeconds:F1}s", "built");
            if (player == null || bootstrap == null || Bonfire.Find(Far) == null)
                yield break;
            yield return 60;

            var fsm = bootstrap.Host.States;
            var input = Object.FindAnyObjectByType<GameInput>();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var director = Object.FindAnyObjectByType<BonfireTravelDirector>();
            Check(director != null, "travel director exists", "found");
            var startBonfire = Bonfire.Find(Start);
            Check(startBonfire != null && Vector3.Distance(player.transform.position, startBonfire.RestPoint) < 1.5f,
                "player starts at the hub bonfire", "< 1.5 m");
            foreach (var id in Lit)
                session.LitBonfires.Add(id);

            // Сесть у костра (как F / X).
            bootstrap.Host.Events.Publish(new BonfireRestRequested(Start));
            var frames = 0;
            while (!(fsm.Current is BonfireState b && b.Screen != null) && frames < 1500)
            {
                yield return 1;
                frames++;
            }

            yield return 90;
            var state = fsm.Current as BonfireState;
            Check(state?.Screen != null && state.Screen.CanTravel, "bonfire menu offers travel", "CanTravel");
            if (state?.Screen == null)
                yield break;
            Shot("01_upgrades_with_travel_hint");

            input.ScriptPress(GameAction.TabRight);
            yield return 20;
            var tab = state.TravelScreen;
            var view = Object.FindAnyObjectByType<BonfireTravelView>();
            Check(tab != null && view != null, "TabRight opens the travel tab", "open");
            if (tab == null)
                yield break;
            var ids = string.Join(",", tab.Destinations.Select(d => d.Id));
            Check(tab.Destinations.Count == Lit.Length, $"lit bonfires listed: {ids}", string.Join(",", Lit));
            Check(view != null && view.HasMap, "world map shown with markers", "map");
            Check(tab.Selected?.Id == Start, $"cursor on the current bonfire: {tab.Selected?.Id}", Start);
            Shot("02_travel_tab");

            // Tab назад — к улучшениям и снова сюда.
            input.ScriptPress(GameAction.TabLeft);
            yield return 20;
            Check(state.Screen != null && state.TravelScreen == null, "TabLeft returns to upgrades", "upgrades");
            input.ScriptPress(GameAction.TabLeft);
            yield return 20;
            tab = state.TravelScreen;
            Check(tab != null, "travel tab opens again", "open");
            if (tab == null)
                yield break;

            var far = tab.Destinations.ToList().FindIndex(d => d.Id == Far);
            tab.Hover(far);
            yield return 10;
            Shot("03_far_selected");
            var before = player.transform.position;
            input.ScriptPress(GameAction.Submit);
            frames = 0;
            var sawBlack = false;
            while (!(fsm.Current is PlayState) && frames < 900)
            {
                sawBlack |= ScreenFade.Visible;
                yield return 1;
                frames++;
            }

            var target = Bonfire.Find(Far);
            var p = player.transform.position;
            Check(fsm.Current is PlayState, $"back in play after travel ({frames} frames)", "PlayState");
            Check(sawBlack, "screen went black during the move", "fade");
            Check(Vector3.Distance(p, target.RestPoint) < 1.5f, $"player at {Far}: {Vector3.Distance(p, target.RestPoint):F2} m (moved {Vector3.Distance(p, before):F0} m)", "< 1.5 m");
            Check(session.LastBonfire == Far, $"last bonfire = {session.LastBonfire}", Far);
            Check(player.SpawnPoint.HasValue && Vector3.Distance(player.SpawnPoint.Value, target.RestPoint) < 0.1f, "spawn point moved to the new bonfire", "rest point");
            Check(director != null && director.Travels == 1, $"one travel done: {director?.Travels}", "1");

            yield return 120;
            var settled = player.transform.position;
            Check(Mathf.Abs(settled.y - target.RestPoint.y) < 0.6f && Vector3.Distance(settled, target.RestPoint) < 1.5f,
                $"player stands at the bonfire after 2 s: dy {settled.y - target.RestPoint.y:F2}", "|dy| < 0.6");
            Check(!ScreenFade.Visible, "fade is gone", "clear");
            Shot("04_arrived");

            // И обратно в хаб через логику состояния.
            bootstrap.Host.Events.Publish(new BonfireRestRequested(Far));
            frames = 0;
            while (!(fsm.Current is BonfireState b2 && b2.Screen != null) && frames < 1500)
            {
                yield return 1;
                frames++;
            }

            state = fsm.Current as BonfireState;
            Check(state != null && state.Travel(Start), "travel back to the hub starts", "started");
            frames = 0;
            while (!(fsm.Current is PlayState) && frames < 900)
            {
                yield return 1;
                frames++;
            }

            yield return 60;
            Check(Vector3.Distance(player.transform.position, startBonfire.RestPoint) < 1.5f, "back at the hub bonfire", "< 1.5 m");
            Check(session.LastBonfire == Start, "hub is the spawn again", Start);
        }
    }
}
