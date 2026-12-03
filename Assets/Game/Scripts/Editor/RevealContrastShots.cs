using System.Collections;
using System.IO;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кадры «раскрытое рядом с закрытым»: контраст раскрашенных поверхностей с грейбоксом и граница раскрытой зоны.
    /// RevealTest — граница открытой зоны start и закрытой зоны костра крупно, раскрытый камень зоны сундука рядом
    /// с серыми зонами (общий план и крупно), кольцо зоны врага на ходу, граница после раскрытия обеих зон;
    /// PaintTest (без зон) — камень и трава рядом с серой полосой. Звук игры выключен на время прогона.
    /// <c>RunFresh("метка")</c> — сначала RevealTest, затем PaintTest; кадры — Temp/RevealContrast/&lt;метка&gt;,
    /// итог — Logs/reveal_contrast_shots_result.txt. Меню: ColorsAction → Debug → Run Reveal Contrast Shots (fresh).
    /// </summary>
    public static class RevealContrastShots
    {
        private const string RevealLevel = "VoxelLevels/RevealTest";
        private const string PaintLevel = "VoxelLevels/PaintTest";
        private const string LabelKey = "ColorsAction.RevealContrast.Label";
        private const string StageKey = "ColorsAction.RevealContrast.Stage";
        private const string MutedKey = "ColorsAction.RevealContrast.WasMuted";

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("RevealContrastShots", "reveal_contrast_shots_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Reveal Contrast Shots (fresh)")]
        public static void RunFreshMenu() => RunFresh("shots_" + System.DateTime.Now.ToString("HHmmss"));

        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Reveal contrast shots: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "shots" : label);
            SessionState.SetInt(StageKey, 0);
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
            EditorUtility.audioMasterMute = true;
            result.Begin();
            LastReport = "starting";
            Enter(RevealLevel);
        }

        private static void Enter(string level)
        {
            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "RevealContrastSave_" + System.DateTime.Now.ToString("HHmmssfff")))
            };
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
                LastReport = "running";
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "RevealContrast",
                    SessionState.GetString(LabelKey, "shots")));
                routine = SessionState.GetInt(StageKey, 0) == 0 ? RevealSequence() : PaintSequence();
                waitUntilTime = Time.time + 0.5f;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                var stage = SessionState.GetInt(StageKey, 0);
                if (stage == 1)
                {
                    // Вторая карта — отдельный запуск Play Mode.
                    SessionState.SetInt(StageKey, 2);
                    EditorApplication.delayCall += () => Enter(PaintLevel);
                    return;
                }

                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
                ShaderUtil.allowAsyncCompilation = true;
                if (stage == 2)
                {
                    result.Finish();
                    LastReport = (result.Failures == 0 ? "PASS" : "FAIL") + " → " + shotDir;
                    Debug.Log("Reveal contrast shots: " + LastReport);
                }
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
                    SessionState.SetInt(StageKey, 3);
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
            SessionState.SetInt(StageKey, SessionState.GetInt(StageKey, 0) == 0 ? 1 : 2);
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

        private static Camera Setup(out PlayerController player)
        {
            player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            result.Add(player != null && bootstrap != null, "scene has player and bootstrap", null);
            if (player == null || bootstrap == null)
                return null;
            bootstrap.SkipMainMenu();
            ShaderUtil.allowAsyncCompilation = false;
            var shooter = new GameObject("RevealContrastCamera").AddComponent<Camera>();
            shooter.CopyFrom(Camera.main);
            shooter.fieldOfView = 40f;
            shooter.farClipPlane = 200f;
            shooter.enabled = false;
            // первый кадр после компиляции вариантов шейдеров бывает пересвечен — прогревочный кадр
            shooter.Render();
            return shooter;
        }

        private static IEnumerator RevealSequence()
        {
            var shooter = Setup(out var player);
            if (shooter == null)
                yield break;
            yield return 1f;
            var view = Object.FindAnyObjectByType<WorldRevealView>();
            result.Add(view != null && view.Reveal != null, "reveal view exists", null);
            if (view == null || view.Reveal == null)
                yield break;
            // Игрок — подальше от кадров, чтобы не закрывал границу.
            player.Teleport(new Vector3(2.5f, 1.1f, 1.5f), 0f);
            yield return 0.6f;
            Aim(shooter, new Vector3(8f, 1f, 7.5f), 0f, 50f, 6f);
            shooter.Render();
            yield return 0.3f;

            // 1. Граница открытой зоны start (x < 8) и закрытой зоны костра — крупно и средне.
            Aim(shooter, new Vector3(8f, 1f, 7.5f), 0f, 50f, 6f);
            Shot(shooter, "1_border_close");
            Aim(shooter, new Vector3(8f, 1f, 6f), 30f, 40f, 13f);
            Shot(shooter, "2_border_mid");

            // 1б. Костёр в ещё закрытой зоне: пятно вокруг него раскрыто всегда (Reveal.json bonfire).
            Aim(shooter, new Vector3(12.5f, 1f, 6.5f), 20f, 45f, 7f);
            Shot(shooter, "11_bonfire_close");
            Aim(shooter, new Vector3(12.5f, 1f, 6.5f), 20f, 45f, 16f);
            Shot(shooter, "12_bonfire_mid");
            // 1в. Реквизит в закрытой зоне сундука: сундук (World.mat, Lit) и валун (x 26..31).
            Aim(shooter, new Vector3(28f, 1f, 4.5f), 20f, 40f, 9f);
            Shot(shooter, "14_props_closed");

            // 2. Раскрыт сундук: камень (x 20..27) рядом с закрытыми зонами костра (x < 20) и врага (z ≥ 12).
            view.Reveal.Fire("chest_1", false);
            yield return 0.6f;
            Aim(shooter, new Vector3(22f, 1f, 9f), 20f, 45f, 18f);
            Shot(shooter, "3_stone_wide");
            Aim(shooter, new Vector3(20.5f, 1f, 11.5f), 210f, 40f, 6f);
            Shot(shooter, "4_stone_corner_close");
            Aim(shooter, new Vector3(28f, 1f, 4.5f), 20f, 40f, 9f);
            Shot(shooter, "15_props_open");
            // 2б. Уступ в ещё закрытой зоне врага (x 26..31, z 14..19, верх 2; камень x 29..31, z 17..19, верх 3) —
            // рёбра кубические.
            Aim(shooter, new Vector3(26f, 2f, 14f), 45f, 35f, 5f);
            Shot(shooter, "16_ledge_closed");

            // 3. Кольцо зоны врага на ходу (граница кольца и статическая граница вместе); игрок стоит на пути кольца —
            // неровный верх (Reveal.json edges.relief) поднимается под ним с панчем.
            player.Teleport(new Vector3(14.5f, 1.1f, 15.5f), 90f);
            yield return 0.4f;
            view.Reveal.Fire("enemyspawn_1", true);
            yield return 0.9f;
            Aim(shooter, new Vector3(14.5f, 1f, 15.5f), 60f, 30f, 5f);
            Shot(shooter, "22_relief_ring_under_player_a");
            yield return 0.7f;
            Aim(shooter, new Vector3(18f, 1f, 13f), 0f, 55f, 22f);
            Shot(shooter, "5_ring_moving");
            Aim(shooter, new Vector3(14.5f, 1f, 15.5f), 60f, 30f, 5f);
            Shot(shooter, "22_relief_ring_under_player_b");
            yield return 4.5f;

            // кольцо идёт по кадрам игры (без фокуса окна Time.time бежит быстрее кадров) — ждём конца по кадрам
            for (int i = 0; i < 1200 && view.Animating; i++)
                yield return null;
            result.Add(!view.Animating, "enemy zone ring finished", null);
            // 3б. Зона врага раскрыта — у уступа скосы и сколы верхних рёбер (Reveal.json edges).
            Aim(shooter, new Vector3(26f, 2f, 14f), 45f, 35f, 5f);
            Shot(shooter, "17_ledge_close");
            Aim(shooter, new Vector3(28.5f, 2f, 16.5f), 30f, 40f, 12f);
            Shot(shooter, "18_ledge_wide");
            Aim(shooter, new Vector3(29f, 3f, 17f), 45f, 40f, 4.5f);
            Shot(shooter, "19_ledge_stone_grass");
            player.Teleport(new Vector3(27.5f, 2.1f, 15.5f), 45f);
            yield return 0.6f;
            Aim(shooter, player.transform.position, 45f, 35f, 6f);
            Shot(shooter, "20_player_on_ledge");

            // 3в. Неровный верх: общий план низким углом, край уступа, игрок и враг на рельефе, трава и россыпь.
            Aim(shooter, new Vector3(22f, 1f, 16f), 210f, 22f, 14f);
            Shot(shooter, "21_relief_overview");
            Aim(shooter, new Vector3(27f, 2f, 16f), 250f, 18f, 4f);
            Shot(shooter, "23_relief_ledge_edge");
            var enemy = Object.FindAnyObjectByType<EnemyController>();
            player.Teleport(new Vector3(21.5f, 1.1f, 15.5f), 90f);
            if (enemy != null && enemy.TryGetComponent<BoxMotor>(out var enemyMotor))
                enemyMotor.Teleport(new Vector3(23.5f, 1.05f, 15.5f));
            yield return 0.5f;
            Aim(shooter, new Vector3(22.5f, 1f, 15.5f), 160f, 20f, 5f);
            Shot(shooter, "24_relief_player_enemy");
            Aim(shooter, new Vector3(20f, 1f, 18f), 200f, 25f, 3.5f);
            Shot(shooter, "25_relief_grass_scatter");
            player.Teleport(new Vector3(2.5f, 1.1f, 1.5f), 0f);
            yield return 0.3f;

            // 4. Обе зоны у границы раскрыты — граница должна исчезнуть.
            view.Reveal.Fire("bonfire_1", false);
            yield return 0.6f;
            Aim(shooter, new Vector3(8f, 1f, 7.5f), 0f, 50f, 6f);
            Shot(shooter, "6_border_both_open");
            // зона костра раскрыта — пятно слилось с ней без шва
            Aim(shooter, new Vector3(12.5f, 1f, 6.5f), 20f, 45f, 7f);
            Shot(shooter, "13_bonfire_zone_open");

            Perf(shooter);
            Object.Destroy(shooter.gameObject);
            result.Add(File.Exists(Path.Combine(shotDir, "6_border_both_open.png")), "reveal shots written", shotDir);
        }

        /// <summary>
        /// Производительность карты: треугольники мира (Voxel) и россыпи (Scatter, с осыпью) и время 120 отрисовок общего
        /// плана (CPU, мс на кадр) — в Logs/reveal_contrast_perf.txt (сравнение до/после правок).
        /// </summary>
        private static void Perf(Camera shooter)
        {
            long voxel = 0, scatter = 0;
            foreach (var mf in Object.FindObjectsByType<MeshFilter>())
            {
                if (mf.sharedMesh == null)
                    continue;
                var tris = 0L;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++)
                    tris += (long)mf.sharedMesh.GetIndexCount(s) / 3;
                for (var t = mf.transform; t != null; t = t.parent)
                {
                    if (t.name == "Voxel")
                    {
                        voxel += tris;
                        break;
                    }

                    if (t.name == ScatterView.RootName)
                    {
                        scatter += tris;
                        break;
                    }
                }
            }

            Aim(shooter, new Vector3(18f, 1f, 12f), 0f, 55f, 30f);
            var rt = RenderTexture.GetTemporary(1280, 720, 24);
            shooter.targetTexture = rt;
            shooter.Render();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int frames = 120;
            for (int i = 0; i < frames; i++)
                shooter.Render();
            sw.Stop();
            shooter.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            var line = $"{SessionState.GetString(LabelKey, "shots")}: voxel tris {voxel}, scatter tris {scatter}, render {sw.Elapsed.TotalMilliseconds / frames:F2} ms/frame (CPU, {frames} frames)";
            File.AppendAllText(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "reveal_contrast_perf.txt")), line + System.Environment.NewLine);
            Debug.Log("Reveal perf: " + line);
        }

        private static IEnumerator PaintSequence()
        {
            var shooter = Setup(out var player);
            if (shooter == null)
                yield break;
            yield return 1f;
            player.Teleport(new Vector3(3.5f, 1.1f, 2.5f), 0f);
            yield return 0.6f;
            // Камень (x 16..23) и трава рядом с серой полосой (z ≥ 20).
            Aim(shooter, new Vector3(16f, 1f, 18f), 0f, 45f, 20f);
            Shot(shooter, "7_paint_stone_grey_wide");
            Aim(shooter, new Vector3(19.5f, 1f, 19.5f), 20f, 40f, 7f);
            Shot(shooter, "8_paint_stone_grey_close");
            Aim(shooter, new Vector3(18f, 1.5f, 5f), 300f, 35f, 12f);
            Shot(shooter, "9_paint_stone_cliff");
            Object.Destroy(shooter.gameObject);
            result.Add(File.Exists(Path.Combine(shotDir, "9_paint_stone_cliff.png")), "paint shots written", shotDir);
        }
    }
}
