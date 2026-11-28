using UnityEngine;
using UnityEngine.InputSystem;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Вибрация геймпада с учётом настройки «Вибрация» (<see cref="GamePlatform.Current"/>): <see cref="Play"/> включает
    /// моторы на время, сам компонент их выключает. Создаётся бутстрапом. Пока вибрирует только переключатель в настройках.
    /// </summary>
    public sealed class Rumble : MonoBehaviour
    {
        private static Rumble instance;
        private float stopAt = -1f;
        private Gamepad pad;

        /// <summary>Вибрация: низкочастотный и высокочастотный моторы 0..1 на <paramref name="seconds"/> секунд реального времени.</summary>
        public static void Play(float low, float high, float seconds)
        {
            if (instance == null || !GamePlatform.Current.Vibration)
                return;
            var gamepad = Gamepad.current;
            if (gamepad == null)
                return;
            instance.pad = gamepad;
            gamepad.SetMotorSpeeds(Mathf.Clamp01(low), Mathf.Clamp01(high));
            instance.stopAt = Time.unscaledTime + Mathf.Max(0.01f, seconds);
        }

        public static void Stop()
        {
            if (instance != null)
                instance.StopNow();
        }

        private void Awake() => instance = this;

        private void Update()
        {
            if (stopAt >= 0f && Time.unscaledTime >= stopAt)
                StopNow();
        }

        private void StopNow()
        {
            stopAt = -1f;
            pad?.SetMotorSpeeds(0f, 0f);
            pad = null;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                StopNow();
        }

        private void OnDisable() => StopNow();

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }
    }
}
