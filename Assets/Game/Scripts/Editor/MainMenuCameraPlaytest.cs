using System.Collections;
using System.Text;
using ColorsAction.States;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Автопрогон перехода из главного меню в игру: «Начать игру», и сразу персонаж идёт вбок (стик / WSAD).
    /// Пока камера возвращается из кадра меню (<see cref="MainMenuStage"/>), она не должна раскручиваться вслед за
    /// поворотом персонажа, а после перехода стоит на обычном угле <see cref="CameraRig.Yaw"/>.
    /// Нужен запуск с главным меню (LaunchOptions.SkipMainMenu выкл.), Play Mode только что запущен.
    /// Меню: ColorsAction → Debug → Run Main Menu Camera Playtest. Итог — <c>Logs/menu_camera_playtest_result.txt</c>.
    /// </summary>
    public static class MainMenuCameraPlaytest
    {
        private static IEnumerator routine;
        private static int waitUntil;
        private static int lastFrame;
        private static readonly StringBuilder report = new StringBuilder();
        private static readonly PlaytestResultFile result = new PlaytestResultFile("MainMenuCameraPlaytest", "menu_camera_playtest_result.txt");

        public static string LastReport { get; private set; } = "not run";

        [MenuItem("ColorsAction/Debug/Run Main Menu Camera Playtest")]
        public static void Run()
        {
            if (!EditorApplication.isPlaying)
            {
                Debug.LogWarning("Menu camera playtest: enter Play Mode first");
                return;
            }

            if (!UnityEditorInternal.InternalEditorUtility.isApplicationActive)
                PlayModeStepper.Enable();
            report.Clear();
            result.Begin();
            LastReport = "running";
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
            LastReport = (failures == 0 ? $"MENU CAMERA PLAYTEST PASSED {result.Total}/{result.Total}\n" : $"MENU CAMERA PLAYTEST FAILED ({failures}/{result.Total})\n")
                         + report + $"result file: {result.Path}\n";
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

        private static IEnumerator Sequence()
        {
            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            var fsm = bootstrap.Host.States;
            var input = Object.FindAnyObjectByType<GameInput>();
            var rig = Object.FindAnyObjectByType<CameraRig>();
            var stage = Object.FindAnyObjectByType<MainMenuStage>();
            yield return 30;

            var menu = fsm.Current as MainMenuState;
            Check(menu != null && stage != null, $"game starts in the main menu: {fsm.Current?.GetType().Name}", "MainMenuState");
            if (menu == null || stage == null)
                yield break;

            var cam = Camera.main.transform;
            menu.StartGame();
            // Идём вбок всё время перехода: раньше камера крутилась за поворотом персонажа без конца.
            input.ScriptedMove = new Vector2(1f, 0f);
            var last = cam.eulerAngles.y;
            var turned = 0f;
            var frames = 0;
            while (stage.Weight > 0f && frames < 600)
            {
                yield return 1;
                frames++;
                var now = cam.eulerAngles.y;
                turned += Mathf.Abs(Mathf.DeltaAngle(last, now));
                last = now;
            }

            // После перехода ещё секунду идём: камера стоит на угле игры.
            for (var i = 0; i < 60; i++)
            {
                yield return 1;
                var now = cam.eulerAngles.y;
                turned += Mathf.Abs(Mathf.DeltaAngle(last, now));
                last = now;
            }

            input.ScriptedMove = null;
            Check(stage.Weight <= 0f, $"menu blend finished: weight={stage.Weight:F2}, frames={frames}", "weight 0");
            // Из кадра меню (лицо персонажа) к обычному углу — не больше пол-оборота плюс покачивание.
            Check(turned < 230f, $"camera did not spin during the blend: turned={turned:F0}°", "total turn < 230°");
            var off = Mathf.Abs(Mathf.DeltaAngle(cam.eulerAngles.y, rig.Yaw));
            Check(off < 2f, $"camera ends at the gameplay yaw: camera={cam.eulerAngles.y:F1}, rig={rig.Yaw:F1}", "within 2°");
        }
    }
}
