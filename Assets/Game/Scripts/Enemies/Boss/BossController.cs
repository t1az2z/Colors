using System.Collections.Generic;
using ColorsAction.Audio;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Localization;
using ColorsAction.Progression;
using GameCore.Config;
using GameCore.DI;
using GameCore.Events;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Босс «Chroma A» на сцене (GDD, раздел 11): тело-куб, два кулака и зелёный ромб второй стадии. Решения —
    /// <see cref="BossBrain"/> (без движка); здесь тело на <see cref="BoxMotor"/>, позы кулаков, прыжок, попадания по игроку,
    /// части-цели (<see cref="BossPart"/>), лучи (<see cref="BossBeam"/>), полоса внизу экрана (<see cref="BossBar"/>),
    /// тема босса (<see cref="MusicOverride"/>), сброс боя (смерть игрока, отдых у костра, игрок убежал) и победа.
    /// Пока вид — серые кубы (этап 1): тело — тот же скруглённый куб с глазами, что у игрока, кулаки — кубы цвета рук,
    /// ромб — октаэдр. Числа — Configs/Bosses.json.
    /// </summary>
    public sealed partial class BossController : GameBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly List<BossController> all = new List<BossController>();

        public static IReadOnlyList<BossController> All => all;

        private LevelBoss spawn;
        private Mesh bodyMesh;
        private Material[] bodyMaterials;

        private BossConfig config;
        private BossBrain brain;
        private GameSession session;
        private Palette palette;
        private IEventBus events;
        private ItemDatabase items;
        private MusicConfig music;
        private readonly List<System.IDisposable> subscriptions = new List<System.IDisposable>();

        private PlayerController player;
        private PlayerDamageReceiver playerDamage;
        private PlayerCombat playerCombat;

        private BoxMotor motor;
        private Collider motorCollider;
        private Transform body;
        private CubeDeformer deformer;
        private Renderer bodyRenderer;
        private MaterialPropertyBlock block;
        private CrackVisual cracks;
        private BossPart bodyPart;
        private Color bodyColor;
        private Color handColor;
        private Color crystalColor;
        private float bodyFlash;

        private readonly HandView[] hands = new HandView[2];

        private Transform crystal;
        private Renderer crystalRenderer;
        private BossPart crystalPart;
        private Transform shards;
        private float crystalSpin;
        private float crystalTilt;
        private float crystalHeight;
        private float crystalFlash;
        private Vector3 crystalShake;

        /// <summary>Атака «спираль»: наклон на бок (вокруг своей оси X, вращение — вокруг вертикали мира), высота перед спуском,
        /// наклон, с которым ромб упал (сбит из спирали — падает лёжа), вид снарядов.</summary>
        private float spiralTilt;
        private float spiralFrom;
        private float fallSpiralTilt;
        private Mesh shotMesh;
        private Material shotMaterial;
        private readonly List<BossSpiralShot> spiralShots = new List<BossSpiralShot>();

        private UnblockableMarker marker;
        private BossBar bar;
        private readonly List<BossBeam> beams = new List<BossBeam>();

        private Vector3 home;
        private float homeYaw;
        private float yaw;
        private Vector3 velocity;
        private Vector3 jumpFrom;
        private Vector3 jumpTo;
        private BoxMotor playerMotor;

        /// <summary>Где тело последний раз стояло на земле внутри арены: сюда оно возвращается, если провалилось.</summary>
        private Vector3 lastSafe;

        /// <summary>Сколько секунд тело подряд застряло в геометрии мира.</summary>
        private float embeddedTime;

        /// <summary>Сглаженная горизонтальная скорость игрока (по смещению за кадр) — для упреждения прыжка и залпа.</summary>
        private Vector3 playerVelocity;
        private Vector3 lastPlayerPos;
        private bool playerTracked;
        private bool shellBroken;
        private float shake;
        private int worldMask;

        /// <summary>Босс побеждён (ромб взорвался): точка на земле, где он погиб.</summary>
        public event System.Action<Vector3> Defeated;

        public BossBrain Brain => brain;
        public BossConfig Config => config;
        public string Id => spawn?.Id;
        public BossBar Bar => bar;

        /// <summary>Центр ромба в мире (сюда летят отражённые лучи).</summary>
        public Vector3 CrystalCenter => crystal != null ? crystal.position : transform.position + Vector3.up * 2f;

        /// <summary>Куда смотрит босс (поворот тела вокруг вертикали).</summary>
        public Quaternion FacingRotation => Facing;

        /// <summary>Рука в мире (0 — левая, 1 — правая), для автотестов.</summary>
        public Transform HandTransform(int hand) => hands[hand]?.T;

        /// <summary>Сколько лучей сейчас в воздухе (для автотестов).</summary>
        public IReadOnlyList<BossBeam> Beams => beams;

        /// <summary>Снаряды спирали в воздухе (для автотестов).</summary>
        public IReadOnlyList<BossSpiralShot> SpiralShots => spiralShots;

        /// <summary>
        /// Конец ромба: 0, 1 — длинные (верх и низ по его собственной оси), 2, 3 — боковые углы (по его оси X).
        /// Лёжа на боку все четыре смотрят вбок крестом — отсюда летят снаряды спирали.
        /// </summary>
        public Vector3 CrystalTip(int end)
        {
            var up = crystal != null ? crystal.up : Vector3.up;
            var right = crystal != null ? crystal.right : Vector3.right;
            var sign = end % 2 == 0 ? 1f : -1f;
            return end < 2
                ? CrystalCenter + up * (config.Crystal.Height * 0.5f) * sign
                : CrystalCenter + right * (config.Crystal.Width * 0.5f) * sign;
        }

        private float B => config.BodySize;
        private float H => config.HandSize;
        private Quaternion Facing => Quaternion.Euler(0f, yaw, 0f);

        private sealed class HandView
        {
            public int Index;
            public float Side;
            public Transform T;
            public Renderer R;
            public Collider C;
            public BossPart Part;
            public MaterialPropertyBlock Block;
            public float Flash;
            public Transform Mesh;
            public CubeDeformer Deformer;
            public int Chips;
            public Vector3 Kick;
            public bool Broken;
            public Vector3 SlamTarget;
            public Vector3 SlamGround;
            public Vector3 From;
        }

        /// <summary>Создать босса на сцене. Тело — скруглённый куб с глазами (меш и материалы игрока).</summary>
        public static BossController Spawn(LevelBoss spawn, Vector3 position, Transform parent, GameBootstrap bootstrap, Mesh mesh, Material[] materials)
        {
            var go = new GameObject($"Boss_{spawn.Type}_{spawn.Id}");
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.layer = EnemyController.EnemyLayer;
            var boss = go.AddComponent<BossController>();
            boss.spawn = spawn;
            boss.bodyMesh = mesh;
            boss.bodyMaterials = materials;
            bootstrap.Inject(go);
            return boss;
        }

        protected override void OnConstruct(IResolver resolver)
        {
            var configs = resolver.Resolve<ConfigService>();
            if (!configs.Exists(BossConfig.Key) || !configs.LoadTable<BossConfig>(BossConfig.Key).TryGet(spawn.Type ?? string.Empty, out config) || config == null)
            {
                Debug.LogError($"[Boss] Unknown boss type '{spawn.Type}' at {transform.position} — not in Bosses.json, skipped.");
                Destroy(gameObject);
                return;
            }

            session = resolver.Resolve<GameSession>();
            palette = resolver.Resolve<Palette>();
            events = resolver.Resolve<IEventBus>();
            items = resolver.Resolve<ItemDatabase>();
            music = configs.Exists(AudioConfig.Key) ? configs.Load<AudioConfig>(AudioConfig.Key).Music : new MusicConfig();
            var combat = configs.Load<CombatConfig>(ConfigKeys.Combat);
            brain = new BossBrain(config, (spawn.Id ?? "boss").GetHashCode(), combat?.Poise);
            if (spawn.WakeRadius > 0f)
                brain.WakeRadius = spawn.WakeRadius.Value;
            brain.StateChanged += OnStateChanged;
            brain.StepStarted += OnStepStarted;
            brain.Impact += OnImpact;
            brain.JumpTakeoff += OnJumpTakeoff;
            brain.HandBroken += OnHandBroken;
            brain.BeamFired += OnBeamFired;
            brain.SpiralShot += OnSpiralShot;
            brain.PoiseBroken += OnPoiseBroken;
            brain.PhaseChanged += OnPhaseChanged;
            brain.Died += OnDied;

            // Смерть игрока и отдых у костра — бой начинается заново целиком.
            subscriptions.Add(events.Subscribe<PlayerRespawned>(_ => ResetFight("player respawned")));
            subscriptions.Add(events.Subscribe<BonfireRested>(_ => ResetFight("bonfire rest")));

            home = transform.position;
            lastSafe = home;
            homeYaw = spawn.Yaw;
            yaw = homeYaw;
            worldMask = ~((1 << EnemyController.EnemyLayer) | (1 << Debris.Layer));
            Build();
            var strings = resolver.TryResolve<Strings>(out var s) ? s : null;
            bar = BossBar.Create(strings != null ? strings.Get(config.Name) : config.Name);
            ApplyPose(0f, true);
            if (!all.Contains(this))
                all.Add(this);
        }

        private void OnDestroy()
        {
            all.Remove(this);
            StopShardsLoop();
            foreach (var s in subscriptions)
                s.Dispose();
            subscriptions.Clear();
            if (bar != null)
                Destroy(bar.gameObject);
            if (marker != null)
                Destroy(marker.gameObject);
            ClearBeams();
            DestroyOwnMaterials();
            // Разлетевшиеся камни груды живут в мире отдельно от босса.
            foreach (var r in rocks)
                if (r?.T != null)
                    Destroy(r.T.gameObject);
            if (brain != null && brain.Fighting && MusicOverride.BossTheme != null)
                MusicOverride.BossTheme = null;
        }

        // ------------------------------------------------------------------ тело

        private void Build()
        {
            bodyColor = palette.Get(config.BodyColor);
            handColor = palette.Get(config.HandColor);
            crystalColor = palette.Get(config.CrystalColor);

            motor = gameObject.AddComponent<BoxMotor>();
            motor.Configure(0.9f * B, B, 1.05f);
            // Не сталкиваемся со своими частями и врагами (слой врагов) и осколками.
            motor.CollisionMask = worldMask;
            motorCollider = transform.Find("MotorCollider")?.GetComponent<Collider>();

            LoadArt();
            body = new GameObject("Body").transform;
            body.SetParent(transform, false);
            var meshGo = new GameObject("Mesh");
            meshGo.layer = gameObject.layer;
            meshGo.transform.SetParent(body, false);
            meshGo.transform.localScale = Vector3.one * B;
            meshGo.AddComponent<MeshFilter>().sharedMesh = bodyMesh;
            bodyRenderer = meshGo.AddComponent<MeshRenderer>();
            bodyRenderer.sharedMaterials = bodyMaterials;
            deformer = meshGo.AddComponent<CubeDeformer>();
            deformer.Configure(120f, 8f);
            block = new MaterialPropertyBlock();
            if (!HasArt)
            {
                cracks = meshGo.AddComponent<CrackVisual>();
                cracks.Init(bodyRenderer, deformer, bodyColor);
            }

            ApplyBodyColor();
            BuildPile();

            bodyPart = gameObject.AddComponent<BossPart>();
            bodyPart.Init(this, BossPartKind.Body);
            bodyPart.Register();

            for (int i = 0; i < 2; i++)
                hands[i] = BuildHand(i);

            BuildCrystal();
            marker = UnblockableMarker.Create(transform, B + 1.3f);
            body.rotation = Facing;
        }

        private HandView BuildHand(int index)
        {
            // Корень кулака — его центр: коллайдер-триггер и часть-цель; вид — дочерний меш (из ассета или серый куб).
            var go = new GameObject(index == 0 ? "HandLeft" : "HandRight");
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            var collider = go.AddComponent<BoxCollider>();
            collider.size = Vector3.one * H;
            // Кулак — цель ударов и пуль, но не стена: игрок и босс сквозь него проходят.
            collider.isTrigger = true;
            var part = go.AddComponent<BossPart>();
            part.Init(this, BossPartKind.Hand, index);
            part.Register();
            var view = new HandView
            {
                Index = index, Side = index == 0 ? -1f : 1f, T = go.transform, C = collider, Part = part,
                Block = new MaterialPropertyBlock()
            };
            BuildHandMesh(view);
            return view;
        }

        private void BuildCrystal()
        {
            var go = new GameObject("Crystal");
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            crystal = go.transform;
            var view = new GameObject("Mesh");
            view.layer = gameObject.layer;
            view.transform.SetParent(crystal, false);
            view.transform.localScale = new Vector3(config.Crystal.Width, config.Crystal.Height, config.Crystal.Width);
            if (!BuildArtCrystal(view.transform))
            {
                view.AddComponent<MeshFilter>().sharedMesh = Octahedron();
                crystalRenderer = view.AddComponent<MeshRenderer>();
                crystalRenderer.sharedMaterial = LitMaterial("BossCrystal (runtime)", crystalColor, true);
                if (crystalRenderer.sharedMaterial.HasProperty("_EmissionColor"))
                    crystalRenderer.sharedMaterial.SetColor("_EmissionColor", Pure(crystalColor) * config.Crystal.Glow);
            }
            var box = view.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(0.8f, 1f, 0.8f);
            crystalPart = go.AddComponent<BossPart>();
            crystalPart.Init(this, BossPartKind.Crystal);
            crystalPart.Register();

            shards = new GameObject("Shards").transform;
            shards.SetParent(crystal, false);
            var shardMaterial = LitMaterial("BossShard (runtime)", palette.Get("yellow"), false);
            var artRing = BuildArtRing(shards);
            for (int i = 0; i < 8 && !artRing; i++)
            {
                var s = GameObject.CreatePrimitive(PrimitiveType.Cube);
                s.name = "Shard";
                Destroy(s.GetComponent<Collider>());
                s.layer = Debris.Layer;
                s.transform.SetParent(shards, false);
                var a = i * Mathf.PI * 2f / 8f;
                s.transform.localPosition = new Vector3(Mathf.Cos(a) * 1.8f, Mathf.Sin(a * 3f) * 0.35f, Mathf.Sin(a) * 1.8f);
                s.transform.localRotation = Quaternion.Euler(i * 37f, i * 53f, i * 21f);
                s.transform.localScale = new Vector3(0.32f, 0.2f, 0.45f);
                s.GetComponent<Renderer>().sharedMaterial = shardMaterial;
            }

            shards.gameObject.SetActive(false);
            crystal.gameObject.SetActive(false);
        }

        private static Material LitMaterial(string name, Color color, bool glow)
        {
            var m = new Material(CurvedWorld.FindLit()) { name = name, enableInstancing = true };
            if (m.HasProperty(BaseColorId))
                m.SetColor(BaseColorId, color);
            m.color = color;
            if (glow && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", color * 0.6f);
            }

            return m;
        }

        /// <summary>Октаэдр с острыми гранями (свои вершины у каждой грани): ромб второй стадии, высота и ширина 1.</summary>
        private static Mesh Octahedron()
        {
            var top = new Vector3(0f, 0.5f, 0f);
            var bottom = new Vector3(0f, -0.5f, 0f);
            var ring = new[] { new Vector3(0.5f, 0f, 0f), new Vector3(0f, 0f, 0.5f), new Vector3(-0.5f, 0f, 0f), new Vector3(0f, 0f, -0.5f) };
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i < 4; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % 4];
                Face(v, t, top, b, a);
                Face(v, t, bottom, a, b);
            }

            var mesh = new Mesh { name = "BossCrystal" };
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void Face(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c)
        {
            var i = v.Count;
            v.Add(a);
            v.Add(b);
            v.Add(c);
            t.Add(i);
            t.Add(i + 1);
            t.Add(i + 2);
        }

        // ------------------------------------------------------------------ кадр

        private void Update()
        {
            if (brain == null)
                return;
            if (player == null)
            {
                player = FindAnyObjectByType<PlayerController>();
                playerDamage = player != null ? player.GetComponent<PlayerDamageReceiver>() : null;
                playerCombat = player != null ? player.GetComponent<PlayerCombat>() : null;
                playerMotor = player != null ? player.GetComponent<BoxMotor>() : null;
                playerTracked = false;
            }

            var dt = Time.deltaTime;
            TrackPlayer(dt);
            var toPlayer = player != null ? player.transform.position - transform.position : Vector3.forward * 1000f;
            var vertical = Mathf.Abs(toPlayer.y);
            toPlayer.y = 0f;
            var distance = toPlayer.magnitude;
            var available = player != null && (playerDamage == null || !playerDamage.Dead) && vertical < 4f;

            // Игрок убежал далеко от места босса — босс возвращается и ложится с полным здоровьем.
            if (brain.Fighting && player != null && (playerDamage == null || !playerDamage.Dead) && FromHome(player.transform.position) > config.LeashRadius)
                brain.BeginReturn();

            var intent = brain.Tick(dt, distance, available);
            if (brain.State == BossState.Returning)
            {
                if (brain.Phase == 2 || FromHome(transform.position) < 0.6f)
                {
                    ResetFight("player ran away");
                    return;
                }

                var back = home - transform.position;
                back.y = 0f;
                Move(back.normalized * config.MoveSpeed, dt);
                Turn(back, dt);
            }
            else if (brain.State == BossState.JumpAir)
            {
                var p = brain.StateProgress;
                transform.position = Vector3.Lerp(jumpFrom, jumpTo, p) + Vector3.up * (4f * config.Jump.Height * p * (1f - p));
                motor.VerticalVelocity = 0f;
                if (p > 0.5f)
                    PushPlayerOut(true); // спуск: тело не опускается на игрока, а выталкивает его из-под себя
            }
            else if (brain.Phase == 1 || brain.State == BossState.Transform)
            {
                var dir = distance > 0.01f ? toPlayer / distance : Facing * Vector3.forward;
                Move(dir * intent.MoveSpeed, dt);
                if (intent.FacePlayer && distance > 0.01f)
                    Turn(toPlayer, dt);
            }
            else
            {
                Move(Vector3.zero, dt);
            }

            KeepOnGround(dt);

            // Стадия 1: тело никогда не стоит на игроке — ни после прыжка, ни в сериях ударов.
            if (!shellBroken && brain.State != BossState.JumpAir)
                PushPlayerOut(brain.State == BossState.JumpLand);
            body.rotation = Facing;
            ApplyPose(dt, false);
            UpdateArt(dt);
            UpdateBars();
            marker.Set(brain.UnblockableTelegraph);
            for (int i = beams.Count - 1; i >= 0; i--)
                if (beams[i] == null)
                    beams.RemoveAt(i);
            for (int i = spiralShots.Count - 1; i >= 0; i--)
                if (spiralShots[i] == null)
                    spiralShots.RemoveAt(i);
        }

        /// <summary>Сколько тело может провалиться ниже последнего надёжного места, прежде чем его вернут туда.</summary>
        private const float FallLimit = 4f;

        /// <summary>
        /// Страховка: тело ушло под пол (из сплошного воксельного массива его не выталкивает — он полый внутри для физики)
        /// или застряло в стене — вернуть на последнее место, где оно стояло на земле внутри арены.
        /// </summary>
        private void KeepOnGround(float dt)
        {
            if (brain.State == BossState.JumpAir || brain.State == BossState.Dying || brain.State == BossState.Dead)
            {
                embeddedTime = 0f;
                return;
            }

            var pos = transform.position;
            var core = Vector3.one * (0.3f * B);
            var embedded = Physics.CheckBox(pos + Vector3.up * (0.5f * B), core, Quaternion.identity, WorldNoPlayer, QueryTriggerInteraction.Ignore);
            embeddedTime = embedded ? embeddedTime + dt : 0f;
            if (motor.Grounded && !embedded && FromHome(pos) <= config.LeashRadius + 2f)
            {
                lastSafe = pos;
                return;
            }

            if (pos.y < lastSafe.y - FallLimit || embeddedTime > 0.25f)
            {
                Debug.LogWarning($"[Boss] {Id}: body {(embedded ? "stuck in the world" : "fell through")} at {pos} — back to {lastSafe}");
                motor.Teleport(lastSafe);
                velocity = Vector3.zero;
                embeddedTime = 0f;
            }
        }

        /// <summary>Мир без игрока: опора и препятствия для тела босса.</summary>
        private int WorldNoPlayer
        {
            get
            {
                var layer = player != null ? player.gameObject.layer : LayerMask.NameToLayer("Player");
                return layer >= 0 ? worldMask & ~(1 << layer) : worldMask;
            }
        }

        private float FromHome(Vector3 p)
        {
            var d = p - home;
            d.y = 0f;
            return d.magnitude;
        }

        private void Move(Vector3 desired, float dt)
        {
            // Вплотную к игроку тело к нему не идёт: иначе шаг (ступенька мотора 1.05 > роста игрока) забирался на игрока
            // и тот оказывался под боссом. К границе касания подходит плавно (скорость к игроку падает до нуля на
            // последних 0.8 м и не перескакивает границу за кадр) — резкое «шаг/стоп» каждый кадр трясло обоих.
            // Отходить и идти вбок можно.
            if (player != null && !shellBroken && dt > 0f)
            {
                var to = player.transform.position - transform.position;
                to.y = 0f;
                var distance = to.magnitude;
                var contact = 0.45f * B + PlayerHalfWidth + 0.3f;
                if (distance < contact + 0.8f && distance > 0.0001f)
                {
                    var dir = to / distance;
                    var room = Mathf.Max(0f, distance - contact);
                    var limit = Mathf.Min(config.MoveSpeed * Mathf.Clamp01(room / 0.8f), room / dt);
                    var toward = Vector3.Dot(desired, dir);
                    if (toward > limit)
                        desired -= dir * (toward - limit);
                    var v = Vector3.Dot(velocity, dir);
                    if (v > limit)
                        velocity -= dir * (v - limit);
                }
            }

            velocity = Vector3.MoveTowards(velocity, desired, 20f * dt);
            var vBefore = motor.VerticalVelocity;
            motor.VerticalVelocity = Mathf.Max(vBefore - 30f * (vBefore < 0f ? 1.4f : 1f) * dt, -25f);
            motor.Move(velocity * dt, dt, (vBefore + motor.VerticalVelocity) * 0.5f * dt);
            // Тяжёлый шаг каждые StepStride кубов пути (каменное тело ходит только в стадии 1).
            if (motor.Grounded && !shellBroken && velocity.sqrMagnitude > 0.09f)
            {
                stepTravel += velocity.magnitude * dt;
                if (stepTravel >= StepStride)
                {
                    stepTravel -= StepStride;
                    GameAudio.Play("boss.step", transform.position);
                }
            }
        }

        /// <summary>Путь между звуками шагов, кубы.</summary>
        private const float StepStride = 1.2f;

        private float stepTravel;

        /// <summary>Звучит луп гула кольца осколков вокруг ромба (пока кольцо видно).</summary>
        private bool shardsLoop;

        private void StopShardsLoop()
        {
            if (!shardsLoop)
                return;
            shardsLoop = false;
            if (shards != null)
                GameAudio.RemoveEmitter(shards);
        }

        private void Turn(Vector3 toward, float dt)
        {
            toward.y = 0f;
            if (toward.sqrMagnitude < 0.0001f)
                return;
            yaw = Mathf.MoveTowardsAngle(yaw, Mathf.Atan2(toward.x, toward.z) * Mathf.Rad2Deg, config.TurnSpeed * dt);
        }

        private Vector3 PlayerFoot => player != null ? player.transform.position : transform.position + Facing * Vector3.forward * 3f;

        /// <summary>Точка земли под <paramref name="p"/>; нет земли — высота ног босса.</summary>
        private Vector3 GroundAt(Vector3 p)
        {
            if (Physics.Raycast(new Vector3(p.x, transform.position.y + 4f, p.z), Vector3.down, out var hit, 12f,
                    worldMask & ~(player != null ? 1 << player.gameObject.layer : 0), QueryTriggerInteraction.Ignore))
                return hit.point;
            return new Vector3(p.x, transform.position.y, p.z);
        }

        /// <summary>
        /// Куда опустится кулак: к игроку, со смещением вбок к своей стороне (<see cref="BossSlamConfig.SideOffset"/>:
        /// левая бьёт левее линии перед боссом, правая — правее), не дальше <see cref="BossSlamConfig.Reach"/> и не вплотную к телу.
        /// </summary>
        private Vector3 SlamPoint(Vector3 target, float side)
        {
            var v = target - transform.position;
            v.y = 0f;
            var min = B * 0.5f + H * 0.5f + 0.2f;
            var len = v.magnitude;
            var forward = len > 0.001f ? v / len : Facing * Vector3.forward;
            var right = Vector3.Cross(Vector3.up, forward);
            v = forward * Mathf.Max(len, min) + right * (side * config.Slam.SideOffset);
            len = v.magnitude;
            if (len > config.Slam.Reach)
                v = v / len * config.Slam.Reach;
            return transform.position + v;
        }

        // ------------------------------------------------------------------ позы

        private Vector3 Local(float x, float y, float z) => transform.position + Facing * new Vector3(x, y, z);

        /// <summary>Кулак в покое лежит на земле рядом с телом (пауза между атаками, подход, вторая рука в серии).</summary>
        private Vector3 RestPose(HandView h, float bob)
        {
            return Local(h.Side * (B * 0.5f + H * 0.5f + 0.12f), H * 0.5f, 0.35f);
        }

        private Vector3 GroundPose(HandView h, float spread) =>
            Local(h.Side * (B * 0.5f + H * 0.5f + 0.1f + spread), H * 0.5f - 0.05f, 0.55f);

        private void ApplyPose(float dt, bool snap)
        {
            var state = brain.State;
            var p = brain.StateProgress;

            // Тело: лежит грудой (утоплено в землю), поднимается, оседает в стане, сжимается перед прыжком.
            var sink = 0f;
            var squash = 0f;
            var pitch = 0f;
            var blink = 0f;
            switch (state)
            {
                case BossState.Dormant:
                    sink = 0.38f;
                    squash = -0.15f;
                    pitch = 0.18f;
                    blink = 1f;
                    break;
                case BossState.Waking:
                    var e = Smooth(p);
                    sink = 0.38f * (1f - e);
                    squash = -0.15f * (1f - e);
                    pitch = 0.18f * (1f - e);
                    blink = 1f - Smooth(Mathf.Clamp01((p - 0.6f) / 0.4f));
                    shake = Mathf.Max(shake, 0.04f * (1f - e));
                    break;
                case BossState.Stunned:
                    squash = -0.2f;
                    pitch = 0.25f;
                    blink = 0.6f;
                    break;
                case BossState.JumpCrouch:
                    squash = -0.38f * Smooth(p);
                    break;
                case BossState.JumpAir:
                    squash = 0.18f * (1f - p);
                    break;
                case BossState.Transform:
                    shake = Mathf.Max(shake, 0.02f + 0.1f * p);
                    blink = 0.4f;
                    break;
            }

            body.localPosition = Vector3.down * (sink * B) + Random.insideUnitSphere * shake;
            shake = Mathf.MoveTowards(shake, 0f, dt * 0.3f);
            deformer.SquashTarget = squash;
            deformer.PitchTarget = pitch;
            deformer.EyeBlink = blink;
            deformer.DirectSquash = Mathf.Sin(Time.time * 2.1f) * 0.015f;
            if (player != null)
            {
                var local = Quaternion.Inverse(Facing) * (player.transform.position - transform.position);
                deformer.EyeOffset = Vector2.MoveTowards(deformer.EyeOffset, new Vector2(Mathf.Clamp(local.x * 0.03f, -0.08f, 0.08f), 0f), dt);
            }

            if (bodyFlash > 0f || state == BossState.Transform)
            {
                bodyFlash = Mathf.Max(0f, bodyFlash - dt);
                ApplyBodyColor();
            }

            // Превращение: каменная оболочка разлетается, внутри — ромб.
            if (state == BossState.Transform && p >= 0.55f && !shellBroken)
                BreakShell();

            foreach (var h in hands)
                ApplyHand(h, dt, snap);
            ApplyCrystal(dt, snap);
        }

        private void ApplyHand(HandView h, float dt, bool snap)
        {
            if (h.Broken)
                return;
            var state = brain.State;
            var p = brain.StateProgress;
            var target = RestPose(h, 1f);
            var sharp = 10f;
            var tilt = Quaternion.identity;
            var mine = (state == BossState.Slam || state == BossState.Punch) && brain.StepHand == h.Index;
            switch (state)
            {
                case BossState.Dormant:
                    target = GroundPose(h, 0.15f);
                    tilt = Quaternion.Euler(8f, 0f, h.Side * 12f);
                    break;
                case BossState.Waking:
                    target = Vector3.Lerp(GroundPose(h, 0.15f), RestPose(h, 1f), Smooth(Mathf.Clamp01((p - 0.3f) / 0.7f)));
                    break;
                case BossState.Stunned:
                    target = GroundPose(h, 0.35f);
                    tilt = Quaternion.Euler(10f, 0f, h.Side * 18f);
                    sharp = 6f;
                    break;
                case BossState.JumpCrouch:
                    target = GroundPose(h, 0.25f);
                    sharp = 14f;
                    break;
                case BossState.JumpAir:
                    target = Local(h.Side * (B * 0.5f + H * 0.5f - 0.1f), B + 0.5f, 0.2f);
                    sharp = 16f;
                    break;
                case BossState.JumpLand:
                    target = GroundPose(h, 0.3f);
                    sharp = 30f;
                    break;
                case BossState.Slam when mine:
                    target = SlamPose(h, dt, out sharp);
                    // Кулак в атаке чуть повёрнут к центру.
                    tilt = Quaternion.Euler(0f, -h.Side * config.HandInwardYaw, 0f);
                    break;
                case BossState.Punch when mine:
                    target = PunchPose(h, out sharp);
                    tilt = Quaternion.Euler(0f, -h.Side * config.HandInwardYaw, 0f);
                    break;
                case BossState.Slam:
                case BossState.Punch:
                    target = RestPose(h, 0f);
                    break;
            }

            h.Kick = Vector3.MoveTowards(h.Kick, Vector3.zero, dt * 3f);
            var k = snap ? 1f : 1f - Mathf.Exp(-sharp * dt);
            h.T.position = Vector3.Lerp(h.T.position, target, k) + (snap ? Vector3.zero : h.Kick * dt * 8f);
            h.T.rotation = Quaternion.Slerp(h.T.rotation, Facing * tilt, snap ? 1f : 1f - Mathf.Exp(-8f * dt));
            h.Flash = Mathf.Max(0f, h.Flash - dt);
            if (!HasArt && (h.Flash > 0f || snap))
            {
                h.R.GetPropertyBlock(h.Block);
                h.Block.SetColor(BaseColorId, Color.Lerp(handColor, Color.white, Mathf.Clamp01(h.Flash / 0.12f) * 0.8f));
                h.R.SetPropertyBlock(h.Block);
            }
        }

        /// <summary>Удар сверху: замах — кулак поднимается над точкой удара (следит за игроком до 70% замаха), удар — падает.</summary>
        private Vector3 SlamPose(HandView h, float dt, out float sharp)
        {
            var c = config.Slam;
            var p = brain.StepProgress;
            switch (brain.StepPhase)
            {
                case BossStepPhase.Windup:
                    if (p < 0.7f)
                    {
                        h.SlamTarget = Vector3.MoveTowards(h.SlamTarget, SlamPoint(PlayerFoot, h.Side), 9f * dt);
                        h.SlamGround = GroundAt(h.SlamTarget);
                    }

                    sharp = 30f;
                    var raised = h.SlamGround + Vector3.up * (c.LiftHeight + H * 0.5f);
                    return Vector3.Lerp(h.From, raised, Smooth(p)) + Vector3.up * (Mathf.Sin(p * Mathf.PI) * 0.6f);
                case BossStepPhase.Strike:
                    sharp = 80f;
                    return Vector3.Lerp(h.SlamGround + Vector3.up * (c.LiftHeight + H * 0.5f), h.SlamGround + Vector3.up * (H * 0.5f), p * p);
                default:
                    sharp = 40f;
                    return h.SlamGround + Vector3.up * (H * 0.5f);
            }
        }

        /// <summary>Удар кулаком: замах назад, выпад вперёд на дальность удара; поглощённый парированием — отлетает вверх-назад.</summary>
        private Vector3 PunchPose(HandView h, out float sharp)
        {
            var p = brain.StepProgress;
            var pulled = Local(h.Side * (B * 0.5f + H * 0.5f + 0.15f), H * 0.5f + 0.7f, -0.7f);
            // Кулак приходит не в центр перед боссом, а ближе к своей стороне.
            var thrust = Local(h.Side * config.Punch.SideOffset, 0.95f, config.Punch.Range - H * 0.5f);
            switch (brain.StepPhase)
            {
                case BossStepPhase.Windup:
                    sharp = 14f;
                    deformer.TwistTarget = -h.Side * 0.25f * p;
                    return Vector3.Lerp(h.From, pulled, Smooth(p));
                case BossStepPhase.Strike:
                    sharp = 90f;
                    deformer.TwistTarget = h.Side * 0.3f;
                    return Vector3.Lerp(pulled, thrust, 1f - (1f - p) * (1f - p));
                case BossStepPhase.Deflected:
                    sharp = 10f;
                    deformer.TwistTarget = 0f;
                    return Local(h.Side * (B * 0.5f + H * 0.5f), H * 0.5f + 1.2f, 0.4f);
                default:
                    sharp = 40f;
                    deformer.TwistTarget = h.Side * 0.3f * (1f - p);
                    return thrust;
            }
        }

        private void ApplyCrystal(float dt, bool snap)
        {
            var state = brain.State;
            if (brain.Phase != 2)
            {
                if (crystal.gameObject.activeSelf)
                    crystal.gameObject.SetActive(false);
                return;
            }

            if (state == BossState.Dead)
                return;
            var c = config.Crystal;
            var p = brain.StateProgress;
            var low = c.Width * 0.5f + 0.1f;
            var hover = c.HoverHeight + Mathf.Sin(Time.time * 2f) * 0.12f;
            var scale = 1f;
            switch (state)
            {
                case BossState.Transform:
                    // Ромб всегда был внутри: до разлёта оболочки его не видно, после — он сразу во весь рост.
                    if (!shellBroken)
                    {
                        if (crystal.gameObject.activeSelf)
                            crystal.gameObject.SetActive(false);
                        return;
                    }

                    crystalHeight = B * 0.5f;
                    crystalTilt = 0f;
                    spiralTilt = 0f;
                    break;
                case BossState.CrystalRise:
                    crystalHeight = Mathf.Lerp(B * 0.5f, hover, Smooth(p));
                    break;
                case BossState.CrystalFall:
                    // Сбит из спирали — уже лежит на боку и просто падает; иначе заваливается на бок.
                    crystalHeight = Mathf.Lerp(crystalHeight, low, p * p);
                    crystalTilt = Mathf.Lerp(0f, FallTilt, Smooth(p));
                    break;
                case BossState.CrystalFallen:
                    crystalHeight = low;
                    crystalTilt = FallTilt + Mathf.Sin(Time.time * 9f) * 2f * (1f - p);
                    break;
                case BossState.CrystalRecover:
                    crystalHeight = Mathf.Lerp(low, hover, Smooth(p));
                    crystalTilt = Mathf.Lerp(FallTilt, 0f, Smooth(p));
                    spiralTilt = Mathf.Lerp(fallSpiralTilt, 0f, Smooth(p));
                    break;
                case BossState.CrystalSpiralDown:
                {
                    // Спуск к земле, потом поворот на бок.
                    var s = c.Spiral;
                    var t = brain.StateTime;
                    crystalHeight = Mathf.Lerp(spiralFrom, s.Height, Smooth(t / Mathf.Max(0.01f, s.Lower)));
                    spiralTilt = Mathf.Lerp(0f, 90f, Smooth((t - s.Lower) / Mathf.Max(0.01f, s.Tilt)));
                    crystalTilt = Mathf.MoveTowards(crystalTilt, 0f, dt * 90f);
                    break;
                }
                case BossState.CrystalSpiral:
                    crystalHeight = c.Spiral.Height + Mathf.Sin(Time.time * 2f) * 0.05f;
                    spiralTilt = 90f;
                    crystalTilt = 0f;
                    break;
                case BossState.CrystalSpiralUp:
                {
                    // Встаёт, потом поднимается в воздух.
                    var s = c.Spiral;
                    var t = brain.StateTime;
                    spiralTilt = Mathf.Lerp(90f, 0f, Smooth(t / Mathf.Max(0.01f, s.Tilt)));
                    crystalHeight = Mathf.Lerp(s.Height, hover, Smooth((t - s.Tilt) / Mathf.Max(0.01f, s.Rise)));
                    break;
                }
                case BossState.Dying:
                    crystalShake = Random.insideUnitSphere * 0.12f * p;
                    scale = 1f + Mathf.Sin(Time.time * 40f) * 0.05f * p;
                    break;
                default:
                    crystalHeight = Mathf.MoveTowards(crystalHeight, hover, dt * 3f);
                    crystalTilt = Mathf.MoveTowards(crystalTilt, 0f, dt * 90f);
                    spiralTilt = Mathf.MoveTowards(spiralTilt, 0f, dt * 90f);
                    break;
            }

            crystalSpin += brain.SpinSpeed * dt;
            crystal.position = transform.position + Vector3.up * crystalHeight + crystalShake;
            // Наклон спирали — вокруг своей оси X до вращения: лёжа на боку ромб крутится вокруг вертикали мира, концы метут по кругу.
            crystal.rotation = Quaternion.AngleAxis(crystalTilt, Facing * Vector3.right) * Quaternion.Euler(0f, crystalSpin, 0f) *
                               Quaternion.AngleAxis(spiralTilt, Vector3.right);
            crystal.localScale = Vector3.one * scale;

            // Кольцо осколков (референс 3): проявляется на раскрутке, держится в залпе, гаснет при замедлении.
            var ring = state == BossState.CrystalSpinUp ? p : state == BossState.CrystalVolley ? 1f : state == BossState.CrystalSpinDown ? 1f - p : 0f;
            shards.gameObject.SetActive(ring > 0.01f);
            // Гул кольца — пока кольцо видно (луп следует за ромбом).
            if (ring > 0.01f && !shardsLoop)
            {
                shardsLoop = true;
                GameAudio.AddEmitter("boss.shards_loop", shards);
            }
            else if (ring <= 0.01f)
                StopShardsLoop();
            if (ring > 0.01f)
            {
                shards.localScale = Vector3.one * (0.4f + 0.6f * ring) / Mathf.Max(0.01f, scale);
                // Кольцо вращается медленнее ромба и не наклоняется вместе с ним.
                shards.rotation = Quaternion.Euler(0f, crystalSpin * 0.35f, 0f);
            }

            if (crystalFlash > 0f || state == BossState.Dying)
            {
                crystalFlash = Mathf.Max(0f, crystalFlash - dt);
                var white = state == BossState.Dying ? 0.5f + 0.5f * Mathf.Sin(Time.time * 30f) : Mathf.Clamp01(crystalFlash / 0.12f);
                var mpb = new MaterialPropertyBlock();
                crystalRenderer.GetPropertyBlock(mpb, 0);
                var baseColor = HasArt && art.Crystal != null ? art.Crystal.color : crystalColor;
                mpb.SetColor(BaseColorId, Color.Lerp(baseColor, Color.white, white * 0.8f));
                crystalRenderer.SetPropertyBlock(mpb, 0);
            }
        }

        /// <summary>Наклон упавшего ромба: сбит из спирали (уже лежит на боку) — без наклона, иначе заваливается на 78°.</summary>
        private float FallTilt => fallSpiralTilt > 45f ? 0f : 78f;

        private void ApplyBodyColor()
        {
            var white = Mathf.Clamp01(bodyFlash / 0.12f);
            var color = bodyColor;
            if (brain != null && brain.State == BossState.Transform)
                color = Color.Lerp(bodyColor, crystalColor, 0.5f + 0.5f * Mathf.Sin(Time.time * (6f + 30f * brain.StateProgress)));
            if (HasArt)
            {
                color = brain != null && brain.State == BossState.Transform
                    ? Color.Lerp(StoneTint(false), crystalColor, 0.5f + 0.5f * Mathf.Sin(Time.time * (6f + 30f * brain.StateProgress)))
                    : StoneTint(false);
                // Камень с трещинами стадии; в превращении свечение трещин разгорается.
                var glow = brain != null && brain.State == BossState.Transform ? 1f + brain.StateProgress : bodyStage <= 0 ? 0f : bodyStage == 1 ? 0.6f : 1f;
                ApplyStone(bodyRenderer, block, Mathf.Max(0, bodyStage), Color.Lerp(color, Color.white, white * 0.8f), glow);
                return;
            }

            bodyRenderer.GetPropertyBlock(block, 0);
            block.SetColor(BaseColorId, Color.Lerp(color, Color.white, white * 0.8f));
            bodyRenderer.SetPropertyBlock(block, 0);
        }

        private void UpdateBars()
        {
            var poise = brain.Stunned ? 1f - brain.StateProgress : brain.Poise.Fraction;
            // Одна полоса на весь бой (внизу экрана); своих полос над кулаками нет — урон по руке виден по трещинам.
            bar.Set(brain.HealthFraction, poise, brain.Stunned);
            if (cracks != null)
                cracks.Refresh(brain.Phase == 1 ? brain.HealthFraction : 1f);
        }

        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        // ------------------------------------------------------------------ события мозга

        private void OnStateChanged(BossState state)
        {
            switch (state)
            {
                case BossState.Waking:
                    ScatterPile();
                    GameAudio.Play("boss.wake", transform.position);
                    MusicOverride.BossTheme = music.BossTheme(1);
                    bar.Show(true);
                    break;
                case BossState.Slam:
                    GameAudio.Play("elite.unblockable", transform.position);
                    break;
                case BossState.JumpCrouch:
                    if (brain.StepIndex == 0) // знак — на всю серию прыжков, звук — один раз
                        GameAudio.Play("elite.unblockable", transform.position);
                    break;
                case BossState.JumpLand:
                    deformer.SetSquash(-0.45f, -3f);
                    break;
                case BossState.Stunned:
                    deformer.SetSquash(-0.3f, -2f);
                    break;
                case BossState.HandBreak:
                    deformer.SetSquash(-0.25f, -2f);
                    shake = 0.08f;
                    break;
                case BossState.Transform:
                    GameAudio.Play("boss.transition", transform.position);
                    break;
                case BossState.CrystalFall:
                    fallSpiralTilt = spiralTilt;
                    break;
                case BossState.CrystalSpiralDown:
                    spiralFrom = crystalHeight;
                    fallSpiralTilt = 0f;
                    GameAudio.Play("boss.windup", CrystalCenter);
                    break;
                case BossState.CrystalWindow:
                    fallSpiralTilt = 0f;
                    break;
                case BossState.CrystalFallen:
                    // Ромб упал на землю (звук стана уже прозвучал, когда лопнула шкала).
                    GameAudio.Play("boss.slam", CrystalCenter);
                    break;
                case BossState.Dying:
                    ClearBeams();
                    break;
            }
        }

        private void OnStepStarted(BossAttack attack, int hand, int step)
        {
            var h = hands[hand];
            h.From = h.T.position;
            if (attack == BossAttack.Slam)
            {
                h.SlamTarget = SlamPoint(PlayerFoot, h.Side);
                h.SlamGround = GroundAt(h.SlamTarget);
            }

            GameAudio.Play("boss.windup", h.T.position);
        }

        private void OnJumpTakeoff()
        {
            jumpFrom = transform.position;
            // Целится не в игрока, а туда, где он будет к приземлению (скорость × время полёта × jump.lead).
            var v = PredictPlayer(config.Jump.Air, config.Jump.Lead) - transform.position;
            v.y = 0f;
            if (v.magnitude > config.Jump.MaxDistance)
                v = v.normalized * config.Jump.MaxDistance;
            // Приземляется вплотную к игроку, а не на него: удар по области и так накрывает, а тело не вдавливает игрока в пол.
            var gap = B * 0.5f + PlayerHalfWidth + 0.15f;
            v = v.magnitude > gap ? v - v.normalized * gap : Vector3.zero;
            jumpTo = JumpLanding(transform.position, v);
            deformer.SetSquash(0.3f, 3f);
            Turn(v, 10f);
        }

        /// <summary>На сколько выше или ниже места взлёта может быть земля в точке приземления (ступень мотора).</summary>
        private const float LandingStep = 1.1f;

        /// <summary>
        /// Куда приземлиться прыжком на <paramref name="v"/> от <paramref name="from"/>: самая дальняя точка на этой линии,
        /// где под всем телом есть земля почти на той же высоте, тело помещается, по пути дуга не проходит сквозь стены
        /// и точка внутри арены (радиус возврата от дома). Раньше точка бралась одним лучом: за краем арены (пустота)
        /// босс садился на высоте ног и падал вниз, а внутри стены — застревал и проваливался сквозь пол.
        /// Нет такой точки — прыжок на месте.
        /// </summary>
        public Vector3 JumpLanding(Vector3 from, Vector3 v)
        {
            v.y = 0f;
            var len = v.magnitude;
            if (len < 0.01f)
                return from;
            var dir = v / len;
            var mask = WorldNoPlayer;
            for (var d = len; d > 0.01f; d -= 0.5f)
                if (TryLanding(from, from + dir * d, mask, out var foot))
                    return foot;
            return from;
        }

        private bool TryLanding(Vector3 from, Vector3 at, int mask, out Vector3 foot)
        {
            foot = from;
            if (FromHome(at) > config.LeashRadius)
                return false;
            var half = 0.45f * B - 0.02f;
            const float thin = 0.05f;
            var top = from.y + config.Jump.Height + B + 1f;
            if (!Physics.BoxCast(new Vector3(at.x, top, at.z), new Vector3(half, thin, half), Vector3.down, out var hit, Quaternion.identity,
                    top - (from.y - LandingStep), mask, QueryTriggerInteraction.Ignore))
                return false; // пустота под точкой
            if (hit.normal.y < 0.7f)
                return false;
            var y = top - hit.distance - thin;
            if (Mathf.Abs(y - from.y) > LandingStep)
                return false; // верх стены или яма
            foot = new Vector3(at.x, y, at.z);
            // Тело в точке приземления и на всей дуге полёта не задевает мир.
            var body = new Vector3(half - 0.03f, 0.5f * B - 0.06f, half - 0.03f);
            const int samples = 16;
            for (int i = 1; i <= samples; i++)
            {
                var p = i / (float)samples;
                var center = Vector3.Lerp(from, foot, p) + Vector3.up * (4f * config.Jump.Height * p * (1f - p) + 0.5f * B + 0.05f);
                if (Physics.CheckBox(center, body, Quaternion.identity, mask, QueryTriggerInteraction.Ignore))
                    return false;
            }

            return true;
        }

        private void OnImpact(BossAttack attack, int hand, int step)
        {
            switch (attack)
            {
                case BossAttack.Slam:
                {
                    var h = hands[hand];
                    var c = config.Slam;
                    AreaHit(h.SlamGround, c.AreaRadius, c.Damage, c.Knockback, DeathColorId);
                    h.Deformer?.SetSquash(-0.35f, -3f);
                    GroundFx(h.SlamGround, c.AreaRadius, handColor);
                    deformer.Impulse(-0.8f);
                    break;
                }
                case BossAttack.Jump:
                {
                    var c = config.Jump;
                    AreaHit(transform.position, c.AreaRadius, c.Damage, c.Knockback, DeathColorId);
                    GroundFx(transform.position, c.AreaRadius, bodyColor);
                    break;
                }
                case BossAttack.Punch:
                    PunchHit();
                    break;
            }
        }

        /// <summary>Удар по области: не блокируется (перекат уводит), отбрасывает из-под удара.</summary>
        private void AreaHit(Vector3 center, float radius, float damage, float knockback, string color)
        {
            if (player == null || playerDamage == null)
                return;
            var to = player.transform.position - center;
            if (Mathf.Abs(to.y) > 1.6f)
                return;
            to.y = 0f;
            if (to.magnitude - PlayerHalfWidth > radius)
                return;
            playerDamage.ReceiveEnemyHit(damage, center, knockback, true, color);
        }

        private void PunchHit()
        {
            if (player == null || playerDamage == null)
                return;
            var c = config.Punch;
            var to = player.transform.position - transform.position;
            if (Mathf.Abs(to.y) > 1.8f)
                return;
            to.y = 0f;
            if (to.magnitude - PlayerHalfWidth > c.Range)
                return;
            if (to.magnitude > 0.5f && Vector3.Angle(Facing * Vector3.forward, to) > c.Arc * 0.5f)
                return;
            if (playerDamage.ReceiveEnemyHit(c.Damage, transform.position, c.Knockback, false, DeathColorId))
                GameAudio.Play("enemy.club_impact", player.transform.position);
        }

        /// <summary>Скорость игрока по горизонтали: смещение за кадр, сглаженное; телепорт (большой скачок) не считается.</summary>
        private void TrackPlayer(float dt)
        {
            if (player == null)
                return;
            var position = player.transform.position;
            if (playerTracked && dt > 0f)
            {
                var v = (position - lastPlayerPos) / dt;
                v.y = 0f;
                if (v.magnitude > 30f)
                    v = Vector3.zero;
                playerVelocity = Vector3.Lerp(playerVelocity, v, 1f - Mathf.Exp(-10f * dt));
            }

            lastPlayerPos = position;
            playerTracked = true;
        }

        /// <summary>Где будут ноги игрока через <paramref name="time"/> секунд, если он продолжит двигаться так же (× <paramref name="lead"/>).</summary>
        private Vector3 PredictPlayer(float time, float lead) =>
            PlayerFoot + playerVelocity * (Mathf.Max(0f, time) * Mathf.Max(0f, lead));

        /// <summary>
        /// Игрок под телом босса (прыжок на него, приземление): выталкиваем наружу по горизонтали — от центра, а если путь
        /// туда занят или там нет земли, в другую сторону. Иначе тело вдавливало игрока в пол, и он проваливался в воду.
        /// </summary>
        /// <param name="landing">Прыжок: выталкивать при любом касании. Иначе — только если тело реально наехало на игрока
        /// (стоит выше него или зашло вглубь), а не когда игрок просто упёрся в бок: это давало дрожь каждый кадр.</param>
        private void PushPlayerOut(bool landing)
        {
            if (player == null || playerMotor == null || (playerDamage != null && playerDamage.Dead))
                return;
            var pp = player.transform.position;
            var boss = transform.position;
            var height = player.Config != null ? player.Config.ColliderHeight : 1f;
            if (pp.y + height < boss.y - 0.05f || pp.y > boss.y + B)
                return;
            var half = motor != null ? 0.45f * B : 0.5f * B;
            var reach = half + PlayerHalfWidth + 0.02f;
            var off = pp - boss;
            off.y = 0f;
            if (Mathf.Abs(off.x) >= reach || Mathf.Abs(off.z) >= reach)
                return;
            if (!landing)
            {
                var deep = Mathf.Abs(off.x) < reach - 0.2f && Mathf.Abs(off.z) < reach - 0.2f;
                var onTop = boss.y > pp.y + 0.2f;
                if (!deep && !onTop)
                    return;
            }

            var away = off.sqrMagnitude > 0.0001f ? off.normalized : -(Facing * Vector3.forward);
            var mask = worldMask & ~(1 << player.gameObject.layer);
            var box = new Vector3(PlayerHalfWidth, height * 0.5f, PlayerHalfWidth) * 0.95f;
            Vector3? fallback = null;
            for (int i = 0; i < 8; i++)
            {
                // 0, +45, -45, +90, -90, +135, -135, 180
                var angle = i == 0 ? 0f : i == 7 ? 180f : ((i + 1) / 2) * 45f * (i % 2 == 1 ? 1f : -1f);
                var dir = Quaternion.Euler(0f, angle, 0f) * away;
                // До края квадрата тела по этому направлению + зазор.
                var scale = (reach + 0.1f) / Mathf.Max(Mathf.Abs(dir.x), Mathf.Abs(dir.z));
                var target = boss + dir * scale;
                if (!Physics.Raycast(new Vector3(target.x, Mathf.Max(pp.y, boss.y) + 2f, target.z), Vector3.down, out var ground, 5f, mask,
                        QueryTriggerInteraction.Ignore))
                    continue;
                var foot = new Vector3(target.x, ground.point.y, target.z);
                fallback ??= foot;
                if (ground.point.y > pp.y + 1.2f)
                    continue; // стена
                if (Physics.CheckBox(foot + Vector3.up * (height * 0.5f + 0.05f), box, Quaternion.identity, mask, QueryTriggerInteraction.Ignore))
                    continue;
                playerMotor.Teleport(foot);
                return;
            }

            if (fallback.HasValue)
                playerMotor.Teleport(fallback.Value);
        }

        private float PlayerHalfWidth => player != null && player.Config != null ? player.Config.ColliderWidth * 0.5f : 0.4f;

        private void GroundFx(Vector3 point, float radius, Color color)
        {
            ParticleFx.Play(ParticleFx.EliteSlam, point, Facing, Color.Lerp(color, Color.white, 0.2f), radius);
            GameAudio.Play("boss.slam", point);
            if (playerCombat != null && player != null)
            {
                var near = 1f - Mathf.Clamp01(Vector3.Distance(player.transform.position, point) / Mathf.Max(1f, radius * 4f));
                playerCombat.Shake(0.6f * near);
            }
        }

        private void OnHandBroken(int index)
        {
            var h = hands[index];
            h.Broken = true;
            Burst(h.T.position, handColor, 18, 0.22f * H, 4.5f, 2.2f);
            GameAudio.Play("enemy.death", h.T.position);
            h.T.gameObject.SetActive(false);
        }

        private void OnPoiseBroken()
        {
            GameAudio.Play("boss.stun", brain.Phase == 1 ? transform.position : CrystalCenter);
        }

        private void OnPhaseChanged(int phase)
        {
            MusicOverride.BossTheme = music.BossTheme(phase);
            crystalHeight = B * 0.5f;
            crystalTilt = 0f;
            crystalSpin = 0f;
            crystalShake = Vector3.zero;
            spiralTilt = 0f;
            fallSpiralTilt = 0f;
            crystalStartHealth = Mathf.Max(1f, brain.BodyHealth);
            crystalStage = -1;
            tipsBroken = 0;
            shellBroken = false;
        }

        /// <summary>Каменная оболочка разлетается: тело прячется, проход под ромбом свободен.</summary>
        private void BreakShell()
        {
            shellBroken = true;
            Burst(transform.position + Vector3.up * B * 0.5f, bodyColor, 30, 0.3f * B / 2.2f, 5f, 2.4f);
            Burst(transform.position + Vector3.up * B * 0.5f, crystalColor, 10, 0.18f, 3f, 1.6f);
            ParticleFx.Flash(transform.position + Vector3.up * B * 0.5f, 2f);
            GameAudio.Play("enemy.death", transform.position);
            body.gameObject.SetActive(false);
            crystal.gameObject.SetActive(true);
            if (motorCollider != null)
                motorCollider.enabled = false;
        }

        private void OnBeamFired(int index)
        {
            if (player == null)
                return;
            var from = CrystalCenter;
            // Упреждение (crystal.volleyLead): точка, где игрок окажется к прилёту луча; две итерации хватает.
            var aim = player.transform.position + Vector3.up * 0.5f;
            var speed = Mathf.Max(0.1f, config.Crystal.BeamSpeed);
            for (int i = 0; i < 2; i++)
            {
                var flight = Vector3.Distance(from, aim) / speed;
                aim = player.transform.position + Vector3.up * 0.5f + playerVelocity * (flight * Mathf.Max(0f, config.Crystal.VolleyLead));
            }

            var dir = (aim - from).normalized;
            // Ромб стреляет теми же янтарными осколками, что кружат вокруг него.
            var color = HasArt && art.Shard != null ? art.Shard.color : crystalColor;
            var beam = BossBeam.Fire(this, config.Crystal, from + dir * (config.Crystal.Width * 0.6f), dir, color, art, index, shardMaterial);
            beams.Add(beam);
            GameAudio.Play("boss.shot", from);
        }

        /// <summary>Спираль: концы лежащего ромба (2 длинных и, если <see cref="BossSpiralConfig.Ends"/> = 4, 2 боковых) выпускают по медленному зелёному снаряду наружу.</summary>
        private void OnSpiralShot(int index)
        {
            if (player == null || crystal == null)
                return;
            if (shotMesh == null)
                shotMesh = Octahedron();
            if (shotMaterial == null)
            {
                // Насыщенный зелёный с ярким свечением (crystal.spiral.shotGlow, ловит bloom): снаряд бросается в глаза на белом полу.
                // Тёмная основа и свет чистым зелёным: снаряд светится сам, а не выбеливается светом сцены.
                shotMaterial = LitMaterial("BossSpiralShot (runtime)", crystalColor * 0.35f, true);
                if (shotMaterial.HasProperty("_EmissionColor"))
                    shotMaterial.SetColor("_EmissionColor", Pure(crystalColor) * config.Crystal.Spiral.ShotGlow);
            }

            var center = CrystalCenter;
            var ends = config.Crystal.Spiral.ShotEnds;
            for (int end = 0; end < ends; end++)
            {
                var tip = CrystalTip(end);
                var outward = tip - center;
                outward.y = 0f;
                if (outward.sqrMagnitude < 1e-4f)
                    outward = Facing * (end == 0 ? Vector3.forward : Vector3.back);
                outward.Normalize();
                var shot = BossSpiralShot.Fire(this, config.Crystal.Spiral, tip + outward * 0.15f, outward, transform.position.y,
                    shotMesh, shotMaterial, HasArt ? art.BeamTrail : null, crystalColor);
                spiralShots.Add(shot);
            }

            GameAudio.Play("boss.shot", center);
        }

        /// <summary>Отражённый луч долетел до ромба: урон и шкала стана.</summary>
        public void OnReflectedBeam(BossBeam beam)
        {
            if (brain == null || brain.Phase != 2)
                return;
            var dealt = brain.ReflectHit();
            crystalFlash = 0.12f;
            var point = CrystalCenter;
            ParticleFx.Play(ParticleFx.ColorHit, point, Quaternion.identity, Color.Lerp(crystalColor, Color.white, 0.3f), 1.4f);
            GameAudio.Play("enemy.club_impact", point);
            if (dealt > 0f)
            {
                GameAudio.Play("boss.hurt", point);
                events.Publish(new DamageDealt(point + Vector3.up * 0.8f, dealt, ColorEffect.Strong, crystalColor));
            }
        }

        private void OnDied()
        {
            var center = CrystalCenter;
            crystal.gameObject.SetActive(false);
            bar.Show(false);
            MusicOverride.BossTheme = null;
            marker.Set(false);
            ParticleFx.Flash(center, 2.5f);
            StopShardsLoop();
            GameAudio.Play("boss.death", center);
            var pieces = Burst(center, crystalColor, 40, 0.22f, 6f, 3f);
            var shardsCount = Mathf.Min(config.ExperiencePieces, pieces.Count);
            var per = shardsCount > 0 ? Mathf.Max(1, config.Experience / shardsCount) : 0;
            var rest = config.Experience - per * shardsCount;
            var experience = session.Experience;
            for (int i = 0; i < shardsCount; i++)
                pieces[i].FlyToAsExperience(player != null ? player.transform : null, per + (i == 0 ? rest : 0), 0.8f + i * 0.04f,
                    amount =>
                    {
                        experience.Value += amount;
                        GameAudio.Play("item.coin");
                    });
            ExplodeArt(center);
            Defeated?.Invoke(GroundAt(center));
        }

        // ------------------------------------------------------------------ сброс

        /// <summary>Бой заново: босс на месте, лежит грудой с полным здоровьем, обе руки целы. Побеждённый не возвращается.</summary>
        public void ResetFight(string reason = null)
        {
            if (brain == null || brain.State == BossState.Dead || brain.State == BossState.Dying)
                return;
            var wasFighting = brain.Fighting || brain.State == BossState.Returning;
            if (wasFighting)
                Debug.Log($"[Boss] {Id}: fight reset — {reason ?? "reset"}");
            brain.Reset();
            ClearBeams();
            StopShardsLoop();
            motor.Teleport(home);
            lastSafe = home;
            embeddedTime = 0f;
            yaw = homeYaw;
            velocity = Vector3.zero;
            body.gameObject.SetActive(true);
            body.rotation = Facing;
            if (motorCollider != null)
                motorCollider.enabled = true;
            deformer.SetChips(null, 0f);
            deformer.TwistTarget = 0f;
            cracks?.Refresh(1f);
            ResetArt();
            shellBroken = false;
            crystal.gameObject.SetActive(false);
            foreach (var h in hands)
            {
                h.Broken = false;
                h.T.gameObject.SetActive(true);
                h.Part.Register();
            }

            ApplyPose(0f, true);
            bar.Show(false);
            marker.Set(false);
            if (wasFighting)
                MusicOverride.BossTheme = null;
        }

        private void ClearBeams()
        {
            foreach (var b in beams)
                if (b != null)
                    Destroy(b.gameObject);
            beams.Clear();
            foreach (var s in spiralShots)
                if (s != null)
                    Destroy(s.gameObject);
            spiralShots.Clear();
        }

        // ------------------------------------------------------------------ части (BossPart)

        /// <summary>
        /// Цвет убийцы для экрана смерти — по стадии, а не по удару (серого не бывает): 1-я стадия — цвет рук
        /// (оранжевый → заливка оранжево-синяя), 2-я и превращение — цвет ромба (зелёный → зелёно-красная).
        /// </summary>
        public string DeathColorId => config == null ? null
            : brain != null && (brain.Phase != 1 || brain.State == BossState.Transform) ? config.CrystalColor : config.HandColor;

        public string ColorOf(BossPart part)
        {
            switch (part.Kind)
            {
                case BossPartKind.Hand: return config.HandColor;
                case BossPartKind.Crystal: return config.CrystalColor;
                default: return config.BodyColor;
            }
        }

        public Vector3 HitPointOf(BossPart part)
        {
            switch (part.Kind)
            {
                case BossPartKind.Hand: return part.transform.position;
                case BossPartKind.Crystal: return CrystalCenter;
                default: return body.position + Vector3.up * B * 0.55f;
            }
        }

        public float DamageMultiplierOf(BossPart part)
        {
            if (brain == null || !brain.Vulnerable)
                return 0f;
            return part.Kind == BossPartKind.Hand ? brain.HandDamageMultiplier : brain.BodyDamageMultiplier;
        }

        /// <summary>Тело в стадии 1: любой удар снимает ровно <see cref="BossConfig.Phase1BodyDamage"/> (0 — обычный урон).</summary>
        public float FixedDamageOf(BossPart part)
        {
            if (brain == null || !brain.Vulnerable || part.Kind != BossPartKind.Body || brain.Phase != 1)
                return 0f;
            return Mathf.Max(0f, config.Phase1BodyDamage);
        }

        public bool ShowsDamage(BossPart part)
        {
            if (brain == null || !brain.Vulnerable)
                return false;
            switch (part.Kind)
            {
                case BossPartKind.Hand: return brain.Phase == 1 && brain.HandAlive(part.Hand);
                case BossPartKind.Crystal: return brain.Phase == 2;
                default: return brain.Phase == 1;
            }
        }

        public bool IsLockable(BossPart part)
        {
            if (brain == null || !brain.Fighting || !part.isActiveAndEnabled)
                return false;
            switch (part.Kind)
            {
                case BossPartKind.Hand: return brain.Phase == 1 && brain.HandAlive(part.Hand);
                case BossPartKind.Crystal: return brain.Phase == 2 && brain.State != BossState.Transform;
                default: return false; // тело в фиксацию не берётся: цель — руки, потом ромб
            }
        }

        /// <summary>Ромб в воздухе мечом не достать: берёт только стрелковое оружие. Остальное — любое оружие.</summary>
        public bool Accepts(BossPart part, string weaponId)
        {
            if (part.Kind != BossPartKind.Crystal || brain == null || !brain.CrystalAirborne)
                return true;
            var item = items != null && !string.IsNullOrEmpty(weaponId) && items.Exists(weaponId) ? items.Get(weaponId) : null;
            return item != null && item.Ranged != null;
        }

        public void OnPartDeflect(BossPart part, Vector3 direction)
        {
            var point = HitPointOf(part);
            ParticleFx.Play(ParticleFx.HitSpark, point, Quaternion.LookRotation(direction.sqrMagnitude > 0.0001f ? direction : Vector3.forward),
                Color.white, 0.8f);
            GameAudio.Play("shield.block", point);
        }

        public void OnPartHit(BossPart part, HitInfo hit)
        {
            if (brain == null || brain.State == BossState.Dead)
                return;
            float dealt;
            switch (part.Kind)
            {
                case BossPartKind.Hand:
                    dealt = brain.HitHand(part.Hand, hit.Damage, hit.Poise);
                    if (part.Hand >= 0 && !hands[part.Hand].Broken)
                    {
                        var dir = hit.Direction;
                        dir.y = 0f;
                        hands[part.Hand].Kick = dir.normalized * 0.6f;
                        hands[part.Hand].Flash = 0.12f;
                    }

                    break;
                case BossPartKind.Crystal:
                    dealt = brain.Phase == 2 ? brain.HitBody(hit.Damage, hit.Poise) : 0f;
                    crystalFlash = 0.12f;
                    break;
                default:
                    dealt = brain.Phase == 1 ? brain.HitBody(hit.Damage, hit.Poise) : 0f;
                    bodyFlash = 0.12f;
                    // Тело каменное: не отшатывается и не гнётся от ударов (дробовик бил толчком за каждую дробину).
                    // Только едва заметное сжатие — от удара с отдачей (ближний бой, первая дробина залпа).
                    if (hit.Knockback > 0f)
                        deformer.Impulse(-0.08f);
                    ApplyBodyColor();
                    break;
            }

            var point = HitPointOf(part);
            if (dealt > 0f)
                GameAudio.Play("boss.hurt", point);
            var d = hit.Direction;
            d.y = 0f;
            var rotation = Quaternion.LookRotation(d.sqrMagnitude > 0.0001f ? d.normalized : Facing * Vector3.forward);
            if (dealt <= 0f && !brain.Vulnerable)
                ParticleFx.Play(ParticleFx.HitSpark, point, rotation, Color.white, 0.8f);
            else if (hit.ColorBonus)
                ParticleFx.Play(ParticleFx.ColorHit, point, rotation, Color.Lerp(hit.WeaponColor, Color.white, 0.3f), 1.2f);
            else
                ParticleFx.Play(ParticleFx.HitSpark, point, rotation, Color.white, 1f);
        }

        // ------------------------------------------------------------------ парирование кулака

        /// <summary>Дальше этого от центра босса парирование удара кулаком не действует.</summary>
        public float PunchParryReach => config != null ? config.Punch.Range + 1f : 0f;

        public bool HandInParryWindow(BossPart part, float widen) =>
            brain != null && part.Kind == BossPartKind.Hand && brain.State == BossState.Punch && brain.StepHand == part.Hand &&
            brain.InParryWindow(widen);

        public bool TryParryHand(BossPart part, float widen, System.Action<Vector3> onContact)
        {
            if (!HandInParryWindow(part, widen) || !brain.Parry())
                return false;
            var h = hands[part.Hand];
            var point = h.T.position;
            // Кулак встретил блок: вспышка, отдача в тело, кулак отлетает.
            ParticleFx.Flash(point, 1.2f);
            h.Flash = 0.1f;
            var away = transform.position - (player != null ? player.transform.position : point);
            away.y = 0f;
            h.Kick = away.normalized * 1.2f + Vector3.up * 0.6f;
            deformer.SetSquash(-0.2f, -1.5f);
            onContact?.Invoke(point);
            return true;
        }
    }
}
