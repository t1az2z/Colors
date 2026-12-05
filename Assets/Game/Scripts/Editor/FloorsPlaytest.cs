using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Прототип этажности (Docs/Floors.html) на карте VoxelLevels/FloorsTest
    /// (Tools/Level/make_floors_test_level.py). Звук выключен на время прогона.
    /// <para>1. Враги на двух ярусах друг над другом: под мостом враг на мосту не замечает игрока (4 блока выше), враг на
    /// тропе замечает; на мосту враг на тропе не замечает; над пещерой враг в зале не замечает, враг на холме — да; в башне
    /// враг внизу не замечает игрока на втором ярусе, а разбуженный внизу поднимается к нему по пандусу.</para>
    /// <para>2. Срез перекрытий (<see cref="FloorCutView"/>): в каждом месте — перекрытие над игроком есть/нет, у
    /// «крыши» есть столбцы; кадры игровой камерой (наклон и дальность Camera.json) с 4 углов для вариантов «выкл.»,
    /// «круг», «крыша» — Temp/FloorsShots/&lt;метка&gt;/&lt;место&gt;_&lt;угол&gt;_&lt;вариант&gt;.png.</para>
    /// Меню: ColorsAction → Debug → Run Floors Playtest (fresh); из CLI — <c>RunFresh("метка")</c>.
    /// Итог — Logs/floors_playtest_result.txt.
    /// </summary>
    public static class FloorsPlaytest
    {
        private const string Level = "VoxelLevels/FloorsTest";

        private static IEnumerator routine;
        private static float waitUntil;
        private static int lastFrame;
        private static string shotDir;
        private static bool muted, wasMuted;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("FloorsPlaytest", "floors_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        /// <summary>Только кадры (без проверки врагов) — быстрее при правке вида.</summary>
        public static bool ShotsOnly { get; set; }

        /// <summary>Только проверка врагов, без кадров.</summary>
        public static bool EnemiesOnly { get; set; }

        /// <summary>Сколько углов снимать (1..4) — меньше при отладке вида.</summary>
        public static int Angles { get; set; } = 4;

        /// <summary>Писать в лог, что лежит между камерой и игроком (отладка вида).</summary>
        public static bool Probe { get; set; }

        // Места: имя, где стоит игрок (ноги), есть ли над ним перекрытие.
        public static readonly (string name, Vector3 feet, bool covered)[] Places =
        {
            ("terraces", new Vector3(10.5f, 3f, 12.5f), false),
            ("bridge", new Vector3(21.5f, 1f, 15.5f), true),
            ("cave", new Vector3(40.5f, 1f, 10.5f), true),
            ("ruin", new Vector3(37.5f, 1f, 27.5f), true),
            ("tower_low", new Vector3(48.5f, 1f, 26.5f), true),
            ("tower_high", new Vector3(48.5f, 5f, 26.5f), true),
            ("descent", new Vector3(27.5f, 1.6f, 11.5f), true),
        };

        // Зона среза каждого места (FloorsTest, cutZones): вне зон срез не работает — тропа под мостом и террасы.
        public static readonly Dictionary<string, string> PlaceZones = new Dictionary<string, string>
        {
            { "terraces", null }, { "bridge", null }, { "cave", "cut_cave" }, { "ruin", "cut_ruin" },
            { "tower_low", "cut_tower" }, { "tower_high", "cut_tower" }, { "descent", "cut_descent" },
        };

        // Варианты кадров: имя в файле, вариант среза, высота среза над полом (null — из конфига).
        public static readonly (string name, FloorCutMode mode, int? height)[] Modes =
        {
            ("off", FloorCutMode.Off, null),
            ("circle", FloorCutMode.Circle, 2),
            ("circle_h1", FloorCutMode.Circle, 1),
            ("roof", FloorCutMode.Roof, 2),
            ("roof_h1", FloorCutMode.Roof, 1),
        };

        [MenuItem("ColorsAction/Debug/Run Floors Playtest (fresh)")]
        public static void RunFreshMenu() => RunFresh(System.DateTime.Now.ToString("HHmmss"));

        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Floors playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "FloorsPlaytestSave"))
            };
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "FloorsShots", label));
            LastReport = "starting";
            muted = true;
            wasMuted = EditorUtility.audioMasterMute;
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
                result.Begin();
                LastReport = "running";
                routine = Sequence();
                waitUntil = Time.realtimeSinceStartup + 0.5f;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                FloorCutView.ModeOverride = null;
                FloorCutView.HeightAboveOverride = null;
                FloorCutView.IgnoreZones = false;
                FloorCutView.Instant = false;
                if (muted)
                    EditorUtility.audioMasterMute = wasMuted;
                muted = false;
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

            if (Time.frameCount == lastFrame || Time.realtimeSinceStartup < waitUntil)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                result.Add(false, "exception: " + e, null);
                more = false;
            }

            if (more)
            {
                if (routine.Current is float seconds)
                    waitUntil = Time.realtimeSinceStartup + seconds;
                return;
            }

            EditorApplication.update -= Tick;
            routine = null;
            ShaderUtil.allowAsyncCompilation = true;
            result.Finish();
            LastReport = (result.Failures == 0 ? "PASS" : "FAIL") + " → " + shotDir;
            Debug.Log("Floors playtest: " + LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what, string expected = null) => result.Add(ok, what, expected);

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(player != null && bootstrap != null, "scene has player and bootstrap");
            if (player == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 1f;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            if (bootstrap.Resolver.TryResolve<ColorsAction.WorldTime.WorldClock>(out var clock))
                clock.SetHour(12f);
            var view = FloorCutView.Current;
            Check(view != null, "FloorCutView on the voxel level");
            if (view == null)
                yield break;

            if (Probe)
                ProbeMesh();
            if (!ShotsOnly)
            {
                if (Probe)
                    Debug.Log("FloorsEnemy start: " + string.Join("; ", Object.FindObjectsByType<EnemyController>(FindObjectsSortMode.None)
                        .Select(e => $"{e.name} {e.transform.position} fwd {e.transform.forward}")));
                var enemies = Object.FindObjectsByType<EnemyController>(FindObjectsSortMode.None).ToList();
                Check(enemies.Count == 7, "7 enemies on the map", "7, actual " + enemies.Count);
                for (var e = Enemies(player, session, enemies); e.MoveNext();)
                    yield return e.Current;
            }

            // Кадры: врагов убираем, чтобы не мешали.
            foreach (var enemy in Object.FindObjectsByType<EnemyController>(FindObjectsSortMode.None))
                Object.Destroy(enemy.gameObject);
            if (EnemiesOnly)
                yield break;
            for (var s = Shots(player, session, view); s.MoveNext();)
                yield return s.Current;
        }

        // ------------------------------------------------------------------ враги на двух ярусах

        private static EnemyController Near(List<EnemyController> enemies, Vector3 spawnFeet)
        {
            var at = spawnFeet + new Vector3(0.5f, 0f, 0.5f);
            return enemies.Where(e => e != null).OrderBy(e => (e.transform.position - at).sqrMagnitude).FirstOrDefault();
        }

        private static bool Noticed(EnemyController e)
        {
            if (Probe && e != null)
            {
                var m = typeof(EnemyController).GetMethod("CanReachPlayer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var player = Object.FindAnyObjectByType<PlayerController>();
                Debug.Log($"FloorsEnemy {e.name}: pos {e.transform.position}, fwd {e.transform.forward}, state {e.Brain.State}, " +
                          $"reach {m?.Invoke(e, null)}, player {player.transform.position}");
            }

            return e != null && e.Brain.State != EnemyState.Idle;
        }

        private static IEnumerator Hold(GameSession session, float seconds)
        {
            var until = Time.time + seconds;
            while (Time.time < until)
            {
                session.Vitals.Health.Restore();
                yield return null;
            }
        }

        private static IEnumerator Enemies(PlayerController player, GameSession session, List<EnemyController> all)
        {
            var bridge = Near(all, new Vector3(21, 5, 15));
            var path = Near(all, new Vector3(21, 1, 19));
            var cave = Near(all, new Vector3(40, 1, 10));
            var hill = Near(all, new Vector3(38, 5, 9));
            var low = Near(all, new Vector3(48, 1, 26));
            var high = Near(all, new Vector3(48, 5, 27));

            // а) под мостом: враг на мосту прямо сверху (4 блока) не замечает, враг на тропе (3.5 м, смотрит к мосту) — да
            player.Teleport(new Vector3(21.5f, 1.05f, 15.5f), 0f);
            for (var w = Hold(session, 3f); w.MoveNext();)
                yield return w.Current;
            Check(!Noticed(bridge), "under the bridge: enemy on the bridge above does not notice", "Idle, actual " + bridge?.Brain.State);
            Check(Noticed(path), "under the bridge: enemy on the path notices", "not Idle, actual " + path?.Brain.State);

            // б) игрок на восточном плато у моста (тот же ярус, враг на мосту смотрит на восток, 3 м) — мостовой враг замечает;
            // враг с тропы уже в погоне, но сквозь мост наверх не лезет (обходит по карте пути или бросает погоню).
            player.Teleport(new Vector3(24.5f, 5.05f, 15.5f), 270f);
            for (var w = Hold(session, 3f); w.MoveNext();)
                yield return w.Current;
            Check(Noticed(bridge), "on the bridge: enemy on the bridge notices", "not Idle, actual " + bridge?.Brain.State);
            Check(path == null || path.transform.position.y < 2f, "on the bridge: path enemy stays below (no climbing through the bridge)",
                "y < 2, actual " + (path != null ? path.transform.position.y.ToString("F2") : "-"));

            // в) над пещерой: враг в зале под игроком не замечает, враг на холме — да
            player.Teleport(new Vector3(39.5f, 5.05f, 11.5f), 0f);
            for (var w = Hold(session, 3f); w.MoveNext();)
                yield return w.Current;
            Check(!Noticed(cave), "on the hill: enemy in the cave below does not notice", "Idle, actual " + cave?.Brain.State);
            Check(Noticed(hill), "on the hill: enemy on the hill notices", "not Idle, actual " + hill?.Brain.State);

            // г) башня: игрок на втором ярусе над врагом внизу — нижний не замечает, верхний замечает
            player.Teleport(new Vector3(47.5f, 5.05f, 25.5f), 90f);
            for (var w = Hold(session, 3f); w.MoveNext();)
                yield return w.Current;
            Check(!Noticed(low), "tower upper floor: enemy downstairs does not notice", "Idle, actual " + low?.Brain.State);
            Check(Noticed(high), "tower upper floor: enemy upstairs notices", "not Idle, actual " + high?.Brain.State);
            if (high != null)
                Object.Destroy(high.gameObject);

            // д) путь между ярусами: нижнего врага будим тревогой (как от соседа), игрок уходит наверх — враг поднимается по пандусу
            player.Teleport(new Vector3(46.5f, 1.05f, 26.5f), 90f);
            low?.Brain.Alarm();
            for (var w = Hold(session, 1.5f); w.MoveNext();)
                yield return w.Current;
            Check(Noticed(low), "tower ground: alarmed enemy downstairs chases", "not Idle, actual " + low?.Brain.State);
            // Враг гонится, пока игрок не выше/ниже 3 м (EnemyController: available); поэтому игрок поднимается как в игре —
            // сначала на площадку между пандусами (верх 3), потом на второй ярус (верх 5).
            float best = 0f;
            player.Teleport(new Vector3(51.5f, 3.05f, 23.5f), 0f);
            for (int i = 0; i < 8 * 60 && low != null && best <= 2.5f; i++)
            {
                session.Vitals.Health.Restore();
                best = Mathf.Max(best, low.transform.position.y);
                if (Probe && i % 60 == 0)
                    Debug.Log($"FloorsClimb {i / 60}s: low {low.transform.position} {low.Brain.State}, player {player.transform.position}");
                yield return null;
            }

            player.Teleport(new Vector3(49.5f, 5.05f, 27.5f), 0f);
            for (int i = 0; i < 12 * 60 && low != null && best <= 4.8f; i++)
            {
                session.Vitals.Health.Restore();
                best = Mathf.Max(best, low.transform.position.y);
                yield return null;
            }

            Check(best > 4.8f, "tower: woken enemy climbs the ramp to the upper floor", "y > 4.8 within 12 s, actual max " + best.ToString("F2"));
        }

        // ------------------------------------------------------------------ кадры

        private static IEnumerator Shots(PlayerController player, GameSession session, FloorCutView view)
        {
            ShaderUtil.allowAsyncCompilation = false;
            Directory.CreateDirectory(shotDir);
            var rig = Object.FindAnyObjectByType<CameraRig>();
            var cam = Camera.main;
            Check(rig != null && cam != null, "camera rig and main camera");
            if (rig == null || cam == null)
                yield break;
            FloorCutView.Instant = true;

            // Зоны среза: настройки по умолчанию (круг, срез из зоны) — срез только в закрытых местах
            FloorCutView.ModeOverride = null;
            FloorCutView.HeightAboveOverride = null;
            FloorCutView.IgnoreZones = false;
            Check(view.ZonesOnly, "config: cut only in cut zones");
            foreach (var (name, feet, covered) in Places)
            {
                player.Teleport(feet + Vector3.up * 0.05f, 225f);
                for (var w = Hold(session, 0.6f); w.MoveNext();)
                    yield return w.Current;
                var zone = PlaceZones[name];
                Check(view.Zone?.Id == zone, $"{name}: cut zone", (zone ?? "none") + ", actual " + (view.Zone?.Id ?? "none"));
                bool cutOn = covered && zone != null;
                Check(view.Covered == cutOn && (view.CircleStrength > 0.99f) == cutOn, $"{name}: circle cut by default",
                    cutOn + ", actual covered " + view.Covered + ", circle " + view.CircleStrength.ToString("F2"));
                if (cutOn)
                    Check(Mathf.Approximately(view.CutY, Mathf.Floor(feet.y + 0.25f) + (view.Zone?.HeightAbove ?? 1)), $"{name}: cut height from the zone",
                        "floor + " + view.Zone?.HeightAbove + ", actual " + view.CutY);
            }

            // Сравнение вариантов — во всех местах, без зон
            FloorCutView.IgnoreZones = true;
            var manifest = new List<string>();
            foreach (var (name, feet, covered) in Places)
            {
                player.Teleport(feet + Vector3.up * 0.05f, 225f);
                for (var w = Hold(session, 0.6f); w.MoveNext();)
                    yield return w.Current;
                FloorCutView.ModeOverride = FloorCutMode.Roof;
                FloorCutView.HeightAboveOverride = 2; // ожидания Places — для среза «пол + 2»
                yield return 0.1f;
                Check(view.Covered == covered, $"{name}: overhead cover", covered + ", actual " + view.Covered);
                Check(!covered || view.RoofColumns > 0, $"{name}: roof mode hides columns", "> 0, actual " + view.RoofColumns);
                for (int a = 0; a < Mathf.Clamp(Angles, 1, 4); a++)
                {
                    float yaw = 45f + 90f * a;
                    foreach (var (variant, mode, height) in Modes)
                    {
                        FloorCutView.ModeOverride = mode;
                        FloorCutView.HeightAboveOverride = height;
                        session.Vitals.Health.Restore();
                        rig.SetShot(yaw, rig.Pitch, rig.Distance, player.transform.position + Vector3.up * 0.5f);
                        yield return 0.15f;
                        rig.SetShot(yaw, rig.Pitch, rig.Distance, player.transform.position + Vector3.up * 0.5f);
                        yield return 0.15f;
                        var file = $"{name}_{a}_{variant}";
                        // смена варианта включает другие варианты шейдеров: кадр вхолостую, чтобы они успели собраться
                        Shot(cam, null);
                        Shot(cam, file);
                        manifest.Add(file);
                        if (Probe && variant == "roof")
                        {
                            LogProbe(cam, player, view, file);
                            ProbeShots(cam, file);
                        }
                    }
                }
            }

            rig.ClearShot();
            FloorCutView.HeightAboveOverride = null;
            FloorCutView.IgnoreZones = false;
            File.WriteAllLines(Path.Combine(shotDir, "manifest.txt"), manifest);
            Check(manifest.Count == Places.Length * Mathf.Clamp(Angles, 1, 4) * Modes.Length, "all shots saved to " + shotDir);
        }

        // Отладка: есть ли в мешах земли верхние грани пола в клетках (под мостом, в тоннеле, в зале, снаружи).
        private static void ProbeMesh()
        {
            var cells = new[] { (21, 15, 1f), (21, 20, 1f), (35, 9, 1f), (39, 9, 1f), (36, 26, 1f), (18, 12, 5f) };
            var counts = new int[cells.Length];
            foreach (var mf in Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                if (!mf.name.StartsWith("Chunk") || mf.sharedMesh == null)
                    continue;
                var m = mf.sharedMesh;
                var v = m.vertices;
                var t = m.triangles;
                for (int i = 0; i < t.Length; i += 3)
                {
                    var a = mf.transform.TransformPoint(v[t[i]]);
                    var b = mf.transform.TransformPoint(v[t[i + 1]]);
                    var c = mf.transform.TransformPoint(v[t[i + 2]]);
                    var mid = (a + b + c) / 3f;
                    var n = Vector3.Cross(b - a, c - a);
                    for (int k = 0; k < cells.Length; k++)
                    {
                        var (x, z, y) = cells[k];
                        if (mid.x > x && mid.x < x + 1 && mid.z > z && mid.z < z + 1 && Mathf.Abs(mid.y - y) < 0.3f)
                            counts[k]++;
                    }
                }
            }

            Debug.Log("FloorsMesh " + string.Join("; ", cells.Select((c, k) => $"{c.Item1},{c.Item2} y{c.Item3}: {counts[k]} tris")));
        }

        // Отладка вида: тот же кадр без теней, без травы/листвы, без земли, без прочих объектов.
        private static void ProbeShots(Camera cam, string file)
        {
            var renderers = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
            var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude).Where(l => l.type == LightType.Directional).ToList();
            var shadows = lights.Select(l => l.shadows).ToList();
            foreach (var l in lights)
                l.shadows = LightShadows.None;
            Shot(cam, null);
            Shot(cam, file + "_noshadow");
            for (int i = 0; i < lights.Count; i++)
                lights[i].shadows = shadows[i];
            foreach (var (tag, pick) in new (string, System.Func<string, bool>)[]
                     {
                         ("nowater", n => n.Contains("Water")),
                         ("noplants", n => n.Contains("Grass") || n.Contains("Foliage")),
                         ("noterrain", n => n.Contains("Terrain")),
                         ("onlyterrain", n => !n.Contains("Terrain")),
                     })
            {
                var off = renderers.Where(r => r.enabled && r.sharedMaterial != null && pick(r.sharedMaterial.shader.name)).ToList();
                foreach (var r in off)
                    r.enabled = false;
                Shot(cam, null);
                Shot(cam, file + "_" + tag);
                foreach (var r in off)
                    r.enabled = true;
            }

            Debug.Log("FloorsProbe shaders: " + string.Join(", ", renderers.Where(r => r.sharedMaterial != null)
                .Select(r => r.sharedMaterial.shader.name).Distinct()));
        }

        private static void LogProbe(Camera cam, PlayerController player, FloorCutView view, string file)
        {
            var target = player.transform.position + Vector3.up * 0.5f;
            var from = cam.transform.position;
            var hits = Physics.RaycastAll(from, (target - from).normalized, Vector3.Distance(from, target), ~0, QueryTriggerInteraction.Ignore);
            var list = string.Join("; ", hits.OrderBy(h => h.distance).Select(h => $"{h.collider.name}@{h.point.x:F1},{h.point.y:F1},{h.point.z:F1}"));
            Debug.Log($"FloorsProbe {file}: player {player.transform.position}, cam {from}, cutY {view.CutY}, covered {view.Covered}, roof {view.RoofColumns}, hits: {list}");
        }

        private static void Shot(Camera camera, string name)
        {
            const int width = 1280, height = 720;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previousTarget = camera.targetTexture;
            camera.targetTexture = rt;
            camera.Render();
            camera.targetTexture = previousTarget;
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            if (name != null)
                File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
