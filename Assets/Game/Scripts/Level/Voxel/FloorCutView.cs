using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Срез перекрытий над игроком (Configs/FloorCut.json, Docs/Floors.html): каждый кадр по логике <see cref="FloorCut"/>
    /// выставляет шейдерам (FloorCut.hlsl) высоту среза, круг (вариант «круг») и карту скрытых столбцов (вариант «крыша»).
    /// Только вид: коллизия, карта пути и логика не меняются. Создаёт <see cref="LevelBuilder"/> на объекте Voxel.
    /// <para>Вариант — из конфига, подмена — <see cref="ModeOverride"/> (автопрогоны) или F7 в редакторе и dev-сборке
    /// (выкл. → круг → крыша).</para>
    /// <para>С <c>zonesOnly</c> срез работает, только пока игрок в зоне среза уровня (<see cref="CutZones.At"/>); высота
    /// среза — зоны или конфига. Подмена — <see cref="IgnoreZones"/> (сравнение вариантов во всех местах).</para>
    /// </summary>
    public sealed class FloorCutView : MonoBehaviour
    {
        private static readonly int CutId = Shader.PropertyToID("_FloorCut");
        private static readonly int CenterId = Shader.PropertyToID("_FloorCutCenter");
        private static readonly int AxisId = Shader.PropertyToID("_FloorCutAxis");
        private static readonly int CapId = Shader.PropertyToID("_FloorCutCap");
        private static readonly int MapId = Shader.PropertyToID("_FloorCutMap");
        private static readonly int MapInfoId = Shader.PropertyToID("_FloorCutMapInfo");
        private static readonly int CullId = Shader.PropertyToID("_FloorCutCull");
        private static readonly int LineId = Shader.PropertyToID("_FloorCutLine");
        private static readonly int StyleId = Shader.PropertyToID("_FloorCutStyle");
        private const string Keyword = "_FLOOR_CUT";

        /// <summary>Подмена варианта поверх конфига (автопрогоны, F7); null — из конфига.</summary>
        public static FloorCutMode? ModeOverride { get; set; }

        /// <summary>Подмена высоты среза над полом (автопрогоны: сравнение 2 и 1); null — из конфига.</summary>
        public static int? HeightAboveOverride { get; set; }

        /// <summary>Подмена: срез везде, без зон среза (автопрогоны сравнения вариантов).</summary>
        public static bool IgnoreZones { get; set; }

        /// <summary>Подмена «мгновенно» (кадры плейтеста без анимации): растворение сразу до конца.</summary>
        public static bool Instant { get; set; }

        public static FloorCutView Current { get; private set; }

        private FloorCut cut;
        private VoxelLevel level;
        private FloorCutConfig config;
        private Transform player;
        private Texture2D map;
        private int minX, minZ, width, height;
        private float[] values;
        private byte[] pixels;
        private readonly HashSet<Column> target = new HashSet<Column>();
        private float circle;
        private Vector3 center;
        private Vector3 axis = Vector3.up;
        private (Column column, int floor, int cut, int toCamX, int toCamZ) roofKey = (new Column(int.MinValue, 0), 0, 0, 0, 0);
        private bool keywordOn;
        private Mesh capMesh;
        private MeshRenderer capRenderer;
        private Material capMaterial;
        private (FloorCutMode mode, int cut, Int3 center, Vector2Int axis, (Column, int, int, int, int) roof) capKey;
        private VoxelLevelView levelView;
        private bool capSection;
        private readonly List<Vector3> capVertices = new List<Vector3>();
        private readonly List<Vector4> capTerrain = new List<Vector4>();
        private readonly List<int> capTriangles = new List<int>();
        private readonly HashSet<Column> capColumns = new HashSet<Column>();

        /// <summary>Вариант сейчас.</summary>
        public FloorCutMode Mode => ModeOverride ?? config?.Mode ?? FloorCutMode.Off;

        /// <summary>Высота среза сейчас, м (мир).</summary>
        public float CutY { get; private set; }

        /// <summary>Над игроком есть перекрытие.</summary>
        public bool Covered { get; private set; }

        /// <summary>Сколько столбцов скрывает вариант «крыша» (с расширением на стены).</summary>
        public int RoofColumns => target.Count;

        /// <summary>Зона среза, в которой стоит игрок; null — вне зон (или зоны не учитываются).</summary>
        public CutZone Zone { get; private set; }

        /// <summary>Срез сейчас только в зонах (конфиг <c>zonesOnly</c> и нет подмены <see cref="IgnoreZones"/>).</summary>
        public bool ZonesOnly => config != null && config.ZonesOnly && !IgnoreZones;

        /// <summary>Сила круга 0..1.</summary>
        public float CircleStrength => circle;

        public void Init(VoxelLevel level, FloorCutConfig config)
        {
            cut = new FloorCut(level);
            this.level = level;
            this.config = config ?? new FloorCutConfig();
            var (min, max) = level.Bounds();
            int margin = Mathf.Max(0, this.config.RoofDilate) + 1;
            minX = min.X - margin;
            minZ = min.Z - margin;
            width = max.X - min.X + 1 + margin * 2;
            height = max.Z - min.Z + 1 + margin * 2;
            values = new float[width * height];
            pixels = new byte[width * height];
            map = new Texture2D(width, height, TextureFormat.R8, false, true)
            {
                name = "FloorCutMap", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            map.SetPixelData(pixels, 0);
            map.Apply(false, false);
            ColorUtility.TryParseHtmlString(this.config.CapColor, out var cap);
            var capLinear = cap.linear;
            capLinear.a = Mathf.Clamp01(this.config.CapShade);
            Shader.SetGlobalColor(CapId, capLinear);
            ColorUtility.TryParseHtmlString(this.config.LineColor, out var line);
            var lineLinear = line.linear;
            Shader.SetGlobalVector(LineId, new Vector4(lineLinear.r, lineLinear.g, lineLinear.b, Mathf.Max(0f, this.config.LineWidth)));
            Shader.SetGlobalVector(StyleId, new Vector4(Mathf.Max(0f, this.config.SectionBlur), Mathf.Clamp01(this.config.SectionNoise),
                Mathf.Max(0.05f, this.config.SectionNoiseScale), Mathf.Max(0f, this.config.SectionDepthFade)));
            levelView = GetComponent<VoxelLevelView>();
            Shader.SetGlobalTexture(MapId, map);
            Shader.SetGlobalVector(MapInfoId, new Vector4(minX, minZ, width, height));
            keywordOn = true;
            SetKeyword(false);
            CreateCap(cap);
            Current = this;
        }

        private void OnDestroy()
        {
            if (Current == this)
                Current = null;
            SetKeyword(false);
            Shader.SetGlobalVector(CenterId, Vector4.zero);
            Shader.SetGlobalVector(AxisId, Vector4.zero);
            Shader.SetGlobalVector(CutId, Vector4.zero);
            Shader.SetGlobalVector(MapInfoId, Vector4.zero);
            Shader.SetGlobalVector(LineId, Vector4.zero);
            if (map != null)
                Destroy(map);
            if (capMesh != null)
                Destroy(capMesh);
            if (capMaterial != null)
                Destroy(capMaterial);
        }

        private void LateUpdate()
        {
            if (cut == null)
                return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Keyboard.current != null && Keyboard.current.f7Key.wasPressedThisFrame)
            {
                ModeOverride = (FloorCutMode)(((int)Mode + 1) % 3);
                Debug.Log("Срез перекрытий: " + ModeOverride);
            }
#endif
            var mode = Mode;
            SetKeyword(mode != FloorCutMode.Off);
            if (player == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                player = pc != null ? pc.transform : null;
            }

            float dt = Time.unscaledDeltaTime;
            float step = Instant ? 1f : dt / Mathf.Max(config.FadeTime, 0.01f);
            target.Clear();
            Covered = false;
            Zone = null;
            if (player != null && mode != FloorCutMode.Off)
            {
                var p = player.position;
                var floorTop = cut.FloorUnder(p.x, p.y, p.z);
                if (floorTop != null)
                {
                    int floor = FloorCut.FloorLevel(floorTop.Value);
                    // вне зоны среза перекрытия видны: высота среза остаётся прежней, пока круг гаснет
                    Zone = CutZones.At(level.CutZones, p.x, p.z, floor);
                    if (!ZonesOnly || Zone != null)
                    {
                        int cutLevel = floor + (HeightAboveOverride ?? Zone?.HeightAbove ?? config.HeightAbove);
                        CutY = cutLevel;
                        Covered = cut.Covered(p.x, p.z, config.BodyRadius, floor, cutLevel);
                        if (mode == FloorCutMode.Roof && Covered)
                            FillRoof(p, floor, cutLevel);
                    }
                }

                // круг — цилиндр вдоль линии взгляда: ось от центра тела игрока к камере, круг перпендикулярен взгляду
                var goal = p + Vector3.up * BodyCenterHeight;
                var goalAxis = CameraAxis(goal);
                bool snap = Instant || circle <= 0f;
                float k = 1f - Mathf.Exp(-dt * 12f);
                center = snap ? goal : Vector3.Lerp(center, goal, k);
                axis = snap ? goalAxis : Vector3.Slerp(axis, goalAxis, k).normalized;
            }

            circle = Mathf.MoveTowards(circle, mode == FloorCutMode.Circle && Covered ? 1f : 0f, step);
            UpdateMap(step);
            UpdateCap(mode);
            Shader.SetGlobalVector(CutId, new Vector4(CutY, circle, config.Radius, config.Softness));
            Shader.SetGlobalVector(CenterId, new Vector4(center.x, center.y, center.z, mode != FloorCutMode.Off ? 1f : 0f));
            Shader.SetGlobalVector(AxisId, new Vector4(axis.x, axis.y, axis.z, 0f));
        }

        private readonly HashSet<Column> lastRoof = new HashSet<Column>();

        private void FillRoof(Vector3 p, int floor, int cutLevel)
        {
            // Крыша пересчитывается при смене столбца, пола или высоты среза.
            var back = CameraBack();
            var (toCamX, toCamZ) = FloorCut.TowardCamera(-back.x, -back.y);
            var key = (new Column(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z)), floor, cutLevel, toCamX, toCamZ);
            if (!key.Equals(roofKey))
            {
                roofKey = key;
                lastRoof.Clear();
                lastRoof.UnionWith(cut.Roof(p.x, p.z, config.BodyRadius, floor, cutLevel, config.RoofDilate, config.RoofMaxColumns,
                    toCamX, toCamZ, config.RoofCameraReach));
            }

            target.UnionWith(lastRoof);
        }

        // ------------------------------------------------------------------ крышка разреза

        /// <summary>
        /// Крышка разреза: квадраты на высоте среза над столбцами, где срез проходит сквозь сплошную толщу
        /// (<see cref="FloorCut.CapAt"/>), и боковые сечения. У меша внутри толщи граней нет — без крышки там видна
        /// пустота под миром. Где верх не срезан, крышка спрятана внутри блоков. В раскрашенном мире — материал
        /// ColorsAction/Terrain с <c>_FloorCutSection</c> (тело блока, темнее), иначе — плоский цвет разреза.
        /// </summary>
        private void CreateCap(Color cap)
        {
            var go = new GameObject("FloorCutCap");
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            capMesh = new Mesh { name = "FloorCutCap" };
            capMesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = capMesh;
            capRenderer = go.AddComponent<MeshRenderer>();
            capMaterial = levelView != null ? levelView.CreateSectionMaterial() : null;
            capSection = capMaterial != null;
            if (!capSection)
            {
                capMaterial = new Material(CurvedWorld.FindUnlit()) { name = "FloorCutCap" };
                capMaterial.SetColor("_BaseColor", cap);
                capMaterial.SetFloat("_Cull", 0f); // боковые грани разреза — с любой стороны
            }

            capRenderer.sharedMaterial = capMaterial;
            capRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            capRenderer.receiveShadows = false;
            capRenderer.enabled = false;
        }

        private void UpdateCap(FloorCutMode mode)
        {
            if (capRenderer == null)
                return;
            int cutLevel = Mathf.RoundToInt(CutY);
            bool show = mode == FloorCutMode.Circle ? circle > 0f : mode == FloorCutMode.Roof && anyHidden;
            capRenderer.enabled = show;
            if (!show)
                return;
            bool isCircle = mode == FloorCutMode.Circle;
            var centerCell = new Int3(Mathf.FloorToInt(center.x), Mathf.FloorToInt(center.y), Mathf.FloorToInt(center.z));
            // ось — с шагом 5°: крышка пересчитывается при повороте камеры, а не каждый кадр
            var axisKey = new Vector2Int(Mathf.RoundToInt(Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg / 5f),
                Mathf.RoundToInt(Mathf.Asin(Mathf.Clamp(axis.y, -1f, 1f)) * Mathf.Rad2Deg / 5f));
            var key = (mode, cutLevel, isCircle ? centerCell : default, isCircle ? axisKey : default,
                mode == FloorCutMode.Roof ? roofKey : default);
            if (key.Equals(capKey))
                return;
            capKey = key;
            capVertices.Clear();
            capTerrain.Clear();
            capTriangles.Clear();
            capColumns.Clear();
            if (mode == FloorCutMode.Roof)
                capColumns.UnionWith(lastRoof);
            else
            {
                // столбцы, где плоскость среза входит в цилиндр (на плоскости — эллипс, вытянутый к камере)
                float reach = config.Radius + 0.75f;
                float rise = Mathf.Max(Mathf.Abs(axis.y), 0.25f);
                int r = Mathf.CeilToInt(reach / rise + Mathf.Abs(cutLevel - center.y) / rise) + 1;
                for (int dx = -r; dx <= r; dx++)
                for (int dz = -r; dz <= r; dz++)
                {
                    var c = new Column(centerCell.X + dx, centerCell.Z + dz);
                    if (AxisDistance(new Vector3(c.X + 0.5f, cutLevel, c.Z + 0.5f)) <= reach)
                        capColumns.Add(c);
                }
            }

            foreach (var c in capColumns)
                AddCapQuad(c, cutLevel);
            // боковые: между срезанным столбцом и сплошным соседом вне среза
            foreach (var (c, n, y) in cut.SectionFaces(capColumns, cutLevel))
                AddSideQuad(c, n, y);

            capMesh.Clear();
            capMesh.SetVertices(capVertices);
            if (capSection)
                WriteSectionAttributes();
            capMesh.SetTriangles(capTriangles, 0);
            capMesh.RecalculateNormals();
            capMesh.RecalculateBounds();
        }

        /// <summary>Атрибуты вершин ColorsAction/Terrain для крышки: тело блока и зона (UV1), остальное — нули.</summary>
        private void WriteSectionAttributes()
        {
            int count = capVertices.Count;
            var zero4 = new List<Vector4>(count);
            var zero2 = new List<Vector2>(count);
            var white = new List<Color>(count);
            for (int i = 0; i < count; i++)
            {
                zero4.Add(Vector4.zero);
                zero2.Add(Vector2.zero);
                white.Add(Color.white);
            }

            capMesh.SetUVs(0, zero2);
            capMesh.SetUVs(1, capTerrain);
            capMesh.SetUVs(2, zero4);
            capMesh.SetUVs(3, zero2);
            capMesh.SetColors(white);
        }

        /// <summary>UV1 четырёх вершин квада крышки по блоку, чьё сечение он показывает.</summary>
        private void AddSectionTerrain(Int3 block, int top)
        {
            var (side, zone) = levelView != null ? levelView.SectionData(block) : (0, 0);
            // z — «верх столбца» далеко над гранью: у сечения нет кромки верха
            var t = new Vector4(side, side, top + 10f, zone);
            for (int k = 0; k < 4; k++)
                capTerrain.Add(t);
        }

        private void AddSideQuad(Column c, Column n, int y)
        {
            // грань на общей стороне столбцов c и n, от y до y + 1
            int i = capVertices.Count;
            if (n.X != c.X)
            {
                float x = Mathf.Max(c.X, n.X);
                capVertices.Add(new Vector3(x, y, c.Z));
                capVertices.Add(new Vector3(x, y + 1, c.Z));
                capVertices.Add(new Vector3(x, y + 1, c.Z + 1));
                capVertices.Add(new Vector3(x, y, c.Z + 1));
            }
            else
            {
                float z = Mathf.Max(c.Z, n.Z);
                capVertices.Add(new Vector3(c.X, y, z));
                capVertices.Add(new Vector3(c.X, y + 1, z));
                capVertices.Add(new Vector3(c.X + 1, y + 1, z));
                capVertices.Add(new Vector3(c.X + 1, y, z));
            }

            AddSectionTerrain(new Int3(n.X, y, n.Z), y);

            capTriangles.Add(i);
            capTriangles.Add(i + 1);
            capTriangles.Add(i + 2);
            capTriangles.Add(i);
            capTriangles.Add(i + 2);
            capTriangles.Add(i + 3);
        }

        private void AddCapQuad(Column c, int cutLevel)
        {
            if (!cut.CapAt(c, cutLevel))
                return;
            int i = capVertices.Count;
            capVertices.Add(new Vector3(c.X, cutLevel, c.Z));
            capVertices.Add(new Vector3(c.X, cutLevel, c.Z + 1));
            capVertices.Add(new Vector3(c.X + 1, cutLevel, c.Z + 1));
            capVertices.Add(new Vector3(c.X + 1, cutLevel, c.Z));
            AddSectionTerrain(new Int3(c.X, cutLevel - 1, c.Z), cutLevel);
            capTriangles.Add(i);
            capTriangles.Add(i + 1);
            capTriangles.Add(i + 2);
            capTriangles.Add(i);
            capTriangles.Add(i + 2);
            capTriangles.Add(i + 3);
        }

        /// <summary>Высота центра тела игрока над его позицией (ногами), м: начало оси выреза.</summary>
        private const float BodyCenterHeight = 0.5f;

        /// <summary>Расстояние от точки до оси выреза — луча от игрока к камере (как FloorCutAxisDistance в шейдере).</summary>
        private float AxisDistance(Vector3 point)
        {
            var v = point - center;
            float t = Mathf.Max(Vector3.Dot(v, axis), 0f);
            return (v - axis * t).magnitude;
        }

        /// <summary>Единичное направление от точки к камере (камеры нет — вверх).</summary>
        private static Vector3 CameraAxis(Vector3 from)
        {
            var cam = Camera.main;
            if (cam == null)
                return Vector3.up;
            var v = cam.orthographic ? -cam.transform.forward : cam.transform.position - from;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.up;
        }

        /// <summary>Направление от игрока к камере по горизонтали (единичное; камеры нет — ноль).</summary>
        private static Vector2 CameraBack()
        {
            var cam = Camera.main;
            if (cam == null)
                return Vector2.zero;
            var f = cam.transform.forward;
            var v = new Vector2(-f.x, -f.z);
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector2.zero;
        }

        private bool anyHidden;

        private void UpdateMap(float step)
        {
            if (target.Count == 0 && !anyHidden)
                return;
            bool changed = false;
            anyHidden = false;
            for (int i = 0; i < values.Length; i++)
            {
                float goal = 0f;
                if (target.Count > 0 && target.Contains(new Column(minX + i % width, minZ + i / width)))
                    goal = 1f;
                if (values[i] != goal)
                    values[i] = Mathf.MoveTowards(values[i], goal, step);
                anyHidden |= values[i] > 0f;
                var b = (byte)Mathf.RoundToInt(values[i] * 255f);
                if (b != pixels[i])
                {
                    pixels[i] = b;
                    changed = true;
                }
            }

            if (!changed)
                return;
            map.SetPixelData(pixels, 0);
            map.Apply(false, false);
        }

        private void SetKeyword(bool on)
        {
            if (on == keywordOn)
                return;
            keywordOn = on;
            if (on)
                Shader.EnableKeyword(Keyword);
            else
                Shader.DisableKeyword(Keyword);
            // Terrain: обратные грани рисуются только при срезе (цвет разреза), иначе — отсечение как обычно
            Shader.SetGlobalFloat(CullId, on ? 0f : 2f);
        }
    }
}
