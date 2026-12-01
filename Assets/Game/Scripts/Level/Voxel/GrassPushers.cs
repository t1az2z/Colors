using System.Collections.Generic;
using ColorsAction.Configs;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Толкатели травы (общие для <see cref="GrassField"/> и <see cref="GrassPatch"/>): игрок, враги, босс и его кулаки —
    /// глобальный массив <c>_GrassPushers</c> (точка сейчас и след с задержкой <see cref="GrassConfig.PushTrail"/>).
    /// Считаются раз в кадр, кто бы ни спросил первым; число толкателей каждый кладёт в свой материал (<c>_GrassPush.z</c>).
    /// </summary>
    public static class GrassPushers
    {
        public const int Max = 32;

        private static readonly Vector4[] Pushers = new Vector4[Max];
        private static readonly Vector4[] Force = new Vector4[Max];
        private static readonly Dictionary<Transform, Vector3> Trails = new Dictionary<Transform, Vector3>();
        private static readonly List<Transform> Seen = new List<Transform>();
        private static readonly int PushersId = Shader.PropertyToID("_GrassPushers");
        private static readonly int ForceId = Shader.PropertyToID("_GrassPusherForce");
        private static PlayerController player;
        private static int frame = -1;
        private static GrassConfig config;

        /// <summary>Сколько толкателей в массиве в этом кадре.</summary>
        public static int Count { get; private set; }

        /// <summary>Обновить массив (раз в кадр) и вернуть число толкателей.</summary>
        public static int Tick(GrassConfig grass)
        {
            if (frame == Time.frameCount)
                return Count;
            frame = Time.frameCount;
            config = grass;
            Count = 0;
            Seen.Clear();
            if (player == null)
                player = Object.FindAnyObjectByType<PlayerController>();
            if (player != null && player.isActiveAndEnabled)
                Add(player.transform, config.PushRadius);
            foreach (var e in EnemyController.All)
            {
                if (e != null && e.isActiveAndEnabled && !e.Dead)
                    Add(e.transform, config.PushRadius * Mathf.Max(1f, e.transform.lossyScale.x));
            }

            foreach (var boss in BossController.All)
            {
                if (boss == null || !boss.isActiveAndEnabled)
                    continue;
                Add(boss.transform, config.PushRadius * 2.5f);
                for (int h = 0; h < 2; h++)
                {
                    var hand = boss.HandTransform(h);
                    if (hand != null && hand.gameObject.activeInHierarchy)
                        Add(hand, config.PushRadius * 1.3f);
                }
            }

            // следы ушедших — забыть
            if (Trails.Count > Seen.Count)
            {
                var stale = new List<Transform>();
                foreach (var t in Trails.Keys)
                {
                    if (t == null || !Seen.Contains(t))
                        stale.Add(t);
                }

                foreach (var t in stale)
                    Trails.Remove(t);
            }

            for (int i = Count; i < Max; i++)
            {
                Pushers[i] = Vector4.zero;
                Force[i] = Vector4.zero;
            }

            Shader.SetGlobalVectorArray(PushersId, Pushers);
            Shader.SetGlobalVectorArray(ForceId, Force);
            return Count;
        }

        private static void Add(Transform t, float radius)
        {
            if (Count + 2 > Max)
                return;
            Seen.Add(t);
            var now = t.position;
            if (!Trails.TryGetValue(t, out var trail))
                trail = now;
            // след догоняет толкателя экспоненциально: за PushTrail секунд остаётся ~5% расстояния
            var k = config.PushTrail > 0f ? 1f - Mathf.Exp(-3f * Time.deltaTime / config.PushTrail) : 1f;
            trail = Vector3.Lerp(trail, now, k);
            Trails[t] = trail;
            Pushers[Count] = new Vector4(now.x, now.y, now.z, radius);
            Force[Count] = new Vector4(1f, 0f, 0f, 0f);
            Count++;
            var lag = Vector3.Distance(trail, now);
            if (lag > 0.05f)
            {
                Pushers[Count] = new Vector4(trail.x, trail.y, trail.z, radius * 0.85f);
                Force[Count] = new Vector4(Mathf.Clamp01(lag / radius) * 0.7f, 0f, 0f, 0f);
                Count++;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Trails.Clear();
            Seen.Clear();
            player = null;
            frame = -1;
            Count = 0;
        }
    }
}
