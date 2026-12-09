using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ColorsAction.Audio;
using ColorsAction.Combat;
using GameCore.Config;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон боя с боссом «Chroma A» на арене VoxelLevels/BossTest (<c>Tools/Level/make_boss_test_level.py</c>):
    /// тишина у костра перед боссом, пробуждение (тема босса, полоса внизу экрана), удары сверху бьют сквозь блок,
    /// удар кулаком парируется, прыжок на далёкого игрока, руки ломаются, превращение в ромб (тема второй стадии),
    /// мечом ромб в воздухе не достать, луч бьёт, парированный луч ранит ромб, победа — награда на земле, музыка
    /// возвращается; смерть игрока и бегство сбрасывают бой. Числа боя — Configs/Bosses.json.
    /// Меню: ColorsAction → Debug → Run Boss Playtest (fresh) — сам запускает Play Mode на арене без меню, с мечом и дробовиком.
    /// Итог — <c>Logs/boss_playtest_result.txt</c>, кадры — Temp/BossPlaytest_&lt;время&gt;.
    /// </summary>
    public static class BossPlaytest
    {
        private const string Level = "VoxelLevels/BossTest";

        private static IEnumerator routine;

        /// <summary>
        /// Время игры, которое прошло на самом деле: сумма deltaTime по кадрам. Time.time не годится: со степпером
        /// (окно Unity в фоне, редактор тикает ~4 раза в секунду) он идёт по реальному времени, а игра — по 0.02 с за кадр,
        /// и ожидания «N секунд» кончались, пока босс не успевал ничего сделать.
        /// </summary>
        private static double gameTime;
        private static int clockFrame = -1;
        private static float Now => (float)gameTime;

        private static void AdvanceClock()
        {
            var frame = Time.frameCount;
            if (clockFrame >= 0 && frame > clockFrame)
                gameTime += Time.deltaTime * (frame - clockFrame);
            clockFrame = frame;
        }
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static string shotDir;
        private static readonly StringBuilder report = new StringBuilder();

        /// <summary>Часы звука идут (Play Mode не на паузе степпера) — можно проверять, что источники реально играют.</summary>
        private static bool audioRunning;

        /// <summary>События звука, прозвучавшие за прогон (из <see cref="AudioService.DebugRecent"/>).</summary>
        private static readonly HashSet<string> heard = new HashSet<string>();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("BossPlaytest", "boss_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Boss Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Boss playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "sword" }, new StartWeapon { Item = "shotgun" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BossPlaytestSave"))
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
                Debug.LogWarning("Boss playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            MuteGame();
            report.Clear();
            heard.Clear();
            AudioService.DebugRecent.Clear();
            result.Begin();
            LastReport = "running";
            shotDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BossPlaytest_" + System.DateTime.Now.ToString("HHmmss")));
            routine = Sequence();
            waitUntil = 0;
            waitUntilTime = 0f;
            lastFrame = -1;
            clockFrame = -1;
            gameTime = 0d;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        /// <summary>Звук игры на время прогона выключен (как «Mute Audio» в Game view), после выхода из Play Mode — как был.</summary>
        private static void MuteGame()
        {
            if (muted)
                return;
            muted = true;
            wasMuted = EditorUtility.audioMasterMute;
            EditorUtility.audioMasterMute = true;
            EditorApplication.playModeStateChanged -= RestoreMute;
            EditorApplication.playModeStateChanged += RestoreMute;
        }

        private static void RestoreMute(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode)
                return;
            EditorApplication.playModeStateChanged -= RestoreMute;
            if (muted)
                EditorUtility.audioMasterMute = wasMuted;
            muted = false;
        }

        /// <summary>Перезагрузка домена посреди прогона (перекомпиляция в Play Mode) не теряет, что звук надо вернуть.</summary>
        [InitializeOnLoadMethod]
        private static void ResubscribeRestoreMute()
        {
            if (!muted)
                return;
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                // Play Mode уже закончился без нас: вернуть звук сразу.
                EditorUtility.audioMasterMute = wasMuted;
                muted = false;
                return;
            }

            EditorApplication.playModeStateChanged -= RestoreMute;
            EditorApplication.playModeStateChanged += RestoreMute;
        }

        // Флаги — в SessionState, а не в статических полях: переживают перезагрузку домена.
        private static bool muted
        {
            get => SessionState.GetBool("BossPlaytest.Muted", false);
            set => SessionState.SetBool("BossPlaytest.Muted", value);
        }

        private static bool wasMuted
        {
            get => SessionState.GetBool("BossPlaytest.WasMuted", false);
            set => SessionState.SetBool("BossPlaytest.WasMuted", value);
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

            // Окно Unity потеряло фокус посреди прогона — без степпера Play Mode встал бы.
            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive && !PlayModeStepper.Enabled)
                PlayModeStepper.Enable();
            AdvanceClock();
            CollectHeard();
            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil || Now < waitUntilTime)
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
                waitUntilTime = Now + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"BOSS PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"BOSS PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\nshots: {shotDir}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
        }

        /// <summary>«кадр событие → клип»: запоминаем события (журнал держит только последние 64).</summary>
        private static void CollectHeard()
        {
            foreach (var line in AudioService.DebugRecent)
            {
                var a = line.IndexOf(' ');
                var b = line.IndexOf(" → ", System.StringComparison.Ordinal);
                if (a > 0 && b > a)
                    heard.Add(line.Substring(a + 1, b - a - 1));
            }
        }

        /// <summary>Играющий источник музыки с клипом <paramref name="clip"/> (ключ "BossBattle/01_…" — имя после «/»).</summary>
        private static AudioSource MusicSource(string clip)
        {
            if (AudioService.Instance == null || string.IsNullOrEmpty(clip))
                return null;
            var name = clip.Substring(clip.LastIndexOf('/') + 1);
            foreach (var s in AudioService.Instance.GetComponentsInChildren<AudioSource>())
                if (s.gameObject.name.StartsWith("Music") && s.isPlaying && s.clip != null && s.clip.name == name)
                    return s;
            return null;
        }

        /// <summary>Состояние источников звука для отчёта, когда проверка звука не прошла.</summary>
        private static string AudioState()
        {
            if (AudioService.Instance == null)
                return "no AudioService";
            var sb = new StringBuilder($"dsp {AudioSettings.dspTime:F2}, rate {AudioSettings.outputSampleRate}; ");
            foreach (var s in AudioService.Instance.GetComponentsInChildren<AudioSource>(true))
                if (s.gameObject.name.StartsWith("Music") || s.gameObject.name.StartsWith("Loop_"))
                    sb.Append($"{s.gameObject.name}={(s.clip != null ? s.clip.name : "-")}/{(s.isPlaying ? "on" : "off")}/v{s.volume:F2}/t{s.time:F2}; ");
            return sb.ToString();
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        /// <summary>Крупный план босса: своя камера спереди-сбоку и сверху от точки <paramref name="focus"/>.</summary>
        private static void CloseShot(string name, Vector3 focus, Vector3 facing, float distance)
        {
            var main = Camera.main;
            if (main == null)
                return;
            var go = new GameObject("BossCloseCamera");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            cam.ResetCullingMatrix();
            facing.y = 0f;
            facing = facing.sqrMagnitude > 0.01f ? facing.normalized : Vector3.forward;
            var side = Vector3.Cross(Vector3.up, facing);
            go.transform.position = focus + facing * distance + side * distance * 0.45f + Vector3.up * distance * 0.55f;
            go.transform.LookAt(focus);
            cam.fieldOfView = 35f;
            Render(name, cam);
            Object.DestroyImmediate(go);
        }

        private static void Shot(string name) => Render(name, Camera.main);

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

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            var d = a - b;
            d.y = 0f;
            return d.magnitude;
        }

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var combat = player != null ? player.GetComponent<PlayerCombat>() : null;
            var damage = player != null ? player.GetComponent<PlayerDamageReceiver>() : null;
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            Check(input != null && player != null && combat != null && damage != null && bootstrap != null, "scene has input, player, combat, bootstrap");
            if (input == null || player == null || combat == null || damage == null || bootstrap == null)
                yield break;
            bootstrap.SkipMainMenu();
            var session = bootstrap.Resolver.Resolve<GameSession>();
            var music = bootstrap.Resolver.Resolve<ConfigService>().Load<AudioConfig>(AudioConfig.Key).Music;
            yield return 0.6f;

            BossController boss = null;
            foreach (var b in BossController.All)
                if (b != null)
                    boss = b;
            Check(boss != null, "boss spawned from the map", "Boss golem on BossTest");
            if (boss == null)
                yield break;
            var brain = boss.Brain;
            var config = boss.Config;
            var home = boss.transform.position;

            void Heal()
            {
                session.Vitals.Health.Restore();
                session.Stamina.Restore();
            }

            void Face(Vector3 target)
            {
                var to = target - player.transform.position;
                to.y = 0f;
                // Только поворот: Teleport каждый кадр сбрасывал «на земле» и скорость — персонаж дёргался и крутился.
                if (to.sqrMagnitude > 0.0001f)
                    player.FaceNow(to);
            }

            // Игрок на расстоянии от босса, но внутри арены (1..22 по X и Z): со стороны, где он стоит, иначе — где хватает места.
            void Place(float distance)
            {
                var b = boss.transform.position;
                var to = player.transform.position - b;
                to.y = 0f;
                var best = to.sqrMagnitude > 0.01f ? to.normalized : Vector3.back;
                var bestScore = float.MinValue;
                for (int k = 0; k < 16; k++)
                {
                    var a = k * Mathf.PI * 2f / 16f;
                    var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var p = b + dir * distance;
                    var inside = p.x >= 1.5f && p.x <= 22.5f && p.z >= 1.5f && p.z <= 22.5f;
                    var score = (inside ? 100f : 0f) + Vector3.Dot(dir, best);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        to = dir;
                    }
                }

                var at = b + to * distance;
                player.Teleport(new Vector3(at.x, 0f, at.z), Mathf.Atan2(-to.x, -to.z) * Mathf.Rad2Deg);
            }

            // 1. У костра перед боссом — тишина, босс спит, полосы нет.
            Check(brain.State == BossState.Dormant, $"boss lies as a heap of stones: {brain.State}", "Dormant");
            Check(MusicOverride.Quiet, "no music near the bonfire before the boss", "MusicOverride.Quiet");
            Check(MusicOverride.BossTheme == null && !boss.Bar.Visible, "no boss theme, no boss bar before the fight");
            Shot("0_dormant");
            var art = BossArt.Instance;
            var bodyCenter = boss.transform.position + Vector3.up * config.BodySize * 0.5f;
            if (art != null && art.HasBody)
            {
                var bodyMesh = boss.GetComponentInChildren<CubeDeformer>()?.SourceMesh;
                Check(bodyMesh == art.Body, $"boss body uses the art mesh: {(bodyMesh != null ? bodyMesh.name : "none")}", art.Body.name);
                var pile = boss.transform.Find("Pile");
                Check(pile != null && pile.gameObject.activeSelf, "sleeping boss is covered with a pile of rocks");
                CloseShot("c0_pile", bodyCenter, boss.FacingRotation * Vector3.forward, 7f);
            }

            // 2. Подошёл — поднимается: тема босса, полоса внизу.
            Place(config.WakeRadius - 1f);
            yield return 0.2f;
            Check(brain.State == BossState.Waking, $"boss rises when the player comes close: {brain.State}", "Waking");
            Check(MusicOverride.BossTheme == music.BossTheme(1), $"boss theme 1 plays: {MusicOverride.BossTheme}", music.BossTheme(1));
            Check(boss.Bar.Visible, "boss bar is shown at the bottom of the screen");
            Check(boss.GetComponentsInChildren<EnemyBars>(true).Length == 0, "no health bars over the fists (one bar for the whole fight)");
            yield return config.WakeDuration * 0.5f;
            Shot("1_waking");
            for (float iEnd = Now + 6f, i = 0; Now < iEnd && brain.State == BossState.Waking; i++)
            {
                Heal();
                yield return 1;
            }
            Check(brain.State == BossState.Rest, $"after rising the boss pauses: {brain.State}", "Rest");
            var parts = boss.GetComponentsInChildren<BossPart>(true);
            Check(parts.Any(x => x.Kind == BossPartKind.Hand && x.Lockable) && !parts.Any(x => x.Kind == BossPartKind.Body && x.Lockable),
                "lock-on takes only the fists, not the body", "hands lockable, body not");

            // В паузе между атаками босс к игроку не поворачивается: игрок обходит сбоку — поворот тела тот же.
            var restYaw = boss.FacingRotation.eulerAngles.y;
            var side = boss.FacingRotation * Vector3.right;
            player.Teleport(boss.transform.position + side * 3f, 0f);
            yield return 0.4f;
            Check(brain.State != BossState.Rest || Mathf.Abs(Mathf.DeltaAngle(restYaw, boss.FacingRotation.eulerAngles.y)) < 1f,
                $"boss does not turn to the player during the pause: {Mathf.DeltaAngle(restYaw, boss.FacingRotation.eulerAngles.y):F1}°", "0°");

            // 2б. Смерть игрока — бой заново целиком: босс снова лежит с полным здоровьем, музыки нет.
            brain.HitHand(0, 20f, 0f);
            Face(boss.transform.position);
            damage.ReceiveEnemyHit(100000f, boss.transform.position, 1f, true);
            Check(damage.Dead, "player dies");
            for (float iEnd = Now + 8f, i = 0; Now < iEnd && damage.Dead; i++)
            {
                Heal();
                yield return 1;
            }
            yield return 0.2f;
            Check(brain.State == BossState.Dormant && brain.HealthFraction >= 0.999f && FlatDistance(boss.transform.position, home) < 0.3f,
                $"after the player's death the fight resets: {brain.State}, health {brain.HealthFraction:P0}", "Dormant, 100%, at home");
            Check(MusicOverride.BossTheme == null && !boss.Bar.Visible, "boss theme and bar are gone after the reset");

            // 2в. Игрок убежал — босс возвращается и ложится (радиус возврата на время проверки уменьшен).
            var leash = config.LeashRadius;
            Place(config.WakeRadius - 1f);
            for (float iEnd = Now + 5f, i = 0; Now < iEnd && brain.State != BossState.Rest; i++)
            {
                Heal();
                yield return 1;
            }

            config.LeashRadius = 5f;
            Place(9f);
            var returned = false;
            for (float iEnd = Now + 10f, i = 0; Now < iEnd && !returned; i++)
            {
                Heal();
                returned = brain.State == BossState.Dormant;
                yield return 1;
            }

            config.LeashRadius = leash;
            Check(returned && FlatDistance(boss.transform.position, home) < 0.6f, $"boss returns home and lies down when the player runs away: {brain.State}", "Dormant at home");

            // Снова в бой.
            Place(config.WakeRadius - 1f);
            for (float iEnd = Now + 6f, i = 0; Now < iEnd && brain.State != BossState.Rest; i++)
            {
                Heal();
                yield return 1;
            }

            // 3. Удары сверху: сквозь блок, урон и отброс.
            config.PunchWeight = 0f;
            config.SlamWeight = 1f;
            Place(3f);
            Heal();
            var hitBySlam = false;
            var telegraph = false;
            for (float fEnd = Now + 12f, f = 0; Now < fEnd && !hitBySlam; f++)
            {
                if (brain.State == BossState.Slam)
                {
                    telegraph |= brain.UnblockableTelegraph;
                    Face(boss.transform.position);
                    input.ScriptHold(GameAction.Secondary, true);
                    if (brain.StepPhase == BossStepPhase.Hold && session.Vitals.Health.Current.Value < session.Vitals.Health.Max - 0.01f)
                        hitBySlam = true;
                }

                yield return 1;
            }

            input.ScriptHold(GameAction.Secondary, false);
            Check(telegraph, "unblockable sign during the slam combo");
            Check(hitBySlam, $"slam goes through the block: health {session.Vitals.Health.Current.Value:F0}/{session.Vitals.Health.Max:F0}", "damaged while blocking");

            // Кулаки бьют не в центр, а со смещением к своей стороне, и повёрнуты к центру; кадр каждого кулака на земле.
            var slamShots = new bool[2];
            var sideOk = new bool[2];
            for (float iEnd = Now + 12f, i = 0; Now < iEnd && !(slamShots[0] && slamShots[1]); i++)
            {
                Heal();
                if (brain.State == BossState.Rest)
                    Place(3f);
                if (brain.State == BossState.Slam && brain.StepPhase == BossStepPhase.Hold && !slamShots[brain.StepHand])
                {
                    var hand = brain.StepHand;
                    var fist = boss.HandTransform(hand);
                    var local = Quaternion.Inverse(boss.FacingRotation) * (fist.position - boss.transform.position);
                    var turn = Mathf.DeltaAngle(boss.FacingRotation.eulerAngles.y, fist.eulerAngles.y);
                    sideOk[hand] = (hand == 0 ? local.x < -0.3f : local.x > 0.3f) && (hand == 0 ? turn > 5f : turn < -5f);
                    slamShots[hand] = true;
                    Shot(hand == 0 ? "2_slam_left" : "2_slam_right");
                }

                yield return 1;
            }

            Check(sideOk[0] && sideOk[1], "slams land off-centre on their own side, fists turned to the centre");
            for (float iEnd = Now + 8f, i = 0; Now < iEnd && brain.State == BossState.Slam; i++)
            {
                Heal();
                yield return 1;
            }

            // 3б. Игрок вплотную к телу во время серий ударов: босс не забирается на него, игрок не оказывается под боссом.
            {
                var under = 0;
                var worst = 0f;
                // Дрожь: босс у игрока дёргается вперёд-назад (смещение к игроку меняет знак) — считаем развороты.
                var flips = 0;
                var lastStep = 0f;
                var lastBoss = boss.transform.position;
                var wasResting = false;
                var combos = 0;
                var wasCombo = false;
                for (float uEnd = Now + 16f, u = 0; Now < uEnd && combos < 2; u++)
                {
                    Heal();
                    var combo = brain.State == BossState.Slam || brain.State == BossState.Punch;
                    if (combo && !wasCombo)
                        combos++;
                    wasCombo = combo;
                    var resting = brain.State == BossState.Rest || brain.State == BossState.Approach;
                    if (resting && !wasResting)
                    {
                        // Перед боссом, вплотную к телу.
                        var front = boss.FacingRotation * Vector3.forward;
                        var at = boss.transform.position + front * (0.45f * config.BodySize + 0.45f);
                        player.Teleport(new Vector3(at.x, player.transform.position.y, at.z), Mathf.Atan2(-front.x, -front.z) * Mathf.Rad2Deg);
                    }

                    var toPlayer = player.transform.position - boss.transform.position;
                    toPlayer.y = 0f;
                    var stepToward = Vector3.Dot(boss.transform.position - lastBoss, toPlayer.sqrMagnitude > 0.0001f ? toPlayer.normalized : Vector3.zero);
                    if (Mathf.Abs(stepToward) > 0.003f)
                    {
                        if (Mathf.Abs(lastStep) > 0.003f && Mathf.Sign(stepToward) != Mathf.Sign(lastStep))
                            flips++;
                        lastStep = stepToward;
                    }

                    lastBoss = boss.transform.position;
                    wasResting = resting;
                    var off = player.transform.position - boss.transform.position;
                    var lift = boss.transform.position.y - player.transform.position.y;
                    if (Mathf.Abs(off.x) < 0.45f * config.BodySize && Mathf.Abs(off.z) < 0.45f * config.BodySize && lift > 0.3f)
                    {
                        under++;
                        worst = Mathf.Max(worst, lift);
                    }

                    if (combos == 1 && !combo && brain.State == BossState.Rest)
                    {
                        config.SlamWeight = 0f; // вторая серия — кулаками
                        config.PunchWeight = 1f;
                    }

                    yield return 1;
                }

                config.SlamWeight = 1f;
                config.PunchWeight = 0f;
                Check(under == 0 && !damage.Dead, $"player next to the body during combos never ends up under the boss: {under} frames, boss {worst:F2} m above, combos {combos}",
                    "0 frames");
                Check(flips <= 4, $"boss does not jitter against the player: {flips} back-and-forth flips", "<= 4");
            }

            // 4. Удар кулаком парируется: урона нет, шкала копится. Сначала кадр удара кулаком без блока.
            config.SlamWeight = 0f;
            config.PunchWeight = 1f;
            var punchShot = false;
            for (float iEnd = Now + 12f, i = 0; Now < iEnd && !punchShot; i++)
            {
                Heal();
                if (brain.State == BossState.Rest || brain.State == BossState.Approach)
                    Place(2.3f);
                if (brain.State == BossState.Punch && brain.StepPhase == BossStepPhase.Hold)
                {
                    punchShot = true;
                    Shot(brain.StepHand == 0 ? "3_punch_left" : "3_punch_right");
                }

                yield return 1;
            }

            for (float iEnd = Now + 8f, i = 0; Now < iEnd && brain.State == BossState.Punch; i++)
            {
                Heal();
                yield return 1;
            }

            var parried = false;
            var poiseBefore = 0f;
            for (float fEnd = Now + 20f, f = 0; Now < fEnd && !parried; f++)
            {
                Heal();
                if (brain.State == BossState.Rest || brain.State == BossState.Approach)
                    Place(2.3f);
                if (brain.State == BossState.Punch && brain.InParryWindow(0f))
                {
                    poiseBefore = brain.Poise.Current;
                    Face(boss.transform.position);
                    input.ScriptHold(GameAction.Secondary, true);
                    yield return 2;
                    parried = brain.StepPhase == BossStepPhase.Deflected || brain.State == BossState.Stunned;
                    input.ScriptHold(GameAction.Secondary, false);
                    if (parried)
                        Shot("3_punch_parried");
                }

                yield return 1;
            }

            Check(parried, $"punch parried: {brain.State} / {brain.StepPhase}", "Deflected or Stunned");
            Check(brain.Poise.Current > poiseBefore || brain.State == BossState.Stunned, $"parry fills the stun bar: {brain.Poise.Current:F0}", "> before");

            // 5. Игрок далеко — прыжок.
            for (float iEnd = Now + 8f, i = 0; Now < iEnd && brain.State != BossState.Rest; i++)
            {
                Heal();
                yield return 1;
            }

            Place(config.Jump.MinDistance + 2f);
            var jumped = false;
            for (float fEnd = Now + 8f, f = 0; Now < fEnd && !jumped; f++)
            {
                Heal();
                jumped = brain.State == BossState.JumpAir;
                yield return 1;
            }

            Check(jumped, $"boss jumps at a far player: {brain.State}", "JumpAir");
            yield return 0.3f;
            Shot("4_jump");

            // 5б. Игрок под боссом, когда тот опускается: тело выталкивает его, а не вдавливает в пол (раньше — смерть в воде).
            for (float wEnd = Now + 2f, w = 0; Now < wEnd && brain.State == BossState.JumpAir && brain.StateProgress < 0.6f; w++)
            {
                Heal();
                yield return 1;
            }

            if (brain.State == BossState.JumpAir)
            {
                var floorY = player.transform.position.y;
                var b0 = boss.transform.position;
                player.Teleport(new Vector3(b0.x, floorY, b0.z), 0f);
                var minY = floorY;
                // До конца серии прыжков: каждый следующий целится в игрока, который стоит рядом.
                var landings = 0;
                var wasLand = false;
                for (float wEnd = Now + 7f, w = 0; Now < wEnd && brain.State != BossState.Rest; w++)
                {
                    Heal();
                    minY = Mathf.Min(minY, player.transform.position.y);
                    var land = brain.State == BossState.JumpLand;
                    if (land && !wasLand)
                        landings++;
                    wasLand = land;
                    yield return 1;
                }

                Check(landings == config.Jump.Count, $"jump series: {landings} landings", config.Jump.Count.ToString());

                var outside = FlatDistance(player.transform.position, boss.transform.position) > 0.45f * config.BodySize;
                Check(!damage.Dead && minY > floorY - 0.3f && outside,
                    $"player under the landing boss is pushed out: dead {damage.Dead}, lowest {minY - floorY:F2} m, distance {FlatDistance(player.transform.position, boss.transform.position):F2}",
                    "alive, not below the floor, outside the body");
            }
            else
                Check(false, $"boss still in the air to test landing on the player: {brain.State}", "JumpAir");
            for (float iEnd = Now + 3f, i = 0; Now < iEnd && brain.State != BossState.Rest; i++)
            {
                Heal();
                yield return 1;
            }

            // 5в. Прыжок не уводит за арену и не проваливает тело сквозь пол (раньше: точка за стеной — посадка в пустоту,
            // точка в стене — тело застревало и падало сквозь пол).
            {
                var from = boss.transform.position;
                var floor = from.y;
                var edge = 24f - 0.45f * config.BodySize + 0.05f;
                foreach (var target in new[] { new Vector3(32f, floor, from.z), new Vector3(24.5f, floor, from.z), new Vector3(from.x, floor, 40f) })
                {
                    var land = boss.JumpLanding(from, target - from);
                    var inside = land.x > -0.05f && land.x < edge && land.z > -0.05f && land.z < edge;
                    Check(inside && Mathf.Abs(land.y - floor) < 0.2f && FlatDistance(land, from) > 3f,
                        $"jump toward {target.x:F1},{target.z:F1} lands inside the arena on the floor: {land.x:F2},{land.y:F2},{land.z:F2}",
                        $"inside 0..{edge:F2}, y {floor:F2}, not in place");
                }

                // Игрок на стене арены (за ней пустота): серия прыжков к нему — тело всё время внутри и на полу.
                Heal();
                player.Teleport(new Vector3(24.5f, 3f, from.z), -90f);
                var jumpedToWall = false;
                var maxX = float.MinValue;
                var lowest = float.MaxValue;
                var wallEnd = Now + 9f;
                for (float w = 0; Now < wallEnd; w++)
                {
                    Heal();
                    if (brain.State == BossState.JumpAir)
                        jumpedToWall = true;
                    var bp = boss.transform.position;
                    maxX = Mathf.Max(maxX, bp.x);
                    if (brain.State != BossState.JumpAir)
                        lowest = Mathf.Min(lowest, bp.y);
                    if (jumpedToWall && brain.State == BossState.Rest)
                        break;
                    yield return 1;
                }

                Shot("4b_jump_to_wall");
                Check(jumpedToWall, $"boss jumps at the player standing on the wall: {brain.State}", "JumpAir");
                Check(maxX < edge + 0.05f && lowest > floor - 0.3f,
                    $"jumping at the wall keeps the boss inside, on the floor: max x {maxX:F2}, lowest {lowest - floor:F2} m",
                    $"x < {edge:F2}, not below the floor");

                // Тело под полом (как после провала) — возвращается на последнее место на земле.
                Place(config.Jump.MinDistance - 1f);
                for (float iEnd = Now + 6f, i = 0; Now < iEnd && brain.State != BossState.Rest; i++)
                {
                    Heal();
                    yield return 1;
                }

                var before = boss.transform.position;
                boss.GetComponent<BoxMotor>().Teleport(before + Vector3.down * 3f);
                var recovered = false;
                for (float rEnd = Now + 3f, r = 0; Now < rEnd && !recovered; r++)
                {
                    Heal();
                    recovered = Mathf.Abs(boss.transform.position.y - floor) < 0.3f && boss.GetComponent<BoxMotor>().Grounded;
                    yield return 1;
                }

                Check(recovered, $"boss that fell under the floor comes back up: y {boss.transform.position.y - floor:F2} m", "on the floor");
                for (float iEnd = Now + 6f, i = 0; Now < iEnd && brain.State != BossState.Rest; i++)
                {
                    Heal();
                    yield return 1;
                }
            }

            // 6. Стан по полной шкале.
            // Шкала копится ударами: один удар с вкладом во всю шкалу.
            brain.HitHand(0, 1f, brain.Poise.Max / Mathf.Max(0.01f, config.HitPoiseMultiplier));

            yield return 0.3f;
            var stunned = brain.State == BossState.Stunned;
            Check(stunned || brain.Poise.Broken, $"full stun bar stuns the boss: {brain.State}", "Stunned");
            if (stunned)
            {
                Shot("5_stunned");
                CloseShot("c5_stunned_eyes", boss.transform.position + Vector3.up * config.BodySize * 0.5f, boss.FacingRotation * Vector3.forward, 6f);
            }

            // Трещины и сколы: руки и общий запас почти на исходе.
            brain.HitHand(0, config.HandHealth * 0.8f, 0f);
            brain.HitHand(1, config.HandHealth * 0.8f, 0f);
            yield return 0.3f;
            CloseShot("c6_cracked", boss.transform.position + Vector3.up * config.BodySize * 0.5f, boss.FacingRotation * Vector3.forward, 7f);

            // 7. Руки ломаются, остаётся одна, потом превращение.
            var left = boss.HandTransform(0);
            brain.HitHand(0, 100000f, 0f);
            yield return 0.2f;
            Check(!brain.HandAlive(0) && (left == null || !left.gameObject.activeSelf), "left hand breaks and falls apart");
            // Обломки руки падают на землю, а не зависают в воздухе.
            yield return 2.2f;
            var hanging = 0;
            var chips = 0;
            foreach (var chip in Object.FindObjectsByType<DebrisChip>(FindObjectsSortMode.None))
            {
                if (!chip.gameObject.activeInHierarchy || chip.Body == null || chip.Body.isKinematic)
                    continue;
                chips++;
                // Высоко и ни на чём не лежит (под ним пусто на полметра) — завис.
                if (chip.transform.position.y > boss.transform.position.y + 0.9f &&
                    !Physics.Raycast(chip.transform.position, Vector3.down, 0.5f, ~(1 << Debris.Layer), QueryTriggerInteraction.Ignore))
                    hanging++;
            }

            Check(hanging == 0, $"debris of the broken hand lies on the ground (or on something): {hanging} of {chips} hang in the air", "0");
            for (float iEnd = Now + 3f, i = 0; Now < iEnd && brain.State == BossState.HandBreak; i++)
            {
                Heal();
                yield return 1;
            }
            brain.HitHand(1, 100000f, 0f);
            for (float iEnd = Now + 3f, i = 0; Now < iEnd && brain.State != BossState.Transform; i++)
            {
                Heal();
                yield return 1;
            }
            Check(brain.Phase == 2 && brain.State == BossState.Transform, $"both hands broken — transformation: {brain.State}", "Transform");
            Check(MusicOverride.BossTheme == music.BossTheme(2), $"boss theme 2 plays: {MusicOverride.BossTheme}", music.BossTheme(2));
            // Стадии — части одной темы: вторая вступает с того же места, где звучит первая (кроссфейд в такт).
            // Звук идёт, только пока Play Mode не на паузе: под степпером (редактор в фоне) часы звука стоят — тогда
            // такт не проверить, остаётся заметка.
            var dspBefore = AudioSettings.dspTime;
            yield return 0.4f;
            audioRunning = AudioSettings.dspTime > dspBefore + 0.05;
            if (audioRunning)
            {
                var part1 = MusicSource(music.BossTheme(1));
                var part2 = MusicSource(music.BossTheme(2));
                var drift = part1 != null && part2 != null
                    ? Mathf.Abs((float)part1.timeSamples / part1.clip.frequency - (float)part2.timeSamples / part2.clip.frequency)
                    : -1f;
                Check(drift >= 0f && drift < 0.1f,
                    $"phase 2 music crossfades in time with phase 1: {(part1 != null ? part1.clip.name : "none")} / {(part2 != null ? part2.clip.name : "none")}, drift {drift:F3}s" +
                    (drift >= 0f && drift < 0.1f ? "" : " — " + AudioState()),
                    "both playing, drift < 0.1 s");
            }
            else
            {
                report.AppendLine("  note audio clock is stopped (Play Mode stepped while the editor is in the background) — music sync not checked");
            }

            foreach (var key in new[] { music.BossTheme(1), music.BossTheme(2) })
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Game/Sounds/" + key + ".wav");
                Check(clip != null && clip.channels == 2 && clip.loadType == AudioClipLoadType.Streaming,
                    $"boss music {key} imported as stereo streaming: {(clip != null ? clip.channels + " ch, " + clip.loadType : "none")}", "2 ch, Streaming");
            }

            yield return Mathf.Max(0f, config.TransformDuration * 0.8f - 0.4f);
            Shot("6_transform");
            for (float iEnd = Now + 8f, i = 0; Now < iEnd && brain.State != BossState.CrystalWindow; i++)
            {
                Heal();
                yield return 1;
            }

            Check(brain.CrystalAirborne, "crystal flies");
            BossPart crystal = null;
            foreach (var part in boss.GetComponentsInChildren<BossPart>())
                if (part.Kind == BossPartKind.Crystal)
                    crystal = part;
            Check(crystal != null && !crystal.Accepts("sword") && crystal.Accepts("shotgun"), "sword cannot reach the flying crystal, shotgun can");

            // 8. Залп: луч бьёт игрока без блока, парированный луч ранит ромб. Спираль пока выключена — у неё своя проверка ниже.
            var spiralWeight = config.Crystal.Spiral.Weight;
            var volleyWeight = config.Crystal.VolleyWeight;
            config.Crystal.Spiral.Weight = 0f;
            config.Crystal.VolleyWeight = 1f;
            Place(6f);
            Heal();
            input.ClearScripted();
            var gotHit = false;
            var reflectedHealth = brain.BodyHealth;
            var reflected = false;
            var ringHum = false;
            for (float fEnd = Now + 20f, f = 0; Now < fEnd && !(gotHit && reflected); f++)
            {
                if (!gotHit)
                {
                    if (brain.State == BossState.CrystalVolley && !ringHum)
                    {
                        // Луп кольца заведён (а если часы звука идут — и звучит).
                        var loop = GameObject.Find("Loop_boss.shards_loop");
                        var source = loop != null ? loop.GetComponent<AudioSource>() : null;
                        ringHum = source != null && source.clip != null && (!audioRunning || source.isPlaying);
                    }

                    if (brain.Phase == 2 && boss.Beams.Count > 0 && session.Vitals.Health.Current.Value < session.Vitals.Health.Max - 0.01f)
                    {
                        gotHit = true;
                        Shot("7_volley");
                        CloseShot("c7_crystal_volley", boss.CrystalCenter, boss.FacingRotation * Vector3.forward, 8f);
                    }

                    yield return 1;
                    continue;
                }

                Heal();
                foreach (var beam in boss.Beams)
                {
                    if (beam == null || beam.Reflected || !beam.InParryWindow(0f))
                        continue;
                    Face(beam.transform.position);
                    reflectedHealth = brain.BodyHealth;
                    input.ScriptHold(GameAction.Secondary, true);
                    break;
                }

                yield return 1;
                if (input != null && brain.BodyHealth < reflectedHealth - 0.01f)
                    reflected = true;
                if (f % 12 == 0)
                    input.ScriptHold(GameAction.Secondary, false);
            }

            input.ScriptHold(GameAction.Secondary, false);
            Check(gotHit, "a beam hits the player without a block");
            Check(ringHum, "the shard ring hums while it spins (boss.shards_loop)" + (ringHum ? "" : " — " + AudioState()));
            Check(reflected, $"a parried beam flies back and damages the crystal: {brain.BodyHealth:F0}", $"< {reflectedHealth:F0}");

            // 8б. Спираль: ромб опускается, ложится на бок, 15 с крутится и стреляет зелёными снарядами с обоих концов.
            config.Crystal.Spiral.Weight = 1f;
            config.Crystal.VolleyWeight = 0f;
            foreach (var e in SpiralChecks())
                yield return e;
            config.Crystal.Spiral.Weight = spiralWeight;
            config.Crystal.VolleyWeight = volleyWeight;

            IEnumerable SpiralChecks()
            {
                var sc = config.Crystal.Spiral;
                for (float iEnd = Now + config.Crystal.Window + 25f, i = 0; Now < iEnd && brain.State != BossState.CrystalSpiralDown; i++)
                {
                    Heal();
                    yield return 1;
                }

                Check(brain.State == BossState.CrystalSpiralDown, $"after the window the crystal starts the spiral: {brain.State}", "CrystalSpiralDown");
                if (brain.State != BossState.CrystalSpiralDown)
                    yield break;
                Place(5.5f);
                Heal();
                yield return sc.Lower * 0.6f;
                var crystalUp = boss.transform.Find("Crystal").up;
                Check(crystalUp.y > 0.95f && boss.CrystalCenter.y < boss.transform.position.y + config.Crystal.HoverHeight - 0.3f,
                    $"it first comes down upright: up.y {crystalUp.y:F2}, height {boss.CrystalCenter.y - boss.transform.position.y:F2}", "upright, lower than hover");
                for (float iEnd = Now + sc.Lower + sc.Tilt + 2f, i = 0; Now < iEnd && brain.State != BossState.CrystalSpiral; i++)
                    yield return 1;
                yield return 0.15f;
                crystalUp = boss.transform.Find("Crystal").up;
                var height = boss.CrystalCenter.y - boss.transform.position.y;
                Check(brain.State == BossState.CrystalSpiral && Mathf.Abs(crystalUp.y) < 0.1f && Mathf.Abs(height - sc.Height) < 0.2f,
                    $"then it lies on its side low above the ground: {brain.State}, up.y {crystalUp.y:F2}, height {height:F2}", $"CrystalSpiral, up.y≈0, height≈{sc.Height}");
                Check(crystal != null && crystal.Accepts("sword"), "the lying crystal can be hit with the sword");
                CloseShot("c9_spiral_lying", boss.CrystalCenter, boss.FacingRotation * Vector3.forward, 7f);

                // Стреляют все концы: залп крестом (длинные концы — в противоположные стороны, боковые — поперёк), снаряды опускаются на высоту полёта.
                yield return 1.2f;
                var shots = boss.SpiralShots;
                var ends = sc.ShotEnds;
                var cross = false;
                // Последний залп: снаряды, разбившиеся о стены арены, убираются из списка и сдвигают группы — берём хвост списка.
                for (int a = Mathf.Max(0, shots.Count - ends); a + ends - 1 < shots.Count; a += ends)
                {
                    if (shots[a] == null || shots[a + 1] == null)
                        continue;
                    var ok = Vector3.Dot(shots[a].Direction, shots[a + 1].Direction) < -0.95f;
                    if (ends == 4)
                        ok &= shots[a + 2] != null && shots[a + 3] != null && Mathf.Abs(Vector3.Dot(shots[a].Direction, shots[a + 2].Direction)) < 0.1f &&
                              Vector3.Dot(shots[a + 2].Direction, shots[a + 3].Direction) < -0.95f;
                    cross |= ok;
                }

                var fired = brain.SpiralFired * ends;
                Check(fired >= ends * 3 && cross, $"shots fly out of {ends} ends: {fired} fired, {shots.Count} in the air", $">= {ends * 3}, {(ends == 4 ? "a cross" : "back to back")}");
                var low = 0;
                foreach (var shot in shots)
                    if (shot != null && Mathf.Abs(shot.transform.position.y - (boss.transform.position.y + sc.ShotHeight)) < 0.15f)
                        low++;
                Check(low > 0, $"shots settle at flight height {sc.ShotHeight}: {low}", "> 0");

                // Без блока снаряд попадает.
                var before = session.Vitals.Health.Current.Value;
                var hit = false;
                for (float iEnd = Now + 6f, i = 0; Now < iEnd && !hit; i++)
                {
                    hit = session.Vitals.Health.Current.Value < before - 0.01f;
                    yield return 1;
                }

                Check(hit, $"a spiral shot hits the player without a block: {session.Vitals.Health.Current.Value:F0}/{before:F0}", "damaged");
                SpiralTopShot("9a_spiral_top_first_half");
                Shot("9b_spiral_game_camera");

                // Под блоком снаряд гасится: урона нет, тратится выносливость.
                Heal();
                Face(boss.transform.position);
                input.ScriptHold(GameAction.Secondary, true);
                yield return 0.2f;
                before = session.Vitals.Health.Current.Value;
                var stamina = session.Stamina.Current.Value;
                var blocked = false;
                for (float iEnd = Now + 6f, i = 0; Now < iEnd && !blocked && brain.State == BossState.CrystalSpiral; i++)
                {
                    Face(boss.transform.position);
                    blocked = combat.Blocking && session.Stamina.Current.Value < stamina - 0.5f;
                    yield return 1;
                }

                var unhurt = session.Vitals.Health.Current.Value >= before - 0.01f;
                input.ScriptHold(GameAction.Secondary, false);
                Check(blocked && unhurt, $"the shield blocks a spiral shot: stamina {session.Stamina.Current.Value:F0}/{stamina:F0}, health {session.Vitals.Health.Current.Value:F0}/{before:F0}",
                    "stamina spent, no damage");

                // Вращение меняет направление на середине.
                var spinBefore = brain.SpinSpeed;
                for (float iEnd = Now + sc.Duration, i = 0; Now < iEnd && brain.State == BossState.CrystalSpiral && brain.StateTime < sc.ReverseAt * sc.Duration + sc.ReverseBlend + 0.5f; i++)
                {
                    Heal();
                    yield return 1;
                }

                Check(sc.ReverseAt <= 0f || sc.ReverseAt >= 1f || Mathf.Sign(brain.SpinSpeed) != Mathf.Sign(spinBefore),
                    $"spin turns around halfway: {spinBefore:F0} → {brain.SpinSpeed:F0} °/s", "opposite sign");
                yield return 2.5f;
                SpiralTopShot("9c_spiral_top_after_turn");

                for (float iEnd = Now + sc.Duration + 2f, i = 0; Now < iEnd && brain.State == BossState.CrystalSpiral; i++)
                {
                    Heal();
                    yield return 1;
                }

                Check(brain.SpiralFired == sc.Shots, $"pairs fired over the whole spiral: {brain.SpiralFired}", sc.Shots.ToString());
                Check(brain.State == BossState.CrystalSpiralUp, $"after {sc.Duration} s it stands up: {brain.State}", "CrystalSpiralUp");
                for (float iEnd = Now + sc.Tilt + sc.Rise + 2f, i = 0; Now < iEnd && brain.State != BossState.CrystalWindow; i++)
                {
                    Heal();
                    yield return 1;
                }

                yield return 0.2f;
                crystalUp = boss.transform.Find("Crystal").up;
                height = boss.CrystalCenter.y - boss.transform.position.y;
                Check(brain.State == BossState.CrystalWindow && crystalUp.y > 0.95f && height > config.Crystal.HoverHeight - 0.5f && brain.CrystalAirborne,
                    $"and rises back into the air: {brain.State}, up.y {crystalUp.y:F2}, height {height:F2}", "CrystalWindow, upright, at hover height");
            }

            // Кадр сверху: вся арена вокруг босса, видна спираль снарядов.
            void SpiralTopShot(string name)
            {
                var main = Camera.main;
                if (main == null)
                    return;
                var go = new GameObject("BossTopCamera");
                var cam = go.AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.orthographic = true;
                cam.orthographicSize = 11f;
                cam.ResetCullingMatrix();
                go.transform.position = boss.transform.position + Vector3.up * 30f;
                go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                cam.nearClipPlane = 0.3f;
                cam.farClipPlane = 80f;
                Render(name, cam);
                Object.DestroyImmediate(go);
            }

            // Уголки ромба отваливаются по мере урона.
            if (art != null && art.HasCrystal)
            {
                brain.HitBody(brain.BodyHealth * 0.6f, 0f);
                yield return 0.3f;
                var tip = boss.transform.Find("Crystal/Mesh/Tip2");
                Check(tip != null && !tip.gameObject.activeSelf, "crystal corners chip off as it loses health");
                CloseShot("c8_crystal_chipped", boss.CrystalCenter, boss.FacingRotation * Vector3.forward, 7f);
            }

            // 9. Победа: ромб разбит — награда на земле, бой окончен, музыка у костра возвращается.
            var explodeAt = boss.CrystalCenter;
            brain.HitBody(100000f, 0f);
            for (float iEnd = Now + 3f, i = 0; Now < iEnd && brain.State != BossState.Dead; i++)
            {
                Heal();
                yield return 1;
            }

            yield return 2;
            CloseShot("c9_explosion", explodeAt, boss.FacingRotation * Vector3.forward, 9f);
            yield return 0.3f;
            Shot("8_dying");
            for (float iEnd = Now + 4f, i = 0; Now < iEnd && brain.State != BossState.Dead; i++)
            {
                Heal();
                yield return 1;
            }
            yield return 0.5f;
            Check(brain.State == BossState.Dead, $"boss is defeated: {brain.State}", "Dead");
            Check(session.DefeatedBosses.Contains(boss.Id), "victory is stored for the save");
            Check(GameObject.Find("Pickup_" + config.Drop) != null, $"drop lies on the ground: Pickup_{config.Drop}");
            Check(MusicOverride.BossTheme == null && !boss.Bar.Visible, "boss theme and bar are gone");

            // Звуки боя (Sounds/BossBattle) прозвучали по своим событиям.
            CollectHeard();
            var missing = new List<string>();
            foreach (var id in new[] { "boss.wake", "boss.step", "boss.windup", "boss.slam", "boss.hurt", "boss.stun", "boss.transition", "boss.shot", "boss.death" })
                if (!heard.Contains(id))
                    missing.Add(id);
            Check(missing.Count == 0, $"boss fight sounds played ({9 - missing.Count}/9){(missing.Count > 0 ? ", missing: " + string.Join(", ", missing) : "")}", "all 9");

            // Награда: зелёный осколок подбирается сценой подбора (как фласка); раскрытие зон босса — по его подбору.
            var drop = GameObject.Find("Pickup_" + config.Drop);
            var dropPickup = drop != null ? drop.GetComponent<Pickup>() : null;
            if (dropPickup != null)
            {
                Check(!session.PickedItems.Contains(boss.Id + ":drop"), "the drop is not counted as picked before the player takes it");
                var to = drop.transform.position - player.transform.position;
                to.y = 0f;
                var stand = drop.transform.position - (to.sqrMagnitude > 0.01f ? to.normalized : Vector3.forward) * 1.1f;
                player.Teleport(new Vector3(stand.x, drop.transform.position.y, stand.z), 0f);
                yield return 0.3f;
                for (float iEnd = Now + 2f, i = 0; Now < iEnd && !player.Grounded; i++)
                    yield return 1;
                Face(drop.transform.position);
                yield return 0.2f;
                var shardsBefore = session.Inventory.CountOf(config.Drop);
                input.ScriptPress(GameAction.Interact);
                yield return 2;
                Check(PickupSequence.Playing, "F on the green shard starts the pickup scene (like a flask)", "PickupSequence.Playing");
                // Кадр, когда осколок поднялся и висит перед персонажем (сцена идёт по реальному времени).
                var scene = player.GetComponent<PickupSequence>();
                for (float iEnd = Now + 10f, i = 0; Now < iEnd && PickupSequence.Playing && scene != null &&
                                                         scene.Elapsed < scene.Config.Item.RiseEnd; i++)
                    yield return 1;
                Shot("10_shard_pickup");
                for (float iEnd = Now + 10f, i = 0; Now < iEnd && PickupSequence.Playing; i++)
                    yield return 1;
                Check(!PickupSequence.Playing && session.Inventory.CountOf(config.Drop) == shardsBefore + 1,
                    $"the green shard is in the inventory after the scene: {session.Inventory.CountOf(config.Drop)}", (shardsBefore + 1).ToString());
                Check(session.PickedItems.Contains(boss.Id + ":drop"), "the picked shard is stored for the save (reveals the boss zones)");
            }
            else
            {
                Check(false, "green shard pickup found", "Pickup_" + config.Drop);
            }
            player.Teleport(new Vector3(13.5f, 0f, 1.5f), 0f);
            yield return 0.3f;
            Check(!MusicOverride.Quiet, "music returns at the bonfire after the victory");
            Shot("9_victory");
            input.ClearScripted();
            yield return 2;
        }
    }
}
