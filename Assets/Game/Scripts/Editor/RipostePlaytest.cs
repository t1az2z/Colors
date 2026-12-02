using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColorsAction.Combat;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон бэкстаба после парирования (<see cref="PlayerCombat"/> — PlayerCombat.Riposte.cs): своя арена без меню,
    /// меч в руках; игрок парирует удар обычного врага (шкала заполняется одним парированием), жмёт атаку — бэкстаб:
    /// подтяжка, укол, враг на мече, толчок щитом, отброс. Проверки: урон × множитель, враг на мече не раскалывается,
    /// пока его не отбросят, остальные враги не атакуют, игрок неуязвим, камера подъезжает и возвращается. Удар сбоку —
    /// обычный удар. Вариант Front — рипост спереди: та же сцена лицом к лицу, урон × frontDamageMultiplier.
    /// Меню: ColorsAction → Debug → Run Riposte Playtest (fresh) / Elite / Front. Итог — <c>Logs/riposte_playtest_result.txt</c>,
    /// кадры — Temp/Riposte_&lt;время&gt;.
    /// </summary>
    public static class RipostePlaytest
    {
        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilReal;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("RipostePlaytest", "riposte_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";
        public static string ShotDir => shotDir;

        private const string EliteKey = "ColorsAction.RipostePlaytest.Elite";
        private const string FrontKey = "ColorsAction.RipostePlaytest.Front";
        private const string MutedKey = "ColorsAction.RipostePlaytest.WasMuted";

        [MenuItem("ColorsAction/Debug/Run Riposte Playtest (fresh)")]
        public static void RunFresh() => Launch(false);

        /// <summary>То же на элитном враге: шкала больше, парировать приходится несколько раз.</summary>
        [MenuItem("ColorsAction/Debug/Run Riposte Playtest Elite (fresh)")]
        public static void RunEliteFresh() => Launch(true);

        /// <summary>Рипост спереди по ошеломлённому обычному врагу.</summary>
        [MenuItem("ColorsAction/Debug/Run Riposte Playtest Front (fresh)")]
        public static void RunFrontFresh() => Launch(false, true);

        private static void Launch(bool elite, bool front = false)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Riposte playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "sword" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "RipostePlaytestSave"))
            };
            LastReport = "starting";
            SessionState.SetBool(EliteKey, elite);
            SessionState.SetBool(FrontKey, front);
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
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                Run();
                waitUntil = Time.frameCount + 10;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                EditorUtility.audioMasterMute = SessionState.GetBool(MutedKey, false);
            }
        }

        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Riposte playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "Riposte_" + System.DateTime.Now.ToString("HHmmss")));
            routine = Sequence();
            waitUntil = 0;
            waitUntilReal = 0f;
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

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil || Time.realtimeSinceStartup < waitUntilReal)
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
            if (more && routine.Current is float seconds)
                waitUntilReal = Time.realtimeSinceStartup + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"RIPOSTE PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"RIPOSTE PLAYTEST FAILED ({failures}/{result.Total})\n")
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

        /// <summary>Точка, на которую смотрит боковая камера (между игроком и врагом), и направление удара.</summary>
        private static Vector3? sideFocus;
        private static Vector3 sideForward;

        /// <summary>Кадр игровой камеры и, если задан <see cref="sideFocus"/>, ещё кадр сбоку крупно (_side).</summary>
        private static void Shot(string name)
        {
            Render(name, Camera.main);
            if (sideFocus == null || Camera.main == null)
                return;
            var go = new GameObject("RiposteSideCamera");
            var side = go.AddComponent<Camera>();
            side.CopyFrom(Camera.main);
            // Сторона, где между камерой и сценой меньше других врагов (они заслоняют кадр).
            var across = Vector3.Cross(Vector3.up, sideForward).normalized;
            var score = 0f;
            foreach (var e in EnemyController.All)
            {
                if (e == null || e.Riposted)
                    continue;
                var off = e.transform.position - sideFocus.Value;
                off.y = 0f;
                if (off.magnitude < 5f)
                    score += Vector3.Dot(off.normalized, across);
            }

            if (score > 0f)
                across = -across;
            go.transform.position = sideFocus.Value + across * 4.2f + Vector3.up * 1.6f - sideForward * 0.6f;
            go.transform.LookAt(sideFocus.Value + Vector3.up * 0.2f);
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
            var director = bootstrap.Resolver.Resolve<CombatDirector>();
            yield return 0.5f;
            if (session.Inventory.Active?.Id != "sword")
                session.Inventory.SetActive("sword");
            yield return 5;
            var sword = session.Inventory.Active?.Config;
            Check(sword?.Riposte != null, $"sword with a riposte in hands: {session.Inventory.Active?.Id}", "active sword, riposte config");
            if (sword?.Riposte == null)
                yield break;
            var config = sword.Riposte;

            // Обычный враг: одно парирование заполняет шкалу; элитному — несколько.
            var elite = SessionState.GetBool(EliteKey, false);
            var fromFront = SessionState.GetBool(FrontKey, false);
            report.AppendLine((elite ? "  (elite enemy" : "  (regular enemy") + (fromFront ? ", front riposte)" : ", backstab)"));
            EnemyController foe = null;
            var best = float.MaxValue;
            foreach (var e in EnemyController.All)
            {
                if (e == null || e.Dead || e.Brain.Config.Elite != elite)
                    continue;
                var d = Vector3.Distance(e.transform.position, player.transform.position);
                if (d < best)
                {
                    best = d;
                    foe = e;
                }
            }

            Check(foe != null, elite ? "found an elite enemy" : "found a regular enemy", "enemy on the arena");
            if (foe == null)
                yield break;

            // Парируем удар, когда он в окне.
            var parried = false;
            var parries = 0;
            for (int attempt = 0; attempt < (elite ? 20 : 6) && !parried; attempt++)
            {
                if (foe == null || foe.Dead)
                    break;
                var fp = foe.transform.position;
                var toFoe = fp - player.transform.position;
                toFoe.y = 0f;
                toFoe = toFoe.sqrMagnitude > 0.01f ? toFoe.normalized : Vector3.forward;
                player.Teleport(fp - toFoe * 1.6f, Mathf.Atan2(toFoe.x, toFoe.z) * Mathf.Rad2Deg);
                for (int f = 0; f < 60 * 6 && !parried; f++)
                {
                    session.Vitals.Health.Restore();
                    session.Stamina.Restore();
                    if (foe != null && !foe.Dead && foe.Brain.InParryWindow)
                    {
                        var face = foe.transform.position - player.transform.position;
                        face.y = 0f;
                        player.Teleport(player.transform.position, Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg);
                        input.ScriptHold(GameAction.Secondary, true);
                        yield return 2;
                        if (foe.Brain.State == EnemyState.Parried)
                            parries++;
                        parried = foe.Brain.State == EnemyState.Parried && foe.Brain.ParryStunned;
                        break;
                    }

                    yield return 1;
                }

                input.ScriptHold(GameAction.Secondary, false);
                yield return 2;
            }

            Check(parried, $"parried the enemy ({parries} parries) and stunned it: {(foe != null ? foe.Brain.State.ToString() : "gone")}, poise {(foe != null ? foe.Brain.Poise.Current.ToString("F0") : "-")}", "Parried, ParryStunned");
            if (!parried)
                yield break;
            yield return 12;
            Shot("0_parried");

            sideFocus = null;
            var cam = Camera.main.transform;
            var camDistance = Vector3.Distance(cam.position, player.transform.position);
            // Сбоку (вне секторов спины и лица) атака — обычный удар, не бэкстаб и не рипост.
            var aside = Vector3.Cross(Vector3.up, foe.Facing).normalized;
            player.Teleport(foe.transform.position + aside * 1.5f, Mathf.Atan2(-aside.x, -aside.z) * Mathf.Rad2Deg);
            yield return 2;
            input.ScriptPress(GameAction.Primary);
            yield return 2;
            Check(!combat.Riposting && !foe.Brain.Riposted, $"attack from the side is a normal hit, not a riposte: riposting={combat.Riposting}", "no riposte from the side");
            // Обычный удар может начаться на кадр позже нажатия: ждём его начала, конца и пару спокойных кадров.
            for (int f = 0; f < 10 && !combat.IsBusy; f++)
                yield return 1;
            var calmFrames = 0;
            for (int f = 0; f < 240 && calmFrames < 6; f++)
            {
                calmFrames = combat.IsBusy ? 0 : calmFrames + 1;
                yield return 1;
            }
            Check(foe != null && foe.CanBeRiposted(false), $"the enemy is still stunned after the side hit: {(foe != null ? foe.Brain.State.ToString() : "gone")}", "Parried");
            if (foe == null || !foe.CanBeRiposted(false))
                yield break;

            // За спину врага (по оси спины) — бэкстаб; перед лицом (по оси взгляда) — рипост спереди.
            var facing = foe.Facing;
            var side = fromFront ? RiposteSide.Front : RiposteSide.Back;
            var stand = fromFront ? foe.transform.position + facing * 1.5f : foe.transform.position - facing * 1.5f;
            player.Teleport(stand, Mathf.Atan2((foe.transform.position - stand).x, (foe.transform.position - stand).z) * Mathf.Rad2Deg);
            yield return 2;
            var hpBefore = foe.Brain.Health.Current.Value;
            var expected = RiposteTimeline.Damage(bootstrap.Resolver.Resolve<DamageRules>(), sword, config, foe.ColorId, side).Damage;
            var frontBefore = combat.FrontRiposteCount;
            var playerHp = session.Vitals.Health.Current.Value;
            var toTarget = foe.transform.position - player.transform.position;
            toTarget.y = 0f;
            // Взгляд в схеме FixedAngles ведёт мышь: разворачиваем к врагу прямо перед нажатием, как игрок, целящийся в него.
            player.Teleport(player.transform.position, Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg);
            string F(string n) => typeof(PlayerCombat).GetField(n, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(combat)?.ToString();
            var attackInfo = $"attackTime {F("attackTime")}, combo {F("comboIndex")}, queued {F("queued")}/{F("queuedRestart")}, timeScale {Time.timeScale}";
            var before = $"{attackInfo}, dist {toTarget.magnitude:F2}, angle {Vector3.Angle(player.Forward, toTarget):F0}, canRiposte {foe.CanBeRiposted(false)}, " +
                         $"grounded {player.Grounded}, control {player.HasControl}, busy {combat.IsBusy}, blocking {combat.Blocking}";
            sideForward = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : player.Forward;
            sideFocus = player.transform.position + toTarget * 0.5f + Vector3.up * 0.5f;
            input.ScriptPress(GameAction.Primary);
            yield return 2;
            Check(combat.Riposting && combat.RiposteTarget == foe && foe.Brain.Riposted && combat.LastRiposteSide == side,
                $"attack from {(fromFront ? "the front of" : "behind")} a parried enemy starts the {side} riposte: riposting={combat.Riposting}, side {combat.LastRiposteSide}, enemy {foe.Brain.State}, busy after {combat.IsBusy} ({before})", $"Riposting, enemy Riposted, side {side}");
            Check(combat.FrontRiposteCount == frontBefore + (fromFront ? 1 : 0), $"front riposte counter: {frontBefore} → {combat.FrontRiposteCount}", fromFront ? "+1" : "unchanged");
            Check(director.Suspended, "enemy attacks are suspended during the riposte", "CombatDirector.Suspended");
            if (!combat.Riposting)
                yield break;

            var start = Time.time;
            var attacksSeen = 0;
            var shots = new HashSet<string>();
            var stabSeen = false;
            var heldWhileDead = false;
            var aliveAtShove = false;
            var cameraCloser = false;
            var gap = 0f;
            var backTurned = false;
            var coilPosition = player.transform.position;
            var shoveStep = 0f;
            var blockInfo = "";
            while (combat.Riposting)
            {
                foreach (var e in EnemyController.All)
                    if (e != null && e != foe && (e.Brain.State == EnemyState.Windup || e.Brain.State == EnemyState.Strike))
                        attacksSeen++;
                var phase = combat.RipostePhase;
                var progress = (Time.time - start);
                if (phase == RipostePhase.Windup && progress > config.Align + config.Windup * 0.7f && shots.Add("1"))
                    Shot("1_windup");
                if (phase == RipostePhase.Impale && !stabSeen)
                {
                    stabSeen = true;
                    Shot("2_stab");
                }

                if (phase == RipostePhase.Impale && progress > config.Align + config.Windup + config.Thrust + config.Impale * 0.45f && shots.Add("3"))
                {
                    Shot("3_impaled");
                    var to = foe.transform.position - player.transform.position;
                    to.y = 0f;
                    gap = to.magnitude;
                    // Что стоит между игроком и целью (если не дотянулся): коллайдеры по пути, как их видит мотор игрока.
                    var motorMask = ~((1 << player.gameObject.layer) | (1 << 2));
                    var names = new System.Collections.Generic.List<string>();
                    foreach (var h in Physics.BoxCastAll(player.transform.position + Vector3.up * 0.5f, new Vector3(0.385f, 0.485f, 0.385f),
                                 to.normalized, Quaternion.identity, to.magnitude, motorMask, QueryTriggerInteraction.Ignore))
                        names.Add($"{h.collider.transform.parent?.name ?? h.collider.name}@{h.distance:F2}");
                    blockInfo = "on the way: " + string.Join(", ", names);
                    var back = foe.transform.Find("Body");
                    var bodyForward = back != null ? back.forward : foe.transform.forward;
                    bodyForward.y = 0f;
                    // Бэкстаб — враг спиной к игроку (взгляд от игрока), рипост — лицом (взгляд на игрока).
                    backTurned = Vector3.Dot(bodyForward.normalized, to.normalized) * (fromFront ? -1f : 1f) > 0.9f;
                    heldWhileDead = foe != null && foe.Brain.Health.IsDead && foe.Brain.DeathPending && foe.Brain.Riposted;
                    cameraCloser = Vector3.Distance(cam.position, player.transform.position) < camDistance * 0.92f;
                }

                if (phase == RipostePhase.Impale && progress > config.Align + config.Windup + config.Thrust + config.Impale * 0.95f && shots.Add("3b"))
                {
                    Shot("3b_coil");
                    coilPosition = player.transform.position;
                }

                if (phase == RipostePhase.Recovery && shots.Add("4"))
                {
                    aliveAtShove = foe != null;
                    Shot("4_contact");
                    yield return 4;
                    Shot("4b_shove");
                    continue;
                }

                if (phase == RipostePhase.Recovery && progress > config.Duration - config.Recovery * 0.4f && shots.Add("5"))
                {
                    Shot("5_thrown");
                    shoveStep = Vector3.Dot(player.transform.position - coilPosition, sideForward);
                }
                yield return 1;
            }

            var dealt = combat.LastRiposteDamage;
            var multiplier = fromFront ? config.FrontDamageMultiplier : config.DamageMultiplier;
            Check(dealt >= expected * 0.99f, $"riposte damage {dealt:F0} = base step × {multiplier} (expected ≥ {expected:F0}), enemy hp was {hpBefore:F0}", $">= {expected:F0}");
            Check(attacksSeen == 0, $"no other enemy winds up or strikes during the riposte: {attacksSeen} frames", "0");
            Check(Mathf.Approximately(session.Vitals.Health.Current.Value, playerHp), $"player took no damage: {playerHp:F0} → {session.Vitals.Health.Current.Value:F0}", "unchanged");
            Check(gap < config.StandOff + 0.35f, $"player stood close for the stab: {gap:F2} m ({blockInfo})", $"< {config.StandOff + 0.35f:F2}");
            Check(shoveStep >= config.ShoveLunge * 0.7f, $"the shield shove throws the whole body forward: {shoveStep:F2} m", $">= {config.ShoveLunge * 0.7f:F2}");
            Check(backTurned, fromFront ? "the enemy faces the player while on the sword" : "the enemy stands with its back to the player while on the sword",
                fromFront ? "enemy forward points at the player" : "enemy forward points away from the player");
            Check(cameraCloser, "camera moved in during the riposte", "closer than normal");
            if (hpBefore <= expected)
            {
                Check(heldWhileDead, "killed enemy stays on the sword (death pending), not shattered", "DeathPending while impaled");
                Check(aliveAtShove, "killed enemy is still there when the shield shoves it", "not destroyed before the shove");
                var destroyed = false;
                for (int f = 0; f < 120 && !destroyed; f++)
                {
                    destroyed = foe == null;
                    if (!destroyed)
                        yield return 1;
                }

                Check(destroyed, "after landing the killed enemy shatters", "destroyed after the throw");
            }

            yield return 0.6f;
            Shot("6_after");
            sideFocus = null;
            Check(!director.Suspended, "enemy attacks resume after the riposte", "Suspended == false");
            Check(player.HasControl && !combat.IsBusy, "control is back", "HasControl, not busy");
            yield return 5;
        }
    }
}
