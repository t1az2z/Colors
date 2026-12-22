using System;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Ровный пронос куба игрока в плейтестах (замер подгрузки, шов регионов): по прямой, сквозь стены, без тряски.
    /// Пока идёт пронос, <see cref="PlayerController"/> выключен — иначе гравитация каждый кадр тянет куб вниз,
    /// а перенос возвращает его обратно. Высота — верх геометрии с просмотром вперёд и сглаживанием: на препятствие
    /// куб въезжает плавно, а не прыгает за один кадр. Шаг — по игровому времени кадра, как у камеры.
    /// </summary>
    public sealed class PlaytestGlide : IDisposable
    {
        private const float Clearance = 0.05f;
        private const float LookAhead = 4f;
        private const float LookBehind = 1f;
        private const float SmoothTime = 0.25f;
        /// <summary>Самый длинный шаг, с: после долгого кадра куб не перескакивает кусок пути.</summary>
        private const float MaxStep = 0.1f;

        private static readonly RaycastHit[] Hits = new RaycastHit[64];

        private readonly PlayerController player;
        private readonly bool wasEnabled;
        private double lastTime;
        private float height;
        private float heightVelocity;

        public PlaytestGlide(PlayerController player)
        {
            this.player = player;
            wasEnabled = player.enabled;
            player.enabled = false;
            lastTime = Time.timeAsDouble;
            height = player.transform.position.y;
        }

        /// <summary>Игровое время с прошлого вызова, с. Не Time.deltaTime: вне кадра игры (EditorApplication.update) он другой.</summary>
        public float NextStep()
        {
            var now = Time.timeAsDouble;
            var dt = (float)(now - lastTime);
            lastTime = now;
            return Mathf.Clamp(dt, 0f, MaxStep);
        }

        /// <summary>Поставить куб в точку пути; <paramref name="direction"/> — куда едет, <paramref name="dt"/> — из <see cref="NextStep"/>.</summary>
        public void MoveTo(float x, float z, Vector3 direction, float dt)
        {
            float? top = null;
            for (var d = -LookBehind; d <= LookAhead; d += 1f)
            {
                var ground = Ground(x + direction.x * d, z + direction.z * d);
                if (ground.HasValue && (top == null || ground.Value > top.Value))
                    top = ground;
            }

            // над пустотой высота прежняя
            if (dt > 0f)
                height = Mathf.SmoothDamp(height, top.HasValue ? top.Value + Clearance : height, ref heightVelocity, SmoothTime, Mathf.Infinity, dt);
            player.Teleport(new Vector3(x, height, z), Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg);
        }

        /// <summary>Верх геометрии в точке, без самого игрока и невидимых стен края карты; null — пустота.</summary>
        public float? Ground(float x, float z)
        {
            var count = Physics.RaycastNonAlloc(new Vector3(x, 200f, z), Vector3.down, Hits, 400f, ~0, QueryTriggerInteraction.Ignore);
            float? best = null;
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                if (hit.collider.transform.IsChildOf(player.transform) || EdgeWall.Is(hit.collider))
                    continue;
                if (best == null || hit.point.y > best.Value)
                    best = hit.point.y;
            }

            return best;
        }

        public void Dispose()
        {
            if (player != null)
                player.enabled = wasEnabled;
        }
    }
}
