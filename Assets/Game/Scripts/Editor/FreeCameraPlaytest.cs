using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон экспериментальной свободной камеры (настройка «Свободное вращение камеры», <see cref="CameraRig"/>) на
    /// карте VoxelLevels/BridgeTest. Проверки: выключенная — шаг ровно 90°; включённая — пока держат поворот, угол растёт
    /// плавно и не кратен 90°, отпустили — встаёт; скорость 100% крутит быстрее; инверсия меняет направление; при фиксации на враге камера уходит за спину
    /// игроку, а поворот её не крутит; выключение возвращает ближайший из четырёх углов. Звук выключен на время прогона.
    /// Меню: ColorsAction → Debug → Run Free Camera Playtest (fresh). Итог — <c>Logs/free_camera_playtest_result.txt</c>.
    /// </summary>
    public static class FreeCameraPlaytest
    {
        private const string Level = "VoxelLevels/BridgeTest";
        private const string MutedKey = "ColorsAction.FreeCameraPlaytest.WasMuted";

        private static IEnumerator routine;
        private static int waitUntil;
        private static float waitUntilTime;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("FreeCameraPlaytest", "free_camera_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Free Camera Playtest (fresh)")]
        public static void RunFresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Free camera playtest: Play Mode is already running — stop it first");
                return;
            }

            LaunchOptionsStore.NextRunOverride = new LaunchOptions
            {
                Enabled = true,
                SkipMainMenu = true,
                Level = Level,
                Weapons = new List<StartWeapon> { new StartWeapon { Item = "shotgun" } },
                SaveFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "FreeCameraPlaytestSave"))
            };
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
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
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
                Debug.LogWarning("Free camera playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
            routine = Sequence();
            waitUntil = 0;
            waitUntilTime = 0f;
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

            if (Time.frameCount == lastFrame || Time.frameCount < waitUntil || Time.time < waitUntilTime)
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
                waitUntilTime = Time.time + seconds;
            if (more)
                return;
            routine = null;
            EditorApplication.update -= Tick;
            Object.FindAnyObjectByType<GameInput>()?.ClearScripted();
            result.Finish();
            var failures = result.Failures;
            LastReport = (failures == 0 ? $"FREE CAMERA PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"FREE CAMERA PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\n";
            if (failures == 0)
                Debug.Log(LastReport);
            else
                Debug.LogError(LastReport);
            // Прогон сам выходит из Play Mode: редактор свободен, звук возвращается как был.
            EditorApplication.ExitPlaymode();
        }

        private static void Check(bool ok, string what, string expected = null)
        {
            result.Add(ok, what, expected);
            report.AppendLine((ok ? "  ok   " : "  FAIL ") + what);
        }

        private static void SetSettings(bool free, bool invert, float speed = ColorsAction.Settings.GameSettings.DefaultCameraSpeed)
        {
            var s = GamePlatform.Current.Clone();
            // Свободная камера — пресет «Удобный», фиксированная — «Классический».
            s.PadScheme = free ? ColorsAction.Settings.PadScheme.Alternative : ColorsAction.Settings.PadScheme.Main;
            s.InvertCamera = invert;
            // Ожидания в прогоне — в кадрах по 60 к/с: без лимита (V-Sync в редакторе не держит кадры) 6 кадров — миг.
            s.VSync = false;
            s.FrameRateLimit = 60;
            s.CameraSpeed = speed;
            new GamePlatform().ApplySettings(s, false);
        }

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var rig = Object.FindAnyObjectByType<CameraRig>();
            bootstrap.SkipMainMenu();
            yield return 30; // 0.5 с при 60 к/с
            var original = GamePlatform.Current.Clone();

            player.Teleport(new Vector3(5.5f, 0f, 3.5f), 90f);
            input.ClearScripted();
            SetSettings(false, false);
            yield return 30; // 0.5 с при 60 к/с

            // 1. Выключено — как раньше: нажатие поворачивает ровно на 90°.
            // Ожидание — в кадрах (под степпером Time.time скачет между кадрами). Твин 90° идёт по реальному времени — под степпером оно почти стоит, проверяем целевой угол.
            var y0 = rig.TargetYaw;
            input.ScriptPress(GameAction.CameraRight);
            yield return 36; // 0.6 с при 60 к/с
            var d = Mathf.DeltaAngle(y0, rig.TargetYaw);
            Check(Mathf.Abs(d - 90f) < 0.5f, $"off: one press turns exactly 90°: {d:F1}", "90");

            // 2. Включено — держим поворот 0.5 с: угол растёт плавно, не на шаг 90°.
            SetSettings(true, false);
            yield return 12; // 0.2 с при 60 к/с
            y0 = rig.Yaw;
            var f0 = Time.frameCount;
            var t0 = Time.time;
            var u0 = Time.unscaledTime;
            input.ScriptHold(GameAction.CameraRight, true);
            yield return 6; // 0.1 с при 60 к/с
            report.AppendLine($"  info frames {Time.frameCount - f0}, time {Time.time - t0:F3}, unscaled {Time.unscaledTime - u0:F3}, dt {Time.deltaTime:F4}, scale {Time.timeScale}, capture {Time.captureDeltaTime:F4}, stepper {PlayModeStepper.Enabled}, focused {UnityEditorInternal.InternalEditorUtility.isApplicationActive}");
            var mid = Mathf.DeltaAngle(y0, rig.Yaw);
            yield return 24; // 0.4 с при 60 к/с
            var held = Mathf.DeltaAngle(y0, rig.Yaw);
            input.ScriptHold(GameAction.CameraRight, false);
            Check(mid > 0.5f && mid < held, $"on: turn grows while held: {mid:F1}° after 0.1 s, {held:F1}° after 0.5 s", "growing");
            Check(held > 20f && held < 80f, $"on: 0.5 s of holding turns smoothly, not a 90° step: {held:F1}°", "20..80");
            yield return 30; // 0.5 с при 60 к/с
            var stop = rig.Yaw;
            yield return 18; // 0.3 с при 60 к/с
            Check(Mathf.Abs(Mathf.DeltaAngle(stop, rig.Yaw)) < 0.5f, $"on: released — camera stays: drift {Mathf.DeltaAngle(stop, rig.Yaw):F2}°", "< 0.5");
            var r = Mathf.Repeat(rig.Yaw - 45f, 90f);
            Check(Mathf.Min(r, 90f - r) > 2f, $"on: stops between the four angles: {rig.Yaw:F1}°", "not 45 + k·90");

            // 2б. Скорость 100% из настроек — тот же поворот за то же время заметно больше (×2.5 к 40%).
            SetSettings(true, false, 1f);
            yield return 6; // 0.1 с при 60 к/с
            y0 = rig.Yaw;
            input.ScriptHold(GameAction.CameraRight, true);
            yield return 30; // 0.5 с при 60 к/с
            var fast = Mathf.DeltaAngle(y0, rig.Yaw);
            input.ScriptHold(GameAction.CameraRight, false);
            Check(fast > held * 2f, $"speed 100%: 0.5 s of holding turns {fast:F1}° vs {held:F1}° at 40%", "> ×2");
            yield return 30; // 0.5 с при 60 к/с

            // 3. Инверсия — та же кнопка крутит в другую сторону.
            SetSettings(true, true);
            yield return 6; // 0.1 с при 60 к/с
            y0 = rig.Yaw;
            input.ScriptHold(GameAction.CameraRight, true);
            yield return 24; // 0.4 с при 60 к/с
            input.ScriptHold(GameAction.CameraRight, false);
            d = Mathf.DeltaAngle(y0, rig.Yaw);
            Check(d < -10f, $"on + invert: the same button turns the other way: {d:F1}°", "< -10");
            SetSettings(true, false);
            yield return 30; // 0.5 с при 60 к/с

            // 4. Фиксация на враге сбоку: камера уходит за спину игроку (смотрит на цель), поворот её не крутит.
            var parent = Object.FindAnyObjectByType<LevelBuilder>()?.transform ?? bootstrap.transform;
            var deformer = player.Deformer;
            var mesh = deformer.SourceMesh != null ? deformer.SourceMesh : deformer.GetComponent<MeshFilter>().sharedMesh;
            var materials = deformer.GetComponent<Renderer>().sharedMaterials;
            var enemy = EnemyController.Spawn("club_cube", new Vector3(8.5f, 0f, 3.5f), 270f, parent, bootstrap, mesh, materials, null, 0.01f);
            enemy.name = "Enemy_FreeCamTarget";
            yield return 18; // 0.3 с при 60 к/с
            var lockOn = player.LockOn;
            lockOn.Release();
            input.ScriptPress(GameAction.LockOn);
            yield return 12; // 0.2 с при 60 к/с
            Check(lockOn.Target == enemy, $"locked on the enemy: {(lockOn.Target != null ? lockOn.Target.name : "none")}", enemy.name);
            input.ScriptHold(GameAction.CameraLeft, true);
            yield return 90; // 1.5 с при 60 к/с
            input.ScriptHold(GameAction.CameraLeft, false);
            var to = enemy.transform.position - player.transform.position;
            var wantYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            d = Mathf.DeltaAngle(wantYaw, rig.Yaw);
            Check(Mathf.Abs(d) < 8f, $"locked: camera looks at the target from behind the player: yaw {rig.Yaw:F1}°, to target {wantYaw:F1}°", "within 8°");
            lockOn.Release();
            yield return 12; // 0.2 с при 60 к/с

            // 5. Выключили — камера встаёт на ближайший из четырёх углов.
            input.ScriptHold(GameAction.CameraRight, true);
            yield return 12; // 0.2 с при 60 к/с
            input.ScriptHold(GameAction.CameraRight, false);
            yield return 18; // 0.3 с при 60 к/с
            SetSettings(false, false);
            yield return 36; // 0.6 с при 60 к/с
            var off = Mathf.Repeat(rig.TargetYaw, 90f) - 45f;
            Check(Mathf.Abs(off) < 0.5f, $"off again: heads back to one of the four angles: {rig.TargetYaw:F1}° (from {rig.Yaw:F1}°)", "45 + k·90");

            new GamePlatform().ApplySettings(original, false);
        }
    }
}
