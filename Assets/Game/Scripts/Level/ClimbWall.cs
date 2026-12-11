using System.Collections.Generic;
using ColorsAction.Level;
using ColorsAction.Localization;
using GameCore.DI;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Дорожка лазания на кинжалах (<see cref="ClimbRoute"/>, раздел <c>climbs</c> карты): жёлтые выступы и царапины на
    /// грани стены. У каждого конца, где можно стоять (<see cref="ClimbExit.CanEnter"/>), — точка взаимодействия
    /// (F / X): «залезть», «спуститься» или «перелезть»; дальше куб сам пролезает дорожку (<see cref="PlayerClimb"/>).
    /// Без кинжалов (<see cref="ClimbRules.RequiredItem"/>) подсказка «Нечем зацепиться за стену».
    /// </summary>
    public sealed class ClimbWall : GameBehaviour
    {
        /// <summary>Выступы — светлый камень с желтизной, царапины — цвет кинжалов.</summary>
        private static readonly Color NubTint = new Color(0.93f, 0.84f, 0.52f);

        private ClimbRoute route;
        private VoxelLevel level;
        private Material material;
        private ClimbPath path;
        private GameSession session;
        private Palette palette;
        private readonly List<End> ends = new List<End>();

        public ClimbPath Path => path;
        public string Id => route?.Id;

        /// <summary>Вызвать до Inject: дорожка, уровень (для выходов) и материал мира (изгибается с миром).</summary>
        public void Init(ClimbRoute climbRoute, VoxelLevel voxelLevel, Material worldMaterial)
        {
            route = climbRoute;
            level = voxelLevel;
            material = worldMaterial;
        }

        protected override void OnConstruct(IResolver resolver)
        {
            session = resolver.Resolve<GameSession>();
            palette = resolver.Resolve<Palette>();
        }

        private void Start()
        {
            path = ClimbRules.Build(level, route, out var problem);
            if (path == null)
            {
                Debug.LogWarning($"Дорожка лазания {route.Id}: {problem}", this);
                return;
            }

            BuildView();
            foreach (var atEnd in new[] { false, true })
            {
                if (path.Holds.Count == 1 && atEnd)
                    break;
                if (path.Exit(atEnd).CanEnter)
                    ends.Add(new End(this, atEnd));
            }

            if (isActiveAndEnabled)
                foreach (var e in ends)
                    Interactables.Register(e);
        }

        private void OnEnable()
        {
            foreach (var e in ends)
                Interactables.Register(e);
        }

        private void OnDisable()
        {
            foreach (var e in ends)
                Interactables.Unregister(e);
        }

        private Color DaggerColor => palette != null ? palette.Get("yellow") : new Color(0.95f, 0.76f, 0.19f);

        private bool HasDaggers => session != null && session.Inventory.HasWeapon(ClimbRules.RequiredItem);

        private static PlayerController player;

        private static PlayerController Player
        {
            get
            {
                if (player == null)
                    player = FindAnyObjectByType<PlayerController>();
                return player;
            }
        }

        private static bool PlayerBusy => Player != null && Player.Climbing;

        /// <summary>Конец дорожки, с которого можно начать лезть.</summary>
        private sealed class End : IInteractable
        {
            private readonly ClimbWall wall;
            private readonly bool atEnd;
            private readonly ClimbExit exit;
            private readonly ClimbExit other;

            public End(ClimbWall wall, bool atEnd)
            {
                this.wall = wall;
                this.atEnd = atEnd;
                exit = wall.path.Exit(atEnd);
                other = wall.path.Exit(!atEnd);
            }

            public bool Available => wall != null && !PlayerBusy;

            public Vector3 InteractPoint => new Vector3(exit.Stand.X + 0.5f, exit.StandY, exit.Stand.Z + 0.5f);

            /// <summary>С уступа — вниз, к выходу заметно выше — вверх, иначе — перелезть.</summary>
            public LocText Prompt
            {
                get
                {
                    if (exit.Kind == ClimbExitKind.Ledge || other.StandY < exit.StandY - 0.75f)
                        return "prompt.climb.down";
                    return other.StandY > exit.StandY + 0.75f || other.Kind == ClimbExitKind.Ledge
                        ? "prompt.climb.up"
                        : "prompt.climb.across";
                }
            }

            public LocText BlockedPrompt => "prompt.climb.locked";

            public bool CanInteract(Vector3 from) => Available && wall.HasDaggers;

            public void Interact(Vector3 from)
            {
                if (!CanInteract(from) || Player == null)
                    return;
                PlayerClimb.Of(Player).Begin(wall.path, atEnd, wall.DaggerColor);
            }
        }

        // ------------------------------------------------------------------ вид

        /// <summary>
        /// Выступы (по два камешка на блок) и царапины (три косых полосы) на грани каждого блока дорожки — два меша:
        /// светлые выступы и царапины цвета кинжалов, на материале мира.
        /// </summary>
        private void BuildView()
        {
            var cube = GetCubeMesh();
            var nubs = new List<CombineInstance>();
            var scratches = new List<CombineInstance>();
            var n = ClimbRules.FaceDir(route.Face);
            var normal = new Vector3(n.X, 0f, n.Z);
            var faceRotation = Quaternion.LookRotation(normal);
            foreach (var h in path.Holds)
            {
                // Центр грани блока; локальные оси грани: x — вдоль стены, y — вверх, z — от стены.
                var center = new Vector3(h.X + 0.5f, h.Y + 0.5f, h.Z + 0.5f) + normal * 0.5f;
                var seed = (h.X * 73856093) ^ (h.Y * 19349663) ^ (h.Z * 83492791);
                var rnd = new System.Random(seed);
                float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

                // Два выступа: под ногу внизу и под руку вверху, по разные стороны.
                var flip = rnd.Next(2) == 0 ? 1f : -1f;
                AddBox(nubs, cube, center, faceRotation, new Vector3(flip * R(0.12f, 0.22f), R(-0.3f, -0.18f), 0.05f),
                    new Vector3(R(0.26f, 0.34f), 0.09f, 0.1f), R(-12f, 12f));
                AddBox(nubs, cube, center, faceRotation, new Vector3(-flip * R(0.1f, 0.2f), R(0.16f, 0.3f), 0.05f),
                    new Vector3(R(0.22f, 0.3f), 0.08f, 0.1f), R(-12f, 12f));

                // Царапины: три косые полосы от кинжалов.
                var slant = R(55f, 70f) * (rnd.Next(2) == 0 ? 1f : -1f);
                for (int i = 0; i < 3; i++)
                {
                    var offset = new Vector3(R(-0.25f, 0.25f), R(-0.25f, 0.25f), 0.006f);
                    AddBox(scratches, cube, center, faceRotation, offset, new Vector3(R(0.28f, 0.45f), 0.035f, 0.012f),
                        slant + R(-8f, 8f));
                }
            }

            CreatePart("Nubs", nubs, NubTint, true);
            CreatePart("Scratches", scratches, DaggerColor, false);
        }

        private static void AddBox(List<CombineInstance> list, Mesh cube, Vector3 faceCenter, Quaternion faceRotation,
            Vector3 local, Vector3 size, float roll)
        {
            var position = faceCenter + faceRotation * local;
            var rotation = faceRotation * Quaternion.Euler(0f, 0f, roll);
            list.Add(new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(position, rotation, size) });
        }

        private void CreatePart(string partName, List<CombineInstance> parts, Color color, bool shadows)
        {
            if (parts.Count == 0)
                return;
            var mesh = new Mesh { name = $"Climb_{route.Id}_{partName}" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.CombineMeshes(parts.ToArray(), true, true);
            var go = new GameObject(partName);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            ownMeshes.Add(mesh);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material != null ? material : new Material(CurvedWorld.FindLit());
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            r.SetPropertyBlock(block);
        }

        /// <summary>Свои меши выступов и царапин: уничтожаются вместе со стеной (пересборка уровня).</summary>
        private readonly List<Mesh> ownMeshes = new List<Mesh>();

        private void OnDestroy()
        {
            foreach (var m in ownMeshes)
                if (m != null)
                    Destroy(m);
            ownMeshes.Clear();
        }

        private static Mesh cubeMesh;

        private static Mesh GetCubeMesh()
        {
            if (cubeMesh != null)
                return cubeMesh;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cubeMesh = go.GetComponent<MeshFilter>().sharedMesh;
            Destroy(go);
            return cubeMesh;
        }
    }
}
