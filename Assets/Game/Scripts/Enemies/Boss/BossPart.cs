using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>Часть босса, по которой бьёт игрок.</summary>
    public enum BossPartKind
    {
        /// <summary>Каменное тело (стадия 1): почти не ранится.</summary>
        Body,

        /// <summary>Кулак: своё здоровье, ломается.</summary>
        Hand,

        /// <summary>Зелёный ромб (стадия 2).</summary>
        Crystal
    }

    /// <summary>
    /// Цель удара, фиксации и парирования — часть босса (<see cref="BossController"/>): тело, кулак или ромб. Всё решает
    /// владелец: цвет части, броня (<see cref="IDamageTakenScale"/>), можно ли взять в фиксацию, достаёт ли оружие
    /// (ромб в воздухе мечом не достать), окно парирования удара кулаком.
    /// </summary>
    public sealed class BossPart : MonoBehaviour, IHittable, IDamageTakenScale, IFixedDamageTaken, ILockable, IWeaponGate, IParryTarget
    {
        public BossController Owner { get; private set; }
        public BossPartKind Kind { get; private set; }

        /// <summary>Рука: 0 — левая, 1 — правая; у тела и ромба -1.</summary>
        public int Hand { get; private set; } = -1;

        public void Init(BossController owner, BossPartKind kind, int hand = -1)
        {
            Owner = owner;
            Kind = kind;
            Hand = hand;
        }

        private void OnEnable()
        {
            LockTargets.Add(this);
            if (Kind == BossPartKind.Hand)
                ParryTargets.Add(this);
        }

        private void OnDisable()
        {
            LockTargets.Remove(this);
            ParryTargets.Remove(this);
        }

        /// <summary>Init вызывается после AddComponent (OnEnable уже прошёл): регистрация руки как цели парирования.</summary>
        public void Register()
        {
            LockTargets.Add(this);
            if (Kind == BossPartKind.Hand)
                ParryTargets.Add(this);
        }

        public string ColorId => Owner != null ? Owner.ColorOf(this) : "none";
        public Vector3 HitPoint => Owner != null ? Owner.HitPointOf(this) : transform.position;

        public void ReceiveHit(HitInfo hit)
        {
            if (Owner != null)
                Owner.OnPartHit(this, hit);
        }

        public float DamageTakenMultiplier => Owner != null ? Owner.DamageMultiplierOf(this) : 1f;

        public float FixedDamage => Owner != null ? Owner.FixedDamageOf(this) : 0f;

        public bool Lockable => Owner != null && Owner.IsLockable(this);

        public bool Accepts(string weaponId) => Owner == null || Owner.Accepts(this, weaponId);

        public void Deflect(Vector3 direction, Color weaponColor)
        {
            if (Owner != null)
                Owner.OnPartDeflect(this, direction);
        }

        public bool ShowsDamageNumbers => Owner != null && Owner.ShowsDamage(this);

        public bool InParryWindow(float widen) => Owner != null && Owner.HandInParryWindow(this, widen);

        public Vector3 ParryPoint => Owner != null ? Owner.transform.position : transform.position;

        public float ParryReach => Owner != null ? Owner.PunchParryReach : 0f;

        public bool TryParry(Vector3 from, float widen, System.Action<Vector3> onContact) =>
            Owner != null && Owner.TryParryHand(this, widen, onContact);
    }
}
