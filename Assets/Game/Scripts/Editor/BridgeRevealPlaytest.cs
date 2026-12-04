using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон раскрытия зоны разводным мостом на карте VoxelLevels/BridgeRevealTest (BridgeTest с раскраской и зонами:
    /// zone_start — x 0..7, zone_bridge — x 8..17, триггер drawbridge_1): до опускания мост серый, как мир (материал с
    /// _REVEAL_PAINT, зона моста целиком — зона его середины), разрыв цепей зону не раскрывает, удар створки о берег —
    /// раскрывает: кольцо от середины моста (8.5, 3.5) ждёт отлёта камеры, отлёт проходит, после — зона раскрыта, настил
    /// на кадре коричневый, а не серый. Звук выключен на время прогона.
    /// Меню: ColorsAction → Debug → Run Bridge Reveal Playtest (fresh). Итог — <c>Logs/bridge_reveal_playtest_result.txt</c>,
    /// кадры — Temp/BridgeReveal_&lt;время&gt;.
    /// </summary>
    public static class BridgeRevealPlaytest
    {
        private const string Level = "VoxelLevels/BridgeRevealTest";
        private const string BridgeId = "drawbridge_1";
        private const string MutedKey = "ColorsAction.BridgeReveal.WasMuted";
        private const string MutingKey = "ColorsAction.BridgeReveal.Muting";

        private static IEnumerator routine;
        private static readonly Stack<IEnumerator> nested = new Stack<IEnumerator>();
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("BridgeRevealPlaytest", "bridge_reveal_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Bridge Reveal Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Bridge reveal playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "shotgun" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BridgeRevealSave"))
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
                Debug.LogWarning("Bridge reveal playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BridgeReveal_" + System.DateTime.Now.ToString("HHmmss")));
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
            ShaderUtil.allowAsyncCompilation = true;
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"BRIDGE REVEAL PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"BRIDGE REVEAL PLAYTEST FAILED ({failures}/{result.Total})\n")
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

        /// <summary>Кадр камеры в файл; возвращает цвет пикселя в точке мира <paramref name="probe"/> (null — не нужен).</summary>
        private static Color? Shot(Camera camera, string name, Vector3? probe = null)
        {
            Directory.CreateDirectory(shotDir);
            if (camera == null)
                return null;
            const int width = 1280, height = 720;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var previousTarget = camera.targetTexture;
            camera.targetTexture = rt;
            camera.Render();
            Vector3? screen = probe.HasValue ? camera.WorldToScreenPoint(probe.Value) : (Vector3?)null;
            camera.targetTexture = previousTarget;
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
            Color? pixel = null;
            if (screen.HasValue && screen.Value.z > 0f)
            {
                // среднее 5×5 вокруг точки: щели между досками не решают
                var sum = Color.black;
                var n = 0;
                for (int dx = -2; dx <= 2; dx++)
                for (int dy = -2; dy <= 2; dy++)
                {
                    var x = Mathf.Clamp(Mathf.RoundToInt(screen.Value.x) + dx * 2, 0, width - 1);
                    var y = Mathf.Clamp(Mathf.RoundToInt(screen.Value.y) + dy * 2, 0, height - 1);
                    sum += tex.GetPixel(x, y);
                    n++;
                }

                pixel = sum / n;
            }

            Object.DestroyImmediate(tex);
            return pixel;
        }

        private static float Warmth(Color c) => c.r - c.b;

        /// <summary>Кадр моста сверху-сбоку своей камерой (камера игры с берега смотрит на мост поверх стены).</summary>
        private static Color? BridgeShot(Camera main, DrawBridge bridge, string name, Vector3 probe)
        {
            var go = new GameObject("BridgeRevealShotCamera");
            var camera = go.AddComponent<Camera>();
            camera.CopyFrom(main);
            // CurvedWorld ставит камере игры свою матрицу отсечения — у копии она не к месту
            camera.ResetCullingMatrix();
            camera.enabled = false;
            var center = bridge.transform.TransformPoint(new Vector3(3.5f, 0f, 1f));
            go.transform.position = center + new Vector3(-2f, 15f, -12f);
            go.transform.LookAt(center);
            var pixel = Shot(camera, name, probe);
            Object.DestroyImmediate(go);
            return pixel;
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
            yield return 0.6f;

            var view = Object.FindAnyObjectByType<WorldRevealView>();
            var director = RevealDirector.Instance;
            DrawBridge bridge = null;
            foreach (var b in Object.FindObjectsByType<DrawBridge>(FindObjectsInactive.Exclude))
                if (b.Id == BridgeId)
                    bridge = b;
            Check(view != null && view.Reveal != null && director != null && bridge != null && bridge.Chain != null,
                "reveal view, director and the raised bridge exist");
            if (view == null || view.Reveal == null || director == null || bridge == null || bridge.Chain == null)
                yield break;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var cam = Camera.main;
            var zone = view.Reveal.IndexOf("zone_bridge");
            Check(zone > 0 && bridge.Zone == zone, $"the whole bridge belongs to its middle column's zone: bridge zone {bridge.Zone}, zone_bridge {zone}", "equal, > 0");
            var painted = 0;
            foreach (var r in bridge.GetComponentsInChildren<MeshRenderer>())
                if (r.sharedMaterial != null && r.sharedMaterial.IsKeywordEnabled("_REVEAL_PAINT"))
                    painted++;
            Check(painted > 20, $"planks, beams and stones are painted on reveal: {painted} parts with _REVEAL_PAINT", "> 20");
            Check(view.RadiusOf(zone) < 0f, $"zone_bridge is grey at start (radius {view.RadiusOf(zone):F1})", "closed");

            // Настил ближней створки (мир), середина: туда смотрит камера с берега.
            var deck = bridge.transform.TransformPoint(new Vector3(1.5f, 0.05f, 1f));
            player.Teleport(new Vector3(2.5f, 0f, 3.5f), 90f);
            yield return 2f;
            // первый кадр после загрузки — с недособранными шейдерами: прогрев
            Shot(cam, "0_warmup");
            yield return 0.5f;
            Shot(cam, "1_grey_player");
            var before = BridgeShot(cam, bridge, "1_grey", deck);
            report.AppendLine($"  info deck pixel before: {before}");
            Check(before.HasValue && Mathf.Abs(Warmth(before.Value)) < 0.08f, $"grey deck before the reveal: r−b {(before.HasValue ? Warmth(before.Value) : float.NaN):F3}", "|r−b| < 0.08");

            // Цепи рвутся — зона ждёт удара створки.
            var held = new List<WorldRevealView.HeldRing>();
            void OnHeld(int index)
            {
                for (int i = 0; i < view.HeldCount; i++)
                    if (view.Held(i).Index == index)
                        held.Add(view.Held(i));
            }

            view.RingHeld += OnHeld;
            bridge.Chain.ReceiveHit(new HitInfo { Damage = 100f, WeaponId = "shotgun", Direction = Vector3.right, Knockback = 1f });
            Check(session.OpenedBridges.Contains(BridgeId), "shotgun hit snaps the chain", "bridge in OpenedBridges");
            yield return 2;
            Check(!session.RevealedZones.Contains("zone_bridge") && view.HeldCount == 0 && bridge.Falling,
                $"the zone waits while the leaf falls (revealed {session.RevealedZones.Contains("zone_bridge")}, held {view.HeldCount}, falling {bridge.Falling})", "not yet");
            var t0 = Time.realtimeSinceStartup;
            while (held.Count == 0 && Time.realtimeSinceStartup - t0 < 5f)
                yield return 1;
            view.RingHeld -= OnHeld;
            Check(held.Count == 1 && bridge.LeafAngle < 1f,
                $"the leaf landing reveals the zone: rings {held.Count}, leaf {bridge.LeafAngle:F1}°", "one ring, leaf down");
            if (held.Count > 0)
                Check(Mathf.Abs(held[0].OriginX - 8.5f) < 0.01f && Mathf.Abs(held[0].OriginZ - 3.5f) < 0.01f,
                    $"the ring starts at the bridge middle: ({held[0].OriginX:F1}, {held[0].OriginZ:F1})", "(8.5, 3.5)");

            // Отлёт камеры на раскрытие.
            var t1 = Time.realtimeSinceStartup;
            while (!RevealDirector.Playing && Time.realtimeSinceStartup - t1 < 4f)
                yield return 1;
            Check(RevealDirector.Playing, "the camera flies out for the bridge zone", "playing");
            var shots = 0;
            var ringSeen = false;
            var t2 = Time.realtimeSinceStartup;
            while (RevealDirector.Playing && Time.realtimeSinceStartup - t2 < 12f)
            {
                var r = view.RadiusOf(zone);
                if (r > 0f && r < 1000f)
                    ringSeen = true;
                if (shots < 5 && Time.realtimeSinceStartup - t2 > 0.35f + shots * 0.7f)
                {
                    Shot(cam, $"2_flyout_{shots + 1}");
                    shots++;
                }

                yield return 1;
            }

            Check(!RevealDirector.Playing && ringSeen, $"fly-out ends, the ring went through ({Time.realtimeSinceStartup - t2:F1}s)", "ends, ring seen");
            yield return 1f;
            Check(view.RadiusOf(zone) > 1000f && session.RevealedZones.Contains("zone_bridge"), $"zone_bridge revealed (radius {view.RadiusOf(zone):F0})", "open");
            Shot(cam, "3_painted_player");
            var after = BridgeShot(cam, bridge, "3_painted", deck);
            report.AppendLine($"  info deck pixel after: {after}");
            Check(after.HasValue && before.HasValue && Warmth(after.Value) > Warmth(before.Value) + 0.08f,
                $"the deck turns to wood after the reveal: r−b {(after.HasValue ? Warmth(after.Value) : float.NaN):F3} (before {(before.HasValue ? Warmth(before.Value) : float.NaN):F3})", "warmer by > 0.08");
        }
    }
}
