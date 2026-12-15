using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Localization;
using GameCore.Config;
using GameCore.DI;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Цветной барьер (заглушка грейбокса: терновник — оранжевый, сжигает кадило): цветная стена в клетке высотой
    /// <see cref="LevelBarrier.Height"/>. Убирается на E / X, если у игрока есть оружие того же цвета
    /// (PlayerInventory.WeaponOfColor); иначе подсказка «Нужно оружие цвета …».
    /// Соседние барьеры одного цвета на одной высоте — одна преграда (<see cref="Group"/>): открываются вместе.
    /// Убранный барьер не возвращается: id всех клеток пишутся в <see cref="GameSession.OpenedShortcuts"/>.
    /// Строит <see cref="LevelBuilder"/>.
    /// </summary>
    public sealed class ColorBarrier : GameBehaviour, IInteractable
    {
        private const float FadeTime = 0.5f;

        private static readonly List<ColorBarrier> all = new List<ColorBarrier>();

        private string id;
        private string color;
        private float height = 3f;
        private Material material;
        private GameSession session;
        private Palette palette;
        private string colorName;
        private Transform body;
        private BoxCollider blocker;
        private float fadeTimer = -1f;

        /// <summary>Барьеры одной преграды (вместе с этим).</summary>
        public List<ColorBarrier> Group { get; set; }

        public string Id => id;
        public string Color => color;
        public bool IsOpen => session != null && session.OpenedShortcuts.Contains(id);

        public static IReadOnlyList<ColorBarrier> All => all;

        public bool Available => !IsOpen && fadeTimer < 0f;
        public Vector3 InteractPoint => transform.position;
        public LocText Prompt => "prompt.barrier";
        public LocText BlockedPrompt => new LocText("prompt.barrier.locked", colorName ?? color);

        public void Init(string barrierId, string barrierColor, float barrierHeight, Material worldMaterial)
        {
            id = barrierId;
            color = barrierColor;
            height = Mathf.Max(1f, barrierHeight);
            material = worldMaterial;
        }

        protected override void OnConstruct(IResolver resolver)
        {
            session = resolver.Resolve<GameSession>();
            palette = resolver.Resolve<Palette>();
            var configs = resolver.Resolve<ConfigService>();
            var table = configs.LoadTable<ColorConfig>(ConfigKeys.Colors);
            colorName = table.TryGet(color ?? string.Empty, out var entry) ? entry.Name : color;
        }

        private void OnEnable()
        {
            all.Add(this);
            Interactables.Register(this);
        }

        private void OnDisable()
        {
            all.Remove(this);
            Interactables.Unregister(this);
        }

        private void Start()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Body";
            Destroy(go.GetComponent<Collider>());
            body = go.transform;
            body.SetParent(transform, false);
            body.localPosition = new Vector3(0f, height * 0.5f, 0f);
            body.localScale = new Vector3(0.96f, height, 0.96f);
            var r = go.GetComponent<MeshRenderer>();
            if (material != null)
                r.sharedMaterial = material;
            var tint = palette != null ? palette.Get(color) : UnityEngine.Color.gray;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", tint);
            block.SetColor("_Color", tint);
            r.SetPropertyBlock(block);

            blocker = gameObject.AddComponent<BoxCollider>();
            blocker.center = new Vector3(0f, height * 0.5f, 0f);
            blocker.size = new Vector3(1f, height, 1f);
            if (IsOpen)
                SetOpened();
        }

        /// <summary>Есть ли у игрока оружие цвета барьера.</summary>
        public bool HasKeyWeapon => session != null && !string.IsNullOrEmpty(color) && session.Inventory.WeaponOfColor(color) != null;

        public bool CanInteract(Vector3 from) => Available && HasKeyWeapon;

        public void Interact(Vector3 from)
        {
            if (!CanInteract(from))
                return;
            GameAudio.Play("world.shortcut_door");
            foreach (var b in Group ?? new List<ColorBarrier> { this })
                b.Open();
        }

        private void Open()
        {
            if (session == null || !session.OpenedShortcuts.Add(id))
                return;
            fadeTimer = 0f;
            if (blocker != null)
                blocker.enabled = false;
        }

        private void Update()
        {
            if (fadeTimer < 0f || body == null)
                return;
            fadeTimer += Time.deltaTime;
            var k = Mathf.Clamp01(fadeTimer / FadeTime);
            body.localScale = new Vector3(0.96f * (1f - k), height * (1f - k), 0.96f * (1f - k));
            body.localPosition = new Vector3(0f, height * 0.5f * (1f - k), 0f);
            if (k >= 1f)
                SetOpened();
        }

        private void SetOpened()
        {
            fadeTimer = -1f;
            if (blocker != null)
                blocker.enabled = false;
            if (body != null)
                body.gameObject.SetActive(false);
        }

        /// <summary>Склеить соседние барьеры одного цвета на одной высоте в преграды.</summary>
        public static void BuildGroups(IReadOnlyList<ColorBarrier> barriers)
        {
            var byCell = new Dictionary<Vector3Int, ColorBarrier>();
            foreach (var b in barriers)
                byCell[Vector3Int.FloorToInt(b.transform.position)] = b;
            var done = new HashSet<ColorBarrier>();
            foreach (var b in barriers)
            {
                if (done.Contains(b))
                    continue;
                var group = new List<ColorBarrier>();
                var stack = new Stack<ColorBarrier>();
                stack.Push(b);
                done.Add(b);
                while (stack.Count > 0)
                {
                    var c = stack.Pop();
                    group.Add(c);
                    var p = Vector3Int.FloorToInt(c.transform.position);
                    foreach (var d in new[] { Vector3Int.right, Vector3Int.left, Vector3Int.forward, Vector3Int.back })
                        if (byCell.TryGetValue(p + d, out var n) && n.color == c.color && done.Add(n))
                            stack.Push(n);
                }

                foreach (var c in group)
                    c.Group = group;
            }
        }
    }
}
