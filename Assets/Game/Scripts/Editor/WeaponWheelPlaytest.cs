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
    /// соседи своего цвета ▼, враг того же цвета ▼▼ (по Combat.json colorWheel/colorDistanceMultipliers); ромбики прокачки в середине по уровню оружия; внешнее кольцо цвета оружия толстой частью к противоположному цвету и искры от него; снимки колеса.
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
            for (int f = 0; f < 240 && !WeaponWheel.IsOpen; f++)
                yield return 1;
            // Кадры в редакторе без фокуса длинные — проверяется время удержания до открытия, а не число кадров.
            Check(WeaponWheel.IsOpen && wheel.LastHoldBeforeOpen >= 0.19f, $"wheel opens on hold after {wheel.LastHoldBeforeOpen:0.00} s", "open after >= 0.2 s");
            var n = colors.Count;
            for (int i = 0; i < n; i++)
            {
                wheel.ScriptedSector = i;
                yield return 30;
                // Ожидание — прямо по кругу: напротив, его соседи, соседи своего цвета, сам цвет.
                var own = colors.Colors[i];
                var opposite = colors.Colors[(i + n / 2) % n];
                var a = colors.Colors[(i + n / 2 + n - 1) % n];
                var b = colors.Colors[(i + n / 2 + 1) % n];
                var near = string.Join(",", System.Array.FindAll(colors.Colors.ToArray(), c => c == a || c == b));
                var c1 = colors.Colors[(i + 1) % n];
                var c2 = colors.Colors[(i + n - 1) % n];
                var close = string.Join(",", System.Array.FindAll(colors.Colors.ToArray(), c => c == c1 || c == c2));
                var expected = $"{opposite} ▲▲ | {near} ▲ | {close} ▼ | {own} ▼▼";
                var got = wheel.ColorHintSummary;
                Check(got == expected, $"sector {i} ({own}): '{got}'", expected);
                if (i == n - 1) // плашка HUD гаснет плавно — проверяем к концу обхода
                {
                    var banner = GameObject.Find("HintBanner")?.GetComponent<CanvasGroup>();
                    Check(banner == null || banner.alpha < 0.05f, $"HUD hint banner hidden under the wheel: {(banner != null ? banner.alpha : 0f):0.00}", "< 0.05");
                }

                var pipsExpected = own == "blue" ? 2 : own == "red" ? 1 : -1;
                Check(wheel.PipsFilled == pipsExpected, $"sector {i} ({own}) upgrade pips filled: {wheel.PipsFilled}", pipsExpected.ToString());
                // Внешнее кольцо: толстой частью к противоположному цвету, цвета выбранного; искры летят от противоположного.
                var facing = Mathf.Repeat(i * (360f / n) + 180f, 360f);
                Check(Mathf.Abs(Mathf.DeltaAngle(wheel.RingFacing, facing)) < 10f, $"sector {i} ring faces {wheel.RingFacing:0}°", $"{facing:0}° ±10");
                Check(wheel.RingVisible, $"sector {i} ring visible", "visible");
                var sparks = wheel.SparkCount(out var sparkAngle);
                Check(sparks > 0 && Mathf.Abs(Mathf.DeltaAngle(sparkAngle, facing)) < 30f, $"sector {i} sparks: {sparks} around {sparkAngle:0}°", $"> 0 around {facing:0}°");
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

            // Короткое нажатие — предыдущее оружие; в HUD маленький кружок предыдущего справа снизу от текущего.
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var hud = Object.FindAnyObjectByType<Hud>();
            var inv = session.Inventory;
            Check(inv.Active?.Id == "sword" && inv.Previous == null, $"start: sword in hands, no previous: {inv.Active?.Id}/{inv.Previous?.Id ?? "none"}", "sword/none");
            Check(hud.PreviousWeaponShown == null, $"no previous-weapon circle yet: {hud.PreviousWeaponShown ?? "hidden"}", "hidden");
            var swaps = wheel.Swaps;
            input.ScriptTap(GameAction.Wheel);
            yield return 10;
            Check(inv.Active?.Id == "sword" && wheel.Swaps == swaps, $"tap without a previous weapon changes nothing: {inv.Active?.Id}", "sword");

            input.ScriptHold(GameAction.Wheel, true);
            for (int f = 0; f < 240 && !WeaponWheel.IsOpen; f++)
                yield return 1;
            wheel.ScriptedSector = colors.IndexOf("red");
            yield return 6;
            input.ScriptHold(GameAction.Wheel, false);
            yield return 10;
            wheel.ScriptedSector = null;
            Check(inv.Active?.Id == "shotgun" && inv.Previous?.Id == "sword", $"wheel → shotgun, previous sword: {inv.Active?.Id}/{inv.Previous?.Id}", "shotgun/sword");
            Check(hud.PreviousWeaponShown == "sword", $"HUD circle shows the previous weapon: {hud.PreviousWeaponShown ?? "hidden"}", "sword");
            var primary = GameObject.Find("Primary")?.GetComponent<RectTransform>();
            var small = hud.PreviousWeaponRect;
            if (primary != null && small != null)
            {
                var a = primary.position;
                var b = small.position;
                var smaller = small.lossyScale.x < primary.lossyScale.x * 0.7f;
                var centerA = (Vector2)primary.TransformPoint(primary.rect.center);
                Check(smaller && b.x > centerA.x && b.y < centerA.y, $"circle is smaller and right-below the current one: scale {small.lossyScale.x / primary.lossyScale.x:0.00}, offset {(Vector2)b - centerA}", "smaller, x+, y-");
            }

            Shot("hud_previous_sword");

            var until = Time.unscaledTime + 0.8f;
            while (Time.unscaledTime < until)
                yield return 1;
            input.ScriptTap(GameAction.Wheel);
            var opened = false;
            for (int f = 0; f < 15; f++)
            {
                opened |= WeaponWheel.IsOpen;
                yield return 1;
            }

            Check(!opened, "a tap never opens the wheel", "closed");
            Check(inv.Active?.Id == "sword" && inv.Previous?.Id == "shotgun" && wheel.Swaps == swaps + 1,
                $"tap → previous weapon: {inv.Active?.Id}/{inv.Previous?.Id}, swaps {wheel.Swaps - swaps}", "sword/shotgun, 1");
            Check(hud.PreviousWeaponShown == "shotgun", $"HUD circle follows the swap: {hud.PreviousWeaponShown ?? "hidden"}", "shotgun");
            Shot("hud_previous_shotgun");
            fsm.SetState<PlayState>();
            yield return 5;
        }
    }
}
