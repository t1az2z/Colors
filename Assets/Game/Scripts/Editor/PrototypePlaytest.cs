using System.Collections;
using System.Collections.Generic;
using System.Text;
using ColorsAction.Inventory;
using ColorsAction.States;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон прототипа в Play Mode через скриптовый ввод: ступени 0.25/0.5/0.75, прыжок, перекат,
    /// подбор, инвентарь, удары по манекену, блок. Работает и без фокуса окна (через <see cref="PlayModeStepper"/>).
    /// Меню: ColorsAction → Debug → Run Prototype Playtest (в Play Mode). Итог — в <c>Logs/playtest_result.txt</c>
    /// (первая строка PASS/FAIL N/M, дальше только упавшие проверки с ожидаемым и фактом) и в консоли.
    /// </summary>
    public static class PrototypePlaytest
    {
        private static IEnumerator routine;
        private static int lastFrame;
        private static int waitUntil;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("PrototypePlaytest", "playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";
        public static bool Running => routine != null;

        private const string MutedKey = "ColorsAction.PrototypePlaytest.WasMuted";

        /// <summary>
        /// Прогон с нуля на своей арене: запускает Play Mode с картой из Game.json (Levels/Test) без главного меню —
        /// разовой подменой параметров запуска (<see cref="LaunchOptionsStore.NextRunOverride"/>), файл «Параметров
        /// запуска» пользователя не трогается, — и сам начинает прогон. Если Play Mode уже идёт — ничего не делает.
        /// </summary>
        [MenuItem("ColorsAction/Debug/Run Prototype Playtest (fresh, own arena)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions { SkipMainMenu = true };
            LastReport = "starting";
            // Звук выключен на время прогона и возвращается как был (переживает перезагрузку домена).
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
                // Подписка остаётся до выхода из Play Mode: там звук возвращается как был.
                Run();
                // Сцена только загрузилась: даём объектам пройти Start.
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            }
        }

        [MenuItem("ColorsAction/Debug/Run Prototype Playtest")]
        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            routine = Sequence();
            lastFrame = -1;
            waitUntil = 0;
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
            if (!more)
            {
                routine = null;
                EditorApplication.update -= Tick;
                var input = Object.FindAnyObjectByType<GameInput>();
                input?.ClearScripted();
                result.Finish();
                var failures = result.Failures;
                LastReport = (failures == 0 ? $"PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"PLAYTEST FAILED ({failures}/{result.Total})\n")
                             + report + $"result file: {result.Path}\n";
                if (failures == 0)
                    Debug.Log(LastReport);
                else
                    Debug.LogError(LastReport);
            }
        }

        /// <param name="expected">Что ожидалось — пишется в файл итога у упавшей проверки (факт — в <paramref name="what"/> после «: »).</param>
        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var combat = player.GetComponent<PlayerCombat>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            // Главное меню не мешает прогону: сразу в игру.
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var fsm = bootstrap.Host.States;
            var cam = Camera.main.transform;
            var pc = player.Config;
            // Шаги 1–10 — в схеме А: в схеме Б взгляд шёл бы за настоящей мышью и мешал проверкам.
            var startScheme = session.ControlScheme.Value;
            report.AppendLine($"  info start scheme: {startScheme}");
            session.ControlScheme.Value = ColorsAction.Configs.CameraScheme.FreeOrbit;

            Vector2 Dir(Vector3 world)
            {
                var local = Quaternion.Euler(0, -cam.eulerAngles.y, 0) * world;
                return new Vector2(local.x, local.z).normalized;
            }

            // 1. Ступень 0.25 — проходится шагом.
            player.Teleport(new Vector3(7.5f, 0f, 18.2f), 0f);
            input.ClearScripted();
            yield return 20;
            input.ScriptedMove = Dir(Vector3.forward);
            yield return Frames(2.2f, pc.WalkSpeed);
            input.ScriptedMove = null;
            yield return 20;
            Check(Mathf.Abs(player.transform.position.y - 0.25f) < 0.03f && player.Grounded,
                $"0.25 step walkable: y={player.transform.position.y:F3}", "y = 0.25 ± 0.03, grounded");

            // 2. Ступень 1.0 без прыжка — упор.
            player.Teleport(new Vector3(12.5f, 0f, 18.2f), 0f);
            input.ClearScripted();
            yield return 20;
            input.ScriptedMove = Dir(Vector3.forward);
            yield return 45;
            // Упор в грань ступени на z = 20: центр куба останавливается на полуширину коллайдера раньше.
            var stopZ = 20f - pc.ColliderWidth * 0.5f + 0.02f;
            Check(player.transform.position.y < 0.05f && player.transform.position.z < stopZ,
                $"1.0 step blocks walking: y={player.transform.position.y:F3} z={player.transform.position.z:F2}", $"y < 0.05 and z < {stopZ:F2}");

            // 3. Ступень 1.0 с прыжком.
            input.ClearScripted();
            player.Teleport(new Vector3(12.5f, 0f, 18.6f), 0f);
            yield return 20;
            var peak = 0f;
            input.ScriptPress(GameAction.Jump);
            input.ScriptedMove = Dir(Vector3.forward);
            for (int i = 0; i < 70; i++)
            {
                peak = Mathf.Max(peak, player.transform.position.y);
                if (player.transform.position.z > 21f)
                    input.ScriptedMove = null;
                yield return 1;
            }

            Check(Mathf.Abs(player.transform.position.y - 1f) < 0.03f,
                $"1.0 step reachable with a jump: y={player.transform.position.y:F3}", "y = 1.0 ± 0.03");

            // 4. Высота прыжка на ровном месте.
            player.Teleport(new Vector3(10.5f, 0f, 5.5f), 0f);
            input.ClearScripted();
            yield return 20;
            peak = 0f;
            input.ScriptPress(GameAction.Jump);
            for (int i = 0; i < 80; i++)
            {
                peak = Mathf.Max(peak, player.transform.position.y);
                yield return 1;
            }

            Check(Mathf.Abs(peak - pc.JumpHeight) < 0.05f, $"jump apex ~{pc.JumpHeight}: {peak:F3}", $"apex = {pc.JumpHeight} ± 0.05");

            // 5. Ступень 2.0 — не запрыгнуть.
            player.Teleport(new Vector3(17.5f, 0f, 18.6f), 0f);
            input.ClearScripted();
            yield return 20;
            input.ScriptPress(GameAction.Jump);
            input.ScriptedMove = Dir(Vector3.forward);
            for (int i = 0; i < 80; i++)
            {
                if (player.transform.position.z > 21f)
                    input.ScriptedMove = null;
                yield return 1;
            }

            Check(player.transform.position.y < 0.05f, $"2.0 step not jumpable: y={player.transform.position.y:F3}", "y < 0.05");

            // 6. Отскок (первый шаг серии) с неуязвимостью, затем серия: 2-й шаг и перекат через верх.
            player.Teleport(new Vector3(8.5f, 0f, 5.5f), 90f);
            input.ClearScripted();
            yield return 20;
            var start = player.transform.position;
            var stamina = session.Stamina.Current.Value;
            input.ScriptPress(GameAction.Roll);
            var invuln = false;
            var lowest = stamina;
            for (int i = 0; i < 60; i++)
            {
                invuln |= player.Invulnerable;
                lowest = Mathf.Min(lowest, session.Stamina.Current.Value);
                yield return 1;
            }

            var dodge1 = pc.Dodge.Steps[0];
            var rolled = Vector3.Distance(start, player.transform.position);
            Check(Mathf.Abs(rolled - dodge1.Distance) < 0.2f, $"dodge step 1 distance ~{dodge1.Distance}: {rolled:F2}", $"distance = {dodge1.Distance} ± 0.2");
            Check(invuln, "dodge has i-frames", "player invulnerable during the dodge");
            Check(lowest <= stamina - dodge1.StaminaCost + 0.5f, $"dodge spends stamina: {stamina:F0} -> {lowest:F0}", $"lowest <= {stamina - dodge1.StaminaCost + 0.5f:F0}");

            // 6б. Серии перекатов нет (GDD: один шаг): повторное нажатие снова даёт тот же перекат.
            Check(pc.Dodge.Steps.Count == 1, $"dodge has a single step (no dodge combo): {pc.Dodge.Steps.Count}", "1 step");
            player.Teleport(new Vector3(8.5f, 0f, 5.5f), 90f);
            session.Stamina.Restore();
            yield return 20;
            var repeatSteps = new List<int>();
            for (int n = 0; n < 2; n++)
            {
                input.ScriptPress(GameAction.Roll);
                for (int i = 0; i < 5 && !player.Rolling; i++)
                    yield return 1;
                repeatSteps.Add(player.Rolling ? player.DodgeStepIndex : -1);
                for (int i = 0; i < 120 && player.Rolling; i++)
                    yield return 1;
                yield return Mathf.CeilToInt((dodge1.Cooldown + 0.05f) * 60f);
            }

            Check(repeatSteps.Count == 2 && repeatSteps[0] == 0 && repeatSteps[1] == 0,
                $"repeated roll is the same single step: {string.Join(",", repeatSteps)}", "0,0");
            session.Stamina.Restore();

            // 7. Подбор меча и щита на F.
            player.Teleport(new Vector3(12.5f, 0f, 12.7f), 0f);
            input.ClearScripted();
            yield return 20;
            input.ScriptPress(GameAction.Interact);
            yield return 10;
            // Новое оружие подбирается сценой (PickupSequence, ~5 с реального времени): ждём её конца.
            for (int i = 0; i < 2000 && PickupSequence.Playing; i++)
                yield return 1;
            player.Teleport(new Vector3(15.5f, 0f, 11.7f), 0f);
            input.ClearScripted();
            yield return 20;
            input.ScriptPress(GameAction.Interact);
            yield return 30;
            for (int i = 0; i < 2000 && PickupSequence.Playing; i++)
                yield return 1;
            var inv = session.Inventory;
            Check(inv.Active?.Id == "sword" && !inv.HasWeapon("shield"),
                $"picked up: sword in hands, shield comes with it: active={inv.Active?.Id} wheel={inv.Weapons.Count}", "active=sword, no separate shield on the wheel");

            // 8. Инвентарь (I / Select): только предметы и превью персонажа, оружие здесь не меняется.
            input.ScriptPress(GameAction.Inventory);
            yield return 5;
            Check(fsm.Current is InventoryState, "I opens inventory", "state InventoryState");
            Check(!session.PlayerControl.Value, "player control is off while inventory is open", "PlayerControl = false");
            var screen = ((InventoryState)fsm.Current).Screen;
            Check(screen.WeaponCaption.Value.Contains(inv.Active.Config.Name), $"preview caption shows the weapon: {screen.WeaponCaption.Value}", $"caption contains \"{inv.Active.Config.Name}\"");
            var view = Object.FindAnyObjectByType<InventoryView>();
            Check(view != null && view.Preview != null, "character preview is built", "InventoryView.Preview != null");
            var yaw0 = view != null && view.Preview != null ? view.Preview.Yaw : 0f;
            input.ScriptedAim = new Vector2(1f, 0f);
            yield return 10;
            input.ScriptedAim = null;
            Check(view != null && view.Preview != null && Mathf.Abs(Mathf.DeltaAngle(yaw0, view.Preview.Yaw)) > 1f, "right stick turns the preview", "preview yaw changes by > 1°");
            input.ScriptPress(GameAction.Inventory);
            yield return 5;
            Check(fsm.Current is PlayState && session.PlayerControl.Value, "I closes inventory", "state PlayState, PlayerControl = true");

            // 9. Удары по манекену: серия, урон, наклон, вспышка.
            var dummy = Object.FindAnyObjectByType<TrainingDummy>();
            var dp = dummy.transform.position;
            player.Teleport(new Vector3(dp.x, dp.y, dp.z - 1.25f), 0f);
            yield return 60;
            var sawHold = false;
            var clip = 0f;
            var damageBeforeChop = 0f;
            for (int i = 0; i < 3; i++)
            {
                if (i == 2)
                    damageBeforeChop = dummy.TotalDamage;
                input.ScriptPress(GameAction.Primary);
                for (int f = 0; f < 14; f++)
                {
                    sawHold |= combat.InHold;
                    clip = Mathf.Max(clip, combat.BladePenetration(Hand.Right));
                    yield return 1;
                }
            }

            for (int f = 0; f < 90; f++)
            {
                sawHold |= combat.InHold;
                clip = Mathf.Max(clip, combat.BladePenetration(Hand.Right));
                yield return 1;
            }

            Check(dummy.TotalDamage > damageBeforeChop + 0.5f, $"third swing (chop) deals damage: {dummy.TotalDamage - damageBeforeChop:F0}", "damage > 0.5");
            Check(clip < 0.02f, $"sword never passes through the cube during the combo and recovery: max depth {clip:F3}", "max depth < 0.02");

            // Ожидаемый урон серии — по цветовому кругу: цвет меча против цвета манекена (прокачка и заряд только добавляют).
            var rules = bootstrap.Resolver.Resolve<ColorsAction.Combat.DamageRules>();
            var swordConfig = inv.Active.Config;
            var expectedCombo = 0f;
            for (int i = 0; i < Mathf.Min(3, swordConfig.Combo.Count); i++)
                expectedCombo += rules.Calculate(swordConfig, swordConfig.Combo[i], dummy.ColorId).Damage;
            Check(dummy.TotalDamage >= expectedCombo * 0.95f - 0.5f,
                $"full 3-hit sword combo lands (chained through the hold window): total damage {dummy.TotalDamage:F0}, expected >= {expectedCombo:F0} ({swordConfig.Color} vs {dummy.ColorId})", $"total damage >= {expectedCombo * 0.95f - 0.5f:F0}");
            Check(sawHold, "each swing holds its final pose (combo window)", "hold pose seen");
            Check(Time.timeScale == 1f, $"hit stop restores time scale: Time.timeScale={Time.timeScale}", "Time.timeScale = 1");

            // 9б. Во время удара перекат запрещён (окно RollLockFrom..RollLockTo, по умолчанию весь удар).
            yield return 60;
            input.ScriptPress(GameAction.Primary);
            yield return 4;
            input.ScriptPress(GameAction.Roll);
            var rolledDuringAttack = false;
            for (int f = 0; f < 90; f++)
            {
                rolledDuringAttack |= player.Rolling && combat.IsBusy;
                yield return 1;
            }

            Check(!rolledDuringAttack, "no roll during an attack (roll lock window)", "no roll started while attacking");
            yield return 30;

            // 9в. 4-й удар меча (рубящий, апгрейд 1) бьёт о землю: урон по площади и волна, один раз за удар.
            var slamStepIndex = swordConfig.Combo.FindIndex(st => st.Slam != null);
            if (slamStepIndex >= 0)
            {
                var upgradeLevel = session.Upgrades.Level("sword");
                session.Upgrades.Set("sword", Mathf.Max(upgradeLevel, swordConfig.Combo[slamStepIndex].Upgrade));
                player.Teleport(new Vector3(dp.x, dp.y, dp.z - 1.25f), 0f);
                yield return 60;
                var slams = combat.SlamCount;
                var slamsBeforeLast = -1;
                for (int i = 0; i <= slamStepIndex; i++)
                {
                    if (i == slamStepIndex)
                        slamsBeforeLast = combat.SlamCount;
                    input.ScriptPress(GameAction.Primary);
                    // Следующее нажатие — в окне комбо этого удара: время берётся из Items.json (замах + удар +
                    // половина удержания), чтобы тест не ломался от правки таймингов.
                    var st = swordConfig.Combo[i];
                    var waitFrames = Mathf.CeilToInt((st.Windup + st.Strike + st.Hold * 0.5f) * 60f) + 2;
                    for (int f = 0; f < waitFrames; f++)
                        yield return 1;
                }

                var last = swordConfig.Combo[slamStepIndex];
                var settleFrames = Mathf.CeilToInt((last.Windup + last.Strike + last.Hold + last.Recovery) * 60f) + 60;
                for (int f = 0; f < settleFrames; f++)
                    yield return 1;
                Check(slamsBeforeLast == slams, $"no ground slam on the swings before step {slamStepIndex + 1}: {slamsBeforeLast - slams}", "0");
                Check(combat.SlamCount == slams + 1, $"step {slamStepIndex + 1} of the sword combo slams the ground once: {combat.SlamCount - slams}", "1 slam");
                Check(Time.timeScale == 1f, $"slam hit stop restores time scale: Time.timeScale={Time.timeScale}", "Time.timeScale = 1");
                session.Upgrades.Set("sword", upgradeLevel);
                yield return 30;
            }

            // 10. Блок щитом (левая рука, ПКМ).
            yield return 60;
            stamina = session.Stamina.Current.Value;
            input.ScriptHold(GameAction.Secondary, true);
            yield return 15;
            Check(combat.Blocking, "shield blocks while RMB is held", "Blocking = true");
            input.ScriptHold(GameAction.Secondary, false);
            yield return 5;
            Check(!combat.Blocking, "block released", "Blocking = false");

            // 10б. Фиксация на цели (СКМ / R3): лицом к цели, камера за спину, перекат вбок — через бок.
            var lockOn = player.LockOn;
            player.Teleport(new Vector3(dp.x, dp.y, dp.z - 3f), 90f);
            input.ClearScripted();
            yield return 10;
            input.ScriptPress(GameAction.LockOn);
            yield return 60;
            Vector3 ToDummy()
            {
                var v = dummy.transform.position - player.transform.position;
                v.y = 0f;
                return v.normalized;
            }

            Check(lockOn != null && lockOn.Target == dummy, $"lock-on picks the dummy: {(lockOn != null && lockOn.Target != null ? lockOn.Target.name : "none")}", $"target = {dummy.name}");
            var lockError = Vector3.Angle(player.Forward, ToDummy());
            Check(lockError < 10f, $"locked player faces the target: error {lockError:F1}", "error < 10°");
            var camLockError = Mathf.Abs(Mathf.DeltaAngle(cam.eulerAngles.y, Mathf.Atan2(ToDummy().x, ToDummy().z) * Mathf.Rad2Deg));
            Check(camLockError < 15f, $"free camera turns behind the player towards the target: error {camLockError:F1}", "error < 15°");

            var toTarget = ToDummy();
            var side = Vector3.Cross(Vector3.up, toTarget);
            var rollStart = player.transform.position;
            var facingBefore = player.Forward;
            input.ScriptedMove = Dir(side);
            input.ScriptPress(GameAction.Roll);
            var facingDrift = 0f;
            var sideways = false;
            var rollEnd = rollStart;
            var sawRoll = false;
            for (int i = 0; i < 60; i++)
            {
                yield return 1;
                if (player.Rolling)
                {
                    // Направление переката задаётся в момент нажатия; дальше стик отпускаем,
                    // чтобы шаги после переката (камера доворачивается — стрейф идёт по дуге) не смешивались с ним.
                    input.ScriptedMove = null;
                    sawRoll = true;
                    facingDrift = Mathf.Max(facingDrift, Vector3.Angle(facingBefore, player.Forward));
                    sideways |= player.RollLocalDirection.x > 0.9f;
                    rollEnd = player.transform.position;
                }
                else if (sawRoll)
                {
                    break;
                }
            }

            input.ScriptedMove = null;
            var rollMove = rollEnd - rollStart;
            rollMove.y = 0f;
            Check(sideways && facingDrift < 5f,
                $"locked side roll goes over the cube's side, facing kept: local dir x>0.9 {sideways}, facing drift {facingDrift:F1}", "local dir x > 0.9, facing drift < 5°");
            Check(rollMove.magnitude > 1f && Mathf.Abs(Vector3.Dot(rollMove, toTarget)) < rollMove.magnitude * 0.3f,
                $"locked side roll moves sideways relative to the target: {rollMove.magnitude:F2} m, towards target {Vector3.Dot(rollMove, toTarget):F2}", "> 1 m, towards target < 30% of the move");
            yield return 30;
            lockError = Vector3.Angle(player.Forward, ToDummy());
            Check(lockError < 10f, $"after the roll the player turns back to the target: error {lockError:F1}", "error < 10°");
            input.ScriptPress(GameAction.LockOn);
            yield return 3;
            // Диагональный ввод — перекат всё равно через грань (вперёд/назад/вбок), не через ребро.
            input.ScriptPress(GameAction.LockOn);
            yield return 40;
            var diagonal = (ToDummy() + Vector3.Cross(Vector3.up, ToDummy())).normalized;
            input.ScriptedMove = Dir(-diagonal);
            input.ScriptPress(GameAction.Roll);
            var axisRoll = true;
            var sawDiagonalRoll = false;
            for (int i = 0; i < 40; i++)
            {
                yield return 1;
                if (!player.Rolling)
                    continue;
                input.ScriptedMove = null;
                sawDiagonalRoll = true;
                var l = player.RollLocalDirection;
                axisRoll &= Mathf.Abs(Mathf.Abs(l.x) + Mathf.Abs(l.z) - 1f) < 0.01f && (Mathf.Abs(l.x) < 0.01f || Mathf.Abs(l.z) < 0.01f);
            }

            input.ScriptedMove = null;
            Check(sawDiagonalRoll && axisRoll, "locked diagonal input rolls over a face, never over an edge", "diagonal roll seen and it went along an axis");
            yield return 30;
            input.ScriptPress(GameAction.LockOn);
            yield return 3;
            Check(!lockOn.Active, "second press releases the lock", "lock-on inactive");

            // 11. Вторая схема: 4 угла камеры на Q/E (LB/RB), правый стик задаёт взгляд.
            session.ControlScheme.Value = ColorsAction.Configs.CameraScheme.FixedAngles;
            player.Teleport(new Vector3(10.5f, 0f, 5.5f), 0f);
            input.ClearScripted();
            yield return 30;
            var fixedYaw = Mathf.DeltaAngle(45f, cam.eulerAngles.y);
            Check(Mathf.Abs(Mathf.Repeat(fixedYaw + 45f, 90f) - 45f) < 1f, $"scheme B snaps camera to an iso angle: {cam.eulerAngles.y:F1}", "yaw = 45° + k·90° (± 1°)");
            var yawBefore = cam.eulerAngles.y;
            input.ScriptPress(GameAction.CameraRight);
            yield return 8;
            var midTurn = Mathf.Abs(Mathf.DeltaAngle(yawBefore, cam.eulerAngles.y));
            yield return 10;
            var turned = Mathf.Abs(Mathf.DeltaAngle(yawBefore, cam.eulerAngles.y));
            Check(midTurn > 20f && midTurn < 80f && Mathf.Abs(turned - 90f) < 1f,
                $"Q/E (LB/RB) turns the camera 90 in ~0.25 s: half-way {midTurn:F0}, after 0.3 s {turned:F1}", "half-way 20..80°, after 0.3 s 90 ± 1°");
            // Идём "вперёд" по экрану, а смотрим вправо по стику.
            input.ScriptedMove = new Vector2(0f, 1f);
            input.ScriptedAim = new Vector2(1f, 0f);
            yield return 30;
            var expected = Quaternion.Euler(0, cam.eulerAngles.y, 0) * Vector3.right;
            var aimError = Vector3.Angle(player.Forward, expected);
            Check(aimError < 10f, $"right stick sets facing independent of movement: error {aimError:F1}", "error < 10°");
            input.ClearScripted();

            // 13. Слоп из ступенек по 0.25: подъём без рывков (высота меняется плавно каждый кадр).
            session.ControlScheme.Value = ColorsAction.Configs.CameraScheme.FreeOrbit;
            player.Teleport(new Vector3(27.5f, 0f, 1.6f), 0f);
            input.ClearScripted();
            yield return 20;
            input.ScriptedMove = Dir(Vector3.forward);
            var maxJump = 0f;
            var lastY = player.transform.position.y;
            var climbFrames = Frames(12f, pc.WalkSpeed);
            for (int i = 0; i < climbFrames; i++)
            {
                yield return 1;
                var y = player.transform.position.y;
                maxJump = Mathf.Max(maxJump, Mathf.Abs(y - lastY));
                lastY = y;
            }

            input.ClearScripted();
            Check(lastY > 2.5f && maxJump < 0.06f,
                $"0.25 staircase is a smooth slope: reached y={lastY:F2}, max height change per frame {maxJump:F3}", "y > 2.5, max change per frame < 0.06");

            // 14. Враги: агро с "!", замах, удар по игроку, айфреймы; атакует только один из трёх.
            var director = bootstrap.Resolver.Resolve<ColorsAction.Combat.CombatDirector>();
            // Только враги исходной площадки 64×64: тир с дробовиком (z >= 64) далеко и в проверку не входит.
            var enemies = new System.Collections.Generic.List<EnemyController>();
            foreach (var e in EnemyController.All)
                if (e != null && e.transform.position.z < 63f)
                    enemies.Add(e);
            Check(enemies.Count == 3, $"three enemies on the main area: {enemies.Count}", "3");
            if (enemies.Count > 0)
            {
                session.ControlScheme.Value = ColorsAction.Configs.CameraScheme.FreeOrbit;
                var first = enemies[0];
                var ep = first.transform.position;
                player.Teleport(new Vector3(ep.x, ep.y, ep.z - 3.2f), 0f);
                input.ClearScripted();
                var hpBefore = session.Vitals.Health.Current.Value;
                var sawAlert = false;
                var sawWindup = false;
                var maxStriking = 0;
                var windupFrames = 0;
                var hitFrame = -1;
                var minChaseDistance = float.MaxValue;
                var invulnerableAfterHit = false;
                for (int f = 0; f < 60 * 7; f++)
                {
                    sawAlert |= first.Brain.State == ColorsAction.Combat.EnemyState.Alerted;
                    if (first.Brain.State == ColorsAction.Combat.EnemyState.Chase)
                    {
                        var d = first.transform.position - player.transform.position;
                        d.y = 0f;
                        minChaseDistance = Mathf.Min(minChaseDistance, d.magnitude);
                    }

                    foreach (var e in enemies)
                        if (e != null && e.Brain.State == ColorsAction.Combat.EnemyState.Windup)
                            windupFrames++;
                    sawWindup |= windupFrames > 0;
                    var striking = 0;
                    foreach (var e in enemies)
                        if (e != null && e.Brain.State == ColorsAction.Combat.EnemyState.Strike)
                            striking++;
                    maxStriking = Mathf.Max(maxStriking, striking);
                    // Первый удар засчитан — дальше держим игрока живым: три врага с уроном из Enemies.json и короткой
                    // неуязвимостью убили бы его, мир бы возродился, и следующие шаги остались бы без врагов.
                    if (hitFrame >= 0)
                        session.Vitals.Health.Restore();
                    if (hitFrame < 0 && session.Vitals.Health.Current.Value < hpBefore)
                    {
                        hitFrame = f;
                        // Длительность — из Player.json (health.hitInvulnerability), её подбирают вручную.
                        invulnerableAfterHit = session.Vitals.InvulnerableTime > pc.Health.HitInvulnerability * 0.5f;
                    }
                    yield return 1;
                }

                Check(sawAlert, "enemy notices the player and shows the alert", "alert seen");
                if (minChaseDistance < float.MaxValue)
                    Check(minChaseDistance >= first.Brain.Config.ApproachDistance - 0.35f,
                        $"chasing enemy stops at a short distance, not point-blank: min {minChaseDistance:F2} (approach {first.Brain.Config.ApproachDistance:F2})", $"min >= {first.Brain.Config.ApproachDistance - 0.35f:F2}");
                Check(sawWindup && windupFrames >= 60, $"attack has a long readable wind-up: {windupFrames / 60f:F1} s of wind-up seen", "wind-up seen, >= 1.0 s");
                Check(maxStriking <= 1, $"two enemies never strike at the same time: {maxStriking}", "<= 1");
                Check(hitFrame >= 0, $"enemy hits the player: hp {hpBefore:F0} -> {session.Vitals.Health.Current.Value:F0}", "player hp drops");
                if (hitFrame >= 0)
                    Check(invulnerableAfterHit, $"player gets ~{pc.Health.HitInvulnerability} s of i-frames after a hit (Player.json)", "player invulnerable after the hit");

                // 15. Бьём врага мечом до смерти: цифры урона, осколки летят к игроку как опыт.
                // Игрок не должен умереть: иначе враги возрождаются, цель исчезает и проверка проходила бы ложно.
                // Свой цвет режет урон меча (цветовой круг), поэтому ударов нужно больше.
                var xpBefore = session.Experience.Value;
                var target = first;
                var playerDamage = player.GetComponent<PlayerDamageReceiver>();
                var playerDied = false;
                for (int i = 0; i < 150 && target != null && !target.Dead && !playerDied; i++)
                {
                    session.Vitals.Health.Restore();
                    playerDied |= playerDamage != null && playerDamage.Dead;
                    var to = target.transform.position - player.transform.position;
                    to.y = 0;
                    player.Teleport(target.transform.position - to.normalized * 1.3f, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
                    input.ScriptPress(GameAction.Primary);
                    yield return 20;
                }

                Check(!playerDied && (target == null || target.Dead),
                    $"enemy dies from sword hits ({inv.Active?.Config.Color} sword vs {first.ColorId} enemy){(playerDied ? ": player died first" : "")}", "enemy dead, player alive");
                // Ждём осколки; другие враги в это время бьют — игрок не должен погибнуть (иначе мир возрождается).
                for (var w = Alive(session, 150); w.MoveNext();)
                    yield return w.Current;
                Check(session.Experience.Value > xpBefore, $"shards fly to the player as experience: {xpBefore} -> {session.Experience.Value}", $"experience > {xpBefore}");

                // 16. Парирование: блок щитом в окно парирования — вспышка, оружие отскакивает, враг стоит ~1 с.
                EnemyController foe = null;
                foreach (var e in enemies)
                    if (e != null && !e.Dead)
                    {
                        foe = e;
                        break;
                    }

                if (foe != null)
                {
                    var fp = foe.transform.position;
                    // Встаём перед врагом со стороны, где игрок уже стоит: за врагом может быть яма или вода
                    // (враги догоняют игрока к краю арены, и прыжок «за спину» ронял его вниз — мир возрождался).
                    var toFoe = fp - player.transform.position;
                    toFoe.y = 0f;
                    toFoe = toFoe.sqrMagnitude > 0.01f ? toFoe.normalized : new Vector3(0f, 0f, 1f);
                    player.Teleport(fp - toFoe * 1.6f, Mathf.Atan2(toFoe.x, toFoe.z) * Mathf.Rad2Deg);
                    input.ClearScripted();
                    var parriesBefore = combat.ParryCount;
                    var parried = false;
                    var flashSeen = false;
                    var staminaFull = false;
                    var deathInfo = "";
                    var lastPos = player.transform.position;
                    for (int f = 0; f < 60 * 8 && !parried; f++)
                    {
                        if (deathInfo.Length == 0 && playerDamage != null && playerDamage.Dead)
                            deathInfo = $", player died at frame {f} near {lastPos} (now {player.transform.position}, hp {session.Vitals.Health.Current.Value:F0})";
                        lastPos = player.transform.position;
                        session.Vitals.Health.Restore();
                        // Бьёт тот, у кого право атаки; блок ставим лицом к нему ровно в окно парирования.
                        EnemyController striker = null;
                        foreach (var e in EnemyController.All)
                            if (e != null && !e.Dead && e.Brain.InParryWindow)
                                striker = e;
                        if (striker != null)
                        {
                            foe = striker;
                            var face = foe.transform.position - player.transform.position;
                            face.y = 0f;
                            player.Teleport(player.transform.position, Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg);
                            session.Stamina.Restore();
                            input.ScriptHold(GameAction.Secondary, true);
                            yield return 2;
                            parried = foe.Brain.State == ColorsAction.Combat.EnemyState.Parried;
                            staminaFull = session.Stamina.Current.Value >= session.Stamina.Max - 0.5f;
                            // Вспышка — в момент столкновения: враг ещё доводит удар до середины (ParryContactTime).
                            for (int w = 0; w < 20 && !flashSeen; w++)
                            {
                                flashSeen = ParticleFx.AnyPlaying(ParticleFx.HitFlash);
                                if (!flashSeen)
                                    yield return 1;
                            }

                            break;
                        }

                        yield return 1;
                    }

                    input.ScriptHold(GameAction.Secondary, false);
                    Check(parried && combat.ParryCount > parriesBefore, $"block in the parry window parries the attack: {(foe != null ? foe.Brain.State + " at " + foe.transform.position : "foe destroyed")}, player at {player.transform.position}, alive enemies {AliveEnemies()}{deathInfo}", "enemy state Parried, ParryCount grows");
                    Check(flashSeen, "parry shows a flash", "flash seen");
                    if (parried)
                    {
                        Check(staminaFull, $"a successful parry costs no stamina: {session.Stamina.Current.Value:F1}/{session.Stamina.Max:F0}", "stamina stays full");
                        Check(foe.Brain.ParryStunned && foe.Brain.Poise.Broken,
                            $"regular enemy: one parry fills the poise bar and stuns: {foe.Brain.Poise.Current:F0}/{foe.Brain.Poise.Max:F0}", "bar full, stunned");
                        for (var w = Alive(session, 35); w.MoveNext();)
                            yield return w.Current;
                        Check(foe.Brain.State == ColorsAction.Combat.EnemyState.Parried, $"parried enemy stands with the weapon lowered: {foe.Brain.State}", "Parried");
                        for (var w = Alive(session, Mathf.CeilToInt(foe.Brain.Config.ParriedDuration * 60f)); w.MoveNext();)
                            yield return w.Current;
                        Check(foe.Brain.State != ColorsAction.Combat.EnemyState.Parried, $"after the stun the enemy fights again: {foe.Brain.State}", "state != Parried");
                    }
                }
            }

            // Шаги проверки мечника — в том же ритме кадров (Tick понимает только int).
            var elite = EliteSwordsman(input, player, combat, session);
            while (elite.MoveNext())
                yield return elite.Current;
            session.ControlScheme.Value = startScheme;
        }

        /// <summary>
        /// Ждать <paramref name="frames"/> кадров, восстанавливая здоровье игрока каждый кадр: урон врагов (Enemies.json)
        /// и короткая неуязвимость (Player.json) подбираются вручную, а гибель игрока возрождает мир и ломает проверки.
        /// </summary>
        private static string AliveEnemies()
        {
            var list = new List<string>();
            foreach (var e in EnemyController.All)
                if (e != null && !e.Dead)
                    list.Add($"{e.name} {e.Brain.State} {e.transform.position}");
            return string.Join("; ", list);
        }

        private static IEnumerator Alive(GameSession session, int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                session.Vitals.Health.Restore();
                yield return 1;
            }

            session.Vitals.Health.Restore();
        }

        /// <summary>
        /// 17. Элитный мечник (тир, z ≥ 64): оранжевый куб 1.3; удар сверху бьёт по области и не блокируется (знак «!»
        /// над головой в замахе), серия из двух ударов накрест блокируется;
        /// парирование без полной шкалы только поглощает удар (серия продолжается), третье парирование ошеломляет.
        /// </summary>
        private static IEnumerator EliteSwordsman(GameInput input, PlayerController player, PlayerCombat combat, GameSession session)
        {
            EnemyController elite = null;
            foreach (var e in EnemyController.All)
                if (e != null && !e.Dead && e.Brain.Config.Elite)
                    elite = e;
            var damage = player.GetComponent<PlayerDamageReceiver>();
            Check(damage == null || !damage.Dead, "player is alive before the elite fight", "not dead");
            Check(elite != null, "elite swordsman is on the test map", "elite_sword spawned");
            if (elite == null)
                yield break;
            var brain = elite.Brain;
            Check(elite.ColorId == "orange" && Mathf.Approximately(brain.Config.Size, 1.3f) && brain.Poise.Max > 0f,
                $"elite: color {elite.ColorId}, size {brain.Config.Size}, poise {brain.Poise.Max}", "orange, 1.3, has a poise bar");

            var ep = elite.transform.position;
            player.Teleport(new Vector3(ep.x, ep.y, ep.z - 3f), 0f);
            input.ClearScripted();
            var vitals = session.Vitals;

            // а) Смотрим, как он атакует (здоровье игрока восстанавливаем, чтобы он не погиб).
            var hitsBy = new HashSet<ColorsAction.Configs.EnemyAttackMotion>();
            var slamFx = false;
            var secondCrossStrike = false;
            for (int f = 0; f < 60 * 16 && !(hitsBy.Contains(ColorsAction.Configs.EnemyAttackMotion.Slam) && secondCrossStrike); f++)
            {
                if (vitals.Health.Current.Value < vitals.Health.Max - 0.01f)
                {
                    if (brain.RootAttack != null)
                        hitsBy.Add(brain.RootAttack.Motion);
                    vitals.Health.Restore();
                }

                slamFx |= brain.State == ColorsAction.Combat.EnemyState.Hold && brain.Attack != null && brain.Attack.IsArea &&
                          ParticleFx.AnyPlaying(ParticleFx.EliteSlam);
                secondCrossStrike |= brain.ComboIndex == 1 && brain.State == ColorsAction.Combat.EnemyState.Strike;
                yield return 1;
            }

            Check(hitsBy.Contains(ColorsAction.Configs.EnemyAttackMotion.Slam), $"overhead slam hits the player: hits by {string.Join(", ", hitsBy)}", "hit by Slam");
            Check(slamFx, "slam shows the ground wave", "EliteSlam playing at the slam");
            Check(secondCrossStrike, "cross combo: the second strike follows the first", "ComboIndex 1 strike seen");

            // в) Неблокируемый удар сверху: знак «!» над головой во время замаха, заранее поднятый блок его не держит,
            // а удары накрест блок держит (выносливость тратится, урона нет).
            var markSeen = false;
            var markOnBlockable = false;
            var slamThroughBlock = false;
            var crossBlocked = false;
            var crossLeaked = false;
            var slamSpent = 0f;
            var slamNormalCost = 0f;
            var shot = false;
            input.ScriptHold(GameAction.Secondary, true);
            for (int f = 0; f < 60 * 20 && !(slamThroughBlock && crossBlocked && markSeen); f++)
            {
                var face = elite.transform.position - player.transform.position;
                face.y = 0f;
                if (face.sqrMagnitude > 0.01f)
                    player.Teleport(player.transform.position, Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg);
                yield return 1;
                var visible = elite.UnblockableMarkVisible;
                if (brain.UnblockableWindup && brain.StateTime > 0.1f)
                {
                    markSeen |= visible;
                    if (visible && !shot && brain.StateTime > 0.3f)
                    {
                        shot = true;
                        ScreenCapture.CaptureScreenshot("Temp/unblockable_mark.png");
                    }
                }

                markOnBlockable |= visible && brain.Attack != null && !brain.Attack.Unblockable && brain.StateTime > 0.2f;
                var slam = brain.RootAttack != null && brain.RootAttack.Unblockable;
                if (vitals.Health.Current.Value < vitals.Health.Max - 0.01f)
                {
                    if (slam && combat.Blocking)
                    {
                        slamThroughBlock = true;
                        slamSpent = session.Stamina.Max - session.Stamina.Current.Value;
                        slamNormalCost = ColorsAction.Combat.BlockRules.Resolve(brain.RootAttack.Damage, combat.BlockAbsorb,
                            session.Stamina.Max, 6f, combat.BlockCostMultiplier).StaminaCost;
                    }
                    else if (!slam)
                        crossLeaked = true;
                    vitals.Health.Restore();
                }
                else if (!slam && combat.Blocking && session.Stamina.Current.Value < session.Stamina.Max - 0.5f &&
                         brain.State != ColorsAction.Combat.EnemyState.Windup)
                {
                    crossBlocked = true;
                }

                session.Stamina.Restore();
            }

            input.ScriptHold(GameAction.Secondary, false);
            yield return 3;
            Check(markSeen, "unblockable slam: \"!\" shows above the elite during the windup", "UnblockableMarkVisible in windup");
            Check(!markOnBlockable, "no \"!\" for blockable cross strikes", "hidden for blockable attacks");
            Check(slamThroughBlock, "unblockable slam goes through a held shield block", "health dropped while blocking the slam");
            Check(slamSpent > slamNormalCost, $"blocking the unblockable slam costs more stamina than a normal block: {slamSpent:F0} vs {slamNormalCost:F0}",
                "spent > normal block cost");
            Check(crossBlocked && !crossLeaked, $"cross strikes are still blocked: blocked {crossBlocked}, leaked {crossLeaked}", "blocked, no damage");

            // б) Парирования: первые два только поглощают удар, третье заполняет шкалу (300) и ошеломляет.
            var absorbed = 0;
            var absorbedNoStun = true;
            var staminaKept = true;
            var comboContinued = false;
            var comboChecked = false;
            var stunned = false;
            for (int f = 0; f < 60 * 30 && !stunned; f++)
            {
                vitals.Health.Restore();
                if (!brain.InParryWindow)
                {
                    yield return 1;
                    continue;
                }

                var face = elite.transform.position - player.transform.position;
                face.y = 0f;
                player.Teleport(player.transform.position, Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg);
                session.Stamina.Restore();
                var wasCombo = brain.RootAttack != null && brain.RootAttack.Steps > 1 && brain.ComboIndex == 0;
                input.ScriptHold(GameAction.Secondary, true);
                yield return 2;
                if (brain.State == ColorsAction.Combat.EnemyState.Parried)
                {
                    staminaKept &= session.Stamina.Current.Value >= session.Stamina.Max - 0.5f;
                    if (brain.ParryStunned)
                        stunned = true;
                    else
                    {
                        absorbed++;
                        absorbedNoStun &= !brain.Status.IsStunned;
                        if (wasCombo && !comboChecked)
                        {
                            comboChecked = true;
                            for (int w = 0; w < 60 && !comboContinued; w++)
                            {
                                comboContinued = brain.ComboIndex == 1 && brain.State == ColorsAction.Combat.EnemyState.Windup;
                                yield return 1;
                            }
                        }
                    }
                }

                input.ScriptHold(GameAction.Secondary, false);
                yield return 3;
            }

            input.ScriptHold(GameAction.Secondary, false);
            Check(absorbed == 2 && absorbedNoStun, $"elite: the first two parries only absorb the blow: absorbed {absorbed}", "2 absorbed, no stun");
            Check(stunned && brain.Poise.Broken, $"elite: the third parry fills the bar and stuns: {brain.Poise.Current:F0}/{brain.Poise.Max:F0}", "stunned on the 3rd parry");
            Check(staminaKept, "parries against the elite cost no stamina", "stamina stays full");
            if (comboChecked)
                Check(comboContinued, "an absorbed first cross strike is followed by the second", "ComboIndex 1 windup after the parry");
            else
                report.AppendLine("  info no first cross strike was parried this run (random attack choice)");
        }

        private static int Frames(float meters, float speed) => Mathf.CeilToInt(meters / Mathf.Max(0.1f, speed) * 60f);

        private static Item FindItem(PlayerInventory inv, string id)
        {
            foreach (var slot in inv.AllSlots())
            {
                var item = inv.Get(slot);
                if (item != null && item.Id == id)
                    return item;
            }

            return null;
        }
    }
}
