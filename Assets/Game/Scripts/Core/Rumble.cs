using ColorsAction.Configs;
using ColorsAction.Feedback;
using ColorsAction.Settings;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Вибрация геймпада. Числа — Configs/Rumble.json (<see cref="RumbleConfig"/>), смешивание — <see cref="RumbleMixer"/>.
    /// События — id звуков: <see cref="AudioService.Play"/> зовёт <see cref="Sound"/> на каждый звук, и если id есть в
    /// Rumble.json, моторы коротко включаются (сила × уровень настройки «Вибрация» × расстояние до источника).
    /// Вибрирует только когда последнее устройство ввода — геймпад (<see cref="GameInput.UsingGamepad"/>); на паузе
    /// (<see cref="GameTimeScale.Paused"/>) и без фокуса окна моторы стоят, импульсы игры сбрасываются. Создаётся
    /// бутстрапом (<see cref="Init"/>).
    /// </summary>
    public sealed class Rumble : MonoBehaviour
    {
        private static Rumble instance;

        private RumbleMixer mixer = new RumbleMixer(new RumbleConfig());
        private GameInput input;
        private Gamepad pad;
        private float lastLow, lastHigh;
        private bool focused = true;

        /// <summary>Сколько импульсов запустили события (для автопроверок).</summary>
        public static int Triggered { get; private set; }

        /// <summary>id последнего события, давшего импульс.</summary>
        public static string LastEvent { get; private set; }

        /// <summary>Моторы, выставленные в последнем кадре (0..1).</summary>
        public static Vector2 Motors => instance != null ? new Vector2(instance.lastLow, instance.lastHigh) : Vector2.zero;

        public void Init(RumbleConfig config, GameInput gameInput)
        {
            mixer = new RumbleMixer(config ?? new RumbleConfig());
            input = gameInput;
        }

        private static VibrationLevel Level => GamePlatform.Current != null ? GamePlatform.Current.VibrationLevel : VibrationLevel.Medium;

        /// <summary>Событие игры (id звука) в точке <paramref name="distance"/> бл от игрока (0 — у игрока).</summary>
        public static void Sound(string eventId, float distance)
        {
            if (instance == null || !instance.CanRumble(false))
                return;
            if (instance.mixer.Trigger(eventId, distance, Level, Time.unscaledTimeAsDouble))
            {
                Triggered++;
                LastEvent = eventId;
            }
        }

        /// <summary>Удержание из Rumble.json <c>holds</c> на этот кадр с силой <paramref name="envelope"/> 0..1 (звать каждый кадр).</summary>
        public static void Hold(string holdId, float envelope)
        {
            if (instance != null && envelope > 0f && instance.CanRumble(false))
                instance.mixer.Hold(holdId, envelope, Level);
        }

        /// <summary>Удержание атаки: вибрация <c>charge</c> от <c>chargeLead</c> до пика заряда и всё окно идеального отпускания.</summary>
        public static void HoldCharge(float time, float peak, float perfectWindow)
        {
            if (instance != null)
                Hold("charge", RumbleMixer.ChargeEnvelope(time, peak, perfectWindow, instance.mixer.Config.ChargeLead));
        }

        /// <summary>Пробный импульс в настройках с силой уровня <paramref name="level"/> (работает и на паузе).</summary>
        public static void Preview(VibrationLevel level)
        {
            if (instance != null && instance.CanRumble(true))
                instance.mixer.Preview(level, Time.unscaledTimeAsDouble);
        }

        /// <summary>Остановить моторы и сбросить все импульсы (вибрацию выключили в настройках).</summary>
        public static void Stop()
        {
            if (instance == null)
                return;
            instance.mixer.Clear();
            instance.SetMotors(0f, 0f);
        }

        private bool CanRumble(bool ui)
        {
            if (!focused || Gamepad.current == null)
                return false;
            if (input != null && !input.UsingGamepad && !ui)
                return false;
            return ui || !GameTimeScale.Paused;
        }

        private void Awake() => instance = this;

        private void Update()
        {
            if (GameTimeScale.Paused)
                mixer.ClearGameplay();
            // Перешли на клавиатуру и мышь — импульсы игры гаснут (пробный импульс меню доигрывает: им проверяют силу).
            if (input != null && !input.UsingGamepad)
                mixer.ClearGameplay();
            if (!focused || Level == VibrationLevel.Off)
                mixer.Clear();
            mixer.Sample(Time.unscaledTimeAsDouble, out var low, out var high);
            SetMotors(low, high);
        }

        private void SetMotors(float low, float high)
        {
            var current = Gamepad.current;
            if (current != pad && pad != null)
            {
                // Сменили геймпад: старый остановить.
                pad.SetMotorSpeeds(0f, 0f);
                lastLow = lastHigh = 0f;
            }

            pad = current;
            if (pad == null)
                return;
            if (Mathf.Abs(low - lastLow) < 0.005f && Mathf.Abs(high - lastHigh) < 0.005f)
                return;
            lastLow = low;
            lastHigh = high;
            if (low <= 0f && high <= 0f)
                pad.SetMotorSpeeds(0f, 0f);
            else
                pad.SetMotorSpeeds(low, high);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus;
            if (!hasFocus)
                Stop();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                Stop();
        }

        private void OnDisable() => Stop();

        private void OnDestroy()
        {
            if (instance == this)
            {
                pad?.SetMotorSpeeds(0f, 0f);
                instance = null;
            }
        }
    }
}
