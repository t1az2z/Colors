using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.UI;
using GameCore.Config;
using GameCore.Newtonsoft;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Экран смерти (<see cref="DeathScreenView"/>, Configs/DeathScreen.json).
    /// 1) Листы паттернов без Play Mode: ColorsAction → Debug → Death Screen → Render Pattern Sheets —
    ///    все паттерны на сером фоне на нескольких стадиях хода + кадры каждого паттерна для GIF (Tools/Dev/frames_to_gif.py),
    ///    папка Temp/DeathScreen_&lt;время&gt;.
    /// 2) Автопрогон в игре: ColorsAction → Debug → Run Death Screen Playtest (fresh) — игрок гибнет несколько раз от
    ///    врагов разных цветов и от «падения»: каждый раз новый паттерн, цвета — убийца и цвет напротив на круге,
    ///    перенос к костру только под закрытым экраном, управление возвращается, экран убран. Звук выключен на время
    ///    прогона. Итог — <c>Logs/death_screen_playtest_result.txt</c>, кадры первых смертей — Temp/DeathScreen_&lt;время&gt;.
    /// </summary>
    public static class DeathScreenPlaytest
    {
        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilReal;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("DeathScreenPlaytest", "death_screen_playtest_result.txt");

        private const string MutedKey = "ColorsAction.DeathScreenPlaytest.WasMuted";

        public static string LastReport { get; private set; } = "not run";
        public static string ShotDir => shotDir;

        private static string NewDir() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DeathScreen_" + System.DateTime.Now.ToString("HHmmss")));

        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(Path.Combine(Application.streamingAssetsPath, "Configs")), new NewtonsoftConfigSerializer());

        // ---------- Листы паттернов (без Play Mode) ----------

        [MenuItem("ColorsAction/Debug/Death Screen/Render Pattern Sheets")]
        public static void RenderSheetsMenu() => Debug.Log("Death screen sheets: " + RenderSheets(null, "red", true));

        /// <summary>
        /// Листы всех паттернов (ход 0.35 / 0.6 / 1 / 1.4) и, если <paramref name="frames"/>, кадры каждого паттерна
        /// (frame_*.png в папке паттерна). Цвета — убийца <paramref name="killerColor"/> и цвет напротив на круге.
        /// Возвращает папку.
        /// </summary>
        public static string RenderSheets(string dir, string killerColor, bool frames)
        {
            dir ??= NewDir();
            Directory.CreateDirectory(dir);
            var configs = Configs();
            var config = configs.Load<DeathScreenConfig>(DeathScreenConfig.Key);
            var palette = new Palette(configs);
            var colors = DeathColors.Resolve(new ColorWheel(configs.Load<CombatConfig>(ConfigKeys.Combat)), killerColor);
            var a = colors.Killer != null ? palette.Get(colors.Killer) : Palette.Parse(config.NeutralColor);
            var b = colors.Counter != null ? palette.Get(colors.Counter) : Palette.Parse(config.NeutralCounterColor);
            var material = DeathScreenView.CreateMaterial();
            var patterns = config.Patterns.Where(p => p.Enabled).ToList();
            const int tileW = 320, tileH = 180, columns = 8;
            var rows = (patterns.Count + columns - 1) / columns;
            foreach (var progress in new[] { 0.35f, 0.6f, 1f, 1.4f })
            {
                var sheet = new Texture2D(tileW * columns, tileH * rows, TextureFormat.RGB24, false);
                var fill = Enumerable.Repeat(new Color(0.2f, 0.2f, 0.22f), sheet.width * sheet.height).ToArray();
                sheet.SetPixels(fill);
                for (int k = 0; k < patterns.Count; k++)
                {
                    DeathScreenView.Setup(material, patterns[k], config, a, b, new Vector2(0.4f, 0.45f), 17 + k, false, false);
                    var tile = Compose(material, progress, null, tileW, tileH);
                    sheet.SetPixels(k % columns * tileW, (rows - 1 - k / columns) * tileH, tileW, tileH, tile.GetPixels());
                    Object.DestroyImmediate(tile);
                }

                sheet.Apply();
                File.WriteAllBytes(Path.Combine(dir, "sheet_" + progress.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ".png"), sheet.EncodeToPNG());
                Object.DestroyImmediate(sheet);
            }

            File.WriteAllLines(Path.Combine(dir, "sheet_order.txt"), patterns.Select((p, k) => $"{k + 1}. {p.Id}"));
            if (frames)
                for (int k = 0; k < patterns.Count; k++)
                {
                    var folder = Path.Combine(dir, $"{k + 1:00}_{patterns[k].Id}");
                    Directory.CreateDirectory(folder);
                    DeathScreenView.Setup(material, patterns[k], config, a, b, new Vector2(0.4f, 0.45f), 17 + k, false, false);
                    var n = 0;
                    for (float p = 0f; p <= 2.001f; p += 0.05f)
                    {
                        var frame = Compose(material, p, null, 480, 270);
                        File.WriteAllBytes(Path.Combine(folder, $"frame_{n++:000}.png"), frame.EncodeToPNG());
                        // Держим закрытый экран пару кадров, как в игре.
                        if (Mathf.Abs(p - 1f) < 0.01f)
                            for (int h = 0; h < 2; h++)
                                File.WriteAllBytes(Path.Combine(folder, $"frame_{n++:000}.png"), frame.EncodeToPNG());
                        Object.DestroyImmediate(frame);
                    }
                }

            Object.DestroyImmediate(material);
            return dir;
        }

        /// <summary>Кадр: фон (картинка или светло-серый мир) и поверх заливка с ходом <paramref name="progress"/>.</summary>
        public static Texture2D Compose(Material material, float progress, Texture background, int width, int height)
        {
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            if (background != null)
                Graphics.Blit(background, rt);
            else
            {
                RenderTexture.active = rt;
                GL.Clear(true, true, new Color(0.9f, 0.9f, 0.91f));
            }

            material.SetFloat("_Progress", progress);
            material.SetVector("_Size", new Vector4(width, height, 0f, 0f));
            Graphics.Blit(Texture2D.whiteTexture, rt, material);
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            return tex;
        }

        // ---------- Автопрогон в игре ----------

        [MenuItem("ColorsAction/Debug/Run Death Screen Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Death screen playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "sword" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DeathScreenPlaytestSave"))
            };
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
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Death screen playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = NewDir();
            routine = Sequence();
            waitUntil = 0;
            waitUntilReal = 0f;
            lastFrame = -1;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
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

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil || Time.realtimeSinceStartup < waitUntilReal)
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
            if (more && routine.Current is float seconds)
                waitUntilReal = Time.realtimeSinceStartup + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"DEATH SCREEN PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"DEATH SCREEN PLAYTEST FAILED ({failures}/{result.Total})\n")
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

        /// <summary>Кадр игровой камеры с заливкой экрана смерти поверх (оверлей-канвас камера не рисует).</summary>
        private static void Frame(string folder, int index)
        {
            var camera = Camera.main;
            var view = DeathScreenView.Instance;
            if (camera == null)
                return;
            const int width = 960, height = 540;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previousTarget = camera.targetTexture;
            camera.targetTexture = rt;
            camera.Render();
            camera.targetTexture = previousTarget;
            Texture2D tex;
            var material = view != null && view.Showing ? view.Material : null;
            if (material != null)
            {
                tex = Compose(material, view.Progress, rt, width, height);
                material.SetVector("_Size", new Vector4(Screen.width, Screen.height, 0f, 0f));
            }
            else
            {
                var previous = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                RenderTexture.active = previous;
            }

            RenderTexture.ReleaseTemporary(rt);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, $"frame_{index:000}.png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var damage = player != null ? player.GetComponent<PlayerDamageReceiver>() : null;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(player != null && damage != null && bootstrap != null, "scene has player, damage receiver, bootstrap");
            if (damage == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var configs = bootstrap.Resolver.Resolve<ConfigService>();
            var config = configs.Load<DeathScreenConfig>(DeathScreenConfig.Key);
            var wheel = new ColorWheel(configs.Load<CombatConfig>(ConfigKeys.Combat));
            var timeline = new DeathTimeline(config);
            yield return 1f;

            // Убийцы: враги разных цветов и смерть без убийцы (как падение) — нейтральные цвета.
            var killers = new[] { "red", "orange", null, "lilac", "teal", "green", "blue", "yellow" };
            var patterns = new List<string>();
            for (int k = 0; k < killers.Length; k++)
            {
                session.Vitals.Health.Restore();
                var spawn = player.SpawnPoint ?? Vector3.zero;
                // Отходим от костра, чтобы перенос был заметен.
                player.Teleport(spawn + new Vector3(3f, 0f, 2f), 0f);
                yield return 10;
                var deathsBefore = damage.DeathCount;
                damage.ReceiveEnemyHit(100000f, player.transform.position + player.Forward, 1f, true, killers[k]);
                Check(damage.Dead && damage.DeathCount == deathsBefore + 1, $"death {k + 1} ({killers[k] ?? "no killer"}): player is dead: {damage.Dead}");
                Check(damage.DeathScreenActive && damage.LastDeathPattern != null, $"death {k + 1}: death screen started: {damage.LastDeathPattern}");
                patterns.Add(damage.LastDeathPattern);
                var colors = damage.LastDeathColors;
                var expectedCounter = killers[k] == null ? null : wheel.Opposite(killers[k]);
                Check(colors.Killer == killers[k] && colors.Counter == expectedCounter,
                    $"death {k + 1}: colors killer/counter: {colors.Killer ?? "-"}/{colors.Counter ?? "-"}", $"{killers[k] ?? "-"}/{expectedCounter ?? "-"}");

                // Время — по часам экрана смерти (игровое): Time.time вне цикла кадра при пошаговом Play Mode врёт.
                var screenTime = 0f;
                var loops = 0;
                var frame = 0;
                var record = k < 3;
                var folder = Path.Combine(shotDir, $"death_{k + 1}_{damage.LastDeathPattern}");
                var sawFull = false;
                var controlAt = -1f;
                while (damage.DeathScreenActive && loops++ < 900)
                {
                    var view = DeathScreenView.Instance;
                    if (view != null && view.Progress >= 1f && view.Progress < 2f)
                        sawFull = true;
                    screenTime = damage.DeathScreenTime;
                    if (controlAt < 0f && !damage.Dead && !player.Frozen)
                        controlAt = screenTime;
                    if (record)
                        Frame(folder, frame++);
                    yield return 1;
                }

                Check(!damage.DeathScreenActive, $"death {k + 1}: death screen finished in {screenTime:F2}s", $"≤ {timeline.End + 0.2f:F2}s");
                Check(sawFull, $"death {k + 1}: screen was fully covered at some frame");
                Check(damage.RespawnCoverProgress >= 1f, $"death {k + 1}: respawned under a covered screen, progress {damage.RespawnCoverProgress:F2}", "≥ 1");
                Check(!damage.Dead && !player.Frozen, $"death {k + 1}: player alive with control: dead {damage.Dead}, frozen {player.Frozen}");
                Check(controlAt > 0f && controlAt <= timeline.ControlTime + 0.15f, $"death {k + 1}: control back after {controlAt:F2}s", $"≤ {timeline.ControlTime:F2}s");
                var offset = player.transform.position - spawn;
                offset.y = 0f;
                Check(offset.magnitude < 1f, $"death {k + 1}: player at the bonfire/spawn, {offset.magnitude:F2} m away", "< 1 m");
                var view2 = DeathScreenView.Instance;
                Check(view2 != null && !view2.Showing, $"death {k + 1}: overlay hidden");
                if (record)
                    for (int extra = 0; extra < 6; extra++)
                    {
                        Frame(folder, frame++);
                        yield return 1;
                    }

                yield return 20;
            }

            Check(patterns.Distinct().Count() == patterns.Count, $"every death got a new pattern: {string.Join(", ", patterns)}");
            report.AppendLine("  patterns: " + string.Join(", ", patterns));
        }
    }
}
