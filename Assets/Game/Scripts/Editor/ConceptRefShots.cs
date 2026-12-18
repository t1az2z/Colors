using System.Collections;
using System.Collections.Generic;
using System.IO;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Референсы для концепт-артов: кадры карты VerticalSlice3 игровым ракурсом (наклон 35°, малый FOV) в 1920×1080.
    /// Сначала закрытый мир (раскрыта только стартовая зона), потом граница одной раскрытой зоны, потом всё раскрыто и
    /// мосты опущены: костры, ломаемые ящики, разводные мосты, руины замка, общий план. Звук выключен на время прогона.
    /// <c>RunFresh()</c> или меню ColorsAction → Debug → Run Concept Reference Shots (fresh); кадры — Docs/ConceptRefs,
    /// итог — Logs/concept_ref_shots_result.txt.
    /// </summary>
    public static class ConceptRefShots
    {
        private const string Level = "VoxelLevels/VerticalSlice3";
        private const string MutedKey = "ColorsAction.ConceptRefs.WasMuted";
        private const int Width = 1920, Height = 1080;

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("ConceptRefShots", "concept_ref_shots_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Concept Reference Shots (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Concept ref shots: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
            EditorUtility.audioMasterMute = true;
            result.Begin();
            LastReport = "starting";
            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ConceptRefSave_" + System.DateTime.Now.ToString("HHmmssfff")))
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
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Docs", "ConceptRefs"));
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
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
                ShaderUtil.allowAsyncCompilation = true;
                result.Finish();
                LastReport = (result.Failures == 0 ? "PASS" : "FAIL") + " → " + shotDir;
                Debug.Log("Concept ref shots: " + LastReport);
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
            EditorApplication.ExitPlaymode();
        }

        /// <summary>Центр клетки уровня (x, y, z) — пол на высоте y.</summary>
        private static Vector3 Cell(float x, float y, float z) => new Vector3(x + 0.5f, y, z + 0.5f);

        private static void Shot(Camera camera, Vector3 target, float yaw, float distance, string name, float pitch = 35f)
        {
            var rot = Quaternion.Euler(pitch, yaw, 0f);
            camera.ResetCullingMatrix();
            camera.transform.SetPositionAndRotation(target - rot * Vector3.forward * distance, rot);
            camera.farClipPlane = distance + 200f;
            Directory.CreateDirectory(shotDir);
            var rt = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            camera.targetTexture = rt;
            camera.Render();
            camera.Render();
            camera.targetTexture = null;
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            var path = Path.Combine(shotDir, name + ".jpg");
            File.WriteAllBytes(path, tex.EncodeToJPG(92));
            Object.DestroyImmediate(tex);
            result.Add(File.Exists(path), "shot " + name, null);
        }

        private static IEnumerator Place(PlayerController player, Vector3 at, float yaw)
        {
            player.Teleport(at + Vector3.up * 0.1f, yaw);
            yield return 0.8f;
        }

        private static IEnumerator Sequence()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            result.Add(player != null && bootstrap != null, "scene has player and bootstrap", null);
            if (player == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            ShaderUtil.allowAsyncCompilation = false;
            yield return 2f;

            var cam = new GameObject("ConceptRefCamera").AddComponent<Camera>();
            cam.CopyFrom(Camera.main);
            cam.fieldOfView = 25f;
            cam.enabled = false;
            var urp = cam.GetUniversalAdditionalCameraData();
            var mainUrp = Camera.main.GetUniversalAdditionalCameraData();
            urp.renderPostProcessing = mainUrp.renderPostProcessing;
            urp.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cam.Render();

            var view = Object.FindAnyObjectByType<WorldRevealView>();
            result.Add(view != null && view.Reveal != null, "reveal view exists", null);
            if (view == null || view.Reveal == null)
                yield break;

            var spawn = Cell(-19, 1, -14);
            var bonfire1 = Cell(20, 1, 30);
            var bonfire2 = Cell(40, 4, -4);
            var crates = Cell(16, 2, 39);
            var crates2 = Cell(25, 3, 58);
            var bridge1 = Cell(20, 2, 18);
            var bridge2 = Cell(0, 2, 3);
            var yard = Cell(24, 2, 30);
            var ruins = Cell(39, 1, 12);
            var center = Cell(28, 2, 30);

            // ---------- 1. Закрытый мир: раскрыта только стартовая зона.
            yield return Place(player, spawn, 45f);
            Shot(cam, spawn + new Vector3(6f, 0f, 6f), 45f, 45f, "01_start_zone_open_from_start");
            Shot(cam, center, 45f, 170f, "02_closed_world_wide", 40f);
            yield return Place(player, yard + new Vector3(-2f, 0f, -2f), 45f);
            Shot(cam, yard, 45f, 45f, "03_closed_castle_yard");
            Shot(cam, bridge1, 225f, 32f, "04_closed_drawbridge_raised");
            yield return Place(player, crates + new Vector3(-1f, 0f, -3f), 0f);
            Shot(cam, crates, 45f, 20f, "05_closed_breakable_crates");
            yield return Place(player, bonfire1 + new Vector3(-2f, 0f, -1.5f), 60f);
            Shot(cam, bonfire1, 45f, 14f, "06_bonfire_in_closed_zone_close");
            Shot(cam, bonfire1, 45f, 34f, "07_bonfire_in_closed_zone_mid");

            // ---------- 2. Раскрыта одна зона (костёр) — граница серого и цветного.
            view.Reveal.Fire("bonfire_1", false);
            yield return 1f;
            Shot(cam, bonfire1, 45f, 50f, "08_border_revealed_vs_closed");
            Shot(cam, bonfire1, 135f, 40f, "09_border_revealed_vs_closed_b");

            // ---------- 3. Всё раскрыто, мосты опущены.
            var triggers = new HashSet<string>
            {
                "weaponpedestal_1", "weaponpedestal_2", "item_1", "YardZoneEnemy", "chest_7", "shortcutdoor_1", "chest_4",
                "enemyspawn_9", "bonfire_2", "chest_3", "chest_6", "chest_1", "chest_2", "boss_1", "drawbridge_2", "drawbridge_1"
            };
            foreach (var id in triggers)
                view.Reveal.Fire(id, false);
            foreach (var bridge in Object.FindObjectsByType<DrawBridge>())
                if (!bridge.IsOpen)
                    bridge.ChainSnapped();
            yield return 6f;
            for (int i = 0; i < 600 && view.Animating; i++)
                yield return null;

            yield return Place(player, bonfire1 + new Vector3(-2f, 0f, -1.5f), 60f);
            Shot(cam, bonfire1, 45f, 14f, "10_revealed_bonfire_close");
            Shot(cam, bonfire1, 45f, 34f, "11_revealed_bonfire_mid");
            yield return Place(player, crates + new Vector3(-1f, 0f, -3f), 0f);
            Shot(cam, crates, 45f, 20f, "12_revealed_breakable_crates");
            Shot(cam, crates2, 135f, 24f, "13_revealed_crates_and_yard");
            yield return Place(player, bridge1 + new Vector3(0f, 0f, -3f), 0f);
            Shot(cam, bridge1, 45f, 30f, "14_revealed_drawbridge_lowered");
            Shot(cam, bridge1, 225f, 30f, "15_revealed_drawbridge_lowered_b");
            Shot(cam, bridge2, 45f, 30f, "16_revealed_drawbridge_2");
            yield return Place(player, yard + new Vector3(-2f, 0f, -2f), 45f);
            Shot(cam, yard, 45f, 45f, "17_revealed_castle_yard");
            Shot(cam, ruins, 315f, 40f, "18_revealed_castle_ruins");
            yield return Place(player, bonfire2 + new Vector3(-2f, 0f, -1.5f), 60f);
            Shot(cam, bonfire2, 45f, 40f, "19_revealed_island_bonfire2");
            yield return Place(player, spawn, 45f);
            Shot(cam, spawn + new Vector3(6f, 0f, 6f), 45f, 45f, "20_revealed_start_area");
            Shot(cam, center, 45f, 170f, "21_revealed_world_wide", 40f);
            Shot(cam, center, 225f, 170f, "22_revealed_world_wide_b", 40f);

            Object.Destroy(cam.gameObject);
        }
    }
}
