using System.Collections.Generic;
using System.Runtime.InteropServices;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Густая трава (Configs/Grass.json): раскладка — <see cref="GrassLayout"/> (логика), здесь — GPU instancing.
    /// Пучки кусками 16×16 клеток: у куска свой буфер данных пучков (<see cref="GraphicsBuffer"/>) и буфер команд
    /// <see cref="Graphics.RenderMeshIndirect"/> на <see cref="Levels"/> долей (пучки в куске перемешаны — первые N
    /// равномерно покрывают кусок). Каждый кадр: отсечение кусков по фрустуму игровой камеры (с её расширенной
    /// матрицей изгиба мира), доля по расстоянию от центра изгиба (игрока), один вызов на видимый кусок. Ветер,
    /// расступание и раскрытие — в шейдере ColorsAction/Grass; толкатели (игрок, враги, босс и его кулаки) — глобальный
    /// массив _GrassPushers: точка сейчас и след с задержкой <see cref="GrassConfig.PushTrail"/>.
    /// </summary>
    public sealed class GrassField : MonoBehaviour
    {
        public const string ShaderName = "ColorsAction/Grass";
        public const string MaterialKey = "Grass/Grass";
        private const int ChunkSize = 16;
        private const int Levels = 8;
        private const int MaxPushers = 32;

        [StructLayout(LayoutKind.Sequential)]
        private struct Instance
        {
            public Vector3 Position;
            public float Yaw;
            public float Height;
            public float Width;
            public float Zone;
            public float Seed;
        }

        private sealed class Chunk
        {
            public Bounds Bounds;
            public int Count;
            public GraphicsBuffer Instances;
            public GraphicsBuffer Args;
            public MaterialPropertyBlock Props;
        }

        private readonly List<Chunk> chunks = new List<Chunk>();
        private Mesh mesh;
        private Material material;
        private GrassConfig config;
        private readonly Plane[] planes = new Plane[6];
        private readonly Vector4[] pushers = new Vector4[MaxPushers];
        private readonly Vector4[] force = new Vector4[MaxPushers];
        private readonly Dictionary<Transform, Vector3> trails = new Dictionary<Transform, Vector3>();
        private readonly List<Transform> seen = new List<Transform>();
        private PlayerController player;

        public int Clumps { get; private set; }
        public int ChunkCount => chunks.Count;
        public int DrawnChunks { get; private set; }
        public int DrawnClumps { get; private set; }

        private static readonly int InstancesId = Shader.PropertyToID("_GrassInstances");
        private static readonly int PushersId = Shader.PropertyToID("_GrassPushers");
        private static readonly int ForceId = Shader.PropertyToID("_GrassPusherForce");
        private static readonly int PushId = Shader.PropertyToID("_GrassPush");

        /// <summary>Строит траву под <paramref name="parent"/>; null — травы нет (нет пучков или шейдера).</summary>
        public static GrassField Build(VoxelLevel level, GrassConfig config, IReadOnlyList<PropBox> props, ScatterConfig scatter,
            Transform parent, Dictionary<Column, int> zones)
        {
            if (config == null || !SystemInfo.supportsComputeShaders)
                return null;
            var clumps = GrassLayout.Build(level, config, props, scatter);
            if (clumps.Count == 0)
                return null;
            var material = CreateMaterial(config);
            if (material == null)
            {
                Debug.LogWarning("Трава: нет шейдера " + ShaderName);
                return null;
            }

            var go = new GameObject("Grass");
            go.transform.SetParent(parent, false);
            var field = go.AddComponent<GrassField>();
            field.config = config;
            field.material = material;
            field.mesh = BuildClumpMesh(config);
            field.Fill(clumps, zones);
            return field;
        }

        private void Fill(List<GrassClump> clumps, Dictionary<Column, int> zones)
        {
            var byChunk = new Dictionary<(int, int), List<Instance>>();
            var bounds = new Dictionary<(int, int), Bounds>();
            foreach (var c in clumps)
            {
                var key = (Mathf.FloorToInt(c.X / ChunkSize), Mathf.FloorToInt(c.Z / ChunkSize));
                if (!byChunk.TryGetValue(key, out var list))
                    byChunk[key] = list = new List<Instance>();
                var zone = zones != null && zones.TryGetValue(Column.Of(c.Cell), out var z) ? z : 0;
                list.Add(new Instance
                {
                    Position = new Vector3(c.X, c.Y, c.Z),
                    Yaw = c.Yaw * Mathf.Deg2Rad,
                    Height = c.Height,
                    Width = c.Width,
                    Zone = zone,
                    Seed = c.Seed
                });
                var top = new Vector3(c.X, c.Y + c.Height + 0.3f, c.Z);
                if (bounds.TryGetValue(key, out var b))
                {
                    b.Encapsulate(new Vector3(c.X, c.Y, c.Z));
                    b.Encapsulate(top);
                    bounds[key] = b;
                }
                else
                    bounds[key] = new Bounds(new Vector3(c.X, c.Y, c.Z), Vector3.zero);
            }

            var indexCount = mesh.GetIndexCount(0);
            var commands = new GraphicsBuffer.IndirectDrawIndexedArgs[Levels];
            foreach (var kv in byChunk)
            {
                var list = kv.Value;
                // перемешать по случайному числу пучка: первые N — равномерная доля куска
                list.Sort((a, b) => a.Seed.CompareTo(b.Seed));
                var chunk = new Chunk { Count = list.Count };
                var bb = bounds[kv.Key];
                bb.Expand(new Vector3(0.6f, 0.6f, 0.6f));
                chunk.Bounds = bb;
                chunk.Instances = new GraphicsBuffer(GraphicsBuffer.Target.Structured, list.Count, Marshal.SizeOf<Instance>());
                chunk.Instances.SetData(list);
                chunk.Args = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, Levels, GraphicsBuffer.IndirectDrawIndexedArgs.size);
                for (int i = 0; i < Levels; i++)
                {
                    commands[i].indexCountPerInstance = indexCount;
                    commands[i].instanceCount = (uint)Mathf.CeilToInt(list.Count * (i + 1) / (float)Levels);
                    commands[i].startIndex = 0;
                    commands[i].baseVertexIndex = 0;
                    commands[i].startInstance = 0;
                }
                chunk.Args.SetData(commands);
                chunk.Props = new MaterialPropertyBlock();
                chunk.Props.SetBuffer(InstancesId, chunk.Instances);
                chunks.Add(chunk);
                Clumps += list.Count;
            }
        }

        private static Material CreateMaterial(GrassConfig config)
        {
            var template = ArtAssets.Load<Material>(MaterialKey);
            Material m;
            if (template != null)
                m = new Material(template);
            else
            {
                var shader = Shader.Find(ShaderName);
                if (shader == null)
                    return null;
                m = new Material(shader);
            }

            m.name = "Grass (runtime)";
            m.hideFlags = HideFlags.DontSave;
            Apply(m, config);
            return m;
        }

        /// <summary>Параметры Grass.json в материал (цвета, ветер, расступание).</summary>
        public static void Apply(Material m, GrassConfig config)
        {
            m.SetColor("_GrassRoot", Hex(config.RootColor, new Color(0.24f, 0.42f, 0.16f)));
            m.SetColor("_GrassTip", Hex(config.TipColor, new Color(0.66f, 0.79f, 0.36f)));
            var dry = Hex(config.DryColor, new Color(0.79f, 0.77f, 0.42f));
            dry.a = config.DryShare;
            m.SetColor("_GrassDry", dry);
            m.SetVector("_GrassWind", new Vector4(config.Wind, config.WindSpeed, config.WindWave, config.WindFlutter));
            var a = config.WindAngle * Mathf.Deg2Rad;
            m.SetVector("_GrassWindDir", new Vector4(Mathf.Cos(a), Mathf.Sin(a), config.BladeHeightJitter, 0f));
            m.SetVector(PushId, new Vector4(config.PushStrength, config.PushHeight, 0f, config.ColorJitter));
        }

        private static Color Hex(string hex, Color fallback)
        {
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var c))
                return c;
            return fallback;
        }

        /// <summary>
        /// Меш пучка: <see cref="GrassConfig.Blades"/> травинок по кругу радиусом <see cref="GrassConfig.ClumpRadius"/>,
        /// у каждой 3 сегмента и острый кончик. Высота — доля 0..1 (настоящую задаёт пучок), uv1 — наклон, номер, высота травинки.
        /// </summary>
        public static Mesh BuildClumpMesh(GrassConfig config)
        {
            const int segments = 3;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv0 = new List<Vector2>();
            var uv1 = new List<Vector4>();
            var tris = new List<int>();
            var rnd = new System.Random(12345);
            var n = config.Blades;
            for (int b = 0; b < n; b++)
            {
                var angle = (b + (float)rnd.NextDouble() * 0.6f) / n * Mathf.PI * 2f;
                var radius = config.ClumpRadius * (b == 0 ? 0.15f : 0.5f + 0.5f * (float)rnd.NextDouble());
                var outward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                var root = outward * radius;
                // травинка повёрнута плоскостью примерно поперёк направления наружу, с разбросом
                var face = angle + Mathf.PI * 0.5f + ((float)rnd.NextDouble() - 0.5f) * 1.2f;
                var side = new Vector2(Mathf.Cos(face), Mathf.Sin(face));
                var normal = new Vector3(-side.y, 0f, side.x);
                var lean = outward * (config.Lean * (0.5f + (float)rnd.NextDouble()));
                var height = b == 0 ? 1f : 0.65f + 0.35f * (float)rnd.NextDouble();
                var width = config.BladeWidth * (0.8f + 0.4f * (float)rnd.NextDouble());
                var start = verts.Count;
                for (int s = 0; s < segments; s++)
                {
                    var t = s / (float)segments;
                    var w = width * (1f - t * 0.75f) * 0.5f;
                    for (int k = 0; k < 2; k++)
                    {
                        var sign = k == 0 ? -1f : 1f;
                        verts.Add(new Vector3(root.x + side.x * w * sign, t, root.y + side.y * w * sign));
                        normals.Add(normal);
                        uv0.Add(new Vector2(k, t));
                        uv1.Add(new Vector4(lean.x, lean.y, b, height));
                    }
                }

                verts.Add(new Vector3(root.x, 1f, root.y));
                normals.Add(normal);
                uv0.Add(new Vector2(0.5f, 1f));
                uv1.Add(new Vector4(lean.x, lean.y, b, height));
                for (int s = 0; s < segments - 1; s++)
                {
                    var i0 = start + s * 2;
                    tris.AddRange(new[] { i0, i0 + 2, i0 + 1, i0 + 1, i0 + 2, i0 + 3 });
                }

                var last = start + (segments - 1) * 2;
                tris.AddRange(new[] { last, last + 2, last + 1 });
            }

            var mesh = new Mesh { name = "GrassClump", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetTriangles(tris, 0);
            // вершины двигает шейдер: границы меша не важны, отсечение — по кускам
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            return mesh;
        }

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += OnBeginCamera;

        private void OnDisable() => RenderPipelineManager.beginCameraRendering -= OnBeginCamera;

        private void LateUpdate()
        {
            if (material == null || chunks.Count == 0)
                return;
            UpdatePushers();
        }

        /// <summary>
        /// Перед рендером каждой камеры (игровая, окно сцены, камера снимков плейтеста): свои отсечение и доли,
        /// вызовы только для этой камеры. Матрица отсечения у игровой камеры шире кадра — изгиб мира (CurvedWorld).
        /// </summary>
        private void OnBeginCamera(ScriptableRenderContext context, UnityEngine.Camera cam)
        {
            if (material == null || chunks.Count == 0 || cam == null)
                return;
            if (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView)
                return;
            var curved = CurvedWorld.Active && cam == UnityEngine.Camera.main;
            var center = curved ? CurvedWorld.Center : cam.transform.position;
            GeometryUtility.CalculateFrustumPlanes(cam.cullingMatrix, planes);
            var rp = new RenderParams(material)
            {
                camera = cam,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = true,
                layer = gameObject.layer
            };
            var main = cam == UnityEngine.Camera.main;
            if (main)
            {
                DrawnChunks = 0;
                DrawnClumps = 0;
            }

            foreach (var chunk in chunks)
            {
                var b = chunk.Bounds;
                var test = b;
                // изгиб мира опускает дальние куски: для отсечения коробка тянется вниз на величину опускания
                if (curved)
                    test.Encapsulate(b.min - new Vector3(0f, CurvedWorld.Drop(b.center) + 2f, 0f));
                if (!GeometryUtility.TestPlanesAABB(planes, test))
                    continue;
                var d = Mathf.Sqrt(SqrDistanceXZ(b, center));
                var share = config.ShareAt(d);
                if (share <= 0f)
                    continue;
                var level = Mathf.Clamp(Mathf.CeilToInt(share * Levels) - 1, 0, Levels - 1);
                rp.worldBounds = test;
                rp.matProps = chunk.Props;
                Graphics.RenderMeshIndirect(rp, mesh, chunk.Args, 1, level);
                if (main)
                {
                    DrawnChunks++;
                    DrawnClumps += Mathf.CeilToInt(chunk.Count * (level + 1) / (float)Levels);
                }
            }
        }

        private static float SqrDistanceXZ(Bounds b, Vector3 p)
        {
            var dx = Mathf.Max(0f, Mathf.Max(b.min.x - p.x, p.x - b.max.x));
            var dz = Mathf.Max(0f, Mathf.Max(b.min.z - p.z, p.z - b.max.z));
            return dx * dx + dz * dz;
        }

        // ------------------------------------------------------------------ толкатели

        private int count;

        private void UpdatePushers()
        {
            count = 0;
            seen.Clear();
            if (player == null)
                player = FindAnyObjectByType<PlayerController>();
            if (player != null && player.isActiveAndEnabled)
                AddPusher(player.transform, config.PushRadius);
            foreach (var e in EnemyController.All)
            {
                if (e != null && e.isActiveAndEnabled && !e.Dead)
                    AddPusher(e.transform, config.PushRadius * Mathf.Max(1f, e.transform.lossyScale.x));
            }

            foreach (var boss in BossController.All)
            {
                if (boss == null || !boss.isActiveAndEnabled)
                    continue;
                AddPusher(boss.transform, config.PushRadius * 2.5f);
                for (int h = 0; h < 2; h++)
                {
                    var hand = boss.HandTransform(h);
                    if (hand != null && hand.gameObject.activeInHierarchy)
                        AddPusher(hand, config.PushRadius * 1.3f);
                }
            }

            // следы ушедших — забыть
            if (trails.Count > seen.Count)
            {
                var stale = new List<Transform>();
                foreach (var t in trails.Keys)
                {
                    if (t == null || !seen.Contains(t))
                        stale.Add(t);
                }

                foreach (var t in stale)
                    trails.Remove(t);
            }

            for (int i = count; i < MaxPushers; i++)
            {
                pushers[i] = Vector4.zero;
                force[i] = Vector4.zero;
            }

            Shader.SetGlobalVectorArray(PushersId, pushers);
            Shader.SetGlobalVectorArray(ForceId, force);
            var push = material.GetVector(PushId);
            push.z = count;
            material.SetVector(PushId, push);
        }

        private void AddPusher(Transform t, float radius)
        {
            if (count + 2 > MaxPushers)
                return;
            seen.Add(t);
            var now = t.position;
            if (!trails.TryGetValue(t, out var trail))
                trail = now;
            // след догоняет толкателя экспоненциально: за PushTrail секунд остаётся ~5% расстояния
            var k = config.PushTrail > 0f ? 1f - Mathf.Exp(-3f * Time.deltaTime / config.PushTrail) : 1f;
            trail = Vector3.Lerp(trail, now, k);
            trails[t] = trail;
            pushers[count] = new Vector4(now.x, now.y, now.z, radius);
            force[count] = new Vector4(1f, 0f, 0f, 0f);
            count++;
            var lag = Vector3.Distance(trail, now);
            if (lag > 0.05f)
            {
                pushers[count] = new Vector4(trail.x, trail.y, trail.z, radius * 0.85f);
                force[count] = new Vector4(Mathf.Clamp01(lag / radius) * 0.7f, 0f, 0f, 0f);
                count++;
            }
        }

        private void OnDestroy()
        {
            foreach (var c in chunks)
            {
                c.Instances?.Release();
                c.Args?.Release();
            }

            chunks.Clear();
            if (mesh != null)
                Destroy(mesh);
            if (material != null)
                Destroy(material);
        }
    }
}
