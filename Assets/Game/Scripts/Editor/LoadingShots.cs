using System.Collections;
using System.IO;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Картинки-заглушки экрана загрузки (<see cref="LoadingScreen"/>): кадры раскрытого мира VerticalSlice3 с нескольких
    /// точек, 1920×1080, в Assets/Game/Resources/Loading (старые loading_*.png заменяются). Свои картинки можно класть туда же.
    /// Меню: ColorsAction → Debug → Make Loading Screenshots (fresh). Итог — Logs/loading_shots_result.txt.
    /// </summary>
    public static class LoadingShots
    {
        private const string Level = "VoxelLevels/VerticalSlice3";
        private const int Width = 1920, Height = 1080;

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static bool wasMuted;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("LoadingShots", "loading_shots_result.txt");

        private static string OutDir => Path.Combine(Application.dataPath, "Game", "Resources", LoadingScreen.ResourceFolder);

        /// <summary>Точки (клетка опоры), откуда снимать: рядом с игроком, как в игре, но шире и ниже.</summary>
        private static readonly (string name, Vector3 at, float yaw, float pitch, float distance)[] Spots =
        {
            ("loading_01", new Vector3(-18.5f, 2f, -13.5f), 45f, 28f, 16f),
            ("loading_02", new Vector3(20.5f, 2f, 30.5f), 135f, 30f, 15f),
            ("loading_03", new Vector3(3.5f, 6f, 57.5f), 45f, 26f, 18f),
            ("loading_04", new Vector3(21.5f, 4f, 61.5f), 225f, 30f, 16f),
            ("loading_05", new Vector3(71.5f, 5f, 66.5f), 315f, 28f, 17f),
            ("loading_06", new Vector3(40.5f, 5f, -3.5f), 135f, 32f, 15f),
        };

        [MenuItem("ColorsAction/Debug/Make Loading Screenshots (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Loading shots: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "LoadingShotsSave"))
            };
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
                EditorUtility.audioMasterMute = wasMuted;
                AssetDatabase.Refresh();
                foreach (var spot in Spots)
                {
                    var path = $"Assets/Game/Resources/{LoadingScreen.ResourceFolder}/{spot.name}.png";
                    if (AssetImporter.GetAtPath(path) is TextureImporter importer)
                    {
                        importer.textureType = TextureImporterType.Default;
                        importer.mipmapEnabled = false;
                        importer.npotScale = TextureImporterNPOTScale.None;
                        importer.maxTextureSize = 2048;
                        importer.SaveAndReimport();
                    }
                }
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                    result.Abort("play mode exited before the shots finished");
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
            Debug.Log("Loading shots: " + (result.Failures == 0 ? "PASS" : "FAIL") + " → " + OutDir);
            EditorApplication.ExitPlaymode();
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

            // мир раскрыт целиком: заглушка показывает раскрашенный мир
            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();
            ShaderUtil.allowAsyncCompilation = false;
            var hud = Object.FindAnyObjectByType<Hud>();
            if (hud != null)
                hud.gameObject.SetActive(false);

            var cam = Camera.main;
            var shooter = new GameObject("LoadingShotCamera").AddComponent<Camera>();
            shooter.CopyFrom(cam);
            shooter.fieldOfView = 35f;
            shooter.farClipPlane = 250f;
            shooter.enabled = false;
            Directory.CreateDirectory(OutDir);
            var written = 0;
            foreach (var spot in Spots)
            {
                // игрок в кадре, чуть в стороне от центра
                player.Teleport(spot.at + Vector3.up * 0.1f, spot.yaw + 180f);
                yield return 1.2f;
                var rot = Quaternion.Euler(spot.pitch, spot.yaw, 0f);
                var look = spot.at + rot * Vector3.right * 2.5f;
                shooter.ResetCullingMatrix();
                shooter.transform.SetPositionAndRotation(look - rot * Vector3.forward * spot.distance, rot);
                Shot(shooter, Path.Combine(OutDir, spot.name + ".png"));
                written++;
            }

            Object.Destroy(shooter.gameObject);
            result.Add(written == Spots.Length, $"loading screenshots written ({written})", OutDir);
        }

        private static void Shot(Camera camera, string path)
        {
            var rt = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
            var previousTarget = camera.targetTexture;
            camera.targetTexture = rt;
            camera.Render();
            camera.targetTexture = previousTarget;
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
