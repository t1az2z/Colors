using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Единственный владелец Time.timeScale. Замедление (колесо оружия) и фриз-кадры удара складываются здесь,
    /// а не перезаписывают друг друга: пока идёт фриз, время стоит; после него — скорость замедления
    /// (или 1, если замедления нет).
    /// </summary>
    public static class GameTimeScale
    {
        private static float slowMotion = 1f;
        private static bool frozen;
        private static bool cinematic;
        private static float paused = -1f;

        /// <summary>Замедление времени (1 — нормальная скорость).</summary>
        public static void SetSlowMotion(float scale)
        {
            slowMotion = Mathf.Clamp(scale, 0.01f, 1f);
            Apply();
        }

        /// <summary>Фриз-кадры: время стоит, пока флаг поднят.</summary>
        public static void SetFrozen(bool value)
        {
            frozen = value;
            Apply();
        }

        /// <summary>
        /// Мир застыл на время сцены (подбор нового предмета): время стоит, пока флаг поднят. Отдельно от фриз-кадров,
        /// чтобы конец фриза удара не запустил время посреди сцены.
        /// </summary>
        public static void SetCinematic(bool value)
        {
            cinematic = value;
            Apply();
        }

        public static bool Cinematic => cinematic;

        private static bool loading;

        /// <summary>Идёт загрузка уровня под экраном загрузки: время стоит (персонаж не падает на непостроенную землю).</summary>
        public static void SetLoading(bool value)
        {
            loading = value;
            Apply();
        }

        /// <summary>Пауза: время идёт со скоростью <paramref name="scale"/> (около нуля). Меньше нуля — снять паузу.</summary>
        public static void SetPaused(float scale)
        {
            paused = scale < 0f ? -1f : Mathf.Clamp(scale, 0f, 1f);
            Apply();
        }

        public static bool Paused => paused >= 0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            slowMotion = 1f;
            frozen = false;
            cinematic = false;
            paused = -1f;
            loading = false;
        }

        private static void Apply() => Time.timeScale = loading ? 0f : paused >= 0f ? paused : frozen || cinematic ? 0f : slowMotion;
    }
}
