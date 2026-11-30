using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using GameCore.Config;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Густая трава (<see cref="GrassField"/>) на VerticalSlice3: строится, рисуется, у стены выше, чем в поле,
    /// качается от ветра (два кадра с паузой различаются), расступается под игроком; до раскрытия зоны травы не видно.
    /// Звук игры выключен на время прогона. Меню: ColorsAction → Debug → Run Grass Playtest (fresh) или
    /// <see cref="RunFresh"/> из Edit Mode. Кадры — Temp/GrassShots_&lt;метка&gt;, итог — Logs/grass_playtest_result.txt.
    /// </summary>
    public static class GrassPlaytest
    {
        private const string Level = "VoxelLevels/VerticalSlice3";

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static string label = "";
        private static bool muted;
        private static bool wasMuted;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("GrassPlaytest", "grass_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Grass Playtest (fresh)")]
        public static void RunFreshMenu() => RunFresh("");

        public static void RunFresh(string shotLabel)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Grass playtest: Play Mode is already running — stop it first");
                return;
            }

            label = shotLabel ?? "";
            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "GrassPlaytestSave"))
            };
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
                var stamp = string.IsNullOrEmpty(label) ? System.DateTime.Now.ToString("HHmmss") : label;
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "GrassShots_" + stamp));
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
                result.Add(false, "exception: " + e.Message + "\n" + e.StackTrace, null);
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
            Debug.Log("Grass playtest: " + LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what) => result.Add(ok, what, null);

        private static Texture2D Shot(Camera camera, string name, bool save = true)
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
            if (save)
                File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
            return tex;
        }

        private static float Difference(Texture2D a, Texture2D b)
        {
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            long sum = 0;
            for (int i = 0; i < pa.Length; i++)
                sum += System.Math.Abs(pa[i].r - pb[i].r) + System.Math.Abs(pa[i].g - pb[i].g) + System.Math.Abs(pa[i].b - pb[i].b);
            return sum / (pa.Length * 3f);
        }

        private static void Aim(Camera cam, Vector3 target, float yaw, float distance, float pitch)
        {
            var dir = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
            var at = target - dir * distance;
            cam.ResetCullingMatrix();
            cam.transform.SetPositionAndRotation(at, Quaternion.LookRotation(target - at));
        }

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(player != null && bootstrap != null, "scene has player and bootstrap");
            if (player == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 1f;

            var field = Object.FindAnyObjectByType<GrassField>();
            Check(field != null, "grass field is built");
            if (field == null)
                yield break;
            Check(field.Clumps > 1000, $"grass clumps on the map: {field.Clumps} in {field.ChunkCount} chunks");

            // та же раскладка, что строит игра: точки у стены и в открытом поле
            var configs = bootstrap.Resolver.Resolve<ConfigService>();
            var level = configs.Load<VoxelLevelData>(Level).ToLevel();
            var grass = configs.Load<GrassConfig>(GrassConfig.Key);
            var props = PropBoxes.Build(level, configs.LoadTable<PropConfig>(ConfigKeys.Props));
            var clumps = GrassLayout.Build(level, grass, props, configs.Load<ScatterConfig>(ConfigKeys.Scatter));
            var byCell = clumps.GroupBy(c => c.Cell).ToDictionary(g => g.Key, g => g.ToList());

            // у стены: клетка у стены, вокруг которой много травы (видно, как высота спадает)
            int Around(Int3 cell, int r)
            {
                var n = 0;
                for (int dx = -r; dx <= r; dx++)
                for (int dz = -r; dz <= r; dz++)
                    if (byCell.ContainsKey(new Int3(cell.X + dx, cell.Y, cell.Z + dz)))
                        n++;
                return n;
            }

            var wallCell = byCell.Where(kv => kv.Value.Average(c => c.WallDistance) < 0.6f)
                .OrderByDescending(kv => Around(kv.Key, 4)).Select(kv => kv.Key).FirstOrDefault();
            var openCell = byCell.Where(kv => kv.Value.All(c => float.IsPositiveInfinity(c.WallDistance)))
                .OrderByDescending(kv => Around(kv.Key, 3)).Select(kv => kv.Key).FirstOrDefault();
            var wallTall = byCell[wallCell].Average(c => c.Height);
            var openShort = byCell[openCell].Average(c => c.Height);
            Check(wallTall > openShort + 0.15f, $"taller at the wall: {wallTall:0.00} m at {wallCell}, open field {openShort:0.00} m at {openCell}");

            ShaderUtil.allowAsyncCompilation = false;
            var cam = Camera.main;
            var shooter = new GameObject("GrassShotCamera").AddComponent<Camera>();
            shooter.CopyFrom(cam);
            shooter.fieldOfView = 40f;
            shooter.farClipPlane = 200f;
            shooter.enabled = false;

            // 0. до раскрытия (как пришло из игры): в закрытых зонах травы нет
            var wallPos = new Vector3(wallCell.X + 0.5f, wallCell.Y + 1f, wallCell.Z + 0.5f);
            var openPos = new Vector3(openCell.X + 0.5f, openCell.Y + 1f, openCell.Z + 0.5f);
            Aim(shooter, wallPos, 225f, 9f, 35f);
            Shot(shooter, "00_wall_before_reveal");

            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();
            yield return 0.3f;

            // 1. стена с разных сторон, поле
            player.Teleport(openPos + new Vector3(0f, 0.1f, 0f), 45f);
            yield return 0.5f;
            for (int i = 0; i < 4; i++)
            {
                Aim(shooter, wallPos, 45f + 90f * i, 8f, 32f);
                Shot(shooter, $"01_wall_{i}");
            }

            Aim(shooter, wallPos, 45f, 22f, 45f);
            Shot(shooter, "02_wall_wide_iso");
            Aim(shooter, openPos, 45f, 6f, 25f);
            var still = Shot(shooter, "03_open_field_close");

            // 2. ветер: тот же кадр через 0.4 с
            yield return 0.4f;
            Aim(shooter, openPos, 45f, 6f, 25f);
            var later = Shot(shooter, "04_open_field_wind", false);
            var windDiff = Difference(still, later);
            Check(windDiff > 0.3f, $"wind moves the grass: frame difference {windDiff:0.00}");

            // 3. расступание: игрок стоит в траве, потом идёт через поле
            player.Teleport(openPos + new Vector3(0f, 0.05f, 0f), 45f);
            yield return 0.6f;
            Aim(shooter, openPos, 45f, 4.5f, 30f);
            var pushed = Shot(shooter, "05_player_in_grass");
            var start = openPos + new Vector3(-1.5f, 0.05f, -1.5f);
            for (int i = 0; i <= 12; i++)
            {
                player.Teleport(Vector3.Lerp(start, openPos + new Vector3(1.5f, 0.05f, 1.5f), i / 12f), 45f);
                yield return 0.04f;
            }

            Aim(shooter, openPos, 45f, 4.5f, 30f);
            Shot(shooter, "06_player_walked_trail");
            // игрок ушёл далеко — трава вернулась
            player.Teleport(openPos + new Vector3(8f, 0.05f, 8f), 45f);
            yield return 1.2f;
            Aim(shooter, openPos, 45f, 4.5f, 30f);
            var back = Shot(shooter, "07_grass_recovered");
            var pushDiff = Difference(pushed, back);
            Check(pushDiff > 1f, $"grass parts under the player: difference with/without player {pushDiff:0.00}");

            // 4. производительность: игровая камера у стены, средний кадр
            player.Teleport(wallPos + new Vector3(0f, 0.1f, 0f), 45f);
            yield return 1f;
            var frames = 0;
            var time = 0f;
            var drawn = 0;
            while (frames < 90)
            {
                time += Time.unscaledDeltaTime;
                drawn = Mathf.Max(drawn, field.DrawnClumps);
                frames++;
                yield return 0f;
            }

            Check(field.DrawnChunks > 0, $"game camera draws grass: {field.DrawnChunks} chunks, {field.DrawnClumps} clumps ({field.DrawnClumps * grass.Blades} blades)");
            Debug.Log($"Grass playtest: average frame {time / frames * 1000f:0.0} ms over {frames} frames (editor), max clumps drawn {drawn}");
            result.Add(true, $"average frame {time / frames * 1000f:0.0} ms (editor, game view)", null);

            Object.Destroy(shooter.gameObject);
            result.Add(true, "shots saved to " + shotDir, null);
            yield return 0.3f;
        }
    }
}
