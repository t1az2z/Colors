using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.States;
using ColorsAction.Combat;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Колесо оружия: блок «по врагам» внизу экрана для каждого сектора — враг напротив на круге ▲▲, его соседи ▲,
    /// враг того же цвета ▼ (по Combat.json colorWheel/colorDistanceMultipliers); ромбики прокачки в середине по уровню оружия; снимки колеса.
    /// Меню: ColorsAction → Debug → Run Weapon Wheel Playtest. Снимки — <c>Temp/WeaponWheel/&lt;метка&gt;/</c>,
    /// итог — <c>Logs/weapon_wheel_playtest_result.txt</c>. Звук на время прогона выключен.
    /// </summary>
    public static class WeaponWheelPlaytest
    {
        private const string LabelKey = "ColorsAction.WeaponWheel.Label";
        private const string MutedKey = "ColorsAction.WeaponWheel.WasMuted";
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("WeaponWheelPlaytest", "weapon_wheel_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Weapon Wheel Playtest")]
        public static void RunMenu() => RunFresh("current");

        /// <param name="label">Подпапка снимков (например, before / after).</param>
        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Weapon wheel playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            var saves = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "WeaponWheelSave"));
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            var options = new LaunchOptions
            {
                Enabled = true, SaveFolder = saves, Experience = 0,
                // Ромбики прокачки: меч (синий) — 2 из 3, дробовик (красный) — 1, остальные секторы пустые.
                Weapons = new System.Collections.Generic.List<StartWeapon>
                {
                    new StartWeapon { Item = "sword", Upgrade = 2 },
                    new StartWeapon { Item = "shotgun", Upgrade = 1 },
                },
            };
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
            var w = Object.FindAnyObjectByType<WeaponWheel>();
            if (w != null)
                w.ScriptedSector = null;
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"WEAPON WHEEL PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"WEAPON WHEEL PLAYTEST FAILED ({failures}/{result.Total})\n")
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
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "WeaponWheel", SessionState.GetString(LabelKey, "current")));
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
            var wheel = Object.FindAnyObjectByType<WeaponWheel>();
            var input = Object.FindAnyObjectByType<GameInput>();
            var colors = bootstrap.Resolver.Resolve<DamageRules>().Wheel;
            Check(wheel != null && input != null, "weapon wheel and input found", "found");
            if (wheel == null || input == null)
                yield break;
            Check(wheel.ColorHintSummary == "", $"hint hidden while the wheel is closed: '{wheel.ColorHintSummary}'", "empty");

            // Рядом с подсказкой на полу — чтобы плашка HUD была видна и проверялось, что колесо её прячет.
            var player = Object.FindAnyObjectByType<PlayerController>();
            var hint = Object.FindObjectsByType<HintMarker>(FindObjectsInactive.Exclude).OrderBy(m => Vector3.Distance(m.transform.position, player.transform.position)).FirstOrDefault();
            if (hint != null)
            {
                var at = hint.transform.position;
                player.Teleport(new Vector3(at.x, at.y - 0.02f, at.z - 1.2f), 0f);
                yield return 90;
            }

            input.ScriptHold(GameAction.Wheel, true);
            yield return 20;
            Check(WeaponWheel.IsOpen, "wheel opens on hold", "open");
            var n = colors.Count;
            for (int i = 0; i < n; i++)
            {
                wheel.ScriptedSector = i;
                yield return 12;
                // Ожидание — прямо по кругу: напротив, его соседи, сам цвет.
                var own = colors.Colors[i];
                var opposite = colors.Colors[(i + n / 2) % n];
                var a = colors.Colors[(i + n / 2 + n - 1) % n];
                var b = colors.Colors[(i + n / 2 + 1) % n];
                var near = string.Join(",", System.Array.FindAll(colors.Colors.ToArray(), c => c == a || c == b));
                var expected = $"{opposite} ▲▲ | {near} ▲ | {own} ▼";
                var got = wheel.ColorHintSummary;
                Check(got == expected, $"sector {i} ({own}): '{got}'", expected);
                if (i == 0)
                {
                    var banner = GameObject.Find("HintBanner")?.GetComponent<CanvasGroup>();
                    Check(banner == null || banner.alpha < 0.05f, $"HUD hint banner hidden under the wheel: {(banner != null ? banner.alpha : 0f):0.00}", "< 0.05");
                }

                var pipsExpected = own == "blue" ? 2 : own == "red" ? 1 : -1;
                Check(wheel.PipsFilled == pipsExpected, $"sector {i} ({own}) upgrade pips filled: {wheel.PipsFilled}", pipsExpected.ToString());
                if (own == "red" || own == "yellow" || own == "blue")
                    Shot($"{i:00}_{own}");
            }

            // Мышь: лепесток под курсором (по положению, а не по направлению движения); середина колеса — ни один.
            wheel.ScriptedSector = null;
            {
                var center = wheel.ScreenCenter(out var scale);
                var mid = (WeaponWheel.SectorInner + WeaponWheel.SectorOuter) * 0.5f * scale;
                foreach (var k in new[] { 2, 5, 3 })
                {
                    var a = k * (360f / n) * Mathf.Deg2Rad;
                    var p = center + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * mid;
                    WeaponWheel.ScriptMousePosition(p);
                    yield return 4;
                    Check(wheel.Hovered == k, $"mouse over petal {k}: hovered {wheel.Hovered}", k.ToString());
                }

                WeaponWheel.ScriptMousePosition(center + new Vector2(20f, 10f) * scale);
                yield return 4;
                Check(wheel.Hovered == -1, $"mouse in the hub: hovered {wheel.Hovered}", "-1");
            }

            input.ScriptHold(GameAction.Wheel, false);
            yield return 20;
            Check(!WeaponWheel.IsOpen, "wheel closes on release", "closed");
            fsm.SetState<PlayState>();
            yield return 5;
        }
    }
}
