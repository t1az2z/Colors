using System.Collections.Generic;
using ColorsAction.Localization;
using ColorsAction.Progression;
using GameCore.DI;
using GameCore.Events;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Костёр (Dark Souls): кольцо серых камней, поленья, тлеющие кубики-угли и пламя на частицах (префаб
    /// Resources/Fx/Campfire: гранёные лепестки огня, угольки, дымок). Тёплый свет на земле — <see cref="GroundGlow"/>
    /// (считает шейдер мира, дешевле настоящего света на телефоне); квад «FloorGlow» из префаба — только на земле без него. Пламя «дышит» (цикл ~1.4 с), на отдыхе вспыхивает выше и ярче. На F / X игрок садится
    /// отдохнуть (<see cref="BonfireRestRequested"/>): игра переходит в меню костра (апгрейды оружия), здоровье и
    /// выносливость восстанавливаются, враги уровня возрождаются, костёр становится точкой возрождения после смерти.
    /// </summary>
    public sealed class Bonfire : GameBehaviour, IInteractable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private static readonly Color StoneColor = new Color(0.58f, 0.59f, 0.62f);
        private static readonly Color LogColor = new Color(0.33f, 0.32f, 0.34f);
        private static readonly Color[] FireColors =
        {
            new Color(1f, 0.42f, 0.08f), new Color(1f, 0.62f, 0.12f), new Color(1f, 0.85f, 0.3f), new Color(0.95f, 0.25f, 0.06f)
        };

        private string id;
        private Vector3 restPoint;
        private float restYaw;
        private Material worldMaterial;

        private IEventBus events;
        private System.IDisposable restedSubscription;
        private Transform[] flames;
        private Vector3[] flameBase;
        private float[] flamePhase;
        private Transform fireFx;
        private ParticleSystem[] fireSystems;
        private float[] fireRates;
        private float[] fireSizes;
        private float[] fireSpeeds;
        private Renderer floorGlow;
        private MaterialPropertyBlock glowBlock;
        private Color glowColor;
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        /// <summary>Период «дыхания» пламени, секунды (медленнее концептного 1.4 с — спокойный огонь для меню).</summary>
        private const float BreathPeriod = 2.6f;

        /// <summary>Свет на земле: радиус (м) и цвет с яркостью (множитель альбедо поверх обычного света).</summary>
        private const float GlowRadius = 2.8f;
        private static readonly Color GroundGlowColor = new Color(1.9f, 0.8f, 0.27f);
        private Material fireMaterial;
        private float flare;

        private static readonly Dictionary<string, Bonfire> all = new Dictionary<string, Bonfire>();
        private BonfireDirectory directory;

        public string Id => id;

        /// <summary>Где игрок встаёт у костра (после смерти и после путешествия) и куда смотрит.</summary>
        public Vector3 RestPoint => restPoint;
        public float RestYaw => restYaw;

        /// <summary>Костёр карты по id (путешествие между кострами), null — нет такого.</summary>
        public static Bonfire Find(string bonfireId) =>
            bonfireId != null && all.TryGetValue(bonfireId, out var b) && b != null ? b : null;

        public bool Available => events != null;
        public Vector3 InteractPoint => transform.position;
        public LocText Prompt => "prompt.bonfire";
        public LocText BlockedPrompt => LocText.None;
        public bool CanInteract(Vector3 from) => true;

        public void Interact(Vector3 from) => events?.Publish(new BonfireRestRequested(id));

        /// <summary>Вызвать до Inject: id, место, где игрок появляется после смерти, материал мира.</summary>
        public void Init(string bonfireId, Vector3 respawnPoint, float respawnYaw, Material material)
        {
            id = bonfireId;
            if (id != null)
                all[id] = this;
            restPoint = respawnPoint;
            restYaw = respawnYaw;
            worldMaterial = material;
        }

        protected override void OnConstruct(IResolver resolver)
        {
            events = resolver.Resolve<IEventBus>();
            restedSubscription = events.Subscribe<BonfireRested>(OnRested);
            // Костёр стоит на карте: к нему можно путешествовать, когда он зажжён.
            if (resolver.TryResolve<BonfireDirectory>(out directory))
                directory.Register(id);
        }

        private void OnEnable() => Interactables.Register(this);
        private void OnDisable()
        {
            Interactables.Unregister(this);
            GroundGlow.Remove(this);
        }

        private void OnDestroy()
        {
            GameAudio.RemoveEmitter(transform);
            restedSubscription?.Dispose();
            directory?.Unregister(id);
            if (id != null && all.TryGetValue(id, out var b) && b == this)
                all.Remove(id);
            if (fireMaterial != null)
                Destroy(fireMaterial);
        }

        private void Start()
        {
            Build();
            // Треск огня: луп громче вблизи (Audio.json → world.campfire_loop, maxDistance).
            GameAudio.AddEmitter("world.campfire_loop", transform);
        }

        private void OnRested(BonfireRested e)
        {
            if (e.BonfireId != id)
                return;
            // Отдых здесь: после смерти игрок появится у этого костра.
            var player = FindAnyObjectByType<PlayerController>();
            if (player != null)
                player.SetSpawn(restPoint, restYaw);
            flare = 1f;
        }

        // ------------------------------------------------------------------ вид

        private void Build()
        {
            // Кольцо камней.
            const int stones = 8;
            for (int i = 0; i < stones; i++)
            {
                var a = i * Mathf.PI * 2f / stones;
                var s = 0.17f + (i % 3) * 0.03f;
                var p = Part($"Stone{i}", new Vector3(Mathf.Sin(a) * 0.42f, s * 0.5f, Mathf.Cos(a) * 0.42f),
                    new Vector3(s * 1.2f, s, s), StoneColor, worldMaterial);
                p.localRotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg + (i % 2) * 15f, 0f);
            }

            // Поленья крест-накрест.
            for (int i = 0; i < 3; i++)
            {
                var log = Part($"Log{i}", new Vector3(0f, 0.07f + i * 0.04f, 0f), new Vector3(0.09f, 0.09f, 0.62f), LogColor, worldMaterial);
                log.localRotation = Quaternion.Euler(-8f + i * 8f, i * 60f + 15f, 0f);
            }

            // Угли: невысокие светящиеся кубики в кострище, над ними — пламя на частицах.
            fireMaterial = FireMaterial();
            const int count = 7;
            flames = new Transform[count];
            flameBase = new Vector3[count];
            flamePhase = new float[count];
            for (int i = 0; i < count; i++)
            {
                var a = i * 2.4f;
                var r = i == 0 ? 0f : 0.11f + (i % 2) * 0.06f;
                var size = i == 0 ? 0.14f : 0.09f + (i % 3) * 0.02f;
                var pos = new Vector3(Mathf.Sin(a) * r, 0.09f + (i % 3) * 0.025f, Mathf.Cos(a) * r);
                var color = FireColors[i % FireColors.Length];
                var flame = Part($"Ember{i}", pos, Vector3.one * size, color, fireMaterial, color * 1.6f);
                flame.localRotation = Quaternion.Euler(Random.Range(-20f, 20f), Random.Range(0f, 90f), Random.Range(-20f, 20f));
                flame.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                flames[i] = flame;
                flameBase[i] = pos;
                flamePhase[i] = Random.value * 10f;
            }

            var fx = ParticleFx.Instantiate(ParticleFx.Campfire);
            if (fx != null)
            {
                fireFx = fx.transform;
                fireFx.SetParent(transform, false);
                fireFx.localPosition = Vector3.zero;
                fireSystems = fx.GetComponentsInChildren<ParticleSystem>(true);
                fireRates = new float[fireSystems.Length];
                fireSizes = new float[fireSystems.Length];
                fireSpeeds = new float[fireSystems.Length];
                for (int i = 0; i < fireSystems.Length; i++)
                {
                    fireRates[i] = fireSystems[i].emission.rateOverTimeMultiplier;
                    fireSizes[i] = fireSystems[i].main.startSizeMultiplier;
                    fireSpeeds[i] = fireSystems[i].main.startSpeedMultiplier;
                    fireSystems[i].Play(false);
                }

                var glowTransform = fireFx.Find("FloorGlow");
                floorGlow = glowTransform != null ? glowTransform.GetComponent<Renderer>() : null;
                if (floorGlow != null)
                {
                    glowColor = floorGlow.sharedMaterial.GetColor(ColorId);
                    glowBlock = new MaterialPropertyBlock();
                }
            }

            // Чтобы не заходить в огонь: низкий блок в размер кольца камней.
            var blocker = gameObject.AddComponent<BoxCollider>();
            blocker.center = new Vector3(0f, 0.3f, 0f);
            blocker.size = new Vector3(0.9f, 0.6f, 0.9f);
        }

        private Transform Part(string name, Vector3 position, Vector3 size, Color color, Material material, Color? emission = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = position;
            go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>();
            if (material != null)
                r.sharedMaterial = material;
            var block = new MaterialPropertyBlock();
            block.SetColor(BaseColorId, color);
            block.SetColor("_Color", color);
            if (emission.HasValue)
                block.SetColor(EmissionColorId, emission.Value);
            r.SetPropertyBlock(block);
            return go.transform;
        }

        private Material FireMaterial()
        {
            var source = worldMaterial != null ? worldMaterial : new Material(CurvedWorld.FindLit());
            var m = new Material(source) { name = "BonfireFire" };
            m.mainTexture = null;
            if (m.HasProperty("_BaseMap"))
                m.SetTexture("_BaseMap", null);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return m;
        }

        private void Update()
        {
            if (flames == null)
                return;
            var t = Time.time;
            flare = Mathf.MoveTowards(flare, 0f, Time.deltaTime * 0.8f);
            var boost = 1f + flare * 0.8f;
            for (int i = 0; i < flames.Length; i++)
            {
                // Угли тлеют: мягко пульсируют размером, на отдыхе чуть подрастают.
                var ph = flamePhase[i] + t * (0.9f + i * 0.12f);
                var baseSize = i == 0 ? 0.14f : 0.09f + (i % 3) * 0.02f;
                flames[i].localScale = Vector3.one * baseSize * (0.92f + Mathf.Sin(ph) * 0.08f) * (1f + flare * 0.2f);
            }

            // Пламя «дышит» (≈1.4 с), на отдыхе вспыхивает выше и гуще; пятно на полу мерцает вместе с ним.
            // Меняется только размер и скорость НОВЫХ лепестков: масштаб всего эффекта качал бы уже летящие частицы
            // разом, и огонь шёл бы волнами, а не ровным потоком.
            var breath = 1f + 0.08f * Mathf.Sin(t * Mathf.PI * 2f / BreathPeriod);
            if (fireFx != null)
            {
                for (int i = 0; i < fireSystems.Length; i++)
                {
                    var emission = fireSystems[i].emission;
                    emission.rateOverTimeMultiplier = fireRates[i] * boost;
                    var main = fireSystems[i].main;
                    main.startSizeMultiplier = fireSizes[i] * breath * (1f + 0.45f * flare);
                    main.startSpeedMultiplier = fireSpeeds[i] * (1f + 0.5f * flare);
                }
            }

            var flicker = 0.88f + 0.24f * Mathf.PerlinNoise(t * 1.4f, 0.3f);
            var glowLevel = flicker * breath * (1f + 0.6f * flare);
            GroundGlow.Set(this, transform.position, GlowRadius * (1f + 0.15f * flare), GroundGlowColor * glowLevel);
            if (floorGlow != null)
                floorGlow.enabled = !GroundGlow.TerrainShaded;
            if (floorGlow != null && floorGlow.enabled)
            {
                floorGlow.GetPropertyBlock(glowBlock);
                glowBlock.SetColor(ColorId, glowColor * glowLevel);
                floorGlow.SetPropertyBlock(glowBlock);
            }
        }
    }
}
