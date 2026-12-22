using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Level;
using ColorsAction.States;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Визуальные варианты F1/F2/F3 (<see cref="VisualPresets"/>) в одних и тех же местах мира: кадры игровой камеры
    /// Temp/VisualPresets/&lt;место&gt;_&lt;пресет&gt;.png, цена кадра каждого варианта, проверки — пресет включается, масштаб
    /// рендера и место камеры возвращаются, после выключения картинка прежняя.
    /// Меню: ColorsAction → Debug → Run Visual Presets. Итог — Logs/visual_presets_result.txt. Звук выключен.
    /// </summary>
    public static class VisualPresetsPlaytest
    {
        private const string MutedKey = "ColorsAction.VisualPresets.WasMuted";
        private const string KeysOnlyKey = "ColorsAction.VisualPresets.KeysOnly";
        private static readonly string Root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        private static string ResultPath => Path.Combine(Root, "Logs", "visual_presets_result.txt");
        private static string ShotDir => Path.Combine(Root, "Temp", "VisualPresets");

        private static IEnumerator routine;
        private static int waitUntil, lastFrame, failures;
        private static readonly StringBuilder report = new StringBuilder();

        [MenuItem("ColorsAction/Debug/Run Visual Presets")]
        public static void RunFresh() => Run(false);

        /// <summary>Коротко, без кадров и замеров: клавиши F1–F4 и ровность Pixel Perfect на ходу.</summary>
        [MenuItem("ColorsAction/Debug/Run Visual Presets (keys)")]
        public static void RunKeys() => Run(true);

        private static void Run(bool keysOnly)
        {
            SessionState.SetBool(KeysOnlyKey, keysOnly);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Visual presets: Play Mode is already running — stop it first");
                return;
            }

            var saves = Path.Combine(Root, "Temp", "VisualPresetsSave");
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            LaunchOptionsStore.NextRunOverride = new LaunchOptions { Enabled = true, SkipMainMenu = true, Level = WorldManifest.Key, SaveFolder = saves };
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
            EditorUtility.audioMasterMute = true;
            File.WriteAllText(ResultPath, $"RUNNING — VisualPresets, {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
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
                EditorApplication.LockReloadAssemblies(); // чужая правка скриптов посреди прогона обрывала его
                report.Clear();
                failures = 0;
                routine = Sequence();
                waitUntil = Time.frameCount + 10;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.UnlockReloadAssemblies();
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            }
        }

        private static void Tick()
        {
            if (routine != null && EditorApplication.isPlaying && (Time.frameCount == lastFrame || Time.frameCount < waitUntil))
                return;
            var verdict = "ABORTED";
            if (routine != null && EditorApplication.isPlaying)
            {
                lastFrame = Time.frameCount;
                try
                {
                    if (routine.MoveNext())
                    {
                        waitUntil = Time.frameCount + (routine.Current is int frames ? frames : 1);
                        return;
                    }

                    verdict = failures == 0 ? "DONE PASS" : $"DONE FAIL ({failures})";
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    report.AppendLine("EXCEPTION: " + e);
                    verdict = "DONE FAIL (exception)";
                }
            }

            EditorApplication.update -= Tick;
            if (routine != null)
                File.WriteAllText(ResultPath, $"{verdict} — VisualPresets, {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{report}");
            routine = null;
            ShaderUtil.allowAsyncCompilation = true;
            if (EditorApplication.isPlaying)
                EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what)
        {
            if (!ok)
                failures++;
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static Color32[] Shot(Camera cam, RenderTexture rt, string name)
        {
            cam.targetTexture = rt;
            cam.Render();
            cam.Render();
            cam.targetTexture = null;
            var active = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = active;
            if (name != null)
            {
                Directory.CreateDirectory(ShotDir);
                File.WriteAllBytes(Path.Combine(ShotDir, name + ".png"), tex.EncodeToPNG());
            }

            var pixels = tex.GetPixels32();
            Object.DestroyImmediate(tex);
            return pixels;
        }

        private static double Measure(Camera cam, RenderTexture rt)
        {
            const int renders = 8;
            cam.targetTexture = rt;
            var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            void Wait()
            {
                var active = RenderTexture.active;
                RenderTexture.active = rt;
                pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                RenderTexture.active = active;
            }

            cam.Render();
            Wait();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < renders; i++)
                cam.Render();
            Wait();
            var ms = watch.Elapsed.TotalMilliseconds / renders;
            cam.targetTexture = null;
            Object.DestroyImmediate(pixel);
            return ms;
        }

        private static IEnumerator Keys(VisualPresets presets, PlayerController player, Camera cam, RenderTexture rt)
        {
            IEnumerator Press(Key key)
            {
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
                yield return 3;
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                yield return 3;
            }

            var steps = new[]
            {
                (Key.F1, VisualPreset.Normals), (Key.F2, VisualPreset.PixelArt), (Key.F3, VisualPreset.PixelTextures),
                (Key.F3, VisualPreset.Off), (Key.F2, VisualPreset.PixelArt)
            };
            foreach (var (key, expected) in steps)
            {
                for (var press = Press(key); press.MoveNext();)
                    yield return press.Current;
                Check(presets.Preset == expected, $"{key} → {presets.Preset}, expected {expected}");
            }

            var perfect = presets.PixelPerfect;
            for (var press = Press(Key.F4); press.MoveNext();)
                yield return press.Current;
            Check(presets.PixelPerfect != perfect, "F4 switches Pixel Perfect");

            // Камера едет вправо по одному пикселю экрана на глубине куба: картинка у куба должна просто сдвигаться.
            double Shimmer(bool on)
            {
                presets.SetPixelPerfect(on);
                var home = cam.transform.position;
                var depth = Vector3.Dot(CurvedWorld.Bend(player.transform.position) - home, cam.transform.forward);
                var step = 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / rt.height;
                var first = Shot(cam, rt, null);
                var centre = cam.WorldToViewportPoint(CurvedWorld.Bend(player.transform.position));
                int cx = (int)(centre.x * rt.width), cy = (int)(centre.y * rt.height);
                double sum = 0, count = 0;
                for (int k = 1; k <= 8; k++)
                {
                    cam.transform.position = home + cam.transform.right * (step * k);
                    var now = Shot(cam, rt, null);
                    for (int y = Mathf.Max(0, cy - 60); y < Mathf.Min(rt.height, cy + 60); y++)
                        for (int x = Mathf.Max(0, cx - 120); x < Mathf.Min(rt.width - 8, cx + 120); x++)
                        {
                            var a = first[y * rt.width + x + k];
                            var b = now[y * rt.width + x];
                            sum += Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);
                            count += 3;
                        }
                }

                cam.transform.position = home;
                return sum / count;
            }

            presets.Set(VisualPreset.PixelArt, false);
            yield return 5;
            var with = Shimmer(true);
            var without = Shimmer(false);
            Check(with < without * 0.7, $"Pixel Perfect keeps pixels still while the camera moves: difference {with:F2} with, {without:F2} without");
            presets.SetPixelPerfect(perfect);
            presets.Set(VisualPreset.Off, false);
        }

        private static IEnumerator Sequence()
        {
            var clock = Stopwatch.StartNew();
            PlayerController player = null;
            GameBootstrap bootstrap = null;
            VoxelLevelView view = null;
            while (clock.Elapsed.TotalSeconds < 90 &&
                   ((player = Object.FindAnyObjectByType<PlayerController>()) == null ||
                    (bootstrap = Object.FindAnyObjectByType<GameBootstrap>()) == null ||
                    (view = Object.FindAnyObjectByType<VoxelLevelView>()) == null || view.Level == null ||
                    !(bootstrap.Host?.States.Current is PlayState)))
            {
                bootstrap?.SkipMainMenu();
                yield return 5;
            }

            var presets = VisualPresets.Current;
            var rig = Object.FindAnyObjectByType<CameraRig>();
            var cam = Camera.main;
            Check(player != null && view?.Level != null && presets != null && rig != null && cam != null, "world, camera and presets loaded");
            if (failures > 0)
                yield break;
            ShaderUtil.allowAsyncCompilation = false;
            var urp = UniversalRenderPipeline.asset;
            var scale = urp.renderScale;
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var all = new[] { VisualPreset.Off, VisualPreset.Normals, VisualPreset.PixelArt, VisualPreset.PixelTextures };

            Vector3 Fire(string region)
            {
                var o = view.Level.Objects.First(x => x.Kind.ToString() == "Bonfire" && x.Id.StartsWith(region + "/"));
                return new Vector3(o.Cell.X + 2.5f, o.Cell.Y, o.Cell.Z + 0.5f);
            }

            // Пол игровой зоны у самого большого скопления деревьев и стен рядом с костром локации.
            Vector3 NearTrees(string region)
            {
                var from = Fire(region);
                var trees = view.Level.Props.Where(p => p.Type == "tree" || p.Type == "twisted_tree" || p.Type == "pine").Select(p => new Vector3(p.Cell.X, p.Cell.Y, p.Cell.Z))
                    .Where(t => (t - from).magnitude < 60f).ToList();
                var best = from;
                var score = -1;
                for (int x = -40; x <= 40; x += 2)
                    for (int z = -40; z <= 40; z += 2)
                    {
                        var c = new Int3(Mathf.FloorToInt(from.x) + x, Mathf.FloorToInt(from.y) - 1, Mathf.FloorToInt(from.z) + z);
                        if (!view.Level.IsSolid(c) || view.Level.IsSolid(new Int3(c.X, c.Y + 1, c.Z)))
                            continue;
                        var at = new Vector3(c.X + 0.5f, c.Y + 1f, c.Z + 0.5f);
                        // камера смотрит по yaw 45: деревья дальше по +x +z и в кадре
                        var n = trees.Count(t => (t - at).magnitude < 13f && Vector3.Dot(t - at, new Vector3(1, 0, 1)) > 3f);
                        if (n > score)
                            (score, best) = (n, at);
                    }

                report.AppendLine($"  {region}: {score} trees ahead at {best}");
                return best;
            }

            IEnumerator Go(Vector3 at)
            {
                player.Teleport(at, 200f);
                rig.Warp();
                WorldStreamView.Current?.Prime(at);
                for (var until = Time.time + 2.5f; Time.time < until;)
                    yield return 1;
            }

            if (SessionState.GetBool(KeysOnlyKey, false))
            {
                for (var keys = Keys(presets, player, cam, rt); keys.MoveNext();)
                    yield return keys.Current;
                rt.Release();
                Object.Destroy(rt);
                yield break;
            }

            // серый мир
            for (var go = Go(Fire("oldcastle")); go.MoveNext();)
                yield return go.Current;
            foreach (var p in all)
            {
                presets.Set(p, false);
                Shot(cam, rt, null); // первый кадр варианта: шейдеры ещё собираются, земли на нём может не быть
                yield return 20;
                Shot(cam, rt, $"grey_{p}");
                yield return 1;
            }

            var session = bootstrap.Resolver.Resolve<GameSession>();
            foreach (var z in view.Level.Zones)
                session.RevealedZones.Add(z.Id);
            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;
            WorldRevealView.PushAllOpen();

            var spots = new List<(string name, Vector3 at)>
            {
                ("hub", Fire("hub")), ("hub_trees", NearTrees("hub")), ("river", NearTrees("river")), ("oldcastle", NearTrees("oldcastle")),
                ("cemetery", Fire("cemetery")), ("colliseum", NearTrees("colliseum"))
            };
            foreach (var (name, at) in spots)
            {
                presets.Set(VisualPreset.Off, false);
                for (var go = Go(at); go.MoveNext();)
                    yield return go.Current;
                foreach (var p in all) // новый свет локации — новые варианты шейдеров: первый кадр снимать рано
                {
                    presets.Set(p, false);
                    Shot(cam, rt, null);
                    yield return 10;
                }

                var pictures = new Dictionary<VisualPreset, Color32[]>();
                foreach (var p in all)
                {
                    presets.Set(p, false);
                    var before = cam.transform.position;
                    pictures[p] = Shot(cam, rt, $"{name}_{p}");
                    if (name == "hub")
                    {
                        Check(presets.Preset == p, $"{p} is on");
                        Check(Mathf.Approximately(urp.renderScale, scale) && cam.transform.position == before, $"{p}: render scale and camera are restored");
                    }
                }

                double Difference(Color32[] a, Color32[] b)
                {
                    double sum = 0;
                    for (int i = 0; i < a.Length; i += 7)
                        sum += Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
                    return sum / (a.Length / 7) / 3;
                }

                presets.Set(VisualPreset.Off, false);
                var again = Difference(pictures[VisualPreset.Off], Shot(cam, rt, null));
                var least = all.Skip(1).Min(p => Difference(pictures[VisualPreset.Off], pictures[p]));
                Check(again < 1.0 && least > 1.5, $"{name}: presets change the picture (min {least:F1}), switching off brings it back ({again:F2})");

                // цена: режимы по кругу, медиана
                var times = all.ToDictionary(p => p, _ => new List<double>());
                for (int round = 0; round < 3; round++)
                    foreach (var p in all)
                    {
                        presets.Set(p, false);
                        times[p].Add(Measure(cam, rt));
                        yield return 1;
                    }

                report.AppendLine($"  {name}, ms at 1920x1080: " + string.Join(", ", all.Select(p => $"{p} {times[p].OrderBy(t => t).ElementAt(1):F1}")));
            }

            var worlds = new[] { "Terrain", "Foliage", "Lit", "Grass" }.Select(n => Shader.Find("ColorsAction/" + n)).ToList();
            Check(worlds.All(x => x != null && !ShaderUtil.ShaderHasError(x)), "world shaders compile with the presets");
            presets.Set(VisualPreset.Off, false);
            rt.Release();
            Object.Destroy(rt);
        }
    }
}
