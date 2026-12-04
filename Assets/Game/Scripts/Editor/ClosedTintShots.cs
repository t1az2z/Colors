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
    /// Кадры объектов в закрытых (серых) зонах VerticalSlice3 в разное время суток: мост drawbridge_1 и ящики cratestack_1 —
    /// проверка, что цвет объектов в закрытой зоне не плывёт со светом (Reveal.hlsl RevealLightGrade). Звук выключен.
    /// Меню: ColorsAction → Debug → Run Closed Tint Shots (fresh). Кадры — Temp/ClosedTint_&lt;время&gt;.
    /// </summary>
    public static class ClosedTintShots
    {
        private const string Level = "VoxelLevels/VerticalSlice3";
        private const string BridgeId = "drawbridge_1";
        private const string MutedKey = "ColorsAction.ClosedTint.WasMuted";
        private const string MutingKey = "ColorsAction.ClosedTint.Muting";

        private static IEnumerator routine;
        private static readonly Stack<IEnumerator> nested = new Stack<IEnumerator>();
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("ClosedTintShots", "closed_tint_shots_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Closed Tint Shots (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Closed tint shots: Play Mode is already running — stop it first");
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
                Debug.LogWarning("Closed tint shots: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ClosedTint_" + System.DateTime.Now.ToString("HHmmss")));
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
            LastReport = (failures == 0 ? $"CLOSED TINT SHOTS PASSED {result.Total}/{result.Total}\n" : $"CLOSED TINT SHOTS FAILED ({failures}/{result.Total})\n")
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
            var rig = Object.FindAnyObjectByType<CameraRig>();
            var driver = Object.FindAnyObjectByType<DayNightDriver>();
            var clock = driver != null
                ? typeof(DayNightDriver).GetField("clock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.GetValue(driver) as ColorsAction.WorldTime.WorldClock
                : null;
            Check(rig != null && clock != null, "camera rig and world clock found");
            if (rig == null || clock == null)
                yield break;
            var spots = new (string name, Vector3 stand, Vector3 look)[]
            {
                ("bridge", new Vector3(30.5f, 2f, 17.5f), new Vector3(25f, 2f, 17.5f)),
                ("crates", new Vector3(15.5f, 2f, 36.5f), new Vector3(16f, 2f, 39.5f)),
            };
            foreach (var hour in new[] { 7f, 12f, 17.5f, 19.5f, 23f })
            {
                foreach (var spot in spots)
                {
                    player.Teleport(spot.stand, 0f);
                    clock.SetHour(hour);
                    yield return 0.6f;
                    rig.SetShot(rig.Yaw, rig.Pitch, 14f, spot.look);
                    clock.SetHour(hour);
                    yield return 1.2f;
                    Shot(Camera.main, $"{spot.name}_{hour:00.0}");
                }
            }

            rig.ClearShot();
            Check(true, "shots saved");
        }
    }
}
