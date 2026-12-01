using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон комбо щитом (2-я ступень меча): своя сессия без меню, меч с прокачкой 2, манекен уровня Levels/Test.
    /// Проверки: удержание ПКМ — блок без удара; короткие нажатия — серия щита слева направо → наотмашь → апперкот
    /// с подлётом на высоту прыжка, урон по манекену; в воздухе после апперкота ПКМ — удар щитом о землю, ЛКМ —
    /// удар мечом в прыжке; без 2-й ступени короткое нажатие удара не даёт.
    /// Меню: ColorsAction → Debug → Run Shield Combo Playtest (fresh). Итог — <c>Logs/shield_combo_playtest_result.txt</c>,
    /// кадры — Temp/ShieldCombo_&lt;время&gt; (кадр игровой камеры и крупно сбоку, _side).
    /// </summary>
    public static class ShieldComboPlaytest
    {
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("ShieldComboPlaytest", "shield_combo_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Shield Combo Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Shield combo playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "sword", Upgrade = 2 } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ShieldComboPlaytestSave"))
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
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Shield combo playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "ShieldCombo_" + System.DateTime.Now.ToString("HHmmss")));
            routine = Sequence();
            waitUntil = 0;
            lastFrame = -1;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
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
            LastReport = (failures == 0 ? $"SHIELD COMBO PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"SHIELD COMBO PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static PlayerController shotPlayer;

        /// <summary>Кадр игровой камеры и крупно сбоку справа от игрока (_side).</summary>
        private static void Shot(string name)
        {
            Render(name, Camera.main);
            if (shotPlayer == null || Camera.main == null)
                return;
            var go = new GameObject("ShieldComboSideCamera");
            var side = go.AddComponent<Camera>();
            side.CopyFrom(Camera.main);
            var forward = shotPlayer.Forward;
            var right = Vector3.Cross(Vector3.up, forward).normalized;
            var focus = shotPlayer.transform.position + Vector3.up * 0.7f + forward * 0.3f;
            // Сбоку со стороны щита (слева) и чуть спереди: видно и щит, и меч.
            go.transform.position = focus - right * 3.4f + forward * 1.4f + Vector3.up * 0.9f;
            go.transform.LookAt(focus);
            side.fieldOfView = 40f;
            Render(name + "_side", side);
            Object.DestroyImmediate(go);
        }

        private static void Render(string name, Camera camera)
        {
            Directory.CreateDirectory(shotDir);
            if (camera == null)
                return;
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

        /// <summary>Время текущего удара, секунды от начала (закрытое поле боя).</summary>
        private static float AttackTime(PlayerCombat combat) =>
            (float)(typeof(PlayerCombat).GetField("attackTime", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.GetValue(combat) ?? 0f);

        /// <summary>
        /// Взгляд на манекен правым стиком (скриптовый прицел): в схеме с мышью взгляд ведёт курсор, а не поворот
        /// при телепорте.
        /// </summary>
        private static void AimAt(GameInput input, PlayerController player, Vector3 target)
        {
            var to = target - player.transform.position;
            to.y = 0f;
            var cam = Camera.main != null ? Camera.main.transform.eulerAngles.y : 0f;
            var local = Quaternion.Euler(0f, -cam, 0f) * to.normalized;
            input.ScriptedAim = new Vector2(local.x, local.z);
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
            shotPlayer = player;
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            yield return 30;
            if (session.Inventory.Active?.Id != "sword")
                session.Inventory.SetActive("sword");
            session.Upgrades.Set("sword", 2);
            yield return 5;
            var items = bootstrap.Resolver.Resolve<ItemDatabase>();
            var shield = items.Get("shield");
            Check(combat.HeldId(Hand.Left) == "shield" && shield.Combo.Count == 3 && shield.Plunge != null,
                $"sword in hands with the shield in the left hand, shield combo of 3 + air smash: left={combat.HeldId(Hand.Left)}", "shield, 3 steps, plunge");

            var dummy = Object.FindAnyObjectByType<TrainingDummy>();
            Check(dummy != null, "training dummy on the level", "TrainingDummy");
            if (dummy == null)
                yield break;
            var dp = dummy.transform.position;
            var stand = new Vector3(dp.x, dp.y, dp.z - 2f);
            player.Teleport(stand, 0f);
            AimAt(input, player, dp);
            yield return 40;
            Shot("0_idle");

            // 1. Удержание ПКМ — блок, удар не начинается.
            var taps = combat.ShieldTapCount;
            input.ScriptHold(GameAction.Secondary, true);
            yield return 25;
            Check(combat.Blocking && !combat.IsBusy, $"holding RMB blocks without a shield hit: blocking={combat.Blocking}, busy={combat.IsBusy}", "Blocking, not busy");
            Shot("1_block");
            input.ScriptHold(GameAction.Secondary, false);
            yield return 4;
            Check(combat.ShieldTapCount == taps && !combat.IsBusy, $"releasing a held block does not hit: taps {combat.ShieldTapCount - taps}", "0 taps");

            // 2. Серия щита короткими нажатиями: каждое следующее — в окне комбо (по таймингам из Items.json).
            yield return 30;
            session.Stamina.Restore();
            var damage0 = dummy.TotalDamage;
            var motions = new List<string>();
            var y0 = player.transform.position.y;
            var peak = y0;
            var swordAside = true;
            for (int i = 0; i < 3; i++)
            {
                var st = shield.Combo[i];
                input.ScriptTap(GameAction.Secondary);
                yield return 2;
                var seen = combat.CurrentMotion;
                for (int f = 0; f < 4 && seen == null; f++)
                {
                    yield return 1;
                    seen = combat.CurrentMotion;
                }

                motions.Add(seen?.ToString() ?? "none");
                // Кадры по ходу удара, а не по счёту кадров: конец замаха и фиксация финальной позы.
                for (int f = 0; f < 30 && combat.CurrentComboIndex == i && AttackTime(combat) < st.Windup * 0.85f; f++)
                    yield return 1;
                Shot($"2_{i + 1}_windup");
                for (int f = 0; f < 30 && combat.CurrentComboIndex == i && !combat.InHold; f++)
                    yield return 1;
                Shot($"2_{i + 1}_impact");
                swordAside &= combat.BladePenetration(Hand.Right) < 0.05f;
                if (i < 2)
                    yield return 2;
            }

            Check(string.Join(",", motions) == "SlashLeft,SlashRight,Uppercut",
                $"short presses run the shield combo: {string.Join(", ", motions)}", "SlashLeft, SlashRight, Uppercut");
            Check(combat.ShieldTapCount >= taps + 3, $"each short press counted as a shield hit: {combat.ShieldTapCount - taps}", ">= 3");

            // Апперкот: подлёт на высоту прыжка. Нажатие щита на подъёме в окне удара в прыжке (не ниже minHeight)
            // запоминается, удар щитом о землю начнётся на вершине; в верхней точке (куб пошёл вниз) — кадр апекса.
            var apexShot = false;
            var smashPressed = false;
            var plunges = combat.PlungeCount;
            var damageBeforeSmash = dummy.TotalDamage;
            for (int f = 0; f < 60; f++)
            {
                var y = player.transform.position.y;
                if (!smashPressed && y > y0 + shield.Plunge.MinHeight + 0.02f && player.VerticalVelocity > 0f)
                {
                    smashPressed = true;
                    input.ScriptTap(GameAction.Secondary);
                }

                if (y > y0 + 0.3f && y < peak - 0.01f)
                {
                    apexShot = true;
                    Shot("3_apex");
                    break;
                }

                peak = Mathf.Max(peak, y);
                yield return 1;
            }

            Check(apexShot, $"the uppercut reaches its apex in the air (hold={combat.InHold})", "apex seen");

            var jump = bootstrap.Resolver.Resolve<GameCore.Config.ConfigService>().Load<PlayerConfig>(ConfigKeys.Player).JumpHeight;
            Check(peak - y0 > jump * 0.7f, $"uppercut lifts the player: {peak - y0:F2} m (jump height {jump:F2})", $"> {jump * 0.7f:F2}");
            Check(dummy.TotalDamage > damage0 + 0.5f, $"shield combo damages the dummy: {dummy.TotalDamage - damage0:F1}", "> 0.5");
            Check(swordAside, "the sword stays out of the cube while the shield swings", "blade depth < 0.05");

            Check(smashPressed, "RMB pressed while rising in the jump-attack window", $"height > {shield.Plunge.MinHeight:F2}");
            // Удар в прыжке ждёт вершины: начинается, когда скорость вверх упала до apexSpeed.
            for (int f = 0; f < 40 && !combat.Plunging; f++)
                yield return 1;
            Check(player.VerticalVelocity <= shield.Plunge.ApexSpeed + 0.5f,
                $"the shield smash starts after the apex: vertical speed {player.VerticalVelocity:F2}", $"<= {shield.Plunge.ApexSpeed:F2}");
            Check(combat.Plunging && combat.ShieldAttacking && combat.CurrentMotion == AttackMotion.DownSmash,
                $"RMB in the air after the uppercut: shield smash down (plunging={combat.Plunging}, shield={combat.ShieldAttacking}, motion={combat.CurrentMotion})",
                "Plunging with the shield, DownSmash");
            // Падение: щит уже опущен под перед куба (замах в воздухе прошёл), до земли ещё есть.
            for (int f = 0; f < 10 && combat.Plunging && AttackTime(combat) < shield.Plunge.Hang * 0.95f; f++)
                yield return 1;
            for (int f = 0, n = Mathf.CeilToInt(shield.Plunge.RollTime * 60f) + 2; f < n && combat.Plunging && !player.Grounded; f++)
                yield return 1;
            var pivot = player.transform.Find("Body/RollPivot");
            var roll = pivot != null ? Vector3.Angle(pivot.up, Vector3.up) : 0f;
            Check(roll > shield.Plunge.BodyRoll * 0.6f, $"the cube tilts onto its shield side in the air: {roll:F0} deg", $"> {shield.Plunge.BodyRoll * 0.6f:F0}");
            var shieldVisual = combat.transform.Find("Body/RollPivot/Mesh/HandL");
            var flat = shieldVisual != null ? Vector3.Angle(shieldVisual.forward, Vector3.down) : 180f;
            Check(flat < 25f, $"the shield lies flat under the cube, face down: {flat:F0} deg off", "< 25");
            Shot("4_descend");
            var landed = false;
            for (int f = 0; f < 120 && !landed; f++)
            {
                landed = combat.PlungeCount > plunges;
                yield return 1;
            }

            Check(landed, "the shield smash lands", "PlungeCount + 1");
            yield return 2;
            Shot("5_smash");
            Check(dummy.TotalDamage > damageBeforeSmash + 0.5f, $"the smash hits the dummy around: {dummy.TotalDamage - damageBeforeSmash:F1}", "> 0.5");
            for (int f = 0; f < 120 && combat.IsBusy; f++)
                yield return 1;
            Check(!combat.IsBusy && player.Grounded, "control is back after the smash", "not busy, grounded");
            yield return 30;
            Shot("6_after");

            // 3. Та же серия, в воздухе — ЛКМ: удар мечом в прыжке.
            player.Teleport(stand, 0f);
            AimAt(input, player, dp);
            session.Stamina.Restore();
            yield return 30;
            for (int i = 0; i < 3; i++)
            {
                var st = shield.Combo[i];
                input.ScriptTap(GameAction.Secondary);
                yield return 2;
                var frames = Mathf.RoundToInt((st.Windup + st.Strike + st.Hold * 0.3f) * 60f) + 2;
                yield return frames;
            }

            var lastY = player.transform.position.y;
            for (int f = 0; f < 60; f++)
            {
                yield return 1;
                var y = player.transform.position.y;
                if (!player.Grounded && y < lastY - 0.005f)
                    break;
                lastY = y;
            }

            plunges = combat.PlungeCount;
            input.ScriptPress(GameAction.Primary);
            yield return 3;
            Check(combat.Plunging && !combat.ShieldAttacking && combat.CurrentMotion == AttackMotion.Chop,
                $"LMB in the air after the uppercut: sword jump attack (plunging={combat.Plunging}, shield={combat.ShieldAttacking}, motion={combat.CurrentMotion})",
                "Plunging with the sword, Chop");
            Shot("7_sword_plunge");
            landed = false;
            for (int f = 0; f < 120 && !landed; f++)
            {
                landed = combat.PlungeCount > plunges;
                yield return 1;
            }

            Check(landed, "the sword jump attack lands", "PlungeCount + 1");
            for (int f = 0; f < 120 && combat.IsBusy; f++)
                yield return 1;
            yield return 30;

            // 3б. Обычный прыжок: любое нажатие щита (даже удержание) — сразу удар щитом о землю, блока в воздухе нет.
            session.Stamina.Restore();
            input.ScriptPress(GameAction.Jump);
            var jumpY = player.transform.position.y;
            // Окно удара в прыжке — с minHeight: жмём на подъёме сразу над ним.
            var windowY = jumpY + shield.Plunge.MinHeight + 0.05f;
            for (int f = 0; f < 60 && !(!player.Grounded && (player.transform.position.y > windowY || player.VerticalVelocity <= shield.Plunge.ApexSpeed)); f++)
                yield return 1;
            plunges = combat.PlungeCount;
            var rising = player.VerticalVelocity > shield.Plunge.ApexSpeed + 0.5f;
            input.ScriptHold(GameAction.Secondary, true);
            // Удар начинается не на подъёме, а когда скорость вверх упала до apexSpeed.
            var startSpeed = float.NaN;
            var blockedInAir = false;
            for (int f = 0; f < 60 && !combat.Plunging; f++)
            {
                yield return 1;
                blockedInAir |= combat.Blocking;
                if (combat.Plunging)
                    startSpeed = player.VerticalVelocity;
            }

            Check(!blockedInAir && !(startSpeed > shield.Plunge.ApexSpeed + 0.5f),
                $"pressed in the window while rising (rising={rising}): the smash starts after the apex at vertical speed {startSpeed:F2}, no air block", $"<= {shield.Plunge.ApexSpeed:F2}");
            Check(combat.Plunging && combat.ShieldAttacking && !combat.Blocking,
                $"holding RMB in a plain jump smashes with the shield, no air block (plunging={combat.Plunging}, shield={combat.ShieldAttacking}, blocking={combat.Blocking})",
                "Plunging with the shield, not blocking");
            Shot("8_jump_smash");
            landed = false;
            for (int f = 0; f < 120 && !landed; f++)
            {
                landed = combat.PlungeCount > plunges;
                yield return 1;
            }

            input.ScriptHold(GameAction.Secondary, false);
            Check(landed, "the jump smash lands", "PlungeCount + 1");
            for (int f = 0; f < 120 && combat.IsBusy; f++)
                yield return 1;
            yield return 30;

            // 3в. Поздние нажатия (на возврате после фиксации) тоже ведут серию к апперкоту, а не начинают её заново.
            // Вплотную к манекену: апперкот попадает в первом кадре удара (фриз-кадры) и всё равно подбрасывает.
            var lateDamage = dummy.TotalDamage;
            player.Teleport(new Vector3(dp.x, dp.y, dp.z - 1.5f), 0f);
            AimAt(input, player, dp);
            session.Stamina.Restore();
            yield return 30;
            var lateMotions = new List<string>();
            var lateY0 = player.transform.position.y;
            var latePeak = lateY0;
            for (int i = 0; i < 3; i++)
            {
                var st = shield.Combo[i];
                input.ScriptTap(GameAction.Secondary);
                yield return 2;
                // Нажатие на возврате запоминается: следующий удар начнётся, когда кончится текущий.
                for (int f = 0; f < 40 && combat.CurrentComboIndex != i; f++)
                    yield return 1;
                lateMotions.Add(combat.CurrentComboIndex == i ? combat.CurrentMotion?.ToString() ?? "none" : $"index {combat.CurrentComboIndex}");
                if (i == 2)
                    break;
                // Ждём конца фиксации: нажатие — на возврате (или сразу после удара).
                var holdEnd = st.Windup + st.Strike + st.Hold;
                for (int f = 0; f < 60 && combat.CurrentComboIndex == i && AttackTime(combat) < holdEnd + 0.02f; f++)
                    yield return 1;
            }

            for (int f = 0; f < 50; f++)
            {
                latePeak = Mathf.Max(latePeak, player.transform.position.y);
                yield return 1;
            }

            Check(string.Join(",", lateMotions) == "SlashLeft,SlashRight,Uppercut",
                $"late presses (after the hold) still continue the shield combo: {string.Join(", ", lateMotions)}", "SlashLeft, SlashRight, Uppercut");
            Check(latePeak - lateY0 > jump * 0.7f, $"the late-chained uppercut lifts the player even when it hits the dummy point-blank: {latePeak - lateY0:F2} m, dummy damage {dummy.TotalDamage - lateDamage:F1}", $"> {jump * 0.7f:F2}");
            for (int f = 0; f < 120 && (combat.IsBusy || !player.Grounded); f++)
                yield return 1;
            yield return 30;

            // 3г. Серия по живому врагу вплотную: апперкот, попавший во врага, всё равно подбрасывает.
            EnemyController foe = null;
            var bestFoe = float.MaxValue;
            foreach (var e in EnemyController.All)
            {
                if (e == null || e.Dead || e.Brain.Config.Elite)
                    continue;
                var d = Vector3.Distance(e.transform.position, player.transform.position);
                if (d < bestFoe)
                {
                    bestFoe = d;
                    foe = e;
                }
            }

            Check(foe != null, "found a regular enemy for the point-blank uppercut", "enemy");
            if (foe != null)
            {
                var foeHitsBefore = foe.Brain.Health.Current.Value;
                var foeLift = float.MaxValue;
                var lifts = new List<string>();
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    if (foe == null || foe.Dead)
                        break;
                    var fp = foe.transform.position;
                    var toFoe = fp - player.transform.position;
                    toFoe.y = 0f;
                    toFoe = toFoe.sqrMagnitude > 0.01f ? toFoe.normalized : Vector3.forward;
                    player.Teleport(fp - toFoe * 1.3f, Mathf.Atan2(toFoe.x, toFoe.z) * Mathf.Rad2Deg);
                    AimAt(input, player, fp);
                    session.Vitals.Health.Restore();
                    session.Stamina.Restore();
                    yield return 3;
                    var y0f = player.transform.position.y;
                    var peakF = y0f;
                    for (int i = 0; i < 3; i++)
                    {
                        if (foe != null)
                            AimAt(input, player, foe.transform.position);
                        input.ScriptTap(GameAction.Secondary);
                        yield return 2;
                        for (int f = 0; f < 40 && combat.CurrentComboIndex != i; f++)
                            yield return 1;
                        if (i == 2)
                            break;
                        for (int f = 0; f < 40 && combat.CurrentComboIndex == i && !combat.InHold; f++)
                            yield return 1;
                        yield return 2;
                    }

                    for (int f = 0; f < 50; f++)
                    {
                        peakF = Mathf.Max(peakF, player.transform.position.y);
                        yield return 1;
                    }

                    foeLift = Mathf.Min(foeLift, peakF - y0f);
                    lifts.Add($"{peakF - y0f:F2}");
                    for (int f = 0; f < 120 && (combat.IsBusy || !player.Grounded); f++)
                        yield return 1;
                    yield return 10;
                }

                var foeDamaged = foe == null || foe.Dead || foe.Brain.Health.Current.Value < foeHitsBefore;
                Check(foeDamaged && foeLift > jump * 0.7f, $"uppercut into an enemy point-blank still lifts the player every time: {string.Join(" / ", lifts)} m, enemy hit {foeDamaged}", $"> {jump * 0.7f:F2}, enemy hit");
            }

            yield return 30;

            // 4. Без 2-й ступени короткое нажатие — только короткий блок.
            session.Upgrades.Set("sword", 1);
            session.Stamina.Restore();
            yield return 5;
            taps = combat.ShieldTapCount;
            input.ScriptTap(GameAction.Secondary);
            yield return 2;
            yield return 6;
            Check(!combat.IsBusy && combat.ShieldTapCount == taps, $"below tier 2 a short press does not hit: busy={combat.IsBusy}", "no attack");
            Check(Time.timeScale == 1f, $"hit stop restores time scale: {Time.timeScale}", "1");
            session.Upgrades.Set("sword", 2);
            yield return 5;
        }
    }
}
