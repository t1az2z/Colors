using ColorsAction.Configs;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Зелёный луч ромба (стадия 2 босса). Летит в игрока; блок гасит его (выносливость), парирование в окно
    /// (<see cref="BossCrystalConfig.ParryFrom"/>..<see cref="BossCrystalConfig.ParryTo"/> от момента попадания) отправляет
    /// его обратно — отражённый луч догоняет ромб, наносит урон и копит шкалу стана (<see cref="BossController.OnReflectedBeam"/>).
    /// Перекат пропускает луч насквозь. Долетев до игрока без блока, луч ждёт конца окна парирования — поздний блок ещё успевает.
    /// </summary>
    public sealed class BossBeam : MonoBehaviour, IParryTarget
    {
        private const float HitRadius = 0.55f;
        private const float PlayerCenter = 0.5f;

        private static Material beamMaterial;
        private static Material reflectedMaterial;

        private static Gradient TrailGradient(Color color)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.Lerp(color, Color.white, 0.5f), 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        /// <summary>Материал отражённого луча при виде из ассета (светлее — подсвечивается MPB).</summary>
        private Material reflectedView;

        /// <summary>Вид осколка: крутится вокруг оси полёта.</summary>
        private Transform spinner;

        private BossController owner;
        private BossCrystalConfig config;
        private PlayerController player;
        private PlayerDamageReceiver playerDamage;
        private PlayerCombat playerCombat;
        private Renderer view;
        private Vector3 direction;
        private float travelled;
        private bool reflected;
        private bool passed;
        private bool held;
        private float heldFor;
        private int worldMask;

        /// <summary>Луч отражён и летит в ромб.</summary>
        public bool Reflected => reflected;

        /// <param name="art">Вид босса: есть — луч из светящегося осколка со шлейфом, нет — светлый брусок.</param>
        /// <param name="shardMaterial">Материал осколка (светящаяся копия из <see cref="BossController"/>); null — из ассета.</param>
        public static BossBeam Fire(BossController owner, BossCrystalConfig config, Vector3 from, Vector3 direction, Color color, BossArt art = null,
            int index = 0, Material shardMaterial = null)
        {
            var go = new GameObject("BossBeam");
            go.layer = Debris.Layer;
            var beam = go.AddComponent<BossBeam>();
            beam.owner = owner;
            beam.config = config;
            beam.direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : owner.transform.forward;
            var body = new GameObject("View");
            body.layer = Debris.Layer;
            body.transform.SetParent(go.transform, false);
            var shard = art != null && art.Shard != null && art.Shards != null && art.Shards.Length > 0
                ? art.Shards[Mathf.Abs(index) % art.Shards.Length]
                : null;
            if (shard != null)
            {
                // Янтарный осколок из кольца вокруг ромба: вытянут по своей вертикали — кладём его вдоль полёта, крутится.
                body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                body.transform.localScale = Vector3.one * 0.7f;
                body.AddComponent<MeshFilter>().sharedMesh = shard;
                beam.view = body.AddComponent<MeshRenderer>();
                beam.view.sharedMaterial = shardMaterial != null ? shardMaterial : art.Shard;
                beam.reflectedView = beam.view.sharedMaterial;
                beam.spinner = body.transform;
                if (art.BeamTrail != null)
                {
                    var trail = go.AddComponent<TrailRenderer>();
                    trail.sharedMaterial = art.BeamTrail;
                    trail.time = 0.16f;
                    trail.minVertexDistance = 0.1f;
                    trail.widthMultiplier = 0.32f;
                    trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
                    trail.colorGradient = TrailGradient(color);
                    trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    trail.receiveShadows = false;
                }
            }
            else
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.AddComponent<MeshFilter>().sharedMesh = cube.GetComponent<MeshFilter>().sharedMesh;
                Destroy(cube);
                body.transform.localScale = new Vector3(0.18f, 0.18f, 1.1f);
                beam.view = body.AddComponent<MeshRenderer>();
                beam.view.sharedMaterial = Material(false, color);
            }

            beam.view.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.transform.SetPositionAndRotation(from, Quaternion.LookRotation(beam.direction));
            beam.player = FindAnyObjectByType<PlayerController>();
            if (beam.player != null)
            {
                beam.playerDamage = beam.player.GetComponent<PlayerDamageReceiver>();
                beam.playerCombat = beam.player.GetComponent<PlayerCombat>();
            }

            beam.worldMask = ~((1 << EnemyController.EnemyLayer) | (1 << Debris.Layer) |
                               (beam.player != null ? 1 << beam.player.gameObject.layer : 0));
            ParryTargets.Add(beam);
            return beam;
        }

        private static Material Material(bool reflect, Color color)
        {
            ref var cached = ref reflect ? ref reflectedMaterial : ref beamMaterial;
            if (cached != null)
                return cached;
            cached = new Material(CurvedWorld.FindUnlit()) { name = reflect ? "BossBeamReflected (runtime)" : "BossBeam (runtime)" };
            var c = reflect ? Color.Lerp(color, Color.white, 0.65f) : Color.Lerp(color, Color.white, 0.25f);
            if (cached.HasProperty("_BaseColor"))
                cached.SetColor("_BaseColor", c);
            cached.color = c;
            return cached;
        }

        private void OnDestroy() => ParryTargets.Remove(this);

        private Vector3 PlayerPoint => player.transform.position + Vector3.up * PlayerCenter;

        private void Update()
        {
            if (owner == null)
            {
                Destroy(gameObject);
                return;
            }

            var dt = Time.deltaTime;
            if (spinner != null)
                spinner.Rotate(Vector3.up, 900f * dt, Space.Self);
            if (reflected)
            {
                // Отражённый луч сам доводится на ромб и не промахивается.
                var to = owner.CrystalCenter - transform.position;
                var step = config.ReflectSpeed * dt;
                if (to.magnitude <= Mathf.Max(0.6f, step))
                {
                    owner.OnReflectedBeam(this);
                    Destroy(gameObject);
                    return;
                }

                direction = to.normalized;
                transform.SetPositionAndRotation(transform.position + direction * step, Quaternion.LookRotation(direction));
                return;
            }

            if (held)
            {
                heldFor += dt;
                if (heldFor >= Mathf.Max(0f, config.ParryTo))
                {
                    Hit();
                    Destroy(gameObject);
                }

                return;
            }

            var from = transform.position;
            var delta = config.BeamSpeed * dt;
            var to2 = from + direction * delta;
            // Стена или пол на пути — луч гаснет.
            if (Physics.Raycast(from, direction, out var wall, delta, worldMask, QueryTriggerInteraction.Ignore))
            {
                ParticleFx.Play(ParticleFx.HitSpark, wall.point, Quaternion.LookRotation(-direction), view.sharedMaterial.color, 0.6f);
                Destroy(gameObject);
                return;
            }

            transform.position = to2;
            travelled += delta;
            if (player != null && playerDamage != null && !playerDamage.Dead && !passed &&
                DistanceToSegment(PlayerPoint, from, to2) <= HitRadius)
            {
                if (player.Invulnerable)
                    passed = true; // перекат: луч проходит насквозь
                else if (playerCombat != null && playerCombat.Blocking)
                {
                    Hit(); // блок гасит удар спереди (выносливость), сзади — урон
                    Destroy(gameObject);
                    return;
                }
                else
                {
                    held = true;
                    heldFor = 0f;
                    transform.position = PlayerPoint - direction * HitRadius;
                }
            }

            if (travelled > config.BeamRange)
                Destroy(gameObject);
        }

        private void Hit()
        {
            if (playerDamage == null)
                return;
            if (playerDamage.ReceiveEnemyHit(config.BeamDamage, transform.position - direction * 2f, config.BeamKnockback, false, owner != null ? owner.CrystalColorId : null))
                GameAudio.Play("enemy.club_impact", transform.position);
        }

        private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            var t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }

        // ------------------------------------------------------------------ парирование

        /// <summary>Время до попадания в игрока (минус — уже долетел и ждёт), секунды.</summary>
        private float TimeToImpact
        {
            get
            {
                if (held)
                    return -heldFor;
                var d = Vector3.Distance(transform.position, PlayerPoint) - HitRadius;
                return Mathf.Max(0f, d) / Mathf.Max(0.01f, config.BeamSpeed);
            }
        }

        public bool InParryWindow(float widen)
        {
            if (reflected || passed || player == null || playerDamage == null || playerDamage.Dead)
                return false;
            var t = -TimeToImpact;
            var from = config.ParryFrom;
            var to = config.ParryTo;
            var pad = Mathf.Max(0f, widen) * (to - from) * 0.5f;
            return t >= from - pad && t <= to + pad;
        }

        public Vector3 ParryPoint => transform.position;

        /// <summary>Луч парируется по времени до попадания, не по дальности.</summary>
        public float ParryReach => 100f;

        public bool TryParry(Vector3 from, float widen, System.Action<Vector3> onContact)
        {
            if (!InParryWindow(widen))
                return false;
            reflected = true;
            held = false;
            if (reflectedView != null)
            {
                // Отражённый луч светлеет: тот же материал, цвет ближе к белому.
                var mpb = new MaterialPropertyBlock();
                mpb.SetColor("_BaseColor", Color.Lerp(reflectedView.color, Color.white, 0.6f));
                view.SetPropertyBlock(mpb);
            }
            else
                view.sharedMaterial = Material(true, view.sharedMaterial.color);
            var contact = PlayerPoint - direction * HitRadius;
            transform.position = contact;
            ParticleFx.Flash(contact, 0.8f);
            ParryTargets.Remove(this);
            onContact?.Invoke(contact);
            return true;
        }
    }
}
