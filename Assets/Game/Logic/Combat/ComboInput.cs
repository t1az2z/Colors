using ColorsAction.Configs;

namespace ColorsAction.Combat
{
    /// <summary>Что сделать с нажатием атаки во время удара серии.</summary>
    public enum ComboPress
    {
        /// <summary>Нажатие пропадает.</summary>
        Ignore,

        /// <summary>Следующий удар серии — сейчас.</summary>
        Now,

        /// <summary>Запомнить: следующий удар серии — на доле фиксации позы (<see cref="ComboWindows.BufferedAt"/>) или в конце удара.</summary>
        Queue,

        /// <summary>Запомнить: серия заново, когда удар закончится.</summary>
        Restart
    }

    /// <summary>Окна ввода одного удара серии: оружие + свои поля удара (<see cref="ComboInputConfig"/>).</summary>
    public readonly struct ComboWindows
    {
        public const float DefaultBufferedAt = 0.4f;

        /// <summary>Самое раннее запоминаемое нажатие, секунды до фиксации позы; меньше нуля — весь удар.</summary>
        public readonly float Buffer;

        /// <summary>Доля фиксации позы, на которой срабатывает запомненное нажатие.</summary>
        public readonly float BufferedAt;

        public readonly ComboRecoveryPress Recovery;

        /// <summary>Окно после удара, секунды.</summary>
        public readonly float After;

        public ComboWindows(float buffer, float bufferedAt, ComboRecoveryPress recovery, float after)
        {
            Buffer = buffer;
            BufferedAt = bufferedAt;
            Recovery = recovery;
            After = after;
        }

        /// <summary>Окна удара <paramref name="step"/> оружия <paramref name="item"/>: поле удара, иначе оружия, иначе по умолчанию.</summary>
        public static ComboWindows For(ItemConfig item, AttackStepConfig step)
        {
            var own = step?.ComboInput;
            var common = item?.ComboInput;
            var after = own?.After ?? common?.After ?? item?.ComboWindow ?? 0f;
            var recovery = own?.Recovery ?? common?.Recovery ?? (after > 0f ? ComboRecoveryPress.Continue : ComboRecoveryPress.Restart);
            return new ComboWindows(own?.Buffer ?? common?.Buffer ?? -1f, own?.BufferedAt ?? common?.BufferedAt ?? DefaultBufferedAt,
                recovery, after < 0f ? 0f : after);
        }

        /// <summary>
        /// Нажатие в момент <paramref name="time"/> (секунды от начала удара); фиксация позы — с <paramref name="holdStart"/>
        /// длиной <paramref name="hold"/>.
        /// </summary>
        public ComboPress Classify(float time, float holdStart, float hold)
        {
            if (time < holdStart)
                return Buffer < 0f || time >= holdStart - Buffer ? ComboPress.Queue : ComboPress.Ignore;
            if (time < holdStart + hold)
                return ComboPress.Now;
            switch (Recovery)
            {
                case ComboRecoveryPress.Continue: return ComboPress.Queue;
                case ComboRecoveryPress.ContinueNow: return ComboPress.Now;
                case ComboRecoveryPress.Restart: return ComboPress.Restart;
                default: return ComboPress.Ignore;
            }
        }

        /// <summary>Запомненное нажатие срабатывает в момент <paramref name="time"/> (в фиксации позы, не раньше её доли <see cref="BufferedAt"/>).</summary>
        public bool QueuedFires(float time, float holdStart, float hold) =>
            time >= holdStart + hold * BufferedAt && time < holdStart + hold;
    }
}
