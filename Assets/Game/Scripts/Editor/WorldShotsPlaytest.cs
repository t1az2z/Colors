using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кадры формы мира из игры: весь мир строится разом (радиус стрима на весь мир), раскрыт (цвета), и снимается
    /// ортографической камерой — сверху весь мир, изометрия всего мира и каждого региона (вид с юго-запада).
    /// Границы регионов — Temp/world_region_bounds.txt (python Tools/Level/export_world_bounds.py).
    /// Меню: ColorsAction → Debug → Run World Shots. Кадры (JPG) — Docs/WorldShots, итог — Logs/world_shots_result.txt.
    /// Звук выключен на время прогона.
    /// </summary>
    public static class WorldShotsPlaytest
    {
        private const string Level = "World/World";
        private static readonly string Root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        private static string ResultPath => Path.Combine(Root, "Logs", "world_shots_result.txt");
        private static string ShotDir => Path.Combine(Root, "Docs", "WorldShots");
        private static string BoundsPath => Path.Combine(Root, "Temp", "world_region_bounds.txt");

        private static IEnumerator routine;
        private static int waitUntil;
        private static bool wasMuted;
        private static readonly StringBuilder report = new StringBuilder();
        private static int failures;

        [MenuItem("ColorsAction/Debug/Run World Shots")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("World shots: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.Combine(Root, "Temp", "WorldShotsSave")
            };
            if (Directory.Exists(LaunchOptionsStore.NextRunOverride.SaveFolder))
                Directory.Delete(LaunchOptionsStore.NextRunOverride.SaveFolder, true);
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
            File.WriteAllText(ResultPath, "RUNNING — WorldShots, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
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
                report.Clear();
                failures = 0;
                routine = Sequence();
                waitUntil = Time.frameCount + 10;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = wasMuted;
            }
        }

        private static void Tick()
        {
            if (routine == null || !EditorApplication.isPlaying)
            {
                if (routine != null)
                    File.WriteAllText(ResultPath, "ABORTED — WorldShots\n" + report);
                EditorApplication.update -= Tick;
                routine = null;
                return;
            }

            if (Time.frameCount < waitUntil)
                return;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                report.AppendLine("EXCEPTION: " + e);
                failures++;
                more = false;
            }

            if (more)
            {
                waitUntil = Time.frameCount + (routine.Current is int frames ? frames : 1);
                return;
            }

            routine = null;
            EditorApplication.update -= Tick;
            ShaderUtil.allowAsyncCompilation = true;
            var verdict = failures == 0 ? "PASS" : $"FAIL ({failures})";
            File.WriteAllText(ResultPath, $"DONE {verdict} — WorldShots, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + report);
            Debug.Log($"WORLD SHOTS {verdict}\n{report}");
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what)
        {
            if (!ok)
                failures++;
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static void Shot(Camera camera, string name, int width, int height)
        {
            Directory.CreateDirectory(ShotDir);
            var desc = new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 24) { msaaSamples = 4, sRGB = true };
            var rt = RenderTexture.GetTemporary(desc);
            camera.targetTexture = rt;
            camera.Render();
            camera.targetTexture = null;
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(ShotDir, name + ".jpg"), tex.EncodeToJPG(88));
            Object.DestroyImmediate(tex);
            report.AppendLine($"  shot {name}.jpg {width}x{height}");
        }

        /// <summary>Ортокамера с поворотом rot, вписывающая коробку b в кадр с полями; возвращает размер кадра.</summary>
        private static Vector2Int Frame(Camera cam, Bounds b, Quaternion rot, int longSide)
        {
            var inv = Quaternion.Inverse(rot);
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = -min;
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                var l = inv * c;
                min = Vector3.Min(min, l);
                max = Vector3.Max(max, l);
            }

            var w = (max.x - min.x) * 1.04f;
            var h = (max.y - min.y) * 1.04f;
            var size = w >= h
                ? new Vector2Int(longSide, Mathf.Max(64, Mathf.RoundToInt(longSide * h / w)))
                : new Vector2Int(Mathf.Max(64, Mathf.RoundToInt(longSide * w / h)), longSide);
            var centerLocal = new Vector3((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f, min.z - 50f);
            cam.transform.SetPositionAndRotation(rot * centerLocal, rot);
            cam.orthographic = true;
            cam.orthographicSize = h * 0.5f;
            cam.aspect = w / h;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = max.z - min.z + 100f;
            cam.ResetCullingMatrix();
            return size;
        }

        private static IEnumerator Sequence()
        {
            var t0 = Time.realtimeSinceStartup;
            PlayerController player = null;
            VoxelLevelView view = null;
            while (Time.realtimeSinceStartup - t0 < 120f &&
                   ((player = Object.FindAnyObjectByType<PlayerController>()) == null ||
                    (view = Object.FindAnyObjectByType<VoxelLevelView>()) == null || view.Level == null))
                yield return 5;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(player != null && view?.Level != null && bootstrap != null, "world loaded");
            if (player == null || view?.Level == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 30;

            var regions = new List<(string id, Bounds b)>();
            if (File.Exists(BoundsPath))
                foreach (var line in File.ReadAllLines(BoundsPath))
                {
                    var p = line.Split(' ');
                    if (p.Length < 7)
                        continue;
                    var mn = new Vector3(float.Parse(p[1]), float.Parse(p[2]) - 2f, float.Parse(p[3]));
                    var mx = new Vector3(float.Parse(p[4]), float.Parse(p[5]), float.Parse(p[6]));
                    var bb = new Bounds();
                    bb.SetMinMax(mn, mx);
                    regions.Add((p[0], bb));
                }

            Check(regions.Count == 9, $"region bounds read ({regions.Count}) from {BoundsPath}");
            if (regions.Count == 0)
                yield break;
            var world = regions[0].b;
            foreach (var r in regions)
                world.Encapsulate(r.b);

            // весь мир — полное кольцо стрима
            var stream = WorldStreamView.Current;
            if (stream != null)
            {
                stream.Streamer.Config.FullRadius = 2000f;
                stream.Streamer.Config.MiddleRadius = 2100f;
                var tb = Time.realtimeSinceStartup;
                stream.Prime(world.center);
                report.AppendLine($"  whole world built in {Time.realtimeSinceStartup - tb:F1}s, chunks {stream.Streamer.BuiltChunks.Count}, pending {stream.Streamer.Pending}");
                Check(stream.Streamer.Pending == 0, "nothing left to stream");
            }

            if (bootstrap.Resolver.TryResolve<ColorsAction.WorldTime.WorldClock>(out var clock))
                clock.SetHour(11f);      // часы игры идут от настоящих: ночью кадры выходили тёмными
            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();
            // игрока — в сторону, под мир, чтобы не торчал на кадрах
            player.Teleport(new Vector3(world.center.x, world.min.y - 200f, world.center.z), 0f);
            player.gameObject.SetActive(false);
            yield return 30;

            ShaderUtil.allowAsyncCompilation = false;
            var fog = RenderSettings.fog;
            RenderSettings.fog = false;
            var shadowDistance = QualitySettings.shadowDistance;
            var cam = new GameObject("WorldShotCamera").AddComponent<Camera>();
            if (Camera.main != null)
                cam.CopyFrom(Camera.main);
            cam.enabled = false;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.86f, 0.88f, 0.9f);

            // Temp/world_shot_only.txt — id регионов через пробел: снять только их (и весь мир), остальные файлы не трогать
            var onlyPath = Path.Combine(Root, "Temp", "world_shot_only.txt");
            var only = File.Exists(onlyPath) ? File.ReadAllText(onlyPath).Split((char[])null, StringSplitOptions.RemoveEmptyEntries) : null;
            bool Skip(string id) => only != null && Array.IndexOf(only, id.Split('/')[0]) < 0;

            var size = Frame(cam, world, Quaternion.Euler(90f, 0f, 0f), 3200);
            Shot(cam, "world_top", size.x, size.y);
            var iso = Quaternion.Euler(35f, 45f, 0f);
            size = Frame(cam, world, iso, 3200);
            Shot(cam, "world_iso", size.x, size.y);
            foreach (var r in regions)
            {
                if (Skip(r.id))
                    continue;
                size = Frame(cam, r.b, iso, 2000);
                Shot(cam, r.id, size.x, size.y);
                size = Frame(cam, r.b, Quaternion.Euler(90f, 0f, 0f), 2000);
                Shot(cam, r.id + "_top", size.x, size.y);
                yield return 2;
            }

            // места вблизи, раскрытые: костры и оружие, игровой наклон камеры
            QualitySettings.shadowDistance = 140f;
            foreach (var o in view.Level.Objects)
            {
                if (Skip(o.Id) || o.Kind != LevelObjectKind.Bonfire && o.Kind != LevelObjectKind.WeaponPedestal)
                    continue;
                cam.transform.SetPositionAndRotation(new Vector3(o.Cell.X + 0.5f, o.Cell.Y, o.Cell.Z + 0.5f) - iso * Vector3.forward * 80f, iso);
                cam.orthographic = false;
                cam.fieldOfView = 26f;
                cam.aspect = 16f / 9f;
                cam.nearClipPlane = 1f;
                cam.farClipPlane = 400f;
                cam.ResetCullingMatrix();
                yield return 2;
                Shot(cam, "near_" + o.Id.Replace('/', '_'), 1600, 900);
            }

            // свои точки игровой камерой: Temp/world_shot_spots.txt, строка — «имя x y z» (y — уровень пола)
            var spots = Path.Combine(Root, "Temp", "world_shot_spots.txt");
            foreach (var line in File.Exists(spots) ? File.ReadAllLines(spots) : Array.Empty<string>())
            {
                var p = line.Split(' ');
                if (p.Length < 4)
                    continue;
                cam.transform.SetPositionAndRotation(new Vector3(int.Parse(p[1]) + 0.5f, int.Parse(p[2]) + 0.5f, int.Parse(p[3]) + 0.5f) - iso * Vector3.forward * 30f, iso);
                cam.orthographic = false;
                cam.fieldOfView = 25f;
                cam.aspect = 16f / 9f;
                cam.nearClipPlane = 0.3f;
                cam.ResetCullingMatrix();
                yield return 2;
                Shot(cam, "spot_" + p[0], 1600, 900);
            }

            RenderSettings.fog = fog;
            QualitySettings.shadowDistance = shadowDistance;
            Object.Destroy(cam.gameObject);
            Check(File.Exists(Path.Combine(ShotDir, "world_top.jpg")), "shots written to " + ShotDir);
        }
    }
}
