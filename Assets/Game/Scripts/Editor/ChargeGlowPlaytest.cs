using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using ColorsAction.Combat;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон свечения заряда (<see cref="WeaponGlow"/>, след <see cref="WeaponTrail"/>): меч и дробовик с апгрейдом
    /// заряда, кнопка удерживается — кадры крупным планом на наборе заряда, во вспышку, на спаде кривой урона
    /// (оружие «остывает») и после отпускания (след заряженного удара меча). Проверки: лезвие меча и дуло дробовика
    /// светятся оболочкой, на спаде накал ниже пика, след заряженного удара светлее цвета меча.
    /// Меню: ColorsAction → Debug → Run Charge Glow Playtest (fresh), или <see cref="RunFresh(string)"/> с меткой кадров.
    /// Звук выключен на время прогона. Итог — <c>Logs/charge_glow_playtest_result.txt</c>, кадры — Temp/ChargeGlow/&lt;метка&gt;.
    /// </summary>
    public static class ChargeGlowPlaytest
    {
        private const string MutedKey = "ColorsAction.ChargeGlow.WasMuted";
        private const string LabelKey = "ColorsAction.ChargeGlow.Label";

        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("ChargeGlowPlaytest", "charge_glow_playtest_result.txt");
        private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Charge Glow Playtest (fresh)")]
        public static void RunFreshMenu() => RunFresh("current");

        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Charge glow playtest: Play Mode is already running — stop it first");
                return;
            }

            SessionState.SetString(LabelKey, string.IsNullOrEmpty(label) ? "current" : label);
            var options = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ChargeGlowPlaytestSave"))
            };
            options.Weapons.Add(new StartWeapon { Item = "sword" });
            options.Weapons.Add(new StartWeapon { Item = "shotgun" });
            LaunchOptionsStore.NextRunOverride = options;
            LastReport = "starting";
            SessionState.SetBool(MutedKey, EditorUtility.audioMasterMute);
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
                report.Clear();
                result.Begin();
                LastReport = "running";
                shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ChargeGlow", SessionState.GetString(LabelKey, "current")));
                routine = Sequence();
                waitUntil = Time.frameCount + 10;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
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

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                Check(false, "exception: " + e.Message, "no exception");
                more = false;
            }

            if (more && routine.Current is int frames)
                waitUntil = Time.frameCount + frames;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"CHARGE GLOW PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"CHARGE GLOW PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var combat = player != null ? player.GetComponent<PlayerCombat>() : null;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(input != null && player != null && combat != null && bootstrap != null, "scene has input, player, combat, bootstrap");
            if (combat == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            yield return 30;
            foreach (var e in new List<EnemyController>(EnemyController.All))
                if (e != null)
                    e.gameObject.SetActive(false);
            session.Upgrades.Set("sword", 3);
            session.Upgrades.Set("shotgun", 3);

            var sword = Weapon("sword", input, player, combat, session, (AttackCharge)typeof(PlayerCombat).GetField("charge", Private).GetValue(combat));
            while (sword.MoveNext())
                yield return sword.Current;
            var gun = Weapon("shotgun", input, player, combat, session, (AttackCharge)typeof(PlayerCombat).GetField("gunCharge", Private).GetValue(combat));
            while (gun.MoveNext())
                yield return gun.Current;
        }

        private static IEnumerator Weapon(string id, GameInput input, PlayerController player, PlayerCombat combat, GameSession session, AttackCharge charge)
        {
            session.Stamina.Restore();
            session.Inventory.SetActive(id);
            yield return 40;
            Check(session.Inventory.Active?.Id == id, $"[{id}] in hands: {session.Inventory.Active?.Id}", id);
            var visual = HandVisual(combat, id);
            Check(visual != null, $"[{id}] weapon model in hand");
            if (visual == null)
                yield break;

            // Набор заряда → вспышка → спад (остывание) → отпускание; кадры на каждом этапе.
            input.ScriptHold(GameAction.Primary, true);
            float rising = -1f, peak = -1f, cooled = -1f;
            var stage = 0;
            for (int f = 0; f < 240 && stage < 3; f++)
            {
                yield return 1;
                if (stage == 0 && charge.Active && !charge.Full && charge.Level >= 0.6f)
                {
                    yield return 1;
                    rising = Glow(visual);
                    Shot($"{id}_1_charging", visual);
                    stage = 1;
                }
                else if (stage == 1 && charge.Full && charge.SincePeak >= Mathf.Min(0.1f, charge.Config.PerfectWindow * 0.7f))
                {
                    peak = Glow(visual);
                    Shot($"{id}_2_peak", visual);
                    stage = 2;
                }
                else if (stage == 2 && charge.Full && charge.SincePeak >= charge.Config.PerfectWindow + charge.Config.Falloff + 0.1f)
                {
                    cooled = Glow(visual);
                    Shot($"{id}_3_cooled", visual);
                    stage = 3;
                }
            }

            Check(stage == 3, $"[{id}] charge went through rising, peak and falloff (stage {stage})", "3");
            Check(peak > rising && peak > 0.5f, $"[{id}] glow at the peak {peak:F2} above the build-up {rising:F2}", "peak > build-up");
            Check(cooled >= 0f && cooled < peak - 0.25f, $"[{id}] glow cools down on the damage falloff: {cooled:F2} (peak {peak:F2})", "≤ peak − 0.25");
            var shell = Shell(visual);
            Check(shell != null, $"[{id}] glowing shell over the {(id == "sword" ? "blade" : "muzzle")}: {(shell != null ? shell.name : "none")}");
            input.ScriptHold(GameAction.Primary, false);
            yield return 40;

            // Отпускание во вспышку: след заряженного удара меча (светло-голубой).
            session.Stamina.Restore();
            input.ScriptHold(GameAction.Primary, true);
            for (int f = 0; f < 120 && !(charge.Active && charge.Full && charge.SincePeak > 0.03f); f++)
                yield return 1;
            input.ScriptHold(GameAction.Primary, false);
            if (id != "sword")
            {
                yield return 2;
                Shot($"{id}_4_released", visual);
                yield return 40;
                yield break;
            }

            var trail = visual.GetComponent<WeaponTrail>();
            Color? trailColor = null;
            for (int f = 0; f < 30; f++)
            {
                yield return 1;
                if (f >= 1 && f <= 12)
                    Shot($"{id}_4_trail_{f:00}", visual, true);
                var c = TrailColor(trail);
                if (c.HasValue && trail.Boost > 0f)
                    trailColor = c;
            }

            var weaponColor = visual.GetComponent<ItemVisual>() != null ? TrailBase(trail) : Color.clear;
            Check(trailColor.HasValue, $"[{id}] charged swing left a trail");
            if (trailColor.HasValue)
            {
                Color.RGBToHSV(trailColor.Value, out _, out var s, out var v);
                Color.RGBToHSV(weaponColor, out _, out var s0, out _);
                Check(s < s0 - 0.3f && v > 0.9f && trailColor.Value.b >= trailColor.Value.r,
                    $"[{id}] charged trail is light blue: {trailColor.Value} (sword {weaponColor}, saturation {s:F2} vs {s0:F2})", "paler than the sword colour, bluish");
            }

            yield return 40;
        }

        private static GameObject HandVisual(PlayerCombat combat, string id)
        {
            var hands = (System.Array)typeof(PlayerCombat).GetField("hands", Private).GetValue(combat);
            foreach (var hand in hands)
            {
                var item = (ColorsAction.Configs.ItemConfig)hand.GetType().GetField("Item").GetValue(hand);
                var visual = (GameObject)hand.GetType().GetField("Visual").GetValue(hand);
                if (visual != null && item != null && item.Id == id)
                    return visual;
            }

            return null;
        }

        /// <summary>Текущий уровень свечения (поле WeaponGlow.current), -1 — нет компонента.</summary>
        private static float Glow(GameObject visual)
        {
            var glow = visual.GetComponent<WeaponGlow>();
            return glow == null ? -1f : (float)typeof(WeaponGlow).GetField("current", Private).GetValue(glow);
        }

        private static Renderer Shell(GameObject visual)
        {
            foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
                if (r.name == "MuzzleHeat" || r.name == "BladeGlow")
                    return r;
            return null;
        }

        private static Color? TrailColor(WeaponTrail trail)
        {
            if (trail == null)
                return null;
            var prop = typeof(WeaponTrail).GetProperty("LastColor");
            return prop != null && trail.SampleCount > 0 ? (Color)prop.GetValue(trail) : (Color?)null;
        }

        private static Color TrailBase(WeaponTrail trail) =>
            trail == null ? Color.clear : (Color)typeof(WeaponTrail).GetField("color", Private).GetValue(trail);

        private static void Shot(string name, GameObject weapon, bool wide = false)
        {
            Directory.CreateDirectory(shotDir);
            var main = Camera.main;
            if (main == null)
                return;
            var go = new GameObject("ChargeGlowCamera");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            var player = Object.FindAnyObjectByType<PlayerController>();
            // Сбоку и чуть сверху: игрок и оружие в профиль, клинок/ствол не смотрит в камеру.
            var center = player != null ? player.transform.position + Vector3.up * 0.5f : weapon.transform.position;
            var focus = Vector3.Lerp(center, weapon.transform.position, wide ? 0.3f : 0.6f);
            var forward = player != null ? player.transform.forward : Vector3.forward;
            forward.y = 0f;
            var across = Vector3.Cross(Vector3.up, forward.normalized);
            if (Vector3.Dot(across, main.transform.forward) > 0f)
                across = -across;
            // След — сверху, чтобы дугу удара не закрывал куб.
            go.transform.position = wide
                ? center + Vector3.up * 5.5f - forward.normalized * 2.5f + across * 1.5f
                : focus + across * 3.2f + Vector3.up * 1.2f - forward.normalized * 0.6f;
            if (wide)
                focus = center + forward.normalized * 0.8f;
            go.transform.LookAt(focus);
            cam.fieldOfView = wide ? 45f : 35f;
            const int width = 1280, height = 720;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(shotDir, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(go);
        }
    }
}
