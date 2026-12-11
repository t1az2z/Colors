namespace ColorsAction.States
{
    /// <summary>
    /// Загрузка уровня под экраном загрузки: пока она идёт (<see cref="Active"/>), <see cref="BootState"/> ждёт и не
    /// переводит игру в меню или в игру. Без <see cref="Begin"/> загрузки нет вовсе (тесты, автопрогоны) — всё как раньше.
    /// Ход (<see cref="Progress"/>, 0..1) пишет строитель уровня, читает экран загрузки.
    /// </summary>
    public sealed class LevelLoading
    {
        /// <summary>Идёт загрузка: начата и ещё не кончилась.</summary>
        public bool Active { get; private set; }

        /// <summary>Загрузка кончилась (или не начиналась).</summary>
        public bool Done => !Active;

        /// <summary>Ход загрузки 0..1.</summary>
        public float Progress { get; private set; }

        /// <summary>Этап для замеров и отладки.</summary>
        public string Stage { get; private set; } = "";

        public void Begin()
        {
            Active = true;
            Progress = 0f;
            Stage = "start";
        }

        public void Report(float progress, string stage = null)
        {
            if (!Active)
                return;
            if (progress > Progress)
                Progress = progress > 1f ? 1f : progress;
            if (stage != null)
                Stage = stage;
        }

        public void Complete()
        {
            Progress = 1f;
            Stage = "done";
            Active = false;
        }
    }
}
