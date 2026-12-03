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
    /// плавно и не кратен 90°, отпустили — встаёт; инверсия меняет направление; при фиксации на враге камера уходит за спину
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

        private static void SetSettings(bool free, bool invert)
        {
            var s = GamePlatform.Current.Clone();
            s.FreeCamera = free;
            s.InvertCamera = invert;
            new GamePlatform().ApplySettings(s, false);
        }

        private static IEnumerator Sequence()
        {
            var input = Object.FindAnyObjectByType<GameInput>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var rig = Object.FindAnyObjectByType<CameraRig>();
            bootstrap.SkipMainMenu();
            yield return 0.5f;
            var original = GamePlatform.Current.Clone();

            player.Teleport(new Vector3(5.5f, 0f, 3.5f), 90f);
            input.ClearScripted();
            SetSettings(false, false);
            yield return 0.5f;

            // 1. Выключено — как раньше: нажатие поворачивает ровно на 90°.
            // Твин 90° идёт по реальному времени — под степпером оно почти стоит, проверяем целевой угол.
            var y0 = rig.TargetYaw;
            input.ScriptPress(GameAction.CameraRight);
            yield return 0.6f;
            var d = Mathf.DeltaAngle(y0, rig.TargetYaw);
            Check(Mathf.Abs(d - 90f) < 0.5f, $"off: one press turns exactly 90°: {d:F1}", "90");

            // 2. Включено — держим поворот 0.5 с: угол растёт плавно, не на шаг 90°.
            SetSettings(true, false);
            yield return 0.2f;
            y0 = rig.Yaw;
            input.ScriptHold(GameAction.CameraRight, true);
            yield return 0.1f;
            var mid = Mathf.DeltaAngle(y0, rig.Yaw);
            yield return 0.4f;
            var held = Mathf.DeltaAngle(y0, rig.Yaw);
            input.ScriptHold(GameAction.CameraRight, false);
            Check(mid > 0.5f && mid < held, $"on: turn grows while held: {mid:F1}° after 0.1 s, {held:F1}° after 0.5 s", "growing");
            Check(held > 20f && held < 80f, $"on: 0.5 s of holding turns smoothly, not a 90° step: {held:F1}°", "20..80");
            yield return 0.5f;
            var stop = rig.Yaw;
            yield return 0.3f;
            Check(Mathf.Abs(Mathf.DeltaAngle(stop, rig.Yaw)) < 0.5f, $"on: released — camera stays: drift {Mathf.DeltaAngle(stop, rig.Yaw):F2}°", "< 0.5");
            var r = Mathf.Repeat(rig.Yaw - 45f, 90f);
            Check(Mathf.Min(r, 90f - r) > 2f, $"on: stops between the four angles: {rig.Yaw:F1}°", "not 45 + k·90");

            // 3. Инверсия — та же кнопка крутит в другую сторону.
            SetSettings(true, true);
            yield return 0.1f;
            y0 = rig.Yaw;
            input.ScriptHold(GameAction.CameraRight, true);
            yield return 0.4f;
            input.ScriptHold(GameAction.CameraRight, false);
            d = Mathf.DeltaAngle(y0, rig.Yaw);
            Check(d < -10f, $"on + invert: the same button turns the other way: {d:F1}°", "< -10");
            SetSettings(true, false);
            yield return 0.5f;

            // 4. Фиксация на враге сбоку: камера уходит за спину игроку (смотрит на цель), поворот её не крутит.
            var parent = Object.FindAnyObjectByType<LevelBuilder>()?.transform ?? bootstrap.transform;
            var deformer = player.Deformer;
            var mesh = deformer.SourceMesh != null ? deformer.SourceMesh : deformer.GetComponent<MeshFilter>().sharedMesh;
            var materials = deformer.GetComponent<Renderer>().sharedMaterials;
            var enemy = EnemyController.Spawn("club_cube", new Vector3(8.5f, 0f, 3.5f), 270f, parent, bootstrap, mesh, materials, null, 0.01f);
            enemy.name = "Enemy_FreeCamTarget";
            yield return 0.3f;
            var lockOn = player.LockOn;
            lockOn.Release();
            input.ScriptPress(GameAction.LockOn);
            yield return 0.2f;
            Check(lockOn.Target == enemy, $"locked on the enemy: {(lockOn.Target != null ? lockOn.Target.name : "none")}", enemy.name);
            input.ScriptHold(GameAction.CameraLeft, true);
            yield return 1.5f;
            input.ScriptHold(GameAction.CameraLeft, false);
            var to = enemy.transform.position - player.transform.position;
            var wantYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            d = Mathf.DeltaAngle(wantYaw, rig.Yaw);
            Check(Mathf.Abs(d) < 8f, $"locked: camera looks at the target from behind the player: yaw {rig.Yaw:F1}°, to target {wantYaw:F1}°", "within 8°");
            lockOn.Release();
            yield return 0.2f;

            // 5. Выключили — камера встаёт на ближайший из четырёх углов.
            input.ScriptHold(GameAction.CameraRight, true);
            yield return 0.2f;
            input.ScriptHold(GameAction.CameraRight, false);
            yield return 0.3f;
            SetSettings(false, false);
            yield return 0.6f;
            var off = Mathf.Repeat(rig.TargetYaw, 90f) - 45f;
            Check(Mathf.Abs(off) < 0.5f, $"off again: heads back to one of the four angles: {rig.TargetYaw:F1}° (from {rig.Yaw:F1}°)", "45 + k·90");

            new GamePlatform().ApplySettings(original, false);
        }
    }
}
