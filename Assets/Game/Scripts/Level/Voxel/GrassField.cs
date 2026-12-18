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
    /// расступание и раскрытие — в шейдере ColorsAction/Grass; толкатели (игрок, враги, босс и его кулаки) — <see cref="GrassPushers"/>.
    /// </summary>
    public sealed class GrassField : MonoBehaviour
    {
        public const string ShaderName = "ColorsAction/Grass";
        public const string MaterialKey = "Grass/Grass";
        private const int ChunkSize = 16;
        private const int Levels = 8;

        [StructLayout(LayoutKind.Sequential)]
        private struct Instance
        {
            public Vector3 Position;
            public float Yaw;
            public float Height;
            public float Width;
            public float Zone;
            public float Seed;

            /// <summary>Граница с другой зоной (<see cref="RevealBorder.Packed"/>): x — её номер + 1 (0 — нет), y — расстояние, м.</summary>
            public Vector2 Border;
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

        public int Clumps { get; private set; }
        public int ChunkCount => chunks.Count;
        public int DrawnChunks { get; private set; }
        public int DrawnClumps { get; private set; }

        private static readonly int InstancesId = Shader.PropertyToID("_GrassInstances");
        public static readonly int PushId = Shader.PropertyToID("_GrassPush");

        /// <summary>Строит траву под <paramref name="parent"/>; null — травы нет (нет пучков или шейдера).</summary>
        public static GrassField Build(VoxelLevel level, GrassConfig config, IReadOnlyList<PropBox> props, ScatterConfig scatter,
            Transform parent, Dictionary<Column, int> zones, RevealBorderConfig border = null)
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
            field.Fill(clumps, zones, new RevealBorders(level, zones, (border ?? new RevealBorderConfig()).PlantWidth + 0.5f));
            return field;
        }

        /// <summary>
        /// Пустое поле травы для мира по кускам (Docs/WorldStreaming.html, шаг 3): пучки куска мира добавляет
        /// <see cref="AddArea"/>, убирает <see cref="RemoveArea"/>. null — нет шейдера или вычислительных шейдеров.
        /// </summary>
        public static GrassField CreateStreamed(GrassConfig config, Transform parent)
        {
            if (config == null || !SystemInfo.supportsComputeShaders)
                return null;
            var material = CreateMaterial(config);
            if (material == null)
                return null;
            var go = new GameObject("Grass");
            go.transform.SetParent(parent, false);
            var field = go.AddComponent<GrassField>();
            field.config = config;
            field.material = material;
            field.mesh = BuildClumpMesh(config);
            return field;
        }

        private readonly Dictionary<ChunkKey, List<Chunk>> areas = new Dictionary<ChunkKey, List<Chunk>>();

        /// <summary>Пучки куска мира <paramref name="key"/> (раскладка — <see cref="GrassLayout.Build(LayoutContext, GrassConfig, IEnumerable{KeyValuePair{Int3, Block}})"/>).</summary>
        public void AddArea(ChunkKey key, List<GrassClump> clumps, Dictionary<Column, int> zones, RevealBorders borders)
        {
            foreach (var _ in AddAreaSteps(key, clumps, zones, borders))
            {
            }
        }

        /// <summary>
        /// То же по шагам (стример мира): шаг — пучки одного куска 16×16 (подсчёт и буфер), чтобы трава большого куска
        /// мира не ложилась в один кадр.
        /// </summary>
        public IEnumerable<int> AddAreaSteps(ChunkKey key, List<GrassClump> clumps, Dictionary<Column, int> zones, RevealBorders borders)
        {
            RemoveArea(key);
            var list = new List<Chunk>();
            areas[key] = list;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (var group in Group(clumps))
            {
                Chunk chunk = null;
                foreach (var step in MakeChunkSteps(group, zones, borders, watch, c => chunk = c))
                    yield return step;
                chunks.Add(chunk);
                list.Add(chunk);
                Clumps += chunk.Count;
                yield return 0;
                watch.Restart();
            }
        }

        /// <summary>Сколько миллисекунд трава куска считается за шаг стримера.</summary>
        private const double StepMs = 1.5;

        /// <summary>Убрать пучки куска мира и освободить их буферы.</summary>
        public void RemoveArea(ChunkKey key)
        {
            if (!areas.TryGetValue(key, out var list))
                return;
            areas.Remove(key);
            foreach (var c in list)
            {
                c.Instances?.Release();
                c.Args?.Release();
                chunks.Remove(c);
                Clumps -= c.Count;
            }
        }

        /// <summary>Граница для шейдера: x — номер зоны + 1 (0 — нет), y — расстояние, м (Reveal.hlsl, RevealBorderFade).</summary>
        public static Vector2 PackBorder(RevealBorder border)
        {
            var (zone, distance) = border.Packed;
            return new Vector2(zone, distance);
        }

        private void Fill(List<GrassClump> clumps, Dictionary<Column, int> zones, RevealBorders borders)
        {
            foreach (var group in Group(clumps))
            {
                var chunk = MakeChunk(group, zones, borders);
                chunks.Add(chunk);
                Clumps += chunk.Count;
            }
        }

        /// <summary>Пучки по кускам 16×16.</summary>
        private static IEnumerable<List<GrassClump>> Group(List<GrassClump> clumps)
        {
            var byChunk = new Dictionary<(int, int), List<GrassClump>>();
            foreach (var c in clumps)
            {
                var key = (Mathf.FloorToInt(c.X / ChunkSize), Mathf.FloorToInt(c.Z / ChunkSize));
                if (!byChunk.TryGetValue(key, out var list))
                    byChunk[key] = list = new List<GrassClump>();
                list.Add(c);
            }

            return byChunk.Values;
        }

        private readonly GraphicsBuffer.IndirectDrawIndexedArgs[] commands = new GraphicsBuffer.IndirectDrawIndexedArgs[Levels];

        /// <summary>Пучки одного куска 16×16 → буфер экземпляров и команды отрисовки долями.</summary>
        private Chunk MakeChunk(List<GrassClump> clumps, Dictionary<Column, int> zones, RevealBorders borders)
        {
            Chunk chunk = null;
            foreach (var _ in MakeChunkSteps(clumps, zones, borders, null, c => chunk = c))
            {
            }

            return chunk;
        }

        /// <summary>То же по шагам: пауза, когда <paramref name="watch"/> перевалил за <see cref="StepMs"/> (null — без пауз).</summary>
        private IEnumerable<int> MakeChunkSteps(List<GrassClump> clumps, Dictionary<Column, int> zones, RevealBorders borders,
            System.Diagnostics.Stopwatch watch, System.Action<Chunk> done)
        {
            var list = new List<Instance>(clumps.Count);
            var bb = new Bounds();
            var first = true;
            var n = 0;
            foreach (var c in clumps)
            {
                if (watch != null && ++n % 64 == 0 && watch.Elapsed.TotalMilliseconds > StepMs)
                {
                    yield return 0;
                    watch.Restart();
                }

                var zone = zones != null && zones.TryGetValue(Column.Of(c.Cell), out var z) ? z : 0;
                list.Add(new Instance
                {
                    Position = new Vector3(c.X, c.Y + TerrainRelief.HeightAt(c.X, c.Y, c.Z), c.Z), // на неровный верх
                    Yaw = c.Yaw * Mathf.Deg2Rad,
                    Height = c.Height,
                    Width = c.Width,
                    Zone = zone,
                    Seed = c.Seed,
                    Border = PackBorder(borders.At(c.Cell, c.X, c.Z))
                });
                var top = new Vector3(c.X, c.Y + c.Height + 0.3f, c.Z);
                if (first)
                {
                    bb = new Bounds(new Vector3(c.X, c.Y, c.Z), Vector3.zero);
                    first = false;
                }
                else
                    bb.Encapsulate(new Vector3(c.X, c.Y, c.Z));
                bb.Encapsulate(top);
            }

            // перемешать по случайному числу пучка: первые N — равномерная доля куска
            list.Sort((a, b) => a.Seed.CompareTo(b.Seed));
            var chunk = new Chunk { Count = list.Count };
            bb.Expand(new Vector3(0.6f, 0.6f, 0.6f));
            chunk.Bounds = bb;
            chunk.Instances = new GraphicsBuffer(GraphicsBuffer.Target.Structured, list.Count, Marshal.SizeOf<Instance>());
            chunk.Instances.SetData(list);
            chunk.Args = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, Levels, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            var indexCount = mesh.GetIndexCount(0);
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
            done(chunk);
        }

        /// <summary>Материал травы из шаблона Resources/Grass/Grass с параметрами Grass.json (null — нет шейдера).</summary>
        public static Material CreateMaterial(GrassConfig config)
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

        private void UpdatePushers()
        {
            var count = GrassPushers.Tick(config);
            var push = material.GetVector(PushId);
            push.z = count;
            material.SetVector(PushId, push);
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
