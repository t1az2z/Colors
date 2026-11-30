using ColorsAction.Configs;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Зелёный снаряд атаки «спираль» (стадия 2 босса, <see cref="BossSpiralConfig"/>): маленький светящийся ромб вылетает из
    /// конца лежащего ромба и медленно летит по прямой, опускаясь до высоты <see cref="BossSpiralConfig.ShotHeight"/>.
    /// Щит блокирует его (выносливость, как удар врага), перекат проходит насквозь, прыжок — поверх. Не парируется.
    /// Стена на пути или дальность <see cref="BossSpiralConfig.ShotRange"/> — гаснет.
    /// </summary>
    public sealed class BossSpiralShot : MonoBehaviour
    {
        /// <summary>Высота куба игрока (от ступней).</summary>
        private const float PlayerHeight = 1f;

        private BossController owner;
        private BossSpiralConfig config;
        private PlayerController player;
        private PlayerDamageReceiver playerDamage;
        private Transform view;
        private Color color;
        private Vector3 direction;
        private float flightY;
        private float travelled;
        private bool passed;
        private int worldMask;

        /// <summary>Летит горизонтально в эту сторону (для автотестов).</summary>
        public Vector3 Direction => direction;

        /// <param name="from">Конец ромба, откуда вылетает снаряд.</param>
        /// <param name="direction">Направление полёта (берётся горизонтальная часть).</param>
        /// <param name="groundY">Высота земли под боссом: снаряд опускается до неё + <see cref="BossSpiralConfig.ShotHeight"/>.</param>
        public static BossSpiralShot Fire(BossController owner, BossSpiralConfig config, Vector3 from, Vector3 direction, float groundY,
            Mesh mesh, Material material, Material trailMaterial, Color color)
        {
            var go = new GameObject("BossSpiralShot");
            go.layer = Debris.Layer;
            var shot = go.AddComponent<BossSpiralShot>();
            shot.owner = owner;
            shot.config = config;
            shot.color = color;
            direction.y = 0f;
            shot.direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : owner.transform.forward;
            shot.flightY = groundY + config.ShotHeight;
            go.transform.SetPositionAndRotation(from, Quaternion.LookRotation(shot.direction));

            var body = new GameObject("View");
            body.layer = Debris.Layer;
            body.transform.SetParent(go.transform, false);
            var size = Mathf.Max(0.05f, config.ShotSize);
            body.transform.localScale = new Vector3(size * 0.7f, size, size * 0.7f);
            body.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = body.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shot.view = body.transform;

            if (trailMaterial != null)
            {
                var trail = go.AddComponent<TrailRenderer>();
                trail.sharedMaterial = trailMaterial;
                trail.time = 0.35f;
                trail.minVertexDistance = 0.08f;
                trail.widthMultiplier = size * 0.55f;
                trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.Lerp(color, Color.white, 0.4f), 0f), new GradientColorKey(color, 1f) },
                    new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0f, 1f) });
                trail.colorGradient = g;
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                trail.receiveShadows = false;
            }

            shot.player = FindAnyObjectByType<PlayerController>();
            if (shot.player != null)
                shot.playerDamage = shot.player.GetComponent<PlayerDamageReceiver>();
            shot.worldMask = ~((1 << EnemyController.EnemyLayer) | (1 << Debris.Layer) |
                               (shot.player != null ? 1 << shot.player.gameObject.layer : 0));
            return shot;
        }

        private void Update()
        {
            if (owner == null)
            {
                Destroy(gameObject);
                return;
            }

            var dt = Time.deltaTime;
            view.Rotate(Vector3.up, 360f * dt, Space.Self);
            var from = transform.position;
            var delta = config.ShotSpeed * dt;
            var to = from + direction * delta;
            // Из конца ромба снаряд плавно опускается на высоту полёта.
            to.y = Mathf.MoveTowards(from.y, flightY, Mathf.Max(delta, 0.01f) * 0.8f);
            var step = to - from;
            if (step.sqrMagnitude > 1e-8f && Physics.Raycast(from, step.normalized, out var wall, step.magnitude, worldMask, QueryTriggerInteraction.Ignore))
            {
                ParticleFx.Play(ParticleFx.HitSpark, wall.point, Quaternion.LookRotation(-direction), color, 0.5f);
                Destroy(gameObject);
                return;
            }

            transform.position = to;
            travelled += delta;
            if (!passed && player != null && playerDamage != null && !playerDamage.Dead && Touches(from, to))
            {
                if (player.Invulnerable)
                    passed = true; // перекат: снаряд проходит насквозь
                else
                {
                    // Щит спереди гасит (выносливость), без щита или сзади — урон.
                    if (playerDamage.ReceiveEnemyHit(config.ShotDamage, transform.position - direction * 2f, config.ShotKnockback, false, owner != null ? owner.CrystalColorId : null))
                        GameAudio.Play("enemy.club_impact", transform.position);
                    ParticleFx.Play(ParticleFx.HitSpark, transform.position, Quaternion.LookRotation(-direction), color, 0.6f);
                    Destroy(gameObject);
                    return;
                }
            }

            if (travelled > config.ShotRange)
                Destroy(gameObject);
        }

        /// <summary>Снаряд на этом шаге задел куб игрока: по горизонтали — до боковой грани, по высоте — между ступнями и макушкой.</summary>
        private bool Touches(Vector3 a, Vector3 b)
        {
            var feet = player.transform.position;
            var r = Mathf.Max(0.05f, config.ShotRadius);
            var half = player.Config != null ? player.Config.ColliderWidth * 0.5f : 0.4f;
            var y = b.y;
            var dy = y < feet.y ? feet.y - y : y > feet.y + PlayerHeight ? y - (feet.y + PlayerHeight) : 0f;
            if (dy > r)
                return false;
            var p = new Vector2(feet.x, feet.z);
            var a2 = new Vector2(a.x, a.z);
            var ab = new Vector2(b.x, b.z) - a2;
            var t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a2, ab) / ab.sqrMagnitude) : 0f;
            return Vector2.Distance(p, a2 + ab * t) <= r + half;
        }
    }
}
