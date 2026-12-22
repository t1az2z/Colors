using System.Collections;
using System.IO;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Обломки малых ящиков и бочек на карте с раскрытием (VerticalSlice3): в закрытой зоне — серые, как сама модель,
    /// после раскрытия той же зоны — деревянные. Меню: ColorsAction → Debug → Run Crate Reveal Playtest (fresh).
    /// Кадры — Temp/CrateRevealShots_&lt;время&gt;, итог — Logs/crate_reveal_result.txt.
    /// </summary>
    public static class CrateRevealPlaytest
    {
        private const string Level = "VoxelLevels/VerticalSlice3";

        private static bool wasMuted;

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("CrateRevealShots", "crate_reveal_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Crate Reveal Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Crate reveal: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "CrateRevealShotsSave"))
            };
            LastReport = "starting";
            // Звук игры на время прогона выключен, после — как был.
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
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                    PlayModeStepper.Enable();
                result.Begin();
                LastReport = "running";
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp",
                    "CrateRevealShots_" + System.DateTime.Now.ToString("HHmmss")));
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

            if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= RestoreMute;
                EditorUtility.audioMasterMute = wasMuted;
            }
            else if (change == PlayModeStateChange.EnteredPlayMode)
            {
                EditorApplication.playModeStateChanged -= RestoreMute;
                EditorApplication.playModeStateChanged += RestoreMute;
            }
        }

        private static void RestoreMute(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode)
                return;
            EditorApplication.playModeStateChanged -= RestoreMute;
            EditorUtility.audioMasterMute = wasMuted;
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
            Debug.Log("Crate reveal: " + LastReport);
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

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            Debug.Log($"Crate reveal: {(ok ? "ok" : "FAIL")} {what}");
        }

        private static void Aim(Camera camera, Vector3 at, Vector3 target)
        {
            camera.ResetCullingMatrix();
            camera.transform.SetPositionAndRotation(at, Quaternion.LookRotation(target - at));
        }

        private static Color PlankColor(BreakableProp prop)
        {
            var plank = prop.transform.Find("Debris/Plank");
            return plank != null ? plank.GetComponent<MeshRenderer>().sharedMaterial.GetColor("_BaseColor") : Color.clear;
        }

        private static bool Blocked(Vector3 from, BreakableProp prop) =>
            Physics.Linecast(from, prop.HitPoint + Vector3.up * 0.3f, out var hit) && hit.collider.GetComponentInParent<BreakableProp>() == null;

        private static bool Same(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) < 0.01f && Mathf.Abs(a.g - b.g) < 0.01f && Mathf.Abs(a.b - b.b) < 0.01f;

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            bootstrap.SkipMainMenu();
            yield return 1f;
            ShaderUtil.allowAsyncCompilation = false;
            var view = WorldRevealView.Current;
            Check(view != null, "level has reveal zones", "WorldRevealView");
            BreakableProp Find(string id) => System.Array.Find(Object.FindObjectsByType<BreakableProp>(FindObjectsInactive.Exclude), b => b.Id == id);
            // Два ящика рядом: первый ломаем в закрытой зоне, второй — после её раскрытия.
            var closed = Find("castle_crate_small_3");
            var open = Find("castle_crate_small_4");
            Check(closed != null && open != null, "two neighbour crates found", "both");
            if (view == null || closed == null || open == null)
                yield break;
            var grey = LevelBuilder.WorldGrey;
            var floor = closed.HitPoint + Vector3.down * 0.5f;
            Check(!WorldRevealView.IsPainted(floor), "crate zone is closed at start", "closed");

            var shooter = new GameObject("CrateRevealCamera").AddComponent<Camera>();
            shooter.CopyFrom(Camera.main);
            shooter.fieldOfView = 45f;
            shooter.enabled = false;
            // Ракурс, с которого оба ящика не закрыты стенами.
            var middle = (closed.HitPoint + open.HitPoint) * 0.5f + Vector3.up * 0.2f;
            var at = middle + Vector3.up * 5f + Vector3.back;
            for (int a = 0; a < 360; a += 15)
            {
                var offset = Quaternion.Euler(0f, a, 0f) * new Vector3(0f, 2.6f, -4f);
                if (Physics.CheckSphere(middle + offset, 0.4f) || Blocked(middle + offset, closed) || Blocked(middle + offset, open))
                    continue;
                at = middle + offset;
                break;
            }

            Aim(shooter, at, middle);
            Shot(shooter, "1_closed_intact");
            closed.LandOn(0.5f);
            yield return 0.12f;
            Shot(shooter, "2_closed_broken");
            Check(closed.IsBroken && Same(PlankColor(closed), grey), $"debris in a closed zone is grey: {PlankColor(closed)}", grey.ToString());

            var painted = false;
            foreach (var zone in view.Reveal.Zones)
            {
                view.Reveal.Fire(zone.Trigger, false);
                painted = WorldRevealView.IsPainted(floor);
                if (painted)
                    break;
            }

            Check(painted, "crate zone opened", "open");
            yield return 3f;
            Shot(shooter, "3_open_intact");
            open.LandOn(0.5f);
            yield return 0.12f;
            Shot(shooter, "4_open_broken");
            Check(open.IsBroken && !Same(PlankColor(open), grey) && PlankColor(open).a > 0f, $"debris in an open zone is wooden: {PlankColor(open)}", "not grey");
            Object.Destroy(shooter.gameObject);
            yield return 0.2f;
        }
    }
}
