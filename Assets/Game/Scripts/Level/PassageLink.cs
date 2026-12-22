using System.Collections;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Localization;
using GameCore.DI;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Конец перехода по точкам (<see cref="LevelLink"/>, заглушка грейбокса): лифт, кольца шуангоу, плот. На E / X игрок
    /// переносится к другому концу (кольца — дугой, лифт и плот — прямо); нужен предмет <see cref="LevelLink.RequiredItem"/>
    /// (оружие на колесе или предмет в инвентаре). Конец B есть только у двусторонней связи; у лифта ход B → A открывается
    /// первым ходом сверху (id связи в <see cref="GameSession.OpenedShortcuts"/>). Метка — цветной столбик цвета предмета.
    /// Строит <see cref="LevelBuilder"/> (по объекту на каждый конец).
    /// </summary>
    public sealed class PassageLink : GameBehaviour, IInteractable
    {
        private const float Speed = 14f;
        private const float MinTime = 0.6f;

        // плот у самой воды: оба конца не выше RaftReach над ней, доска плывёт верхом на RaftDeck выше воды
        private const float RaftReach = 1.5f;
        private const float RaftDeck = 0.15f;
        private const float RaftSize = 1.8f;
        private const float RaftThickness = 0.3f;
        private const float RaftShoreTime = 0.35f;

        private LevelLink link;
        private bool fromA;
        private Vector3 target;
        private float targetYaw;
        private Material material;
        private GameSession session;
        private Palette palette;
        private ItemDatabase items;
        private PlayerController player;
        private bool moving;

        public LevelLink Link => link;

        /// <summary>Конец A (иначе B).</summary>
        public bool IsA => fromA;

        public bool Available => !moving;
        public Vector3 InteractPoint => transform.position;

        public LocText Prompt
        {
            get
            {
                switch (link?.Action)
                {
                    case "GrappleAnchor":
                        return "prompt.grapple";
                    case "Raft":
                        return "prompt.raft";
                    default:
                        return "prompt.lift";
                }
            }
        }

        public LocText BlockedPrompt => !HasItem
            ? new LocText("prompt.link.locked", ItemName)
            : (LocText)"prompt.lift.locked";

        public void Init(LevelLink passage, bool endA, Vector3 otherEnd, Material worldMaterial)
        {
            link = passage;
            fromA = endA;
            target = otherEnd;
            material = worldMaterial;
            var d = otherEnd - transform.position;
            targetYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        protected override void OnConstruct(IResolver resolver)
        {
            session = resolver.Resolve<GameSession>();
            palette = resolver.Resolve<Palette>();
            items = resolver.Resolve<ItemDatabase>();
        }

        private void OnEnable() => Interactables.Register(this);
        private void OnDisable() => Interactables.Unregister(this);

        private void Start()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Marker";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            var lift = link?.Action == "Lift";
            go.transform.localPosition = lift ? new Vector3(0f, 0.05f, 0f) : new Vector3(0f, 0.6f, 0f);
            go.transform.localScale = lift ? new Vector3(1.4f, 0.1f, 1.4f) : new Vector3(0.25f, 1.2f, 0.25f);
            var r = go.GetComponent<MeshRenderer>();
            if (material != null)
                r.sharedMaterial = material;
            var tint = HasRequirement && items != null && items.Exists(link.RequiredItem) && palette != null
                ? palette.Get(items.Get(link.RequiredItem).Color)
                : new Color(0.45f, 0.45f, 0.5f);
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", tint);
            block.SetColor("_Color", tint);
            r.SetPropertyBlock(block);
        }

        private bool HasRequirement => link != null && !string.IsNullOrEmpty(link.RequiredItem);

        private string ItemName => HasRequirement && items != null && items.Exists(link.RequiredItem) ? items.Get(link.RequiredItem).Name : link?.RequiredItem;

        /// <summary>Есть ли у игрока нужный предмет (оружие на колесе или предмет в инвентаре).</summary>
        public bool HasItem
        {
            get
            {
                if (!HasRequirement)
                    return true;
                if (session == null)
                    return false;
                return session.Inventory.HasWeapon(link.RequiredItem) || session.Inventory.CountOf(link.RequiredItem) > 0;
            }
        }

        /// <summary>Работает ли ход отсюда: конец B у лифта — после первого хода сверху.</summary>
        public bool Open => fromA || link == null || !link.BackAfterFirstUse || (session != null && session.OpenedShortcuts.Contains(link.Id));

        public bool CanInteract(Vector3 from) => Available && HasItem && Open;

        public void Interact(Vector3 from)
        {
            if (!CanInteract(from))
                return;
            if (player == null)
                player = FindAnyObjectByType<PlayerController>();
            if (player == null)
                return;
            if (fromA && link.BackAfterFirstUse)
                session.OpenedShortcuts.Add(link.Id);
            StartCoroutine(Travel());
        }

        private IEnumerator Travel()
        {
            moving = true;
            player.Frozen = true;
            var start = player.transform.position;
            var end = target + Vector3.up * 0.05f;
            var time = Mathf.Max(MinTime, Vector3.Distance(start, end) / Speed);
            var raft = BuildRaft(start, end, out var deck);
            var arc = link.Action == "GrappleAnchor" ? 2f + Vector3.Distance(start, end) * 0.15f : 0f;
            for (var t = 0f; t < time; t += Time.deltaTime)
            {
                var k = t / time;
                var p = Vector3.Lerp(start, end, k * k * (3f - 2f * k)) + Vector3.up * (arc * 4f * k * (1f - k));
                if (raft != null)
                {
                    // у берегов игрок спускается на доску и поднимается с неё, всё остальное время — на уровне воды
                    var afloat = Mathf.SmoothStep(0f, 1f, Mathf.Min(t, time - t) / Mathf.Min(RaftShoreTime, time * 0.5f));
                    p.y = Mathf.Lerp(p.y, deck, afloat);
                    raft.position = new Vector3(p.x, deck - RaftThickness * 0.5f, p.z);
                }

                player.Teleport(p, targetYaw);
                yield return null;
            }

            if (raft != null)
                Destroy(raft.gameObject);
            player.Teleport(end, targetYaw);
            player.Frozen = false;
            moving = false;
        }

        /// <summary>Доска-заглушка под игроком; null — это не плот или берег высоко над водой (тогда перенос прямо).</summary>
        private Transform BuildRaft(Vector3 start, Vector3 end, out float deck)
        {
            var water = Water.Active;
            deck = water != null ? water.Layout.Surface + RaftDeck : 0f;
            if (water == null || link.Action != "Raft" || Mathf.Max(start.y, end.y) - water.Layout.Surface > RaftReach)
                return null;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Raft";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform.parent, false);
            go.transform.rotation = Quaternion.Euler(0f, targetYaw, 0f);
            go.transform.localScale = new Vector3(RaftSize, RaftThickness, RaftSize);
            if (material != null)
                go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go.transform;
        }

        /// <summary>Перенести сразу, без анимации (плейтест).</summary>
        public bool TryTravelInstant(PlayerController who)
        {
            if (!CanInteract(who.transform.position))
                return false;
            if (fromA && link.BackAfterFirstUse)
                session.OpenedShortcuts.Add(link.Id);
            who.Teleport(target + Vector3.up * 0.05f, targetYaw);
            return true;
        }
    }
}
