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
    /// Настроения локаций (Configs/RegionMoods.json): игрок переносится в Хаб, на границу и на Кладбище; проверяются доли
    /// настроений, свет, туман, частицы, и игровой камерой снимаются кадры — серый и раскрытый мир.
    /// Меню: ColorsAction → Debug → Run Region Moods. Кадры (JPG) — Docs/LocationVisuals/shots, итог — Logs/region_mood_result.txt.
    /// Звук выключен на время прогона.
    /// </summary>
    public static class RegionMoodPlaytest
    {
        private const string Level = "World/World";
        private static readonly string Root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        private static string ResultPath => Path.Combine(Root, "Logs", "region_mood_result.txt");
        private static string ShotDir => Path.Combine(Root, "Docs", "LocationVisuals", "shots");

        private static IEnumerator routine;
        private static int waitUntil;
        private static bool wasMuted;
        private static readonly StringBuilder report = new StringBuilder();
        private static int failures;

        [MenuItem("ColorsAction/Debug/Run Region Moods")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Region moods: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.Combine(Root, "Temp", "RegionMoodSave")
            };
            if (Directory.Exists(LaunchOptionsStore.NextRunOverride.SaveFolder))
                Directory.Delete(LaunchOptionsStore.NextRunOverride.SaveFolder, true);
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
            File.WriteAllText(ResultPath, "RUNNING — RegionMoods, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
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
                    File.WriteAllText(ResultPath, "ABORTED — RegionMoods\n" + report);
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
            File.WriteAllText(ResultPath, $"DONE {verdict} — RegionMoods, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + report);
            Debug.Log($"REGION MOODS {verdict}\n{report}");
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

        private static IEnumerator Sequence()
        {
            var t0 = Time.realtimeSinceStartup;
            PlayerController player = null;
            VoxelLevelView view = null;
            while (Time.realtimeSinceStartup - t0 < 90f &&
                   ((player = Object.FindAnyObjectByType<PlayerController>()) == null ||
                    (view = Object.FindAnyObjectByType<VoxelLevelView>()) == null || view.Level == null || RegionMoodDriver.Current == null))
                yield return 5;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var mood = RegionMoodDriver.Current;
            Check(player != null && view?.Level != null && bootstrap != null && mood != null, "world and mood driver loaded");
            if (failures > 0)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 30;

            var level = view.Level;
            var hub = level.FindObject("hub/bonfire_1");
            var cemetery = level.FindObject("cemetery/bonfire_1");
            Check(hub != null && cemetery != null, "hub and cemetery bonfires exist");
            if (failures > 0)
                yield break;
            var a = new Vector3(hub.Cell.X + 2.5f, hub.Cell.Y, hub.Cell.Z + 0.5f);
            var b = new Vector3(cemetery.Cell.X + 2.5f, cemetery.Cell.Y, cemetery.Cell.Z + 0.5f);
            var atmosphere = Atmosphere.Current;
            var rig = Object.FindAnyObjectByType<CameraRig>();

            IEnumerator Go(Vector3 p)
            {
                player.Teleport(p, 0f);
                rig.Warp();
                WorldStreamView.Current?.Prime(p);
                // частицы успевают проявиться
                var until = Time.time + 3.5f;
                while (Time.time < until)
                    yield return 1;
            }

            float Weight(string id) => mood.Weights.TryGetValue(id, out var w) ? w : 0f;

            // серый мир: настроение есть, частиц нет
            for (var go = Go(b); go.MoveNext();)
                yield return go.Current;
            Check(Weight("cemetery") > 0.99f, $"cemetery mood on the grey world ({Weight("cemetery"):F2})");
            report.AppendLine($"  grey cemetery: particles {mood.Fx.Alive}");
            Shot(Camera.main, "cemetery_grey", 1600, 900);

            // раскрыть всё
            var session = bootstrap.Resolver.Resolve<GameSession>();
            foreach (var z in level.Zones)
                session.RevealedZones.Add(z.Id);
            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();

            for (var go = Go(a); go.MoveNext();)
                yield return go.Current;
            var hubValues = atmosphere.Values;
            Check(Weight("hub") > 0.99f, $"hub mood at the hub bonfire ({Weight("hub"):F2})");
            Check(mood.Fx.Alive > 3, $"hub particles alive ({mood.Fx.Alive})");
            Check(atmosphere.Sun.cookie != null && mood.Clouds.Strength > 0.3f, $"cloud shadows in the hub ({mood.Clouds.Strength:F2})");
            Shot(Camera.main, "hub", 1600, 900);
            // те же облака через несколько секунд: тень уплыла
            for (var until = Time.time + 6f; Time.time < until;)
                yield return 1;
            Shot(Camera.main, "hub_clouds_later", 1600, 900);
            foreach (var id in new[] { "river", "oldcastle", "colliseum" })
            {
                var fire = level.FindObject(id + "/bonfire_1");
                Check(fire != null, id + " bonfire exists");
                if (fire == null)
                    continue;
                for (var go = Go(new Vector3(fire.Cell.X + 2.5f, fire.Cell.Y, fire.Cell.Z + 0.5f)); go.MoveNext();)
                    yield return go.Current;
                Check(mood.Clouds.Strength > 0.3f, $"cloud shadows in {id} ({mood.Clouds.Strength:F2})");
                Shot(Camera.main, "clouds_" + id, 1600, 900);
            }

            for (var go = Go(b); go.MoveNext();)
                yield return go.Current;
            var cemValues = atmosphere.Values;
            Check(Weight("cemetery") > 0.99f, $"cemetery mood at its bonfire ({Weight("cemetery"):F2})");
            Check(mood.Fx.Alive > 10, $"cemetery particles alive ({mood.Fx.Alive})");
            Check(cemValues.SunColor.b > cemValues.SunColor.r && hubValues.SunColor.r > hubValues.SunColor.b, "cold moon in the cemetery, warm sun in the hub");
            Check(atmosphere.Sun.cookie == null, "no cloud shadows in the cemetery");
            Shot(Camera.main, "cemetery", 1600, 900);

            // путь точкой взгляда от костра к костру: свет меняется без скачков
            var previous = cemValues.SunColor;
            var worst = 0f;
            var middle = (at: b, w: 0f);
            for (int i = 0; i <= 400; i++)
            {
                var p = Vector3.Lerp(b, a, i / 400f);
                mood.PointOverride = p;
                yield return 1;
                var now = atmosphere.Values.SunColor;
                worst = Mathf.Max(worst, Mathf.Abs(now.r - previous.r) + Mathf.Abs(now.b - previous.b));
                previous = now;
                if (Mathf.Min(Weight("hub"), Weight("cemetery")) > middle.w)
                    middle = (p, Mathf.Min(Weight("hub"), Weight("cemetery")));
            }

            mood.PointOverride = null;
            Check(worst < 0.1f, $"no light jumps along the way (max step {worst:F3})");
            Check(middle.w > 0.3f, $"both moods mix at the border ({middle.w:F2} at {middle.at})");
            var top = WorldTop(level, middle.at);
            for (var go = Go(new Vector3(middle.at.x, top, middle.at.z)); go.MoveNext();)
                yield return go.Current;
            report.AppendLine($"  border: hub {Weight("hub"):F2}, cemetery {Weight("cemetery"):F2}");
            Shot(Camera.main, "border", 1600, 900);
        }

        private static float WorldTop(VoxelLevel level, Vector3 p)
        {
            var (min, max) = level.Bounds();
            for (int y = max.Y; y >= min.Y; y--)
                if (level.IsSolid(new Int3(Mathf.FloorToInt(p.x), y, Mathf.FloorToInt(p.z))))
                    return y + 1f;
            return p.y;
        }
    }
}
