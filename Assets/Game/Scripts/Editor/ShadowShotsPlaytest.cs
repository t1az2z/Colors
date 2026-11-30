using System.Collections;
using System.IO;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кадры теней игровой камерой на карте VerticalSlice3: старт и замок, обычное (22) и максимальное (40) расстояние, день (12 ч) и ночь (1 ч), звук выключен.
    /// Для сравнения настроек теней «до/после». Меню: ColorsAction → Debug → Run Shadow Shots (fresh), или
    /// <see cref="RunFresh(string)"/> с меткой. Кадры — Temp/ShadowShots_&lt;метка&gt;, итог — Logs/shadow_shots_result.txt.
    /// </summary>
    public static class ShadowShotsPlaytest
    {
        private const string Level = "VoxelLevels/VerticalSlice3";

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static string label = "run";
        private static readonly PlaytestResultFile result = new PlaytestResultFile("ShadowShots", "shadow_shots_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Shadow Shots (fresh)")]
        public static void RunFreshMenu() => RunFresh("run");

        public static void RunFresh(string runLabel)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Shadow shots: Play Mode is already running — stop it first");
                return;
            }

            label = string.IsNullOrEmpty(runLabel) ? "run" : runLabel;
            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ShadowShotsSave"))
            };
            LastReport = "starting";
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                    PlayModeStepper.Enable();
                result.Begin();
                LastReport = "running";
                EditorUtility.audioMasterMute = true;
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ShadowShots_" + label));
                routine = Sequence();
                waitUntilTime = Time.time + 0.5f;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                {
                    result.Abort("play mode exited before the shots finished");
                    LastReport = "aborted";
                }

                EditorApplication.update -= Tick;
                routine = null;
                return;
            }

            if (Time.frameCount == lastFrame || Time.time < waitUntilTime)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                result.Add(false, "exception: " + e.Message, null);
                more = false;
            }

            if (more)
            {
                if (routine.Current is float seconds)
                    waitUntilTime = Time.time + seconds;
                return;
            }

            EditorApplication.update -= Tick;
            routine = null;
            ShaderUtil.allowAsyncCompilation = true;
            EditorUtility.audioMasterMute = false;
            result.Finish();
            LastReport = (result.Failures == 0 ? "PASS" : "FAIL") + " → " + shotDir;
            Debug.Log("Shadow shots: " + LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Shot(Camera camera, string name)
        {
            Directory.CreateDirectory(shotDir);
            const int width = 1920, height = 1080;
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
            var rig = Object.FindAnyObjectByType<CameraRig>();
            result.Add(player != null && bootstrap != null && rig != null, "scene has player, bootstrap and camera rig", null);
            if (player == null || bootstrap == null || rig == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 1f;

            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();
            ShaderUtil.allowAsyncCompilation = false;

            var start = player.transform.position;
            var spots = new (string name, Vector3 at)[]
            {
                ("start", start),
                ("castle", new Vector3(3.5f, 6.1f, 57.5f))
            };
            // Часы: день (12) и ночь (1) — WorldClock из DayNightDriver.
            var driver = Object.FindAnyObjectByType<DayNightDriver>();
            var clock = driver != null
                ? typeof(DayNightDriver).GetField("clock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.GetValue(driver) as ColorsAction.WorldTime.WorldClock
                : null;
            result.Add(clock != null, "world clock found", null);
            foreach (var hour in new[] { 12f, 1f })
            {
                clock?.SetHour(hour);
                var tag = hour >= 6f && hour < 19f ? "day" : "night";
                foreach (var spot in spots)
                {
                    player.Teleport(spot.at, 45f);
                    yield return 0.8f;
                    foreach (var distance in new[] { 22f, 40f })
                    {
                        rig.SetShot(rig.Yaw, rig.Pitch, distance, player.transform.position + Vector3.up * 0.5f);
                        clock?.SetHour(hour);
                        yield return 1.2f;
                        Shot(Camera.main, $"{spot.name}_{distance:0}_{tag}");
                    }
                }
            }

            rig.ClearShot();
            result.Add(true, "shots saved to " + shotDir, null);
            yield return 0.3f;
        }
    }
}
