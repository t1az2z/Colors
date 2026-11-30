using System.Collections;
using System.IO;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кадры нераскрытого (серого) мира на карте VerticalSlice3: потёртости, стыки, сколы, подтёки (Greybox.hlsl).
    /// Зоны раскрытия не трогаются (мир серый, как на старте), в конце — один кадр с раскрытым миром для сравнения.
    /// Меню: ColorsAction → Debug → Run Greybox Shots (fresh). Кадры — Temp/GreyboxShots_&lt;время&gt;,
    /// итог — Logs/greybox_shots_result.txt.
    /// </summary>
    public static class GreyboxShotsPlaytest
    {
        private const string Level = "VoxelLevels/VerticalSlice3";

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("GreyboxShots", "greybox_shots_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Greybox Shots (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Greybox shots: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "GreyboxShotsSave"))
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
                if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                    PlayModeStepper.Enable();
                result.Begin();
                LastReport = "running";
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp",
                    "GreyboxShots_" + System.DateTime.Now.ToString("HHmmss")));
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
            result.Finish();
            LastReport = (result.Failures == 0 ? "PASS" : "FAIL") + " → " + shotDir;
            Debug.Log("Greybox shots: " + LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Shot(Camera camera, string name)
        {
            Directory.CreateDirectory(shotDir);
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

        private static void Aim(Camera shooter, Vector3 target, float yaw, float pitch, float distance)
        {
            var rot = Quaternion.Euler(pitch, yaw, 0f);
            shooter.ResetCullingMatrix();
            shooter.transform.SetPositionAndRotation(target - rot * Vector3.forward * distance, rot);
        }

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            result.Add(player != null && bootstrap != null, "scene has player and bootstrap", null);
            if (player == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 1f;

            var view = Object.FindAnyObjectByType<VoxelLevelView>();
            result.Add(view != null && view.Painted, "voxel view is painted", null);

            ShaderUtil.allowAsyncCompilation = false;
            var cam = Camera.main;
            var shooter = new GameObject("GreyboxShotCamera").AddComponent<Camera>();
            shooter.CopyFrom(cam);
            shooter.fieldOfView = 40f;
            shooter.farClipPlane = 200f;
            shooter.enabled = false;

            // Точки: стены замка. Общий план — как камера игры (наклон 35°), крупный — ближе и ниже.
            var spots = new (string name, Vector3 at)[]
            {
                ("castle_c", new Vector3(-0.5f, 6f, 65.5f)),
                ("castle_a", new Vector3(3.5f, 6f, 57.5f)),
                ("castle_b", new Vector3(34.5f, 4f, 1.5f))
            };
            foreach (var spot in spots)
            {
                player.Teleport(spot.at + Vector3.up * 0.1f, 45f);
                yield return 0.8f;
                Aim(shooter, spot.at, 45f, 35f, 14f);
                Shot(shooter, $"{spot.name}_wide");
                Aim(shooter, spot.at + Vector3.down * 1.5f, 225f, 25f, 8f);
                Shot(shooter, $"{spot.name}_close");
            }

            // Для сравнения: раскрытый мир в той же точке не должен измениться.
            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();
            player.Teleport(spots[1].at + Vector3.up * 0.1f, 45f);
            yield return 0.5f;
            Aim(shooter, spots[1].at, 45f, 35f, 14f);
            Shot(shooter, "castle_a_revealed");

            Object.Destroy(shooter.gameObject);
            result.Add(File.Exists(Path.Combine(shotDir, "castle_a_revealed.png")), "shots written", shotDir);
        }
    }
}
