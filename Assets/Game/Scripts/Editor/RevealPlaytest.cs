using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Save;
using ColorsAction.Unity.Voxel;
using GameCore.Events;
using GameCore.Config;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон раскрытия мира на карте VoxelLevels/RevealTest (<c>Tools/Level/make_reveal_test_level.py</c>):
    /// зона "start" открыта сразу, три зоны раскрываются первым отдыхом у костра, открытием сундука и смертью врага.
    /// Проверки: состояние зон в начале, кольцо растёт и доходит до края, зона попадает в сохранение, второй отдых и
    /// возрождение врага ничего не меняют. Кадры: общий вид сверху по ходу каждого кольца и игровая камера.
    /// Меню: ColorsAction → Debug → Run Reveal Playtest (fresh) — сам запускает Play Mode на этой карте без меню.
    /// Итог — <c>Logs/reveal_playtest_result.txt</c>, кадры — Temp/RevealPlaytest_&lt;время&gt;.
    /// </summary>
    public static class RevealPlaytest
    {
        private const string Level = "VoxelLevels/RevealTest";

        private static IEnumerator routine;
        private static readonly Stack<IEnumerator> nested = new Stack<IEnumerator>();
        private static object current;
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("RevealPlaytest", "reveal_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        /// <summary>Запуск из меню (fresh): после итога выйти из Play Mode и вернуть звук, как было.</summary>
        private static bool fresh;
        private static bool wasMuted;

        [MenuItem("ColorsAction/Debug/Run Reveal Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Reveal playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "RevealPlaytestSave"))
            };
            LastReport = "starting";
            fresh = true;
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
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                if (fresh)
                {
                    fresh = false;
                    EditorUtility.audioMasterMute = wasMuted;
                }
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Reveal playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "RevealPlaytest_" + System.DateTime.Now.ToString("HHmmss")));
            routine = Sequence();
            nested.Clear();
            waitUntil = 0;
            waitUntilTime = 0f;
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

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil || Time.time < waitUntilTime)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                // Вложенные шаги (yield return IEnumerator) идут через стек.
                while (true)
                {
                    var top = nested.Count > 0 ? nested.Peek() : routine;
                    if (top.MoveNext())
                    {
                        if (top.Current is IEnumerator inner)
                        {
                            nested.Push(inner);
                            continue;
                        }

                        more = true;
                        current = top.Current;
                        break;
                    }

                    if (nested.Count == 0)
                    {
                        more = false;
                        current = null;
                        break;
                    }

                    nested.Pop();
                }
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                Check(false, "exception: " + e.Message, "no exception");
                more = false;
            }

            if (more && current is int frames)
                waitUntil = Time.frameCount + frames;
            if (more && current is float seconds)
                waitUntilTime = Time.time + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"REVEAL PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"REVEAL PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
            if (fresh)
            {
                // не оставлять Play Mode висеть после итога: следующий плейтест иначе откажется стартовать
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                EditorApplication.ExitPlaymode();
            }
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static void Shot(Camera camera, string name)
        {
            Directory.CreateDirectory(shotDir);
            if (camera == null)
                return;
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
            File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(player != null && bootstrap != null, "scene has player and bootstrap");
            if (player == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            ShaderUtil.allowAsyncCompilation = false;
            yield return 0.5f;

            var view = Object.FindAnyObjectByType<WorldRevealView>();
            Check(view != null && view.Reveal != null, "world reveal is built for the map", "WorldRevealView");
            if (view == null || view.Reveal == null)
                yield break;
            var reveal = view.Reveal;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var events = bootstrap.Resolver.Resolve<IEventBus>();
            int start = reveal.IndexOf("zone_start"), bonfire = reveal.IndexOf("zone_bonfire"),
                chest = reveal.IndexOf("zone_chest"), enemyZone = reveal.IndexOf("zone_enemy"), shardZone = reveal.IndexOf("zone_shard");
            Check(start == 1 && bonfire == 2 && chest == 3 && enemyZone == 4 && shardZone == 5,
                $"zones in file order: {start},{bonfire},{chest},{enemyZone},{shardZone}", "1,2,3,4,5");
            Check(reveal.IsRevealed(start) && !reveal.IsRevealed(bonfire) && !reveal.IsRevealed(chest) && !reveal.IsRevealed(enemyZone) &&
                  !reveal.IsRevealed(shardZone) && !reveal.IsRevealed(0),
                "at start only the 'start' zone is open, outside zones is grey", "start open, others closed");
            Check(view.RadiusOf(start) > 1000f && view.RadiusOf(bonfire) < 0f && view.RadiusOf(0) < 0f,
                $"shader state: start {view.RadiusOf(start)}, bonfire {view.RadiusOf(bonfire)}, outside {view.RadiusOf(0)}", "open / closed / closed");
            var scatter = GameObject.Find(ScatterView.RootName);
            var scatterMat = scatter != null ? scatter.GetComponentInChildren<MeshRenderer>()?.sharedMaterial : null;
            Check(scatterMat != null && scatterMat.shader.name == ScatterView.ShaderName, $"scatter uses {ScatterView.ShaderName}: {(scatterMat != null ? scatterMat.shader.name : "none")}", ScatterView.ShaderName);

            var cam = Camera.main;
            var overview = new GameObject("RevealPlaytestOverview").AddComponent<Camera>();
            overview.CopyFrom(cam);
            overview.ResetCullingMatrix();
            overview.transform.SetPositionAndRotation(new Vector3(18f, 34f, -10f), Quaternion.Euler(58f, 0f, 0f));
            overview.fieldOfView = 50f;
            overview.farClipPlane = 200f;
            overview.enabled = false;
            Shot(overview, "0_warmup");
            yield return 0.5f;
            Shot(overview, "1_start");

            // Ход одного кольца: радиус растёт, кадры по пути, в конце зона раскрыта целиком.
            IEnumerator Ring(int index, string name)
            {
                var sawGrowing = false;
                var last = -1f;
                var monotonic = true;
                var shots = 0;
                var t0 = Time.realtimeSinceStartup;
                // Кольцо ждёт отлёта камеры (RevealDirector), у осколка — ещё и конца сцены подбора.
                while (Time.realtimeSinceStartup - t0 < 14f)
                {
                    var r = view.RadiusOf(index);
                    if (r > 0f && r < 1000f)
                    {
                        sawGrowing = true;
                        if (r < last - 1e-3f)
                            monotonic = false;
                        last = r;
                        if (shots < 4 && Time.realtimeSinceStartup - t0 > 0.3f + shots * 0.35f)
                        {
                            Shot(overview, $"{name}_{shots + 1}");
                            Shot(cam, $"{name}_{shots + 1}_cam");
                            shots++;
                        }
                    }

                    if (r > 1000f && !view.Animating)
                        break;
                    yield return 1;
                }

                Check(sawGrowing && monotonic, $"{name}: the ring grows from the trigger (last radius {last:F1})", "growing radius");
                Check(view.RadiusOf(index) > 1000f && reveal.IsRevealed(index), $"{name}: the zone ends fully open", "open");
                Shot(overview, name + "_done");
            }

            // 1. Первый отдых у костра.
            player.Teleport(new Vector3(11.5f, 1f, 4.5f), 0f);
            yield return 0.3f;
            events.Publish(new BonfireRested("bonfire_1"));
            yield return Ring(bonfire, "2_bonfire");
            Check(session.RevealedZones.Contains("zone_bonfire"), "bonfire zone is stored in the session", "zone_bonfire");
            Check(!reveal.IsRevealed(chest) && !reveal.IsRevealed(enemyZone), "other zones stay closed", "closed");
            events.Publish(new BonfireRested("bonfire_1"));
            yield return 0.2f;
            Check(!view.Animating, "second rest at the same bonfire changes nothing", "no ring");

            // 2. Сундук: открытие (как от игрока).
            var chestObj = Object.FindAnyObjectByType<Chest>();
            Check(chestObj != null, "chest is on the map");
            if (chestObj != null)
            {
                player.Teleport(new Vector3(24.5f, 1f, 6.5f), 90f);
                yield return 0.3f;
                chestObj.Interact(player.transform.position);
                yield return 0.25f;
                Check(chestObj.Glowing, "opened chest glows while its loot is out", "glowing");
                yield return Ring(chest, "3_chest");
                Check(session.OpenedChests.Contains("chest_1"), "chest is opened", "chest_1");
                var t0 = Time.time;
                while (chestObj.Glowing && Time.time - t0 < 8f)
                    yield return 1;
                Check(!chestObj.Glowing, $"glow fades once the loot is collected ({Time.time - t0:F1}s after the ring)", "not glowing");

                // Как после загрузки сохранения: сундук из OpenedChests строится открытым и без свечения.
                var go = new GameObject("RevealPlaytestChestReload");
                go.transform.position = chestObj.transform.position + Vector3.right * 2f;
                var reloaded = go.AddComponent<Chest>();
                reloaded.Init("chest_1", null, 1, null);
                bootstrap.Inject(go);
                yield return 0.3f;
                Check(!reloaded.Available && !reloaded.Glowing, "loaded opened chest is open and dark", "open, not glowing");
                Object.Destroy(go);
            }

            // 3. Враг: смерть от ударов.
            EnemyController enemy = null;
            foreach (var e in EnemyController.All)
                if (e != null && !e.Dead)
                    enemy = e;
            Check(enemy != null, "enemy is on the map");
            if (enemy != null)
            {
                player.Teleport(new Vector3(18.5f, 1f, 13.5f), 0f);
                yield return 0.3f;
                for (int i = 0; i < 40 && !enemy.Dead; i++)
                {
                    enemy.ReceiveHit(new HitInfo { Damage = 50f, Direction = Vector3.forward, Point = enemy.transform.position, WeaponColor = Color.white, WeaponId = "sword" });
                    yield return 0.1f;
                }

                Check(enemy.Dead, "enemy dies", "dead");
                yield return Ring(enemyZone, "4_enemy");
            }

            // 4. Зелёный осколок, поставленный на карту предметом: F запускает сцену подбора, зону раскрывает подбор.
            var shard = GameObject.Find("Pickup_green_shard");
            var input = Object.FindAnyObjectByType<GameInput>();
            Check(shard != null && input != null, "green shard lies on the map", "Pickup_green_shard");
            if (shard != null && input != null)
            {
                Check(!reveal.IsRevealed(shardZone), "shard zone is closed before the pickup", "closed");
                player.Teleport(shard.transform.position + Vector3.back * 1.1f, 0f);
                yield return 0.5f;
                input.ScriptPress(GameAction.Interact);
                yield return 2;
                Check(PickupSequence.Playing, "F on the placed shard starts the pickup scene", "PickupSequence.Playing");
                yield return Ring(shardZone, "5_shard");
                for (float iEnd = Time.time + 10f; Time.time < iEnd && PickupSequence.Playing;)
                    yield return 1;
                Check(session.PickedItems.Contains("item_shard") && session.Inventory.CountOf("green_shard") >= 1,
                    "shard is in the inventory and stored as picked", "item_shard");
            }

            Check(!reveal.IsRevealed(0), "outside zones stays grey", "closed");

            // 5. Сохранение: раскрытые зоны в снимке карты.
            var data = SaveSnapshot.Capture(session, null, "VoxelLevels/RevealTest");
            var saved = data.LevelOf("VoxelLevels/RevealTest", false)?.Zones;
            Check(saved != null && saved.Count == 4 && saved.Contains("zone_bonfire") && saved.Contains("zone_chest") && saved.Contains("zone_enemy") && saved.Contains("zone_shard"),
                $"save keeps revealed zones: {(saved != null ? string.Join(",", saved) : "none")}", "zone_bonfire, zone_chest, zone_enemy, zone_shard");

            player.Teleport(new Vector3(14.5f, 1f, 8.5f), 45f);
            yield return 0.6f;
            Shot(cam, "5_game_camera");
            Object.Destroy(overview.gameObject);
            ShaderUtil.allowAsyncCompilation = true;
            yield return 2;
        }
    }
}
