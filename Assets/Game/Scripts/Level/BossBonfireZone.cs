using System;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Костёр перед боссом (галочка в редакторе уровней, <see cref="ColorsAction.Configs.LevelBonfire.BeforeBoss"/>): пока
    /// игрок ближе <see cref="ColorsAction.Audio.MusicConfig.BossBonfireRadius"/> к костру, а ближайший к нему босс не побеждён,
    /// музыки нет — только эмбиент (<see cref="MusicOverride.Quiet"/>). Работает и в главном меню: игрок сидит у костра.
    /// Создаёт <see cref="LevelBuilder"/>.
    /// </summary>
    public sealed class BossBonfireZone : MonoBehaviour
    {
        private Vector3 center;
        private float radius;
        private Func<bool> bossAlive;
        private Func<bool> probe;
        private PlayerController player;

        /// <summary>Зона сейчас глушит музыку (для автотестов).</summary>
        public bool Active => Probe();

        public static BossBonfireZone Create(Transform parent, string id, Vector3 center, float radius, Func<bool> bossAlive)
        {
            var go = new GameObject($"BossBonfireZone_{id}");
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            var zone = go.AddComponent<BossBonfireZone>();
            zone.center = center;
            zone.radius = Mathf.Max(0f, radius);
            zone.bossAlive = bossAlive;
            MusicOverride.AddQuiet(zone.probe);
            return zone;
        }

        private void Awake() => probe = Probe;

        private void OnEnable()
        {
            if (probe != null && bossAlive != null)
                MusicOverride.AddQuiet(probe);
        }

        private void OnDisable() => MusicOverride.RemoveQuiet(probe);

        private bool Probe()
        {
            if (this == null || !isActiveAndEnabled)
                return false;
            if (player == null)
                player = FindAnyObjectByType<PlayerController>();
            if (player == null || (bossAlive != null && !bossAlive()))
                return false;
            var d = player.transform.position - center;
            d.y = 0f;
            return d.magnitude <= radius;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.4f, 0.8f, 1f, 0.6f);
            Gizmos.DrawWireSphere(center, radius);
        }
    }
}
