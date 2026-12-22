using System.Collections;
using System.IO;
using System.Text;
using ColorsAction.Unity.Voxel;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кит руин замка на карте VoxelLevels/CastleTest (Tools/Level/make_castle_test_level.py): арки, стены, колонны,
    /// лестницы, бочки, плющ и деревья кита природы под палитрой листвы. Проверки: модели на ColorsAction/Foliage, серые
    /// блоки невидимы, коллайдеры — по твёрдым частям (Props.json solids), проём арки свободен, опора — нет, ступени
    /// лестницы по 0.25, палитра листвы задана. Кадры: мир закрыт и открыт, крупно арки, стены с плющом, лестницы,
    /// колонны и деревья, та же сцена с зелёной палитрой. Меню: ColorsAction → Debug → Run Castle Kit Playtest (fresh).
    /// Кадры — Temp/CastleShots_&lt;время&gt;, итог — Logs/castle_shots_result.txt.
    /// </summary>
    public static class CastlePlaytest
    {
        private const string Level = "VoxelLevels/CastleTest";

        /// <summary>Коллайдеров у блокирующего реквизита CastleTest (корень «Props»): части арок 3+4+3+3, стен 1+1+3+3,
        /// колонн 4+1+1, лестниц 4+12, деревьев 2. Бочки и малые ящики разрушаемые — у них свои объекты.</summary>
        private const int ExpectedColliders = 45;

        /// <summary>Разрушаемого реквизита на CastleTest: 3 бочки, бочка на боку, 2 малых ящика.</summary>
        private const int ExpectedBreakables = 6;

        private static bool wasMuted;

        private static IEnumerator routine;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("CastleShots", "castle_shots_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Castle Kit Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Castle shots: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "CastleShotsSave"))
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
                    "CastleShots_" + System.DateTime.Now.ToString("HHmmss")));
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
            Debug.Log("Castle shots: " + LastReport);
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
            Debug.Log($"Castle playtest: {(ok ? "ok" : "FAIL")} {what}");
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

        /// <summary>Есть ли на пути коробки с игрока (0.9) коллайдер реквизита (корень «Props»).</summary>
        private static bool PropHit(Vector3 from, Vector3 dir, float distance, out string what)
        {
            what = "";
            foreach (var hit in Physics.BoxCastAll(from, Vector3.one * 0.45f, dir, Quaternion.identity, distance))
            {
                if (hit.collider.transform.parent != null && hit.collider.transform.parent.name == "Props")
                {
                    what = hit.collider.name;
                    return true;
                }
            }

            return false;
        }

        /// <summary>Есть ли на пути коробки (0.9) коллайдер разрушаемого реквизита <paramref name="id"/>.</summary>
        private static bool PropHitAny(Vector3 from, Vector3 dir, float distance, string id)
        {
            foreach (var hit in Physics.BoxCastAll(from, Vector3.one * 0.45f, dir, Quaternion.identity, distance))
            {
                var prop = hit.collider.GetComponentInParent<BreakableProp>();
                if (prop != null && prop.Id == id)
                    return true;
            }

            return false;
        }

        private static float PropTop(float x, float z)
        {
            foreach (var hit in Physics.RaycastAll(new Vector3(x, 8f, z), Vector3.down, 10f))
            {
                if (hit.collider.transform.parent != null && hit.collider.transform.parent.name == "Props")
                    return hit.point.y;
            }

            return float.NaN;
        }

        private static void SetLeafPalette(string a, string b, string c, bool kit)
        {
            var config = new ColorsAction.Configs.FoliageConfig { Palette = new System.Collections.Generic.List<string> { a, b, c }, KitLeaves = kit };
            config.OnConfigLoaded();
            FoliagePalette.Apply(config);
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
            int propTris = 0, wrongShader = 0;
            if (art != null)
            {
                foreach (var r in art.GetComponentsInChildren<MeshRenderer>())
                {
                    propTris += (int)(r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3);
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader.name != ScatterView.ShaderName)
                            wrongShader++;
                    }
                }
            }

            Check(art != null && propTris > 0, $"prop models built: {propTris} triangles", "> 0");
            Check(wrongShader == 0, $"prop materials on {ScatterView.ShaderName}: {wrongShader} not", "0");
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
            Check(colliders == ExpectedColliders, $"colliders by solid parts: {colliders}", ExpectedColliders.ToString());

            // Арка arch_1: коробка x 2..6, z 13..14, опоры x 2..3 и 5..6, перемычка с 3.5.
            Check(!PropHit(new Vector3(4f, 1.55f, 11.5f), Vector3.forward, 4f, out var through), $"arch opening is free {through}", "no hit");
            Check(PropHit(new Vector3(2.5f, 1.55f, 11.5f), Vector3.forward, 4f, out _), "arch pillar blocks", "hit");
            // Двойная арка arch_2 (x 8..15): проёмы x 9..11 и 12..14.
            Check(!PropHit(new Vector3(10f, 1.55f, 11.5f), Vector3.forward, 4f, out through), $"double arch left opening is free {through}", "no hit");
            Check(!PropHit(new Vector3(13f, 1.55f, 11.5f), Vector3.forward, 4f, out through), $"double arch right opening is free {through}", "no hit");
            // Лестница stairs_1: x 4..6, z 6..8, низ 1, нижняя ступень у z 8.
            var steps = new[] { PropTop(5f, 7.75f), PropTop(5f, 7.25f), PropTop(5f, 6.75f), PropTop(5f, 6.25f) };
            var stepsOk = Mathf.Abs(steps[0] - 1.25f) < 0.02f && Mathf.Abs(steps[1] - 1.5f) < 0.02f &&
                          Mathf.Abs(steps[2] - 1.75f) < 0.02f && Mathf.Abs(steps[3] - 2f) < 0.02f;
            Check(stepsOk, $"stairs steps by 0.25 from the front: {string.Join(", ", System.Array.ConvertAll(steps, s => s.ToString("F2")))}", "1.25, 1.50, 1.75, 2.00");
            Check(Shader.GetGlobalVector("_LeafPaletteParams").x > 0.5f, "leaf palette set from Foliage.json", "_LeafPaletteParams.x = 1");

            var reveal = Object.FindAnyObjectByType<WorldRevealView>();
            if (reveal != null)
                reveal.enabled = false;

            ShaderUtil.allowAsyncCompilation = false;
            var cam = Camera.main;
            var shooter = new GameObject("CastleShotCamera").AddComponent<Camera>();
            shooter.CopyFrom(cam);
            shooter.fieldOfView = 45f;
            shooter.farClipPlane = 200f;
            shooter.enabled = false;
            player.Teleport(new Vector3(12.5f, 1.1f, 10.5f), 0f);
            yield return 0.8f;

            var overviewAt = new Vector3(12f, 17f, -9f);
            var overviewTo = new Vector3(12f, 1f, 11f);
            PushAll(-1f);
            yield return 0.2f;
            Aim(shooter, overviewAt, overviewTo);
            Shot(shooter, "1_closed_overview");
            PushAll(1e6f);
            yield return 0.4f;
            Aim(shooter, overviewAt, overviewTo);
            Shot(shooter, "2_open_overview");
            Aim(shooter, new Vector3(9f, 4.5f, 4.5f), new Vector3(11f, 2.5f, 13.5f));
            Shot(shooter, "3_arches");
            Aim(shooter, new Vector3(6f, 3.5f, 11f), new Vector3(6f, 2f, 17f));
            Shot(shooter, "4_walls_ivy");
            Aim(shooter, new Vector3(7f, 4.5f, 12f), new Vector3(7f, 1f, 5f));
            Shot(shooter, "5_stairs_barrels");
            Aim(shooter, new Vector3(16f, 4f, 10f), new Vector3(19f, 2f, 3f));
            Shot(shooter, "6_trees_autumn");
            Aim(shooter, new Vector3(16f, 4f, 11f), new Vector3(17f, 2f, 17f));
            Shot(shooter, "7_columns");
            // Та же листва зелёной палитрой — сезон одной правкой Foliage.json.
            SetLeafPalette("#3F6B22", "#5E8F2E", "#8FAE3A", true);
            yield return 0.2f;
            Aim(shooter, new Vector3(16f, 4f, 10f), new Vector3(19f, 2f, 3f));
            Shot(shooter, "8_trees_green_palette");
            Aim(shooter, new Vector3(6f, 3.5f, 11f), new Vector3(6f, 2f, 17f));
            Shot(shooter, "9_walls_ivy_green_palette");
            SetLeafPalette("#9E2A14", "#D9531A", "#E3A21A", true);
            PushAll(-1f);
            yield return 0.2f;
            Aim(shooter, new Vector3(9f, 4.5f, 4.5f), new Vector3(11f, 2.5f, 13.5f));
            Shot(shooter, "10_arches_closed");
            PushAll(1e6f);

            // Разрушаемый реквизит: свои объекты с моделью и коллайдером, ломаются ударом и кувырком.
            var breakables = Object.FindObjectsByType<BreakableProp>(FindObjectsInactive.Exclude);
            Check(breakables.Length == ExpectedBreakables, $"breakable props built: {breakables.Length}", ExpectedBreakables.ToString());
            BreakableProp Find(string id) => System.Array.Find(breakables, b => b != null && b.Id == id);
            var withModels = System.Array.FindAll(breakables, b => b.GetComponentInChildren<MeshRenderer>() != null &&
                                                                   b.transform.Find("Collider/Greybox") == null).Length;
            Check(withModels == ExpectedBreakables, $"breakable props have kit models: {withModels}", ExpectedBreakables.ToString());
            Aim(shooter, new Vector3(11f, 3.2f, 10.5f), new Vector3(14f, 1.4f, 5.5f));
            Shot(shooter, "11_breakables");
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var barrel = Find("barrel_1");
            Check(barrel != null && PropHitAny(new Vector3(14.5f, 1.55f, 7.5f), Vector3.back, 3f, "barrel_1"), "barrel blocks before break", "hit");
            barrel?.ReceiveHit(new HitInfo { Damage = 1f, Direction = Vector3.back, WeaponId = "sword", Point = barrel.HitPoint });
            yield return 0.15f;
            Shot(shooter, "12_barrel_hit");
            Check(barrel != null && barrel.IsBroken && session.BrokenCrates.Contains("barrel_1"), "barrel breaks from one sword hit, saved as broken", "broken");
            Check(!PropHitAny(new Vector3(14.5f, 1.55f, 7.5f), Vector3.back, 3f, "barrel_1"), "broken barrel no longer blocks", "no hit");
            var side = Find("barrel_side_1");
            side?.ReceiveHit(new HitInfo { Damage = 0.2f, Direction = Vector3.right, WeaponId = "shotgun" });
            Check(side != null && side.IsBroken, "weak hit from another weapon also breaks", "broken");

            // Кувырок (с вводом к −Z: без ввода был бы короткий отскок назад) от дорожки (z 10.5) к ящику crate_small_2 (z 7.5).
            var input = Object.FindAnyObjectByType<GameInput>();
            var crate = Find("crate_small_2");
            player.Teleport(new Vector3(12.5f, 1.1f, 10.5f), 180f);
            yield return 0.4f;
            session.Stamina.Current.Value = session.Stamina.Max;
            input.ClearScripted();
            var back = Quaternion.Euler(0f, -Camera.main.transform.eulerAngles.y, 0f) * Vector3.back;
            input.ScriptedMove = new Vector2(back.x, back.z).normalized;
            input.ScriptPress(GameAction.Roll);
            var started = false;
            for (int i = 0; i < 90 && !(crate != null && crate.IsBroken); i++)
            {
                started |= player.Rolling;
                if (started)
                    input.ScriptedMove = null;
                yield return 0.02f;
            }

            input.ClearScripted();

            Check(started, "player rolled", "rolling");
            Check(crate != null && crate.IsBroken && session.BrokenCrates.Contains("crate_small_2"), $"roll breaks the small crate (player z {player.transform.position.z:F2})", "broken");
            Check(Find("crate_small_1") != null && !Find("crate_small_1").IsBroken, "neighbour crate untouched", "intact");

            // Приземление сверху: сход с высоты меньше порога не ломает, падение с высоты прыжка (0.5 м над верхом) — ломает.
            var top = Find("crate_small_1");
            if (top != null)
            {
                var lid = top.HitPoint + Vector3.up * 0.5f;
                player.Teleport(lid + Vector3.up * 0.04f, 180f);
                yield return 0.4f;
                Check(!top.IsBroken && player.Grounded, $"standing on the crate does not break it: broken {top.IsBroken}, grounded {player.Grounded}", "intact, grounded");
                Aim(shooter, new Vector3(10.5f, 3.4f, 10.5f), lid);
                Shot(shooter, "14_crate_standing");
                player.Teleport(lid + Vector3.up * 0.5f, 180f);
                for (int i = 0; i < 60 && !top.IsBroken; i++)
                    yield return 0.02f;
                yield return 0.08f;
                Shot(shooter, "15_crate_landed");
                yield return 0.5f;
                Check(top.IsBroken && session.BrokenCrates.Contains("crate_small_1"), $"landing from above breaks the small crate: broken {top.IsBroken}", "broken");
                Check(player.transform.position.y < lid.y - 0.5f, $"player falls through the broken crate: y {player.transform.position.y:F2}, crate top {lid.y:F2}", "below the crate top");
            }

            Aim(shooter, new Vector3(11f, 3.2f, 10.5f), new Vector3(13f, 1.4f, 6.5f));
            Shot(shooter, "13_crate_rolled");
            yield return 2f;

            Object.Destroy(shooter.gameObject);
            Check(true, "shots saved to " + shotDir);
            yield return 0.3f;
        }
    }
}
