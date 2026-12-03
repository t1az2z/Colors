using System.Collections.Generic;
using System.Runtime.InteropServices;
using ColorsAction.Configs;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Островок высокой травы (под точкой подсказки, префаб Resources/Level/HintMarker): та же трава, что на блоках
    /// (<see cref="GrassField"/>: меш пучка, шейдер ColorsAction/Grass — ветер и расступание от <see cref="GrassPushers"/>),
    /// но пятном с неровным краем вокруг своей точки. Высота пучков — <see cref="centerHeight"/> в середине и плавно
    /// к нулю у края: островок уходит в пол без бортика. Трава вне раскрытия мира (зона −1) — видна всегда.
    /// Пучки ставятся в <see cref="Build"/> (после того как точка села на пол) — в мировых координатах.
    /// </summary>
    public sealed class GrassPatch : MonoBehaviour
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Instance
        {
            public Vector3 Position;
            public float Yaw;
            public float Height;
            public float Width;
            public float Zone;
            public float Seed;

            /// <summary>Граница с другой зоной (как у GrassField); у островка её нет — нули.</summary>
            public Vector2 Border;
        }

        [Tooltip("Средний радиус пятна, м (край неровный).")]
        [SerializeField] private float radius = 0.75f;
        [Tooltip("Неровность края: доля радиуса.")]
        [SerializeField] private float edgeNoise = 0.22f;
        [Tooltip("Высота пучков в середине, м.")]
        [SerializeField] private float centerHeight = 0.75f;
        [Tooltip("Пучков на квадратный метр.")]
        [SerializeField] private float density = 30f;
        [Tooltip("Пустая середина, м: трава от неё плавно поднимается (под предметом на земле — чтобы его было видно).")]
        [SerializeField] private float clearRadius;

        private static Mesh mesh;
        private static Material material;
        private static GrassConfig sharedConfig;

        private GrassConfig config;
        private GraphicsBuffer instances;
        private GraphicsBuffer args;
        private MaterialPropertyBlock props;
        private Bounds bounds;
        private int count;

        public int Clumps => count;

        /// <summary>Островок под предметом на земле (без префаба): своя высота и пустая середина.</summary>
        public static GrassPatch Create(Transform parent, Vector3 position, float radius, float height, float clearRadius, GrassConfig grass)
        {
            var go = new GameObject("GrassPatch");
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            var patch = go.AddComponent<GrassPatch>();
            patch.radius = radius;
            patch.centerHeight = height;
            patch.clearRadius = clearRadius;
            patch.Build(grass);
            return patch;
        }

        /// <summary>Поставить пучки вокруг текущей точки (вызывать, когда точка уже на полу). Без Grass.json — травы нет.</summary>
        public void Build(GrassConfig grass)
        {
            Release();
            config = grass;
            if (config == null || !SystemInfo.supportsComputeShaders)
                return;
            if (material == null || sharedConfig != config)
            {
                sharedConfig = config;
                material = GrassField.CreateMaterial(config);
                mesh = GrassField.BuildClumpMesh(config);
            }

            if (material == null)
                return;

            var center = transform.position;
            // своя форма у каждого островка — от его места
            var rnd = new System.Random(Mathf.RoundToInt(center.x * 73.1f) ^ Mathf.RoundToInt(center.z * 19.7f) * 397);
            var p1 = (float)rnd.NextDouble() * 6.283f;
            var p2 = (float)rnd.NextDouble() * 6.283f;
            var p3 = (float)rnd.NextDouble() * 6.283f;
            float Edge(float a) => radius * (1f + edgeNoise * (0.55f * Mathf.Sin(2f * a + p1) + 0.3f * Mathf.Sin(3f * a + p2) + 0.15f * Mathf.Sin(5f * a + p3)));

            var list = new List<Instance>();
            var target = Mathf.CeilToInt(Mathf.PI * radius * radius * density);
            var r0 = radius * (1f + edgeNoise);
            for (int tries = 0; list.Count < target && tries < target * 6; tries++)
            {
                var x = ((float)rnd.NextDouble() * 2f - 1f) * r0;
                var z = ((float)rnd.NextDouble() * 2f - 1f) * r0;
                var d = Mathf.Sqrt(x * x + z * z);
                var edge = Edge(Mathf.Atan2(z, x));
                if (d >= edge)
                    continue;
                // 1 в середине → 0 у края, плавно: трава сходит на нет, бортика нет
                var k = 1f - d / edge;
                var h = centerHeight * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k * 1.6f));
                // пустая середина: от неё трава поднимается так же плавно
                if (clearRadius > 0f)
                {
                    if (d < clearRadius)
                        continue;
                    h *= Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - clearRadius) / (clearRadius * 1.2f)));
                }
                h *= 1f + ((float)rnd.NextDouble() * 2f - 1f) * config.HeightJitter;
                if (h < 0.04f)
                    continue;
                list.Add(new Instance
                {
                    Position = new Vector3(center.x + x, center.y, center.z + z),
                    Yaw = (float)rnd.NextDouble() * Mathf.PI * 2f,
                    Height = h,
                    Width = 1f + ((float)rnd.NextDouble() * 2f - 1f) * config.WidthJitter,
                    Zone = -1f,
                    Seed = (float)rnd.NextDouble()
                });
            }

            count = list.Count;
            if (count == 0)
                return;
            instances = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, Marshal.SizeOf<Instance>());
            instances.SetData(list);
            args = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            args.SetData(new[]
            {
                new GraphicsBuffer.IndirectDrawIndexedArgs { indexCountPerInstance = mesh.GetIndexCount(0), instanceCount = (uint)count }
            });
            props = new MaterialPropertyBlock();
            props.SetBuffer("_GrassInstances", instances);
            bounds = new Bounds(center + Vector3.up * centerHeight * 0.5f, new Vector3(r0 * 2f + 1f, centerHeight + 1f, r0 * 2f + 1f));
        }

        private void LateUpdate()
        {
            if (count == 0 || material == null)
                return;
            var push = material.GetVector(GrassField.PushId);
            push.z = GrassPushers.Tick(config);
            material.SetVector(GrassField.PushId, push);

            var test = bounds;
            // изгиб мира опускает дальнее — коробка для отсечения тянется вниз
            if (CurvedWorld.Active)
                test.Encapsulate(bounds.min - new Vector3(0f, CurvedWorld.Drop(bounds.center) + 2f, 0f));
            var rp = new RenderParams(material)
            {
                worldBounds = test,
                matProps = props,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = true,
                layer = gameObject.layer
            };
            Graphics.RenderMeshIndirect(rp, mesh, args, 1, 0);
        }

        private void Release()
        {
            instances?.Release();
            args?.Release();
            instances = null;
            args = null;
            count = 0;
        }

        private void OnDestroy() => Release();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            mesh = null;
            material = null;
            sharedConfig = null;
        }
    }
}
