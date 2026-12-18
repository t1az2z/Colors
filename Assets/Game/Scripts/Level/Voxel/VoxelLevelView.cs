using System;
using System.Collections.Generic;
using ColorsAction.Level;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>Как показывать этажи выше активного.</summary>
    public enum UpperFloorsMode
    {
        Visible,
        Ghost,
        Hidden
    }

    /// <summary>
    /// Показывает <see cref="VoxelLevel"/>: куски 16×16 клеток отдельно для каждого этажа, перестраиваются только
    /// изменённые куски. В редакторе активный этаж обычный, этажи выше полупрозрачные или скрыты, ниже — затемнены.
    /// С раскраской (<see cref="SurfaceArt"/> в <see cref="Bind"/>, на карте есть покрашенные блоки) обычные куски рисуются
    /// шейдером ColorsAction/Terrain: у каждого этажа своя карта поверхностей (<see cref="SurfaceMap"/>), весь этаж —
    /// на раскраске, чтобы переход к серым клеткам был плавным и на границе кусков. Поверхность главнее игрового цвета:
    /// покрашенный цветной блок показывает поверхность, непокрашенный — свой цвет.
    /// </summary>
    [ExecuteAlways]
    public sealed class VoxelLevelView : MonoBehaviour
    {
        public const int ChunkSize = 16;

        [SerializeField] private Material baseMaterial;
        [SerializeField] private bool colliders = true;

        private VoxelLevel level;
        private Func<string, Color> palette;
        private readonly Dictionary<(int cx, int cz, int floor), GameObject> chunks = new Dictionary<(int, int, int), GameObject>();
        private readonly Dictionary<(int cx, int cz, int floor), List<string>> chunkColors = new Dictionary<(int, int, int), List<string>>();
        private readonly HashSet<(int cx, int cz, int floor)> dirty = new HashSet<(int, int, int)>();
        private readonly Dictionary<(string color, int mode), Material> materials = new Dictionary<(string, int), Material>();
        private bool fullRebuild;

        private SurfaceArt art;
        private bool painted;
        private bool mapsDirty;
        private readonly Dictionary<int, (SurfaceMap map, Texture2D texture)> floorMaps = new Dictionary<int, (SurfaceMap, Texture2D)>();
        private readonly Dictionary<(string color, int floor), Material> terrainMaterials = new Dictionary<(string, int), Material>();

        private Dictionary<Column, int> zoneIndex;
        private int zoneVersion = -1;

        /// <summary>Рисуется ли мир раскраской (есть ассеты и покрашенные блоки).</summary>
        public bool Painted => painted;

        private int activeFloor = -1;
        private UpperFloorsMode upperMode = UpperFloorsMode.Visible;
        private bool darkenBelow;

        public VoxelLevel Level => level;
        public bool HasPendingChanges => fullRebuild || dirty.Count > 0;

        public Material BaseMaterial
        {
            get => baseMaterial;
            set => baseMaterial = value;
        }

        public bool Colliders
        {
            get => colliders;
            set => colliders = value;
        }

        // ------------------------------------------------------------------ стриминг (Docs/WorldStreaming.html, шаг 3)

        private bool streamed;
        private readonly Dictionary<ChunkKey, ChunkRing> areas = new Dictionary<ChunkKey, ChunkRing>();
        private Dictionary<(int cx, int cz, int floor), List<Int3>> cellsByChunk;

        /// <summary>
        /// Мир по кускам: меши строятся только для кусков мира 64×64 (<see cref="ChunkKey"/>), поднятых
        /// <see cref="SetArea"/> (стример <see cref="WorldStreamView"/>), коллайдеры — только в полном кольце. Ставить до
        /// <see cref="Bind"/>. Карты поверхностей этажей остаются на весь мир (пиксель на столбец — дёшево).
        /// </summary>
        public bool Streamed
        {
            get => streamed;
            set => streamed = value;
        }

        /// <summary>Кольцо куска мира у вида (что построено).</summary>
        public ChunkRing AreaRing(ChunkKey key) => areas.TryGetValue(key, out var r) ? r : ChunkRing.None;

        /// <summary>Число построенных кусков меша (16×16 по этажам).</summary>
        public int MeshChunkCount => chunks.Count;

        /// <summary>
        /// Перевести кусок мира в кольцо <paramref name="ring"/>: построить меши его кусков 16×16 (среднее), добавить
        /// коллайдеры (полное), убрать коллайдеры или всё. Шаги — по одному куску 16×16, стример делит их по кадрам.
        /// </summary>
        public IEnumerable<int> SetArea(ChunkKey key, ChunkRing ring)
        {
            if (!streamed || level == null)
                yield break;
            if (fullRebuild)
                Flush();
            var old = AreaRing(key);
            if (ring == ChunkRing.None)
                areas.Remove(key);
            else
                areas[key] = ring;
            if (old == ring)
                yield break;
            var per = WorldChunks.Size / ChunkSize;
            var floors = Math.Max(1, level.Floors.Count);
            for (int f = 0; f < floors; f++)
            for (int dz = 0; dz < per; dz++)
            for (int dx = 0; dx < per; dx++)
            {
                var vk = (key.X * per + dx, key.Z * per + dz, f);
                if (ring == ChunkRing.None)
                {
                    if (chunks.TryGetValue(vk, out var go))
                    {
                        DestroyMesh(go);
                        DestroySafe(go);
                        chunks.Remove(vk);
                        chunkColors.Remove(vk);
                    }

                    continue;
                }

                if (old == ChunkRing.None)
                {
                    if (cellsByChunk != null && cellsByChunk.TryGetValue(vk, out var cells))
                    {
                        // меш куска 16×16 — по частям кадров (MeshStepMs на шаг), а не одним куском
                        foreach (var step in BuildChunkSteps(vk, cells))
                        {
                            StreamProbe.Label = "mesh";
                            yield return step;
                        }

                        StreamProbe.Label = "mesh";
                        yield return 0;
                    }

                    continue;
                }

                if (!chunks.TryGetValue(vk, out var built) || !colliders)
                    continue;
                // Коллайдер выключается, а не уничтожается: Destroy отложен до конца кадра, и подъём обратно в том же
                // кадре (Prime без срочной точки, затем обычный шаг с ней) нашёл бы ещё живой коллайдер и не добавил новый.
                var collider = built.GetComponent<MeshCollider>();
                if (ring == ChunkRing.Full && collider == null)
                {
                    StreamProbe.Label = "collider";
                    built.AddComponent<MeshCollider>().sharedMesh = built.GetComponent<MeshFilter>().sharedMesh;
                    yield return 0;
                }
                else if (ring == ChunkRing.Full && !collider.enabled)
                    collider.enabled = true;
                else if (ring < ChunkRing.Full && collider != null)
                    collider.enabled = false;
            }
        }

        private ChunkKey AreaOf((int cx, int cz, int floor) key) => ChunkKey.Of(key.cx * ChunkSize, key.cz * ChunkSize);

        /// <summary>
        /// Привязывает уровень; <paramref name="colorOf"/> переводит id цвета палитры в цвет;
        /// <paramref name="surfaceArt"/> — раскраска (null — серый мир).
        /// </summary>
        public void Bind(VoxelLevel newLevel, Func<string, Color> colorOf, SurfaceArt surfaceArt = null)
        {
            if (level != null)
            {
                level.BlocksChanged -= OnBlocksChanged;
                level.MarkupChanged -= OnMarkupChanged;
            }

            level = newLevel;
            palette = colorOf;
            art = surfaceArt;
            ClearMaterials();
            ClearMaps();
            painted = art != null && level != null && art.Layers.AnyPainted(level);
            // Свет костров на земле считает шейдер мира (у неокрашенного уровня — квад костра).
            if (Application.isPlaying)
                GroundGlow.TerrainShaded = painted;
            mapsDirty = painted;
            if (level != null)
            {
                level.BlocksChanged += OnBlocksChanged;
                level.MarkupChanged += OnMarkupChanged;
                zonesSignature = ZonesSignature(level);
            }

            fullRebuild = true;
            blocksVersion++;
            Flush();
        }

        /// <summary>Режим этажей: активный обычный, выше — по режиму, ниже — затемнены (если включено). -1 — все обычные.</summary>
        public void SetFloorDisplay(int active, UpperFloorsMode upper, bool darken)
        {
            if (active == activeFloor && upper == upperMode && darken == darkenBelow)
                return;
            activeFloor = active;
            upperMode = upper;
            darkenBelow = darken;
            foreach (var kv in chunks)
                ApplyMaterials(kv.Key, kv.Value);
        }

        /// <summary>Перестраивает изменённые куски.</summary>
        public void Flush()
        {
            if (level == null)
            {
                ClearChunks();
                return;
            }

            if (painted && (mapsDirty || fullRebuild || dirty.Count > 0))
                RebuildMaps();

            if (fullRebuild)
            {
                fullRebuild = false;
                dirty.Clear();
                ClearChunks();
                var all = new Dictionary<(int, int, int), List<Int3>>();
                foreach (var cell in level.Blocks.Keys)
                {
                    var key = ChunkOf(cell);
                    if (!all.TryGetValue(key, out var list))
                        all[key] = list = new List<Int3>();
                    list.Add(cell);
                }

                if (streamed)
                    cellsByChunk = all;
                foreach (var kv in all)
                    if (!streamed || AreaRing(AreaOf(kv.Key)) != ChunkRing.None)
                        BuildChunk(kv.Key, kv.Value);
                return;
            }

            if (dirty.Count == 0)
                return;
            var keys = new List<(int, int, int)>(dirty);
            dirty.Clear();
            if (!streamed)
            {
                foreach (var key in keys)
                    BuildChunk(key);
                return;
            }

            // по кускам: списки клеток изменённых кусков обновить одним проходом по миру, меш — только если кусок мира построен
            var fresh = new Dictionary<(int, int, int), List<Int3>>();
            foreach (var key in keys)
                fresh[key] = new List<Int3>();
            foreach (var cell in level.Blocks.Keys)
                if (fresh.TryGetValue(ChunkOf(cell), out var list))
                    list.Add(cell);
            foreach (var key in keys)
            {
                var cells = fresh[key];
                if (cellsByChunk != null)
                    cellsByChunk[key] = cells;
                if (AreaRing(AreaOf(key)) != ChunkRing.None)
                    BuildChunk(key, cells);
            }
        }

        private void LateUpdate()
        {
            if (HasPendingChanges)
                Flush();
        }

        private void OnDestroy()
        {
            if (level != null)
            {
                level.BlocksChanged -= OnBlocksChanged;
                level.MarkupChanged -= OnMarkupChanged;
            }

            ClearChunks();
            ClearMaterials();
            ClearMaps();
        }

        // ------------------------------------------------------------------ куски

        public (int cx, int cz, int floor) ChunkOf(Int3 cell) =>
            (FloorDiv(cell.X, ChunkSize), FloorDiv(cell.Z, ChunkSize), level.FloorIndexOf(cell.Y));

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : (a - b + 1) / b;

        private void OnBlocksChanged(IReadOnlyCollection<Int3> cells)
        {
            blocksVersion++;
            if (TerrainRelief.Current != null && TerrainRelief.Current.Level == level)
                TerrainRelief.Current.Invalidate();
            if (cells.Count > 4096)
            {
                fullRebuild = true;
                return;
            }

            foreach (var c in cells)
            {
                dirty.Add(ChunkOf(c));
                // Соседи могли открыть или закрыть свои грани.
                dirty.Add(ChunkOf(new Int3(c.X + 1, c.Y, c.Z)));
                dirty.Add(ChunkOf(new Int3(c.X - 1, c.Y, c.Z)));
                dirty.Add(ChunkOf(new Int3(c.X, c.Y, c.Z + 1)));
                dirty.Add(ChunkOf(new Int3(c.X, c.Y, c.Z - 1)));
                dirty.Add(ChunkOf(c.Above));
                dirty.Add(ChunkOf(c.Below));
            }
        }

        private int floorsSignature;
        private int zonesSignature;

        private void OnMarkupChanged()
        {
            // Этажи поменялись — куски по этажам нужно разложить заново.
            var sig = 17;
            foreach (var f in level.Floors)
                sig = sig * 31 + f.BaseY;
            // Номер зоны запечён в вершины куска (UV1.w): сменились зоны — куски со старыми номерами пересобрать.
            var zonesSig = ZonesSignature(level);
            if (sig != floorsSignature || zonesSig != zonesSignature)
            {
                if (TerrainRelief.Current != null && TerrainRelief.Current.Level == level)
                    TerrainRelief.Current.Invalidate();
                floorsSignature = sig;
                zonesSignature = zonesSig;
                fullRebuild = true;
                blocksVersion++;
            }
        }

        /// <summary>Отпечаток зон: порядок (он же номер зоны в меше) и столбцы каждой, без учёта порядка столбцов.</summary>
        private static int ZonesSignature(VoxelLevel level)
        {
            unchecked
            {
                var sig = 23;
                foreach (var z in level.Zones)
                {
                    var cells = 0;
                    foreach (var c in z.Cells)
                        cells += (c.X * 73856093) ^ (c.Z * 19349663);
                    sig = (sig * 31 + (z.Id?.GetHashCode() ?? 0)) * 31 + cells * 7 + z.Cells.Count;
                }

                return sig;
            }
        }

        /// <summary>Сколько миллисекунд меш куска строится за шаг стримера (<see cref="BuildChunkSteps"/>).</summary>
        public const double MeshStepMs = 1.5;

        /// <summary>Растёт при каждой правке блоков: постройка по шагам, заставшая правку, пересобирает кусок сразу.</summary>
        private int blocksVersion;

        /// <summary>
        /// <see cref="BuildChunk"/> по шагам: клетки меша идут частями (<see cref="VoxelMesher.BuildSteps"/>), объект куска
        /// появляется в последнем шаге. Правка уровня между шагами — кусок строится заново целиком.
        /// </summary>
        private IEnumerable<int> BuildChunkSteps((int cx, int cz, int floor) key, List<Int3> cells)
        {
            var version = blocksVersion;
            var (from, to) = level.FloorRange(key.floor);
            Func<Block, SurfaceLayers.Pair> layersOf = null;
            Func<Int3, int> zoneOf = null;
            if (painted)
            {
                layersOf = art.Layers.Of;
                var zones = Zones();
                zoneOf = c => zones.TryGetValue(Column.Of(c), out var z) ? z : 0;
            }

            VoxelMesher.Result result = null;
            foreach (var step in VoxelMesher.BuildSteps(level, cells, c => c.Y >= from && c.Y < to,
                         $"Voxel_{key.cx}_{key.cz}_f{key.floor}", layersOf, zoneOf, MeshStepMs, r => result = r))
                yield return step;
            if (version != blocksVersion || level == null)
            {
                if (result != null)
                    DestroySafe(result.Mesh);
                if (level != null)
                    BuildChunk(key, cells);
                yield break;
            }

            if (chunks.TryGetValue(key, out var old))
            {
                DestroyMesh(old);
                DestroySafe(old);
                chunks.Remove(key);
                chunkColors.Remove(key);
            }

            if (result == null)
                yield break;
            AttachChunk(key, result);
        }

        private void BuildChunk((int cx, int cz, int floor) key, List<Int3> known = null)
        {
            if (chunks.TryGetValue(key, out var old))
            {
                DestroyMesh(old);
                DestroySafe(old);
                chunks.Remove(key);
                chunkColors.Remove(key);
            }

            var (from, to) = level.FloorRange(key.floor);
            var cells = known ?? new List<Int3>();
            int x0 = key.cx * ChunkSize, z0 = key.cz * ChunkSize;
            foreach (var cell in known != null ? (IEnumerable<Int3>)Array.Empty<Int3>() : level.Blocks.Keys)
            {
                if (cell.X >= x0 && cell.X < x0 + ChunkSize && cell.Z >= z0 && cell.Z < z0 + ChunkSize && cell.Y >= from && cell.Y < to)
                    cells.Add(cell);
            }

            if (cells.Count == 0)
                return;
            Func<Block, SurfaceLayers.Pair> layersOf = null;
            Func<Int3, int> zoneOf = null;
            if (painted)
            {
                layersOf = art.Layers.Of;
                var zones = Zones();
                zoneOf = c => zones.TryGetValue(Column.Of(c), out var z) ? z : 0;
            }

            var result = VoxelMesher.Build(level, cells, c => c.Y >= from && c.Y < to, $"Voxel_{key.cx}_{key.cz}_f{key.floor}", layersOf, zoneOf);
            if (result == null)
                return;
            AttachChunk(key, result);
        }

        private void AttachChunk((int cx, int cz, int floor) key, VoxelMesher.Result result)
        {
            var go = new GameObject($"Chunk_{key.cx}_{key.cz}_f{key.floor}");
            go.hideFlags = gameObject.hideFlags;
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = result.Mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.On;
            if (colliders && (!streamed || AreaRing(AreaOf(key)) == ChunkRing.Full))
                go.AddComponent<MeshCollider>().sharedMesh = result.Mesh;
            chunks[key] = go;
            chunkColors[key] = result.Colors;
            ApplyMaterials(key, go);
        }

        private void ApplyMaterials((int cx, int cz, int floor) key, GameObject go)
        {
            var r = go.GetComponent<MeshRenderer>();
            var mode = 0;
            if (activeFloor >= 0 && key.floor > activeFloor)
            {
                if (upperMode == UpperFloorsMode.Hidden)
                {
                    r.enabled = false;
                    return;
                }

                if (upperMode == UpperFloorsMode.Ghost)
                    mode = 2;
            }
            else if (activeFloor >= 0 && key.floor < activeFloor && darkenBelow)
                mode = 1;

            r.enabled = true;
            r.shadowCastingMode = mode == 2 ? ShadowCastingMode.Off : ShadowCastingMode.On;
            var colors = chunkColors[key];
            var mats = new Material[colors.Count];
            for (int i = 0; i < colors.Count; i++)
                mats[i] = painted && mode == 0 ? TerrainMaterialFor(colors[i], key.floor) : MaterialFor(colors[i], mode);
            r.sharedMaterials = mats;
        }

        /// <summary>Материал цвета: 0 — обычный, 1 — затемнённый, 2 — полупрозрачный.</summary>
        private Material MaterialFor(string color, int mode)
        {
            if (materials.TryGetValue((color, mode), out var m) && m != null)
                return m;
            var source = baseMaterial != null ? baseMaterial : new Material(CurvedWorld.FindLit());
            m = new Material(source) { name = $"Voxel_{color ?? "world"}_{mode}", hideFlags = HideFlags.DontSave };
            var baseColor = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : Color.white;
            var c = color == null || palette == null ? baseColor : palette(color);
            if (mode == 1)
                c = Color.Lerp(c, Color.black, 0.55f);
            if (mode == 2)
            {
                c.a = 0.18f;
                MakeTransparent(m);
            }

            if (m.HasProperty("_BaseColor"))
                m.SetColor("_BaseColor", c);
            m.color = c;
            materials[(color, mode)] = m;
            return m;
        }

        /// <summary>Материал раскраски этажа: грейбокс этого цвета + карта поверхностей этажа.</summary>
        private Material TerrainMaterialFor(string color, int floor)
        {
            if (terrainMaterials.TryGetValue((color, floor), out var m) && m != null)
                return m;
            var source = baseMaterial;
            var baseColor = source != null && source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : Color.white;
            var c = color == null || palette == null ? baseColor : palette(color);
            var maps = MapOf(floor);
            m = art.CreateMaterial(source, c, maps.texture, maps.map, $"Terrain_{color ?? "world"}_f{floor}");
            terrainMaterials[(color, floor)] = m;
            return m;
        }

        /// <summary>
        /// Материал крышки разреза перекрытий (<see cref="FloorCutView"/>): копия материала раскраски этажа 0
        /// с <c>_FloorCutSection</c> = 1 — сечение толщи материалом тела блока. null — мир не раскрашен.
        /// </summary>
        public Material CreateSectionMaterial()
        {
            if (!painted)
                return null;
            var m = new Material(TerrainMaterialFor(null, 0)) { name = "FloorCutSection", hideFlags = HideFlags.DontSave };
            m.SetFloat("_FloorCutSection", 1f);
            return m;
        }

        /// <summary>Слой тела блока (кадр массива поверхностей) и зона раскрытия его столбца — для крышки разреза.</summary>
        public (int side, int zone) SectionData(Int3 cell)
        {
            if (!painted || level == null || !level.Blocks.TryGetValue(cell, out var block))
                return (0, 0);
            return (art.Layers.Of(block).Side, Zones().TryGetValue(Column.Of(cell), out var z) ? z : 0);
        }

        /// <summary>
        /// Номер зоны раскрытия для шейдера по столбцу (в вершинах кусков и в канале A карты этажа): в мире больше 63 зон —
        /// слот <see cref="RevealSlots"/>, иначе номер зоны.
        /// </summary>
        private Dictionary<Column, int> Zones()
        {
            if (zoneIndex == null || zoneVersion != level.Version)
            {
                zoneIndex = RevealSlots.ByColumn(level);
                zoneVersion = level.Version;
            }

            return zoneIndex;
        }

        private (SurfaceMap map, Texture2D texture) MapOf(int floor)
        {
            if (floorMaps.TryGetValue(floor, out var entry))
                return entry;
            var map = SurfaceMap.Build(level, floor, art.Layers, Zones());
            entry = (map, SurfaceArt.CreateMapTexture(map));
            floorMaps[floor] = entry;
            return entry;
        }

        /// <summary>Пересобирает карты поверхностей этажей (дёшево: пиксель на столбец) и обновляет материалы.</summary>
        private void RebuildMaps()
        {
            mapsDirty = false;
            var floors = Math.Max(1, level.Floors.Count);
            for (int f = 0; f < floors; f++)
            {
                var map = SurfaceMap.Build(level, f, art.Layers, Zones());
                floorMaps.TryGetValue(f, out var old);
                var tex = SurfaceArt.CreateMapTexture(map, old.texture);
                floorMaps[f] = (map, tex);
                foreach (var kv in terrainMaterials)
                {
                    if (kv.Key.floor != f || kv.Value == null)
                        continue;
                    kv.Value.SetTexture("_SurfaceMap", tex);
                    kv.Value.SetVector("_SurfaceMapInfo", new Vector4(map.MinX, map.MinZ, map.Width, map.Height));
                }
            }
        }

        private void ClearMaps()
        {
            foreach (var m in terrainMaterials.Values)
                DestroySafe(m);
            terrainMaterials.Clear();
            foreach (var entry in floorMaps.Values)
                DestroySafe(entry.texture);
            floorMaps.Clear();
        }

        private static void MakeTransparent(Material m)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }

        private void ClearChunks()
        {
            foreach (var go in chunks.Values)
            {
                DestroyMesh(go);
                DestroySafe(go);
            }

            chunks.Clear();
            chunkColors.Clear();
            // Остатки после перезагрузки домена.
            for (int i = transform.childCount - 1; i >= 0; i--)
                DestroySafe(transform.GetChild(i).gameObject);
        }

        private void ClearMaterials()
        {
            foreach (var m in materials.Values)
                DestroySafe(m);
            materials.Clear();
        }

        private static void DestroyMesh(GameObject go)
        {
            if (go == null)
                return;
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                DestroySafe(mf.sharedMesh);
        }

        private static void DestroySafe(UnityEngine.Object o)
        {
            if (o == null)
                return;
            if (Application.isPlaying)
                Destroy(o);
            else
                DestroyImmediate(o);
        }
    }
}
