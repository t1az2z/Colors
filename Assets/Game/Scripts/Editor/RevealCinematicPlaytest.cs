using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColorsAction.Save;
using ColorsAction.States;
using ColorsAction.Unity.Voxel;
using GameCore.Events;
using GameCore.Fsm;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон отлёта камеры на раскрытие зоны (<see cref="RevealDirector"/>) на карте VoxelLevels/RevealTest:
    /// костёр — отлёт до меню, меню после него; сундук — кольцо ждёт отлёта, мир стоит, камера уходит выше и дальше,
    /// кольцо идёт в кадре, всё возвращается; осколок — сцена подбора отдаёт камеру прямо в отлёт, Esc/Start — пропуск
    /// (пауза не открывается); враг при мёртвом персонаже — зона открывается без сцены. Звук выключен на время прогона.
    /// Меню: ColorsAction → Debug → Run Reveal Cinematic Playtest (fresh). Итог — <c>Logs/reveal_cinematic_playtest_result.txt</c>,
    /// кадры — Temp/RevealCinematic_&lt;время&gt;.
    /// </summary>
    public static class RevealCinematicPlaytest
    {
        private const string Level = "VoxelLevels/RevealTest";
        private const string MutedKey = "ColorsAction.RevealCinematic.WasMuted";
        private const string MutingKey = "ColorsAction.RevealCinematic.Muting";

        private static IEnumerator routine;
        private static readonly Stack<IEnumerator> nested = new Stack<IEnumerator>();
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("RevealCinematicPlaytest", "reveal_cinematic_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Reveal Cinematic Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Reveal cinematic playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "RevealCinematicSave"))
            };
            LastReport = "starting";
            Mute();
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void Mute()
        {
            if (SessionState.GetBool(MutingKey, false))
                return;
            SessionState.SetBool(MutingKey, true);
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
            EditorUtility.audioMasterMute = true;
        }

        private static void Unmute()
        {
            if (!SessionState.GetBool(MutingKey, false))
                return;
            SessionState.SetBool(MutingKey, false);
            EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
        }

        [InitializeOnLoadMethod]
        private static void Resubscribe()
        {
            if (!SessionState.GetBool(MutingKey, false))
                return;
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Unmute();
                return;
            }

            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                if (routine == null)
                {
                    Run();
                    waitUntil = Time.frameCount + 10;
                }
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                Unmute();
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Reveal cinematic playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "RevealCinematic_" + System.DateTime.Now.ToString("HHmmss")));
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

            // Мир в отлёте стоит (timeScale 0): ожидания — по реальному времени игры.
            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil || Time.unscaledTime < waitUntilTime)
                return;
            lastFrame = Time.frameCount;
            bool more;
            object current = null;
            try
            {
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
                waitUntilTime = Time.unscaledTime + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"REVEAL CINEMATIC PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"REVEAL CINEMATIC PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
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

        private static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(player != null && bootstrap != null, "scene has player and bootstrap");
            if (player == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            ShaderUtil.allowAsyncCompilation = false;
            yield return 0.6f;

            var view = Object.FindAnyObjectByType<WorldRevealView>();
            var director = RevealDirector.Instance;
            var rig = Object.FindAnyObjectByType<CameraRig>();
            var input = Object.FindAnyObjectByType<GameInput>();
            Check(view != null && view.Reveal != null && director != null && rig != null && input != null,
                "reveal view, director, camera rig and input exist");
            if (view == null || view.Reveal == null || director == null || rig == null || input == null)
                yield break;
            Check(view.Deferred, "animated rings wait for the fly-out (WorldRevealView.Deferred)", "Deferred");
            var reveal = view.Reveal;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var events = bootstrap.Resolver.Resolve<IEventBus>();
            var fsm = bootstrap.Resolver.Resolve<StateMachine>();
            var cam = Camera.main;
            int bonfire = reveal.IndexOf("zone_bonfire"), chest = reveal.IndexOf("zone_chest"),
                enemyZone = reveal.IndexOf("zone_enemy"), shardZone = reveal.IndexOf("zone_shard");
            var normalDistance = rig.Distance;
            var normalPitch = rig.Pitch;

            // Ждать отлёта (не дольше limit с реального времени).
            IEnumerator WaitPlaying(float limit)
            {
                var t0 = Time.realtimeSinceStartup;
                while (!RevealDirector.Playing && Time.realtimeSinceStartup - t0 < limit)
                    yield return 1;
            }

            // Отлёт целиком: кадры по ходу, проверки дальности, наклона, застывшего мира и кольца в кадре.
            IEnumerator Watch(int index, string name, bool frozen)
            {
                var maxDistance = 0f;
                var maxPitch = 0f;
                var worldStill = true;
                var ringInShot = false;
                var centerOff = 0f;
                var fogOff = 0f;
                var farthest = 0f;
                var shots = 0;
                var t0 = Time.realtimeSinceStartup;
                while (RevealDirector.Playing && Time.realtimeSinceStartup - t0 < 12f)
                {
                    if (rig.ShotActive)
                    {
                        maxDistance = Mathf.Max(maxDistance, rig.ShotDistance);
                        maxPitch = Mathf.Max(maxPitch, rig.ShotPitch);
                        // Изгиб и туман — от точки взгляда сцены, а не от игрока (иначе далёкая зона в тумане).
                        centerOff = Mathf.Max(centerOff, FlatDistance(CurvedWorld.Center, rig.ShotLook));
                        fogOff = Mathf.Max(fogOff, FlatDistance(Shader.GetGlobalVector("_AtmoCenter"), rig.ShotLook));
                        farthest = Mathf.Max(farthest, FlatDistance(player.transform.position, rig.ShotLook));
                    }

                    if (frozen && Time.timeScale > 0f)
                        worldStill = false;
                    var r = view.RadiusOf(index);
                    if (r > 0f && r < 1000f && rig.ShotDistance > normalDistance)
                        ringInShot = true;
                    if (shots < 5 && Time.realtimeSinceStartup - t0 > 0.35f + shots * 0.7f)
                    {
                        Shot(cam, $"{name}_{shots + 1}");
                        shots++;
                    }

                    yield return 1;
                }

                Check(!RevealDirector.Playing, $"{name}: fly-out ends ({Time.realtimeSinceStartup - t0:F1}s)", "ends within 12s");
                Check(maxDistance > normalDistance + 2f && maxPitch > normalPitch + 10f,
                    $"{name}: camera flies out: up to {maxDistance:F1} m (normal {normalDistance:F1}), pitch {maxPitch:F0}° (normal {normalPitch:F0}°)",
                    "farther and steeper");
                Check(ringInShot, $"{name}: the ring grows while the camera is out", "ring during the shot");
                if (frozen)
                    Check(worldStill, $"{name}: the world stands still during the fly-out", "timeScale 0");
                Check(centerOff < 0.05f && fogOff < 1.5f,
                    $"{name}: world bend and fog centre follow the shot (bend off {centerOff:F2} m, fog off {fogOff:F2} m, shot up to {farthest:F1} m from the player)",
                    "centred on the shot");
                yield return 0.5f;
                Check(FlatDistance(CurvedWorld.Center, player.transform.position) < 0.05f,
                    $"{name}: world bend is back on the player ({FlatDistance(CurvedWorld.Center, player.transform.position):F2} m)", "on the player");
                Check(!rig.ShotActive && Time.timeScale > 0f && HudFade.Alpha > 0.9f || fsm.Current is BonfireState,
                    $"{name}: camera, time and HUD are back (timeScale {Time.timeScale}, HUD {HudFade.Alpha:F2})", "normal");
            }

            // 1. Костёр: отлёт до меню, меню после него.
            player.Teleport(new Vector3(11.5f, 1f, 4.5f), 0f);
            yield return 0.4f;
            events.Publish(new BonfireRestRequested("bonfire_1"));
            yield return 1;
            Check(fsm.Current is BonfireState && view.HeldCount == 1 && view.RadiusOf(bonfire) < 0f,
                $"bonfire: rest started, its zone waits (held {view.HeldCount}, radius {view.RadiusOf(bonfire):F1})", "held, grey");
            yield return WaitPlaying(4f);
            Check(RevealDirector.Playing && (fsm.Current as BonfireState)?.Screen == null, "bonfire: the fly-out plays before the menu", "playing, no menu");
            var sawMenuDuring = false;
            var t1 = Time.realtimeSinceStartup;
            while (RevealDirector.Playing && Time.realtimeSinceStartup - t1 < 12f)
            {
                if ((fsm.Current as BonfireState)?.Screen != null)
                    sawMenuDuring = true;
                if (Time.realtimeSinceStartup - t1 > 1.6f && Time.realtimeSinceStartup - t1 < 1.7f)
                    Shot(cam, "1_bonfire_out");
                yield return 1;
            }

            Check(!sawMenuDuring, "bonfire: the menu never overlaps the fly-out", "no menu during");
            var t2 = Time.realtimeSinceStartup;
            while ((fsm.Current as BonfireState)?.Screen == null && Time.realtimeSinceStartup - t2 < 6f)
                yield return 1;
            Check((fsm.Current as BonfireState)?.Screen != null, $"bonfire: the menu opens after the fly-out ({Time.realtimeSinceStartup - t2:F1}s)", "menu");
            Shot(cam, "1_bonfire_menu");
            fsm.SetState<PlayState>();
            yield return 1f;

            // 2. Сундук: полный отлёт.
            var chestObj = Object.FindAnyObjectByType<Chest>();
            Check(chestObj != null, "chest is on the map");
            if (chestObj != null)
            {
                player.Teleport(new Vector3(24.5f, 1f, 6.5f), 90f);
                yield return 0.5f;
                normalDistance = rig.Distance;
                Shot(cam, "2_chest_0_before");
                chestObj.Interact(player.transform.position);
                yield return 2;
                // Как после погони: зона раскрылась, а персонаж уже далеко от неё (туман не должен висеть над зоной).
                player.Teleport(new Vector3(6.5f, 1f, 18.5f), 90f);
                Check(view.HeldCount == 1 && view.RadiusOf(chest) < 0f && reveal.IsRevealed(chest),
                    "chest: the zone is revealed in the session but its ring waits", "held");
                Check(!RevealDirector.Playing, "chest: no fly-out before the start delay", "not yet");
                yield return WaitPlaying(3f);
                Check(RevealDirector.Playing, "chest: the fly-out starts", "playing");
                yield return Watch(chest, "2_chest", true);
                var t3 = Time.realtimeSinceStartup;
                while (view.Animating && Time.realtimeSinceStartup - t3 < 6f)
                    yield return 1;
                Check(view.RadiusOf(chest) > 1000f, "chest: the zone ends fully open", "open");
                yield return 0.5f;
            }

            // 3. Осколок: сцена подбора отдаёт камеру прямо в отлёт; Esc/Start — пропуск, пауза не открывается.
            var shard = GameObject.Find("Pickup_green_shard");
            Check(shard != null, "green shard lies on the map", "Pickup_green_shard");
            if (shard != null)
            {
                player.Teleport(shard.transform.position + Vector3.back * 1.1f, 0f);
                yield return 0.6f;
                input.ScriptPress(GameAction.Interact);
                yield return 2;
                Check(PickupSequence.Playing, "shard: F starts the pickup scene", "PickupSequence.Playing");
                var heldDuringPickup = true;
                var gap = false;
                var handedOff = false;
                var t4 = Time.realtimeSinceStartup;
                while ((PickupSequence.Playing || RevealDirector.Playing) && Time.realtimeSinceStartup - t4 < 10f)
                {
                    if (PickupSequence.Playing && view.RadiusOf(shardZone) >= 0f)
                        heldDuringPickup = false;
                    if (!rig.ShotActive)
                        gap = true;
                    if (RevealDirector.Playing && !handedOff)
                    {
                        handedOff = true;
                        Check(!PickupSequence.Playing, "shard: the fly-out starts when the pickup scene ends", "after pickup");
                        Shot(cam, "3_shard_1_handoff");
                    }

                    if (handedOff && Time.realtimeSinceStartup - t4 > 0f && director.Indices.Count > 0 && view.RadiusOf(shardZone) > 4f && !director.Skipped)
                    {
                        Shot(cam, "3_shard_2_ring");
                        report.AppendLine($"  info shard shot: look {rig.ShotLook}, yaw {rig.ShotYaw:F0}, pitch {rig.ShotPitch:F0}, distance {rig.ShotDistance:F1}, " +
                                          $"ring radius {view.RadiusOf(shardZone):F1}, player {player.transform.position}, frame distance {director.FrameDistance:F1}");
                        // Пропуск: Esc / Start.
                        input.ScriptPress(GameAction.Pause);
                        yield return 2;
                        Check(director.Skipped, "shard: Esc / Start skips the fly-out", "skipped");
                        continue;
                    }

                    yield return 1;
                }

                Check(heldDuringPickup, "shard: the ring waits during the pickup scene", "grey during pickup");
                Check(handedOff, "shard: the pickup scene hands the camera to the fly-out", "handed off");
                Check(!gap, "shard: the camera never snaps back between the two scenes", "shot all the way");
                yield return 0.3f;
                Check(fsm.Current is PlayState, $"shard: skipping does not open the pause ({fsm.Current?.GetType().Name})", "PlayState");
                Check(!rig.ShotActive && Time.timeScale > 0f, "shard: camera and time are back after the skip", "normal");
                var t5 = Time.realtimeSinceStartup;
                while (view.Animating && Time.realtimeSinceStartup - t5 < 3f)
                    yield return 1;
                Check(view.RadiusOf(shardZone) > 1000f, $"shard: the skipped ring finishes fast ({Time.realtimeSinceStartup - t5:F1}s after)", "open");
            }

            // 4. Враг раскрывает зону, а персонаж в это время мёртв: зона открывается без сцены.
            session.Vitals.Kill();
            reveal.Fire("enemyspawn_1");
            yield return 3;
            Check(view.HeldCount == 0 && view.RadiusOf(enemyZone) > 1000f && !RevealDirector.Playing,
                "dead player: the zone opens at once, no fly-out", "open, no cinematic");
            session.Vitals.Revive();
            yield return 0.5f;

            var data = SaveSnapshot.Capture(session, null, Level);
            var saved = data.LevelOf(Level, false)?.Zones;
            Check(saved != null && saved.Count == 4, $"all four zones are saved ({(saved != null ? string.Join(",", saved) : "none")})", "4 zones");
            ShaderUtil.allowAsyncCompilation = true;
            yield return 2;
        }
    }
}
