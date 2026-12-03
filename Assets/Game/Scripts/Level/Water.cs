using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Лоу-поли вода вокруг уровня (Configs/Water.json): сетка треугольников со сдвинутыми вершинами под всей картой
    /// и далеко за её краем, шейдер ColorsAction/Water качает её волнами и изгибает вместе с миром. Коллайдера нет —
    /// упавший игрок тонет по <see cref="PlayerController.KillHeight"/> (её поднимает <see cref="LevelBuilder"/>
    /// до <see cref="WaterLayout.DrownHeight"/>). Здесь только брызги, когда игрок уходит под воду.
    /// Пена и мелководье — по расстоянию до берега (<see cref="WaterShore"/>, текстура R8 на материале): текстуры
    /// глубины в веб-билде (качество Mobile) нет. Отражения берегов по экрану — только если у текущего качества URP есть
    /// текстуры глубины и непрозрачной сцены (PC), иначе только небо.
    /// </summary>
    public sealed class Water : MonoBehaviour
    {
        /// <summary>Материал с шейдером ColorsAction/Water (держит шейдер в сборке).</summary>
        public const string MaterialResource = "Water/Water";

        private static readonly int ShallowId = Shader.PropertyToID("_ShallowColor");
        private static readonly int DeepId = Shader.PropertyToID("_DeepColor");
        private static readonly int FoamId = Shader.PropertyToID("_FoamColor");
        private static readonly int OpacityId = Shader.PropertyToID("_Opacity");
        private static readonly int DepthFadeId = Shader.PropertyToID("_DepthFade");
        private static readonly int FoamWidthId = Shader.PropertyToID("_FoamWidth");
        private static readonly int WaveHeightId = Shader.PropertyToID("_WaveHeight");
        private static readonly int WaveLengthId = Shader.PropertyToID("_WaveLength");
        private static readonly int WaveSpeedId = Shader.PropertyToID("_WaveSpeed");
        private static readonly int WaveDirectionId = Shader.PropertyToID("_WaveDirection");
        private static readonly int SpecularId = Shader.PropertyToID("_Specular");
        private static readonly int FacetsId = Shader.PropertyToID("_Facets");
        private static readonly int GlossinessId = Shader.PropertyToID("_Glossiness");
        private static readonly int ReflectionId = Shader.PropertyToID("_Reflection");
        private static readonly int FresnelPowerId = Shader.PropertyToID("_FresnelPower");
        private static readonly int RippleScaleId = Shader.PropertyToID("_RippleScale");
        private static readonly int RippleStrengthId = Shader.PropertyToID("_RippleStrength");
        private static readonly int RippleSpeedId = Shader.PropertyToID("_RippleSpeed");
        private static readonly int ReflectionDistanceId = Shader.PropertyToID("_ReflectionDistance");
        private static readonly int ShoreTexId = Shader.PropertyToID("_ShoreTex");
        private static readonly int ShoreRectId = Shader.PropertyToID("_ShoreRect");
        private static readonly int ShoreMaxId = Shader.PropertyToID("_ShoreMaxDistance");
        private const string ScreenReflectionsKeyword = "_SCREEN_REFLECTIONS";
        private static readonly Color DefaultSplashColor = new Color(0.24f, 0.61f, 0.9f);

        private WaterConfig config;
        private WaterLayout layout;
        private Transform player;
        private Material material;
        private Mesh mesh;
        private Texture2D shoreTexture;
        private bool wasAbove = true;
        private Color splashColor;

        /// <summary>Вода текущего уровня (null — воды нет): по ней враги видят, где тонут (<see cref="EnemyController"/>).</summary>
        public static Water Active { get; private set; }

        public WaterLayout Layout => layout;
        public Material Material => material;

        /// <param name="shore">Расстояние до берега (null — всюду открытая вода, без пены).</param>
        public void Init(WaterConfig config, WaterLayout layout, Transform player, WaterShore shore = null)
        {
            this.config = config;
            this.layout = layout;
            this.player = player;
            Active = this;
            transform.position = new Vector3(0f, layout.Surface, 0f);

            mesh = BuildMesh(config, layout);
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = gameObject.AddComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            material = CreateMaterial(config);
            shoreTexture = ApplyShore(material, shore);
            r.sharedMaterial = material;
            splashColor = Hex(config.SplashColor, DefaultSplashColor);
        }

        private static Material CreateMaterial(WaterConfig config)
        {
            var source = Resources.Load<Material>(MaterialResource);
            var m = source != null ? new Material(source) : new Material(Shader.Find("ColorsAction/Water"));
            m.name = "Water (runtime)";
            m.SetColor(ShallowId, Hex(config.ShallowColor, new Color(0.56f, 0.85f, 0.89f)));
            m.SetColor(DeepId, Hex(config.DeepColor, new Color(0.25f, 0.56f, 0.71f)));
            m.SetColor(FoamId, Hex(config.FoamColor, Color.white));
            m.SetFloat(OpacityId, config.Opacity);
            m.SetFloat(DepthFadeId, config.DepthFade);
            m.SetFloat(FoamWidthId, config.FoamWidth);
            m.SetFloat(WaveHeightId, config.WaveHeight);
            m.SetFloat(WaveLengthId, config.WaveLength);
            m.SetFloat(WaveSpeedId, config.WaveSpeed);
            m.SetFloat(WaveDirectionId, config.WaveDirection);
            m.SetFloat(SpecularId, config.Specular);
            m.SetFloat(FacetsId, config.Facets);
            m.SetFloat(GlossinessId, config.Glossiness);
            m.SetFloat(ReflectionId, config.Reflection);
            m.SetFloat(FresnelPowerId, config.FresnelPower);
            m.SetFloat(RippleScaleId, config.RippleScale);
            m.SetFloat(RippleStrengthId, config.RippleStrength);
            m.SetFloat(RippleSpeedId, config.RippleSpeed);
            m.SetFloat(ReflectionDistanceId, config.ScreenReflectionDistance);
            if (config.ScreenReflections && ScreenReflectionsSupported())
                m.EnableKeyword(ScreenReflectionsKeyword);
            else
                m.DisableKeyword(ScreenReflectionsKeyword);
            return m;
        }

        /// <summary>Отражения по экрану нужны текстуры глубины и непрозрачной сцены — они есть у качества PC, не у Mobile.</summary>
        private static bool ScreenReflectionsSupported() =>
            GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp
            && urp.supportsCameraDepthTexture && urp.supportsCameraOpaqueTexture;

        /// <summary>Поле расстояний до берега → текстура R8 (0..1 = 0..MaxDistance) и её прямоугольник в мире.</summary>
        private static Texture2D ApplyShore(Material m, WaterShore shore)
        {
            if (shore == null)
            {
                m.SetVector(ShoreRectId, Vector4.zero);
                return null;
            }
            var tex = new Texture2D(shore.Width, shore.Length, TextureFormat.R8, false, true)
            {
                name = "WaterShore",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var bytes = new byte[shore.Width * shore.Length];
            var d = shore.Distances;
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = (byte)Mathf.RoundToInt(Mathf.Clamp01(d[i] / shore.MaxDistance) * 255f);
            tex.SetPixelData(bytes, 0);
            tex.Apply(false, true);
            m.SetTexture(ShoreTexId, tex);
            m.SetVector(ShoreRectId, new Vector4(shore.OriginX, shore.OriginZ,
                1f / (shore.Width * shore.TexelSize), 1f / (shore.Length * shore.TexelSize)));
            m.SetFloat(ShoreMaxId, shore.MaxDistance);
            return tex;
        }

        private static Color Hex(string hex, Color fallback) =>
            !string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;

        /// <summary>
        /// Плоская сетка в локальных координатах (y = 0 — поверхность): вершины решётки сдвинуты на случайную долю клетки
        /// (детерминированно по индексу), диагональ квадрата чередуется — грани получаются разной формы, без «тетрадки».
        /// </summary>
        private static Mesh BuildMesh(WaterConfig config, WaterLayout layout)
        {
            var cell = config.CellSize;
            var nx = Mathf.Max(1, Mathf.CeilToInt((layout.MaxX - layout.MinX) / cell));
            var nz = Mathf.Max(1, Mathf.CeilToInt((layout.MaxZ - layout.MinZ) / cell));
            var vertices = new Vector3[(nx + 1) * (nz + 1)];
            var jitter = config.Jitter * cell;
            for (int z = 0, i = 0; z <= nz; z++)
            for (int x = 0; x <= nx; x++, i++)
            {
                var px = layout.MinX + x * cell;
                var pz = layout.MinZ + z * cell;
                // Край сетки не сдвигаем — прямоугольник ровный.
                if (x > 0 && x < nx && z > 0 && z < nz)
                {
                    px += (Hash(x, z, 0) - 0.5f) * 2f * jitter;
                    pz += (Hash(x, z, 1) - 0.5f) * 2f * jitter;
                }
                vertices[i] = new Vector3(px, 0f, pz);
            }

            var triangles = new int[nx * nz * 6];
            for (int z = 0, t = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                var a = z * (nx + 1) + x;
                var b = a + 1;
                var c = a + nx + 1;
                var d = c + 1;
                if (((x + z) & 1) == 0)
                {
                    triangles[t++] = a; triangles[t++] = c; triangles[t++] = d;
                    triangles[t++] = a; triangles[t++] = d; triangles[t++] = b;
                }
                else
                {
                    triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
                    triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
                }
            }

            var mesh = new Mesh { name = "Water", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            // Волны поднимают и опускают вершины в шейдере — границы с запасом по высоте.
            var bounds = mesh.bounds;
            bounds.Expand(new Vector3(0f, config.WaveHeight * 4f + 1f, 0f));
            mesh.bounds = bounds;
            return mesh;
        }

        private static float Hash(int x, int z, int salt)
        {
            unchecked
            {
                var h = (uint)(x * 73856093) ^ (uint)(z * 19349663) ^ (uint)(salt * 83492791);
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        private void Update()
        {
            if (player == null || config == null)
                return;
            var p = player.position;
            // Луп воды: громче, чем ниже игрок над водой (у берега и на нижних ярусах).
            GameAudio.SetAmbienceLevel("water", 1f - Mathf.Clamp01((p.y - layout.Surface - WaterSoundNear) / WaterSoundFade));
            var above = p.y > layout.Surface;
            if (wasAbove && !above && Inside(p))
            {
                // Упал в воду — тонет (плавания нет): всплеск, звук утопления, мир глохнет до возрождения.
                Splash(p);
                GameAudio.Play("player.drown");
                GameAudio.Drowning = true;
            }

            wasAbove = above;
        }

        /// <summary>До какой высоты над водой (метры) её луп звучит в полную силу и за сколько метров выше стихает.</summary>
        private const float WaterSoundNear = 1.5f;
        private const float WaterSoundFade = 8f;

        /// <summary>Что-то ушло под воду в точке <paramref name="p"/>: брызги на поверхности (если включены) и звук всплеска.</summary>
        /// <param name="size">Множитель размера брызг (крупный враг — крупнее).</param>
        public void Splash(Vector3 p, float size = 1f)
        {
            if (config == null)
                return;
            if (config.Splash)
                ParticleFx.Play(ParticleFx.WaterSplash, new Vector3(p.x, layout.Surface + 0.02f, p.z), splashColor, config.SplashSize * size);
            GameAudio.Play("world.water_splash", p);
        }

        /// <summary>Точка над плоскостью воды по X/Z (не за её дальним краем).</summary>
        public bool Inside(Vector3 p) => p.x > layout.MinX && p.x < layout.MaxX && p.z > layout.MinZ && p.z < layout.MaxZ;

        private void OnDestroy()
        {
            if (Active == this)
                Active = null;
            if (mesh != null)
                Destroy(mesh);
            if (material != null)
                Destroy(material);
            if (shoreTexture != null)
                Destroy(shoreTexture);
        }
    }
}
