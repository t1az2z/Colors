using System.Collections;
using System.IO;
using System.Text;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кит природы на карте VoxelLevels/NatureTest: модели реквизита (деревья, камни, кусты, растения) и трава кита в россыпи.
    /// Проверки: куски реквизита и россыпи на ColorsAction/Foliage, у реквизита с моделью серый блок невидим (коллайдер
    /// остаётся у блокирующего), треугольники реквизита и россыпи. Кадры: мир закрыт (ствол и камни серые, листвы и
    /// травы нет), мир открыт, крупно трава и кусты. Меню: ColorsAction → Debug → Run Nature Kit Playtest (fresh).
    /// Кадры — Temp/NatureShots_&lt;время&gt;, итог — Logs/nature_shots_result.txt.
    /// </summary>
    public static class NaturePlaytest
    {
        private const string Level = "VoxelLevels/NatureTest";

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("NatureShots", "nature_shots_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Nature Kit Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Nature shots: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "NatureShotsSave"))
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
                    "NatureShots_" + System.DateTime.Now.ToString("HHmmss")));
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
            Debug.Log("Nature shots: " + LastReport);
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
            Debug.Log($"Nature playtest: {(ok ? "ok" : "FAIL")} {what}");
        }

        private static void PushAll(float radius)
        {
            var zones = new Vector4[WorldRevealView.MaxZones];
            for (int i = 0; i < zones.Length; i++)
                zones[i] = new Vector4(0f, 0f, radius, 1f);
            Shader.SetGlobalVectorArray("_RevealZones", zones);
        }

        private static void Aim(Camera camera, Vector3 at, Vector3 target)
        {
            camera.ResetCullingMatrix();
            camera.transform.SetPositionAndRotation(at, Quaternion.LookRotation(target - at));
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

            var art = GameObject.Find(PropArtView.RootName);
            Check(art != null && art.transform.childCount > 0, $"prop models built: {(art != null ? art.transform.childCount : 0)} renderers", "> 0");
            int propTris = 0, shadowCasters = 0, wrongShader = 0;
            if (art != null)
            {
                foreach (var r in art.GetComponentsInChildren<MeshRenderer>())
                {
                    propTris += (int)(r.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0) / 3);
                    if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
                        shadowCasters++;
                    if (r.sharedMaterial == null || r.sharedMaterial.shader.name != ScatterView.ShaderName)
                        wrongShader++;
                }
            }

            Check(wrongShader == 0, $"prop renderers on {ScatterView.ShaderName}: {wrongShader} not", "0");
            Check(shadowCasters > 0, $"trees and rocks cast shadows: {shadowCasters} renderers", "> 0");
            var blocks = GameObject.Find("Props");
            int visible = 0, colliders = 0;
            if (blocks != null)
            {
                foreach (var r in blocks.GetComponentsInChildren<MeshRenderer>())
                {
                    if (r.enabled)
                        visible++;
                    if (r.GetComponent<Collider>() != null)
                        colliders++;
                }
            }

            Check(visible == 0, $"grey prop blocks hidden where a model exists: {visible} visible", "0");
            Check(colliders == 13, $"blocking props keep colliders (trees, rocks): {colliders}", "13");

            var scatter = GameObject.Find(ScatterView.RootName);
            int scatterTris = 0;
            if (scatter != null)
            {
                foreach (var r in scatter.GetComponentsInChildren<MeshRenderer>())
                    scatterTris += (int)(r.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0) / 3);
            }

            Check(scatterTris > 0, $"grass scatter triangles: {scatterTris} on {16 * 20} grass cells ({scatterTris / 320f:F0} per cell)", "> 0");
            Check(propTris > 0, $"prop model triangles: {propTris}", "> 0");

            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;

            ShaderUtil.allowAsyncCompilation = false;
            var cam = Camera.main;
            var shooter = new GameObject("NatureShotCamera").AddComponent<Camera>();
            shooter.CopyFrom(cam);
            shooter.fieldOfView = 45f;
            shooter.farClipPlane = 200f;
            shooter.enabled = false;
            player.Teleport(new Vector3(8.5f, 1.1f, 2.5f), 45f);
            yield return 0.8f;

            var overviewAt = new Vector3(12f, 13f, -9f);
            var overviewTo = new Vector3(13f, 1f, 10f);
            PushAll(-1f);
            yield return 0.2f;
            Aim(shooter, overviewAt, overviewTo);
            Shot(shooter, "1_closed_overview");
            PushAll(1e6f);
            yield return 0.3f;
            Aim(shooter, overviewAt, overviewTo);
            Shot(shooter, "2_open_overview");
            Aim(shooter, new Vector3(4f, 3.2f, 0.5f), new Vector3(9f, 1f, 6f));
            Shot(shooter, "3_bushes_grass");
            Aim(shooter, new Vector3(8f, 3f, 6f), new Vector3(8f, 3f, 16f));
            Shot(shooter, "4_trees");
            Aim(shooter, new Vector3(13f, 6f, 1f), new Vector3(18f, 2.5f, 8f));
            Shot(shooter, "5_wall_rocks");
            PushAll(-1f);
            yield return 0.2f;
            Aim(shooter, new Vector3(8f, 3f, 6f), new Vector3(8f, 3f, 16f));
            Shot(shooter, "6_trees_closed");
            PushAll(1e6f);

            Object.Destroy(shooter.gameObject);
            Check(true, "shots saved to " + shotDir);
            yield return 0.3f;
        }
    }
}
