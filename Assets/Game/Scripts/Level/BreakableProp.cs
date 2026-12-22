using System;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using GameCore.Config;
using GameCore.DI;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Разрушаемый реквизит карты (<see cref="PropConfig.Breakable"/>: бочки, малые ящики). Ломается любым оружием
    /// (Configs/PropBreak.json: здоровье, каждый удар снимает не меньше 1), кувырком игрока (<see cref="IRollBreakable"/>)
    /// и приземлением сверху (<see cref="ILandBreakable"/>).
    /// Модель — свой кусок (<c>PropArtView.BuildOne</c>, не общий запечённый), коллайдер — коробка реквизита.
    /// Разбитый разлетается досками цвета <see cref="PropConfig.Icon"/> (в нераскрытой зоне — серыми, как сама модель) и пропадает навсегда: id попадает в
    /// <see cref="GameSession.BrokenCrates"/> (сохраняется, как ящики), карта пути врагов открывает клетку (барьер с id реквизита).
    /// </summary>
    public sealed class BreakableProp : GameBehaviour, IHittable, IWeaponGate, IRollBreakable, ILandBreakable
    {
        private string id;
        private PropBox box;
        private Color wood;
        private GameObject art;
        private BoxCollider hull;

        private PropBreakConfig config;
        private GameSession session;
        private BreakableState state;
        private Material debrisMaterial;
        private float shakeTimer;
        private Vector3 shakeDirection;

        public string Id => id;
        public bool IsBroken => state != null && state.Broken;

        public string ColorId => "none";

        /// <summary>Центр коробки в мире (объект стоит в начале корня уровня: координаты коробки — локальные).</summary>
        public Vector3 HitPoint => transform.TransformPoint(LocalCenter);

        private Vector3 LocalCenter => new Vector3(box.CenterX, box.Base + box.Size.H * 0.5f, box.CenterZ);

        public bool ShowsDamageNumbers => false;

        /// <summary>Цвет обломков: дерево, а пока место не раскрыто — серый мир, как у целой модели.</summary>
        private Color DebrisColor =>
            WorldRevealView.IsPainted(transform.TransformPoint(new Vector3(box.CenterX, box.Base, box.CenterZ))) ? wood : LevelBuilder.WorldGrey;

        /// <summary>Вызвать до Inject: id и коробка реквизита, цвет досок, модель (может быть null — тогда серый блок).</summary>
        public void Init(PropBox propBox, Color woodColor, GameObject model, Material greybox)
        {
            id = propBox.Id;
            box = propBox;
            wood = woodColor;
            art = model;
            var go = new GameObject("Collider");
            go.transform.SetParent(transform, false);
            go.transform.SetLocalPositionAndRotation(LocalCenter, Quaternion.Euler(0f, box.Yaw, 0f));
            hull = go.AddComponent<BoxCollider>();
            hull.size = new Vector3(box.Size.W, box.Size.H, box.Size.D);
            if (art == null && greybox != null)
            {
                // Модели нет: серый блок размером с коробку (как у прочего реквизита без модели).
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "Greybox";
                DestroyCollider(cube);
                cube.transform.SetParent(go.transform, false);
                cube.transform.localScale = hull.size;
                cube.GetComponent<MeshRenderer>().sharedMaterial = greybox;
                art = cube;
            }
        }

        protected override void OnConstruct(IResolver resolver)
        {
            var configs = resolver.Resolve<ConfigService>();
            config = configs.Exists(PropBreakConfig.Key) ? configs.Load<PropBreakConfig>(PropBreakConfig.Key) : new PropBreakConfig();
            session = resolver.Resolve<GameSession>();
        }

        private void Start()
        {
            if (config == null)
                return;
            if (session != null && session.BrokenCrates.Contains(id))
            {
                Destroy(gameObject);
                return;
            }

            state = new BreakableState(config.Hp, Array.Empty<string>());
        }

        private void OnDestroy()
        {
            DestroyArt();
            if (debrisMaterial != null)
                Destroy(debrisMaterial);
        }

        // ------------------------------------------------------------------ удары

        public bool Accepts(string weaponId) => true;

        public void Deflect(Vector3 direction, Color weaponColor)
        {
        }

        public void ReceiveHit(HitInfo hit)
        {
            if (state == null || state.Broken)
                return;
            var direction = Flat(hit.Direction);
            // Любой удар снимает хотя бы 1: hp в PropBreak.json — «сколько ударов» для слабого оружия.
            var result = state.Hit(hit.WeaponId, Mathf.Max(1f, hit.Damage));
            if (result == BreakHitResult.Broken)
            {
                Break(direction);
                return;
            }

            if (result == BreakHitResult.Ignored)
                return;
            GameAudio.Play(config.HitSound, HitPoint);
            Debris.Burst(HitPoint - direction * 0.35f, DebrisColor, 3, 0.06f, 2.5f, 1f, true);
            shakeDirection = direction;
            shakeTimer = config.ShakeTime;
        }

        public void RollInto(Vector3 direction)
        {
            if (state == null || state.Broken || !config.Roll)
                return;
            Break(Flat(direction));
        }

        public void LandOn(float fallHeight)
        {
            if (state == null || state.Broken || !config.BreaksOnLanding(fallHeight))
                return;
            // Удар сверху: доски разлетаются во все стороны поровну.
            Break(Vector3.zero);
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward;
        }

        /// <summary>Разрушение: доски и щепки разлетаются от удара, модель и коллайдер пропадают, путь врагов открыт.</summary>
        private void Break(Vector3 direction)
        {
            state.Hit(null, state.Hp);
            session?.BrokenCrates.Add(id);
            GameAudio.Play(config.BreakSound, HitPoint);
            if (hull != null)
                Destroy(hull.gameObject);
            hull = null;
            DestroyArt();

            var color = DebrisColor;
            debrisMaterial = new Material(CurvedWorld.FindLit()) { name = "PropDebris" };
            // Свет закрытых зон — тот же, что у целой модели.
            debrisMaterial.EnableKeyword(LevelBuilder.RevealLightKeyword);
            if (debrisMaterial.HasProperty("_BaseColor"))
                debrisMaterial.SetColor("_BaseColor", color);
            debrisMaterial.color = color;
            var root = new GameObject("Debris").transform;
            root.SetParent(transform, false);
            var center = HitPoint;
            var w = Mathf.Max(0.3f, Mathf.Min(box.Size.W, box.Size.D));
            var h = box.Size.H;
            for (int i = 0; i < config.Pieces; i++)
            {
                // Доски — клёпки/доски ящика: длинные вдоль высоты, тонкие; по кругу вокруг центра.
                var a = (i + UnityEngine.Random.value * 0.5f) / Mathf.Max(1, config.Pieces) * Mathf.PI * 2f;
                var offset = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (w * 0.35f);
                var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
                piece.name = "Plank";
                piece.layer = Debris.Layer;
                piece.transform.SetParent(root, false);
                piece.transform.SetPositionAndRotation(center + offset + Vector3.up * UnityEngine.Random.Range(-0.15f, 0.15f) * h,
                    Quaternion.LookRotation(offset.sqrMagnitude > 1e-4f ? offset : Vector3.forward) * Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(-20f, 20f)));
                piece.transform.localScale = new Vector3(w * UnityEngine.Random.Range(0.22f, 0.32f), h * UnityEngine.Random.Range(0.45f, 0.85f), 0.04f);
                piece.GetComponent<MeshRenderer>().sharedMaterial = debrisMaterial;
                var rb = piece.AddComponent<Rigidbody>();
                rb.mass = 0.3f;
                var outward = offset.normalized;
                var velocity = (direction * 0.8f + outward * 0.7f + Vector3.up * UnityEngine.Random.Range(0.5f, 1.1f) +
                                UnityEngine.Random.insideUnitSphere * 0.4f) * config.Force * UnityEngine.Random.Range(0.6f, 1.1f);
                rb.AddForce(velocity, ForceMode.VelocityChange);
                rb.AddTorque(UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(4f, 12f), ForceMode.VelocityChange);
                piece.AddComponent<FadeAndDie>().Life = config.DebrisLife * UnityEngine.Random.Range(0.8f, 1.2f);
            }

            Debris.Burst(center, color, config.Chips, 0.07f, 3.5f, 1.3f, true);
            Destroy(gameObject, config.DebrisLife * 1.25f + 0.5f);
        }

        private void DestroyArt()
        {
            if (art == null)
                return;
            // Меши куска созданы под этот реквизит (DontSave) — уничтожаем вместе с объектом.
            foreach (var mf in art.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh != null && (mf.sharedMesh.hideFlags & HideFlags.DontSave) != 0)
                    Destroy(mf.sharedMesh);
            }

            Destroy(art);
            art = null;
        }

        private static void DestroyCollider(GameObject go)
        {
            var c = go.GetComponent<Collider>();
            if (Application.isPlaying)
                Destroy(c);
            else
                DestroyImmediate(c);
        }

        private void Update()
        {
            if (art == null || shakeTimer <= 0f)
                return;
            shakeTimer = Mathf.Max(0f, shakeTimer - Time.deltaTime);
            var k = shakeTimer / Mathf.Max(0.01f, config.ShakeTime);
            var offset = shakeDirection * (Mathf.Sin(shakeTimer * 70f) * config.ShakeAmount * k);
            if (art.transform.parent == transform)
                art.transform.localPosition = offset;
            else
                art.transform.position = art.transform.parent.position + offset;
        }
    }
}
