using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ColorsAction.Configs;
using ColorsAction.Combat;
using ColorsAction.Inventory;
using ColorsAction.Status;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Кинжалы в бою на стартовой карте (манекен и враги). Звук выключен на время прогона.
    /// <para>1. Кинжал в каждой руке.</para>
    /// <para>2. Серия ЛКМ у манекена: укол правым (Stab), укол левым (OffStab), удар с подскока сверху (DownStab): в
    /// уколе вперёд уходит своя рука; в ударе сверху куб подпрыгивает, оба кинжала подняты над головой и почти отвесно
    /// остриём вниз падают перед кубом; клинки не входят в куб. Манекен получил урон.</para>
    /// <para>2б. Окна серии поздние и широкие: нажатие на возврате и через 0.15 с после удара продолжает серию.
    /// Покой — кинжалы по бокам, клинки вперёд с наклоном ~20° вверх; при ходьбе качаются вперёд-назад по очереди.</para>
    /// <para>3. Удержание ПКМ — блок кинжалами (скрещены перед кубом), удар не начинается; удар спереди в блок снимает
    /// 80% урона, без блока — 100%.</para>
    /// <para>4. Блок, поставленный в окно атаки врага, парирует её, и кинжалы сами делают рипост (без нажатия).</para>
    /// <para>5. Яд (апгрейд 1): каждое попадание — стак на враге, на 6-м яд взрывается зелёным облаком (урон носителю).
    /// Апгрейд 2: яд тикает. Апгрейд 3: после серии и паузы — 4-й удар обоими кинжалами (DoubleStab, вспышка «X»):
    /// клинки входят с двух сторон и не расходятся, враг оглушён на 2 с, +3 стака (свой и ещё 2).</para>
    /// Кадры фаз — Temp/DaggerShots/&lt;метка&gt;. Меню: ColorsAction → Debug → Run Dagger Playtest (fresh); из CLI —
    /// <c>RunFresh("метка")</c>. Итог — Logs/dagger_playtest_result.txt.
    /// </summary>
    public static class DaggerPlaytest
    {
        private static IEnumerator routine;
        private static float waitUntil;
        private static int lastFrame;
        private static string shotDir;
        private static bool muted, wasMuted;
        private static readonly PlaytestResultFile result = new PlaytestResultFile("DaggerPlaytest", "dagger_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Dagger Playtest (fresh)")]
        public static void RunFreshMenu() => RunFresh(System.DateTime.Now.ToString("HHmmss"));

        public static void RunFresh(string label)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Dagger playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "daggers" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DaggerPlaytestSave"))
            };
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "DaggerShots", label));
            LastReport = "starting";
            muted = true;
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
                if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                    PlayModeStepper.Enable();
                result.Begin();
                LastReport = "running";
                routine = Sequence();
                waitUntil = Time.realtimeSinceStartup + 0.5f;
                lastFrame = -1;
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                LaunchOptionsStore.NextRunOverride = null;
                if (muted)
                    EditorUtility.audioMasterMute = wasMuted;
                muted = false;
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

            if (Time.frameCount == lastFrame || Time.realtimeSinceStartup < waitUntil)
                return;
            lastFrame = Time.frameCount;
            bool more;
            try
            {
                more = routine.MoveNext();
            }
            catch (System.Exception e)
            {
                result.Add(false, "exception: " + e, null);
                more = false;
            }

            if (more)
            {
                if (routine.Current is float seconds)
                    waitUntil = Time.realtimeSinceStartup + seconds;
                return;
            }

            EditorApplication.update -= Tick;
            routine = null;
            result.Finish();
            LastReport = (result.Failures == 0 ? "PASS" : "FAIL") + " → " + shotDir;
            Debug.Log("Dagger playtest: " + LastReport);
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what, string expected = null) => result.Add(ok, what, expected);

        private static PlayerController shotPlayer;

        /// <summary>
        /// Кадр игровой камеры в PNG и крупный кадр сбоку-спереди от игрока (&lt;имя&gt;_close): позы кинжалов видно
        /// и тогда, когда игровая камера смотрит в спину. Рендер в свою текстуру: ScreenCapture не пишет без фокуса.
        /// </summary>
        private static void Shot(string name, bool front = false)
        {
            Render(Camera.main, name);
            if (shotPlayer == null || Camera.main == null)
                return;
            var t = shotPlayer.transform;
            var f = shotPlayer.Forward;
            var right = Vector3.Cross(Vector3.up, f);
            var go = new GameObject("DaggerShotCamera");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(Camera.main);
            cam.orthographic = false;
            cam.fieldOfView = 40f;
            var center = t.position + Vector3.up * 0.55f + f * 0.45f;
            go.transform.position = front
                ? center + f * 2.8f + right * 0.4f + Vector3.up * 0.9f
                : center + right * 2.6f + f * 0.2f + Vector3.up * 1.2f;
            go.transform.LookAt(center);
            Render(cam, name + "_close");
            Object.DestroyImmediate(go);
        }

        /// <summary>Кадр сбоку от линии игрок → <paramref name="focus"/>: видно и игрока, и врага (облако яда, кинжалы в цели).</summary>
        private static void ShotSide(string name, Vector3 focus)
        {
            if (shotPlayer == null || Camera.main == null)
                return;
            var from = shotPlayer.transform.position;
            var line = focus - from;
            line.y = 0f;
            line = line.sqrMagnitude > 0.01f ? line.normalized : shotPlayer.Forward;
            var side = Vector3.Cross(Vector3.up, line);
            var center = Vector3.Lerp(from, focus, 0.55f) + Vector3.up * 0.6f;
            var go = new GameObject("DaggerShotCamera");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(Camera.main);
            cam.orthographic = false;
            cam.fieldOfView = 40f;
            go.transform.position = center + side * 3.6f + Vector3.up * 1.6f - line * 0.4f;
            go.transform.LookAt(center);
            Render(cam, name + "_side");
            Object.DestroyImmediate(go);
        }

        private static void Render(Camera camera, string name)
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

        private static float AttackTime(PlayerCombat combat) =>
            (float)(typeof(PlayerCombat).GetField("attackTime", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combat) ?? 0f);

        /// <summary>Поза руки в координатах меша куба (+Z вперёд, +X вправо).</summary>
        private static Vector3 HandPos(PlayerCombat combat, Hand hand)
        {
            var hands = typeof(PlayerCombat).GetField("hands", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combat) as System.Array;
            var state = hands?.GetValue((int)hand);
            var current = state?.GetType().GetField("Current")?.GetValue(state);
            return current is Pose pose ? pose.position : Vector3.zero;
        }

        /// <summary>Направление клинка руки (ось +Y сокета) в координатах меша куба.</summary>
        private static Vector3 BladeDir(PlayerCombat combat, Hand hand)
        {
            var hands = typeof(PlayerCombat).GetField("hands", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(combat) as System.Array;
            var state = hands?.GetValue((int)hand);
            var current = state?.GetType().GetField("Current")?.GetValue(state);
            return current is Pose pose ? pose.rotation * Vector3.up : Vector3.zero;
        }

        /// <summary>Взгляд на цель правым стиком (скриптовый прицел): в схеме с мышью взгляд ведёт курсор.</summary>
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
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var input = Object.FindAnyObjectByType<GameInput>();
            Check(player != null && bootstrap != null && input != null, "scene has player, bootstrap and input");
            if (player == null || bootstrap == null || input == null)
                yield break;
            bootstrap.SkipMainMenu();
            yield return 1f;
            var session = bootstrap.Resolver.Resolve<GameSession>();
            if (bootstrap.Resolver.TryResolve<ColorsAction.WorldTime.WorldClock>(out var clock))
                clock.SetHour(12f);
            var combat = player.GetComponent<PlayerCombat>();
            shotPlayer = player;
            var receiver = player.GetComponent<PlayerDamageReceiver>();
            if (session.Inventory.Active?.Id != "daggers")
                session.Inventory.SetActive("daggers");
            yield return 0.2f;

            // 1. Кинжал в каждой руке.
            Check(combat.HeldId(Hand.Right) == "daggers" && combat.HeldId(Hand.Left) == "dagger_off", "a dagger in each hand",
                $"right daggers / left dagger_off, actual {combat.HeldId(Hand.Right)} / {combat.HeldId(Hand.Left)}");
            var daggers = session.Inventory.Active.Config;
            // Смена оружия туда и обратно: новые модели кинжалов тоже светятся.
            string other = null;
            foreach (var w in session.Inventory.Weapons)
                if (w.Id != "daggers")
                    other = w.Id;
            if (other != null)
            {
                session.Inventory.SetActive(other);
                yield return 0.2f;
                session.Inventory.SetActive("daggers");
                yield return 0.2f;
            }

            var bladeVisuals = player.GetComponentsInChildren<ItemVisual>();
            var bladeGlow = bladeVisuals.Length > 0 ? bladeVisuals[0].GlowColor : Color.black;
            var emissionOn = bladeVisuals.Length > 0;
            foreach (var v in bladeVisuals)
                emissionOn &= v.EmissionVisible;
            Color.RGBToHSV(bladeGlow, out var glowHue, out _, out _);
            Check(bladeVisuals.Length == 2 && emissionOn && bladeGlow.maxColorComponent > 1f && glowHue * 360f > 48f && glowHue * 360f < 62f,
                $"both daggers glow yellow like the boss shots after switching weapons ({other ?? "no other weapon"} and back): {bladeVisuals.Length} blades, " +
                $"emission on {emissionOn}, glow {bladeGlow}, hue {glowHue * 360f:F0}°",
                "2 blades, _EMISSION on, HDR glow > 1, hue 48–62°");

            var dummy = Object.FindAnyObjectByType<TrainingDummy>();
            Check(dummy != null, "training dummy on the level", "TrainingDummy");
            if (dummy == null)
                yield break;
            var dp = dummy.transform.position;
            player.Teleport(new Vector3(dp.x, dp.y, dp.z - 2.2f), 0f);
            AimAt(input, player, dp);
            yield return 0.6f;
            Shot("0_idle");

            // 2. Серия: каждое следующее нажатие — в фиксации позы прошлого удара. Шаг времени — ровно 1/60 с на кадр,
            // иначе в редакторе без фокуса кадр длинный и короткий замах проскакивает мимо кадра.
            Time.captureFramerate = 60;
            session.Stamina.Restore();
            var damage0 = dummy.TotalDamage;
            var motions = new List<string>();
            var penetration = 0f;
            var flashSeen = false;
            var forward = new float[3, 2];
            Vector3 endRight = Vector3.zero, endLeft = Vector3.zero;
            var downHigh = float.MaxValue;
            var hopStart = 0f;
            var hopPeak = float.MinValue;
            Vector3 endDirR = Vector3.zero, endDirL = Vector3.zero;
            var comboFlashes = combat.ComboFlashCount;
            var flashPeak = 0f;
            for (int i = 0; i < 3; i++)
            {
                var st = daggers.Combo[i];
                input.ScriptPress(GameAction.Primary);
                yield return null;
                for (int f = 0; f < 6 && combat.CurrentComboIndex != i; f++)
                    yield return null;
                motions.Add(combat.CurrentComboIndex == i ? combat.CurrentMotion?.ToString() : "none");
                var shotWindup = false;
                for (int f = 0; f < 90 && combat.CurrentComboIndex == i && !combat.InHold; f++)
                {
                    if (!shotWindup && AttackTime(combat) >= st.Windup * 0.85f)
                    {
                        shotWindup = true;
                        if (i == 2)
                            downHigh = Mathf.Min(HandPos(combat, Hand.Right).y, HandPos(combat, Hand.Left).y);
                        Shot($"1_{i + 1}_windup");
                    }

                    penetration = Mathf.Max(penetration, combat.BladePenetration(Hand.Right), combat.BladePenetration(Hand.Left));
                    if (i == 2)
                    {
                        if (hopPeak == float.MinValue)
                            hopStart = player.transform.position.y;
                        hopPeak = Mathf.Max(hopPeak, player.transform.position.y);
                    }
                    if (!flashSeen && Object.FindObjectsByType<CrossFlash>(FindObjectsSortMode.None).Length > 0)
                    {
                        flashSeen = true;
                        // Крест вырастает за несколько кадров — снимаем на полном размере.
                        for (int w = 0; w < 4; w++)
                            yield return null;
                        Shot($"1_{i + 1}_flash");
                    }

                    yield return null;
                }

                // Попадание: вспышка и фриз-кадры приходят в фазе удара.
                flashSeen |= Object.FindObjectsByType<CrossFlash>(FindObjectsSortMode.None).Length > 0;
                foreach (var v in bladeVisuals)
                    flashPeak = Mathf.Max(flashPeak, v.Pulse);
                Shot($"1_{i + 1}_impact");
                forward[i, 0] = HandPos(combat, Hand.Right).z;
                forward[i, 1] = HandPos(combat, Hand.Left).z;
                if (i == 2)
                {
                    endRight = HandPos(combat, Hand.Right);
                    endLeft = HandPos(combat, Hand.Left);
                    endDirR = BladeDir(combat, Hand.Right);
                    endDirL = BladeDir(combat, Hand.Left);
                    Shot("1_3_downstab", true);
                }

                penetration = Mathf.Max(penetration, combat.BladePenetration(Hand.Right), combat.BladePenetration(Hand.Left));
                if (i < 2)
                    yield return null;
            }

            var comboFlashCount = combat.ComboFlashCount - comboFlashes;

            // Возврат после серии — тоже без проникновения клинков в куб.
            for (int f = 0; f < 60 && combat.IsBusy; f++)
            {
                penetration = Mathf.Max(penetration, combat.BladePenetration(Hand.Right), combat.BladePenetration(Hand.Left));
                yield return null;
            }

            Shot("1_4_recovered");

            // 2б. Окно серии позже и шире: нажатие на возврате и сразу после удара продолжает серию, а не начинает заново.
            yield return 0.6f;
            session.Stamina.Restore();
            var lateMotions = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                input.ScriptPress(GameAction.Primary);
                yield return null;
                for (int f = 0; f < 6 && combat.CurrentComboIndex != i; f++)
                    yield return null;
                lateMotions.Add(combat.CurrentComboIndex == i ? combat.CurrentMotion?.ToString() : "none");
                if (i == 2)
                    break;
                // Первый удар — нажатие на возврате (после фиксации позы), второй — через 0.15 с после конца удара.
                var st = daggers.Combo[i];
                if (i == 0)
                {
                    for (int f = 0; f < 120 && combat.IsBusy && AttackTime(combat) < st.Windup + st.Strike + st.Hold + st.Recovery * 0.5f; f++)
                        yield return null;
                }
                else
                {
                    for (int f = 0; f < 120 && combat.IsBusy; f++)
                        yield return null;
                    for (int f = 0; f < 9; f++)
                        yield return null;
                }
            }

            for (int f = 0; f < 120 && combat.IsBusy; f++)
                yield return null;
            Check(string.Join(",", lateMotions) == "Stab,OffStab,DownStab",
                $"late presses (in recovery, 0.15 s after the strike) still continue the combo: {string.Join(", ", lateMotions)}",
                "Stab, OffStab, DownStab");

            // 2в. Покой: кинжалы по бокам, клинки вперёд с наклоном ~20° вверх.
            yield return 0.5f;
            var restR = HandPos(combat, Hand.Right);
            var restL = HandPos(combat, Hand.Left);
            var dirR = BladeDir(combat, Hand.Right);
            var dirL = BladeDir(combat, Hand.Left);
            var tiltR = Mathf.Asin(Mathf.Clamp(dirR.y, -1f, 1f)) * Mathf.Rad2Deg;
            var tiltL = Mathf.Asin(Mathf.Clamp(dirL.y, -1f, 1f)) * Mathf.Rad2Deg;
            Check(restR.x > 0.6f && restL.x < -0.6f && dirR.z > 0.85f && dirL.z > 0.85f && Mathf.Abs(tiltR - 20f) < 6f && Mathf.Abs(tiltL - 20f) < 6f,
                $"idle: daggers at the sides, blades forward tilted up: R x {restR.x:F2} tilt {tiltR:F0}°, L x {restL.x:F2} tilt {tiltL:F0}°",
                "|x| > 0.6, blades forward, tilt 20±6°");
            Shot("1_5_idle", true);

            // 2г. Ходьба: кинжалы по очереди качаются вперёд-назад (в противофазе).
            input.ScriptedMove = new Vector2(1f, 0f);
            var zr = new List<float>();
            var zl = new List<float>();
            for (int f = 0; f < 90; f++)
            {
                yield return null;
                if (f < 20)
                    continue;
                zr.Add(HandPos(combat, Hand.Right).z);
                zl.Add(HandPos(combat, Hand.Left).z);
                if (f == 50)
                    Shot("1_6_walk");
            }

            input.ScriptedMove = null;
            var mr = zr.Average();
            var ml = zl.Average();
            var cov = 0f;
            for (int k = 0; k < zr.Count; k++)
                cov += (zr[k] - mr) * (zl[k] - ml);
            var swingR = zr.Max() - zr.Min();
            var swingL = zl.Max() - zl.Min();
            Check(swingR > 0.08f && swingL > 0.08f && cov < 0f,
                $"walking: daggers swing forward-back in turn: range R {swingR:F2} / L {swingL:F2}, covariance {cov:F4}",
                "range > 0.08 each, opposite phase");
            Time.captureFramerate = 0;
            Check(string.Join(",", motions) == "Stab,OffStab,DownStab", $"LMB combo: {string.Join(", ", motions)}",
                "Stab, OffStab, DownStab");
            Check(forward[0, 0] > 0.9f && forward[0, 1] < 0.6f, $"stab: the right dagger goes forward (z R {forward[0, 0]:F2} / L {forward[0, 1]:F2})",
                "right z > 0.9, left stays");
            Check(forward[1, 1] > 0.9f && forward[1, 0] < 0.6f, $"left stab: the left dagger goes forward (z R {forward[1, 0]:F2} / L {forward[1, 1]:F2})",
                "left z > 0.9, right pulled back");
            Check(downHigh > 1.2f && endRight.z > 0.8f && endLeft.z > 0.8f && endRight.y < 1.1f && endLeft.y < 1.1f && endRight.x > 0f && endLeft.x < 0f,
                $"3rd hit: both daggers raised overhead (lower hand y {downHigh:F2}) come down in front: R {endRight}, L {endLeft}",
                "both y > 1.2 on the windup, end in front z > 0.8, y < 1.1");
            Check(endDirR.y < -0.85f && endDirL.y < -0.85f, $"3rd hit: blades point down almost vertically: R {endDirR}, L {endDirL}", "dir.y < -0.85");
            Check(hopPeak - hopStart > 0.2f, $"3rd hit is done from a small hop: rose {hopPeak - hopStart:F2} m", "> 0.2 m");
            Check(!flashSeen, "no X flash on the single-dagger combo", "no CrossFlash");
            Check(comboFlashCount == 2 && flashPeak > 1f,
                $"blades flash when the next combo hit's window opens: {comboFlashCount} flashes, peak +{flashPeak:F2}",
                "2 (after the 1st and 2nd hits), peak > 1");
            Check(penetration < 0.06f, $"blades never go into the cube: worst {penetration:F3} m", "< 0.06");
            Check(dummy.TotalDamage > damage0, $"the dummy took damage: {dummy.TotalDamage - damage0:F1}", "> 0");

            // 3. Блок кинжалами — в стороне от манекена, чтобы позу было видно.
            yield return 0.4f;
            player.Teleport(new Vector3(dp.x - 3f, dp.y, dp.z - 3f), 0f);
            AimAt(input, player, new Vector3(dp.x - 3f, dp.y, dp.z + 3f));
            yield return 0.4f;
            session.Stamina.Restore();
            input.ScriptHold(GameAction.Secondary, true);
            yield return 0.35f;
            Check(combat.Blocking && combat.GuardBlocking && !combat.IsBusy,
                $"holding RMB blocks with the daggers: blocking={combat.Blocking}, guard={combat.GuardBlocking}, busy={combat.IsBusy}",
                "Blocking, GuardBlocking, not busy");
            var gr = HandPos(combat, Hand.Right);
            var gl = HandPos(combat, Hand.Left);
            Check(gr.z > 0.6f && gl.z > 0.6f && gr.x > 0f && gl.x < 0f, $"guard: both daggers in front of the cube, R {gr}, L {gl}",
                "both z > 0.6, on their own sides");
            Shot("2_block", true);

            var front = player.transform.position + player.Forward * 2f;
            var health = session.Vitals.Health;
            health.Restore();
            session.Stamina.Restore();
            var before = health.Current.Value;
            receiver.ReceiveEnemyHit(10f, front, 0f);
            var blocked = before - health.Current.Value;
            Check(Mathf.Abs(blocked - 8f) < 0.05f, $"a blocked 10-damage hit takes {blocked:F2}", "8 (80%)");
            input.ScriptHold(GameAction.Secondary, false);
            yield return 0.2f;
            for (int f = 0; f < 600 && session.Vitals.Invulnerable; f++)
                yield return null;
            health.Restore();
            before = health.Current.Value;
            receiver.ReceiveEnemyHit(10f, player.transform.position + player.Forward * 2f, 0f);
            var open = before - health.Current.Value;
            Check(Mathf.Abs(open - 10f) < 0.05f, $"the same hit without a block takes {open:F2}", "10");
            health.Restore();
            for (int f = 0; f < 600 && session.Vitals.Invulnerable; f++)
                yield return null;

            // 4. Парирование: блок в окно атаки ближайшего обычного врага.
            EnemyController foe = null;
            var best = float.MaxValue;
            foreach (var e in EnemyController.All)
            {
                if (e == null || e.Dead || e.Brain.Config.Elite)
                    continue;
                var d = Vector3.Distance(e.transform.position, player.transform.position);
                if (d < best)
                {
                    best = d;
                    foe = e;
                }
            }

            Check(foe != null, "found a regular enemy", "enemy on the map");
            if (foe == null)
                yield break;
            var parried = false;
            var parriesBefore = combat.ParryCount;
            var autoBefore = combat.AutoRiposteCount;
            for (int attempt = 0; attempt < 6 && !parried; attempt++)
            {
                if (foe == null || foe.Dead)
                    break;
                var fp = foe.transform.position;
                var toFoe = fp - player.transform.position;
                toFoe.y = 0f;
                toFoe = toFoe.sqrMagnitude > 0.01f ? toFoe.normalized : Vector3.forward;
                player.Teleport(fp - toFoe * 1.6f, Mathf.Atan2(toFoe.x, toFoe.z) * Mathf.Rad2Deg);
                var start = Time.realtimeSinceStartup;
                while (!parried && Time.realtimeSinceStartup - start < 6f)
                {
                    session.Vitals.Health.Restore();
                    session.Stamina.Restore();
                    if (foe != null && !foe.Dead && foe.Brain.InParryWindow)
                    {
                        var face = foe.transform.position - player.transform.position;
                        face.y = 0f;
                        player.Teleport(player.transform.position, Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg);
                        input.ScriptHold(GameAction.Secondary, true);
                        yield return null;
                        yield return null;
                        parried = foe.Brain.State == EnemyState.Parried;
                        if (parried)
                            Shot("3_parry");
                        // Кинжалы: рипост сам. Кнопку блока отпускаем, атаку не нажимаем.
                        input.ScriptHold(GameAction.Secondary, false);
                        for (int f = 0; f < 90 && parried && !combat.Riposting; f++)
                            yield return null;
                        if (combat.Riposting)
                        {
                            yield return 0.35f;
                            Shot("3_auto_riposte", true);
                        }

                        break;
                    }

                    yield return null;
                }

                input.ScriptHold(GameAction.Secondary, false);
                yield return 0.1f;
            }

            Check(parried && combat.ParryCount > parriesBefore,
                $"a dagger block in the attack window parries it: {(foe != null ? foe.Brain.State.ToString() : "gone")}, parries {combat.ParryCount - parriesBefore}",
                "Parried");
            Check(combat.AutoRiposteCount > autoBefore, $"after the parry the daggers riposte by themselves: auto ripostes {combat.AutoRiposteCount - autoBefore}",
                "1, without pressing attack");
            for (int f = 0; f < 600 && combat.Riposting; f++)
                yield return null;
            yield return 0.5f;

            // 5. Яд и 4-й удар.
            // Бэкстаб на время проверки яда выключен: оглушённого врага спереди кинжалы иначе могли бы взять рипостом.
            var riposte = daggers.Riposte;
            daggers.Riposte = null;
            var poisonPart = PoisonAndFinisher(player, combat, input, session, daggers);
            while (poisonPart.MoveNext())
                yield return poisonPart.Current;
            daggers.Riposte = riposte;
        }

        private static EnemyController NearestRegular(PlayerController player, EnemyController except = null)
        {
            EnemyController found = null;
            var best = float.MaxValue;
            foreach (var e in EnemyController.All)
            {
                if (e == null || e.Dead || e == except || e.Brain.Config.Elite)
                    continue;
                var d = Vector3.Distance(e.transform.position, player.transform.position);
                if (d < best)
                {
                    best = d;
                    found = e;
                }
            }

            return found;
        }

        /// <summary>
        /// Повернуться к врагу на месте. Взгляд в редакторе ведёт и курсор мыши — без этого игрок за паузу мог
        /// отвернуться от врага.
        /// </summary>
        private static void TurnTo(PlayerController player, EnemyController enemy)
        {
            var to = enemy.transform.position - player.transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 0.01f)
                player.Teleport(player.transform.position, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
        }

        /// <summary>Встать перед врагом лицом к нему на <paramref name="distance"/> м.</summary>
        private static void Face(PlayerController player, GameInput input, EnemyController enemy, float distance)
        {
            var ep = enemy.transform.position;
            var to = ep - player.transform.position;
            to.y = 0f;
            to = to.sqrMagnitude > 0.01f ? to.normalized : Vector3.forward;
            player.Teleport(ep - to * distance, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            // Без скриптового прицела: в схеме, где правый стик крутит камеру, он со временем развернул бы игрока.
            input.ScriptedAim = null;
        }

        private static IEnumerator PoisonAndFinisher(PlayerController player, PlayerCombat combat, GameInput input, GameSession session, ItemConfig daggers)
        {
            var poison = daggers.Poison;
            Check(poison != null, "daggers have poison", "Items.json daggers.poison");
            var target = NearestRegular(player);
            Check(target != null, "a regular enemy for the poison", "enemy on the map");
            if (poison == null || target == null)
                yield break;
            Time.captureFramerate = 60;
            session.Upgrades.Set("daggers", 1);
            // Враг стоит: долгое оглушение, чтобы каждый укол попадал.
            target.Status.Apply(StatusEffectsConfig.StunId, 60f);
            Face(player, input, target, 1.3f);
            yield return 0.3f;

            // 5а. Шесть одиночных уколов: стаки 1..5, на 6-м — взрыв.
            var stacks = new List<int>();
            var bursts = combat.PoisonBursts;
            for (int k = 0; k < 6 && target != null && !target.Dead; k++)
            {
                target.Brain.Health.Restore();
                // Шкала стойкости не ломается: иначе нажатие у ошеломлённого врага станет рипостом спереди.
                target.Brain.Poise.Reset();
                session.Stamina.Restore();
                session.Vitals.Health.Restore();
                Face(player, input, target, 1.3f);
                yield return null;
                input.ScriptPress(GameAction.Primary);
                for (int f = 0; f < 120 && (combat.IsBusy || f < 3); f++)
                {
                    yield return null;
                    if (k == 5 && combat.PoisonBursts > bursts && f < 200)
                    {
                        for (int w = 0; w < 6; w++)
                            yield return null;
                        Shot("5_poison_burst");
                        ShotSide("5_poison_burst", target.transform.position);
                        for (int w = 0; w < 18; w++)
                            yield return null;
                        ShotSide("5_poison_burst_late", target.transform.position);
                        break;
                    }
                }

                stacks.Add(PoisonRules.Current(target.Status, poison));
                // Пауза: следующее нажатие — снова первый удар серии.
                yield return 0.5f;
            }

            Check(string.Join(",", stacks) == "1,2,3,4,5,0", $"each hit adds a poison stack, the 6th bursts: {string.Join(", ", stacks)}", "1, 2, 3, 4, 5, 0");
            Check(combat.PoisonBursts == bursts + 1 && combat.LastPoisonBurstDamage >= 2f * 6 * 0.5f,
                $"poison burst: {combat.PoisonBursts - bursts}, damage {combat.LastPoisonBurstDamage:F1}", "1 burst, 2 × 6 × colour");
            if (target == null || target.Dead)
                yield break;

            // 5б. Апгрейд 2: яд тикает, пока висит.
            session.Upgrades.Set("daggers", 2);
            var ticks = combat.PoisonTicksSeen;
            for (int k = 0; k < 2; k++)
            {
                target.Brain.Health.Restore();
                target.Brain.Poise.Reset();
                session.Stamina.Restore();
                Face(player, input, target, 1.3f);
                yield return null;
                input.ScriptPress(GameAction.Primary);
                for (int f = 0; f < 120 && (combat.IsBusy || f < 3); f++)
                    yield return null;
                yield return 0.5f;
            }

            var stacked = PoisonRules.Current(target.Status, poison);
            target.Brain.Health.Restore();
            var hp = target.Brain.Health.Current.Value;
            for (int f = 0; f < 140; f++)
            {
                session.Vitals.Health.Restore();
                yield return null;
                if (f == 70)
                    ShotSide("5_poison_tick", target.transform.position);
            }

            var tickDamage = hp - target.Brain.Health.Current.Value;
            Check(stacked == 2 && combat.PoisonTicksSeen >= ticks + 2 && tickDamage > 0.5f,
                $"tier 2: {stacked} stacks tick: {combat.PoisonTicksSeen - ticks} ticks, {tickDamage:F1} damage over 2.3 s", "2 stacks, >= 2 ticks, damage > 0");
            target.Status.Remove(poison.Effect);

            // 5в. Апгрейд 3: серия из 3, пауза, 4-й удар обоими кинжалами — стан 2 с и ещё 2 стака.
            session.Upgrades.Set("daggers", 3);
            target.Status.Remove(StatusEffectsConfig.StunId);
            target.Status.Apply(StatusEffectsConfig.StunId, 1.2f);
            target.Brain.Health.Restore();
            session.Stamina.Restore();
            Face(player, input, target, 1.3f);
            yield return 0.6f;
            target.Status.Remove(StatusEffectsConfig.StunId);
            target.Status.Apply(StatusEffectsConfig.StunId, 1.8f);
            var finishers = combat.FinisherCount;
            var stuns = combat.StunsApplied;
            bursts = combat.PoisonBursts;
            var steps = $"start dist {Vector3.Distance(target.transform.position, player.transform.position):F2} fwd·to {Vector3.Dot(player.Forward, (target.transform.position - player.transform.position).normalized):F2}";
            for (int i = 0; i < 3; i++)
            {
                target.Brain.Poise.Reset();
                if (i == 0)
                    Face(player, input, target, 1.3f);
                else
                    TurnTo(player, target);
                input.ScriptPress(GameAction.Primary);
                yield return null;
                for (int f = 0; f < 90 && !(combat.CurrentComboIndex == i && combat.InHold); f++)
                    yield return null;
                if (i == 2)
                    ShotSide("6_downstab_enemy", target.transform.position);
                steps += $" | {i}:{combat.CurrentMotion} d {Vector3.Distance(target.transform.position, player.transform.position):F2} st {PoisonRules.Current(target.Status, poison)}";
            }

            var comboStacks = PoisonRules.Current(target.Status, poison);
            var diag = $"target dead {target.Dead}, state {target.Brain.State}, hp {target.Brain.Health.Current.Value:F0}, dist {Vector3.Distance(target.transform.position, player.transform.position):F2}, " +
                       $"dy {target.transform.position.y - player.transform.position.y:F2}, motion {combat.CurrentMotion}; {steps}";
            var bladeVisuals = player.GetComponentsInChildren<ItemVisual>();
            var cues = combat.FinisherCueCount;
            var cuePulse = 0f;
            var cueShot = false;
            for (int f = 0; f < 60 && combat.InHold; f++)
                yield return null;
            for (int f = 0; f < 15; f++)
            {
                foreach (var v in bladeVisuals)
                    cuePulse = Mathf.Max(cuePulse, v.Pulse);
                if (!cueShot && combat.FinisherCueCount > cues)
                {
                    cueShot = true;
                    Shot("7_finisher_cue");
                }

                yield return null;
            }

            var cueCount = combat.FinisherCueCount - cues;
            target.Brain.Poise.Reset();
            TurnTo(player, target);
            input.ScriptPress(GameAction.Primary);
            yield return null;
            yield return null;
            var fourth = combat.CurrentMotion;
            var flash = false;
            var hpBefore = target.Brain.Health.Current.Value;
            var fdiag = $"4th start: dist {Vector3.Distance(target.transform.position, player.transform.position):F2}, grounded {player.Grounded}, fwd·to {Vector3.Dot(player.Forward, (target.transform.position - player.transform.position).normalized):F2}";
            var minDist = float.MaxValue;
            var frames = 0;
            for (int f = 0; f < 90 && combat.StunsApplied == stuns; f++)
            {
                flash |= Object.FindObjectsByType<CrossFlash>(FindObjectsSortMode.None).Length > 0;
                if (combat.CurrentMotion == AttackMotion.DoubleStab)
                    frames++;
                minDist = Mathf.Min(minDist, Vector3.Distance(target.transform.position, player.transform.position));
                yield return null;
            }

            fdiag += $", min dist {minDist:F2}, frames in DoubleStab {frames}, hp {hpBefore:F0} -> {target.Brain.Health.Current.Value:F0}, finishers {combat.FinisherCount - finishers}";

            var stun = target != null ? target.Status.Get(StatusEffectsConfig.StunId) : null;
            var stunLeft = stun != null ? stun.Remaining : 0f;
            for (int f = 0; f < 30 && combat.InHold == false && combat.IsBusy; f++)
            {
                flash |= Object.FindObjectsByType<CrossFlash>(FindObjectsSortMode.None).Length > 0;
                yield return null;
            }

            var r = HandPos(combat, Hand.Right);
            var l = HandPos(combat, Hand.Left);
            Shot("6_finisher_hold");
            if (target != null)
                ShotSide("6_finisher_hold", target.transform.position);
            Check(fourth == AttackMotion.DoubleStab && combat.FinisherCount == finishers + 1,
                $"after 3 hits and a pause the 4th attack is the double stab: {fourth}, finishers {combat.FinisherCount - finishers}", "DoubleStab");
            Check(combat.StunsApplied > stuns && stunLeft > 1.5f,
                $"the 4th attack stuns (every enemy it hits): {combat.StunsApplied - stuns}, target stun left {stunLeft:F2} s; {fdiag}", "target stun ~2 s");
            Check(comboStacks == 3 && combat.PoisonBursts == bursts + 1,
                $"3 combo stacks + the 4th attack's 3 = burst: combo {comboStacks}, bursts {combat.PoisonBursts - bursts}; {diag}", "3, then 1 burst");
            Check(Mathf.Abs(r.x) < 0.5f && Mathf.Abs(l.x) < 0.5f && r.z > 0.9f && l.z > 0.9f && r.x > 0f && l.x < 0f,
                $"double stab: blades in the target from both sides, not spread: R {r}, L {l}", "|x| < 0.5, z > 0.9");
            Check(flash, "double stab hit shows the X flash", "a CrossFlash spawned");
            Check(cueCount == 1 && cuePulse > daggers.Glow.ComboFlash,
                $"the 4th-hit window is signalled (flash, sound {PlayerCombat.FinisherReadySound}, rumble): cues {cueCount}, flash +{cuePulse:F2}",
                $"1 cue, flash brighter than the combo flash (+{daggers.Glow.ComboFlash})");
            for (int f = 0; f < 120 && combat.IsBusy; f++)
                yield return null;
            Time.captureFramerate = 0;
        }
    }
}
