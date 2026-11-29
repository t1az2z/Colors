using System.Collections;
using System.IO;
using System.Text;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кадры раскраски «трава на камне» на карте VerticalSlice3: обрывы, где верхний блок столбца покрыт травой, а ниже —
    /// камень. Мир раскрыт целиком (<see cref="WorldRevealView.PushAllOpen"/>), камера смотрит на обрыв с четырёх сторон.
    /// Меню: ColorsAction → Debug → Run Top Cover Shots (fresh). Кадры — Temp/TopCoverShots_&lt;время&gt;, итог —
    /// Logs/top_cover_shots_result.txt.
    /// </summary>
    public static class TopCoverPlaytest
    {
        private const string Level = "VoxelLevels/VerticalSlice3";

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("TopCoverShots", "top_cover_shots_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Top Cover Shots (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Top cover shots: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "TopCoverShotsSave"))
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
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp",
                    "TopCoverShots_" + System.DateTime.Now.ToString("HHmmss")));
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
            Debug.Log("Top cover shots: " + LastReport);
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
            // треугольники арт-слоя на всю карту (бюджет веба на телефоне)
            foreach (var rootName in new[] { ScatterView.RootName, PropArtView.RootName })
            {
                var root = GameObject.Find(rootName);
                long tris = 0;
                if (root != null)
                {
                    foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                        tris += mf.sharedMesh.GetIndexCount(0) / 3;
                }

                Debug.Log($"Top cover shots: {rootName} triangles on the whole map: {tris}");
            }

            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();

            ShaderUtil.allowAsyncCompilation = false;
            var cam = Camera.main;
            var shooter = new GameObject("TopCoverShotCamera").AddComponent<Camera>();
            shooter.CopyFrom(cam);
            shooter.fieldOfView = 40f;
            shooter.farClipPlane = 200f;
            shooter.enabled = false;

            // Обрывы «трава поверх камня»: верх травы, ниже по столбцу — камень.
            var spots = new (string name, Vector3 top)[]
            {
                ("castle_a", new Vector3(3.5f, 6f, 57.5f)),
                ("castle_b", new Vector3(34.5f, 4f, 1.5f)),
                ("castle_c", new Vector3(-0.5f, 6f, 65.5f))
            };
            foreach (var spot in spots)
            {
                player.Teleport(spot.top + Vector3.up * 0.1f, 45f);
                yield return 0.8f;
                for (int i = 0; i < 4; i++)
                {
                    var yaw = 45f + 90f * i;
                    var dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                    var at = spot.top - dir * 7f + Vector3.up * 2.5f;
                    shooter.ResetCullingMatrix();
                    shooter.transform.SetPositionAndRotation(at, Quaternion.LookRotation(spot.top + Vector3.down * 1.5f - at));
                    Shot(shooter, $"{spot.name}_{i}");
                }
            }

            Object.Destroy(shooter.gameObject);
            result.Add(true, "shots saved to " + shotDir, null);
            yield return 0.3f;
        }
    }
}
