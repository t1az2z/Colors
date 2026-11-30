using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Цель со своим множителем входящего урона (броня тела босса, увеличенный урон в стане). Учитывается в
    /// <see cref="StatusDamage"/> вместе со статус-эффектами — цифры урона показывают уже уменьшенный урон.
    /// </summary>
    public interface IDamageTakenScale
    {
        float DamageTakenMultiplier { get; }
    }

    /// <summary>
    /// Цель, которая получает фиксированный урон за удар любым оружием (тело босса в стадии 1). <see cref="FixedDamage"/> ≤ 0 —
    /// обычный урон. Учитывается в <see cref="StatusDamage"/>, чтобы цифра урона совпадала.
    /// </summary>
    public interface IFixedDamageTaken
    {
        float FixedDamage { get; }
    }

    /// <summary>
    /// Цель фиксации кроме врагов, манекенов и цепей мостов (части босса). Регистрируется в <see cref="LockTargets"/>;
    /// <see cref="Lockable"/> = false — сейчас взять нельзя (сломанная рука, превращение).
    /// </summary>
    public interface ILockable
    {
        bool Lockable { get; }
    }

    /// <summary>Список дополнительных целей фиксации (<see cref="PlayerLockOn"/> берёт их вместе с врагами).</summary>
    public static class LockTargets
    {
        private static readonly List<Component> all = new List<Component>();

        public static IReadOnlyList<Component> All => all;

        public static void Add(Component target)
        {
            if (target != null && !all.Contains(target))
                all.Add(target);
        }

        public static void Remove(Component target) => all.Remove(target);
    }

    /// <summary>
    /// То, что парируется блоком кроме обычных врагов: удар кулака босса, луч ромба. <see cref="PlayerCombat"/> на подъёме
    /// блока (и ударом щитом) проверяет окно, дальность и угол блока, потом зовёт <see cref="TryParry"/>.
    /// </summary>
    public interface IParryTarget
    {
        /// <summary>Сейчас окно парирования (с расширением апгрейда щита — доля длины окна).</summary>
        bool InParryWindow(float widen);

        /// <summary>Откуда идёт удар — по этой точке проверяются угол блока и дальность.</summary>
        Vector3 ParryPoint { get; }

        /// <summary>Дальше этого от игрока (по горизонтали) парирование не действует.</summary>
        float ParryReach { get; }

        /// <summary>
        /// Парировать: true — получилось. <paramref name="onContact"/> — момент столкновения с блоком (фриз-кадры, звук,
        /// выстрел дробовика после парирования), точка контакта.
        /// </summary>
        bool TryParry(Vector3 from, float widen, System.Action<Vector3> onContact);
    }

    /// <summary>Список целей <see cref="IParryTarget"/> на сцене.</summary>
    public static class ParryTargets
    {
        private static readonly List<IParryTarget> all = new List<IParryTarget>();

        public static IReadOnlyList<IParryTarget> All => all;

        public static void Add(IParryTarget target)
        {
            if (target != null && !all.Contains(target))
                all.Add(target);
        }

        public static void Remove(IParryTarget target) => all.Remove(target);
    }
}
