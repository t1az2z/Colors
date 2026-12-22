using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Картинка раскрытия мира: каждый кадр отдаёт шейдерам (ColorsAction/Terrain, /Scatter — Reveal.hlsl) состояние зон
    /// <c>_RevealZones[номер]</c> = центр кольца, текущий радиус, скорость. Закрытая зона — радиус −1 (серая),
    /// раскрытая — огромный радиус (кольца не видно), раскрывающаяся — радиус растёт от клетки объекта-триггера до
    /// дальнего угла зоны за <see cref="RevealConfig.DurationFor"/> (по реальному времени: кольцо идёт и во время сцены
    /// подбора). Логика (что раскрыто) — <see cref="WorldReveal"/>; здесь же опрос наборов сессии (<see cref="WorldReveal.Check"/>).
    /// Создаёт <see cref="LevelBuilder"/> на воксельной карте с раскраской.
    /// В мире больше 63 зон: состояние держится по номерам зон мира, а шейдеру уходят слоты <see cref="RevealSlots"/> —
    /// какие зоны в слотах, решает окно 2×2 куска вокруг точки взгляда камеры (игрок или отлёт на раскрытие).
    /// </summary>
    public sealed class WorldRevealView : MonoBehaviour
    {
        /// <summary>Длина массива <c>_RevealZones</c> в шейдере (слоты 0..63).</summary>
        public const int MaxZones = 64;
        private const float Open = 100000f;
        private const float Closed = -1f;

        private static readonly int ZonesId = Shader.PropertyToID("_RevealZones");
        private static readonly int EdgeId = Shader.PropertyToID("_RevealEdge");
        private static readonly int EdgeColorId = Shader.PropertyToID("_RevealEdgeColor");
        private static readonly int PunchId = Shader.PropertyToID("_RevealPunch");
        private static readonly int BorderId = Shader.PropertyToID("_RevealBorder");
        private static readonly int BorderPlantId = Shader.PropertyToID("_RevealBorderPlant");
        private static readonly int SpotsId = Shader.PropertyToID("_RevealSpots");
        private static readonly int SpotInfoId = Shader.PropertyToID("_RevealSpotInfo");
        private static readonly int SpotPlantId = Shader.PropertyToID("_RevealSpotPlant");
        private static readonly int LightColdId = Shader.PropertyToID("_RevealLightCold");
        private static readonly int LightWarmId = Shader.PropertyToID("_RevealLightWarm");
        private static readonly int LightLevelId = Shader.PropertyToID("_RevealLightLevel");
        private static readonly int LightSatId = Shader.PropertyToID("_RevealLightSat");
        private static readonly int ObjectTintId = Shader.PropertyToID("_RevealObjectTint");
        private static readonly int ZoneMapId = Shader.PropertyToID("_RevealZoneMap");
        private static readonly int ZoneMapInfoId = Shader.PropertyToID("_RevealZoneMapInfo");
        private Texture2D zoneMap;

        private sealed class Ring
        {
            public int Index;
            public float Elapsed;
            public float Duration;
            public float Radius;
            public float Rate = 1f;
            public float OriginX;
            public float OriginZ;
        }

        /// <summary>Кольцо, ждущее отлёта камеры (<see cref="Deferred"/>): зона уже раскрыта в сессии, на карте ещё серая.</summary>
        public readonly struct HeldRing
        {
            public readonly int Index;
            public readonly RevealZone Zone;
            public readonly float OriginX;
            public readonly float OriginZ;
            public readonly float Duration;

            public HeldRing(int index, RevealZone zone, float originX, float originZ, float duration)
            {
                Index = index;
                Zone = zone;
                OriginX = originX;
                OriginZ = originZ;
                Duration = duration;
            }
        }

        private readonly List<Ring> held = new List<Ring>();

        /// <summary>
        /// Кольца с анимацией не стартуют сами, а ждут (<see cref="Held"/>), пока их не запустит отлёт камеры
        /// (<see cref="Release"/>) или не откроет сразу (<see cref="OpenHeld"/>). Ставит RevealDirector.
        /// </summary>
        public bool Deferred { get; set; }

        /// <summary>Кольцо встало в очередь (номер зоны) — сразу, в момент срабатывания триггера.</summary>
        public event System.Action<int> RingHeld;

        public int HeldCount => held.Count;

        public HeldRing Held(int i)
        {
            var r = held[i];
            return new HeldRing(r.Index, reveal.Zones[r.Index - 1], r.OriginX, r.OriginZ, r.Duration);
        }

        /// <summary>Запустить все ждущие кольца сейчас (без задержки <see cref="RevealConfig.Delay"/>).</summary>
        public void Release()
        {
            foreach (var r in held)
            {
                r.Elapsed = 0f;
                rings.RemoveAll(x => x.Index == r.Index);
                rings.Add(r);
            }

            held.Clear();
        }

        /// <summary>Открыть все ждущие зоны сразу, без кольца (персонаж умер, пока они ждали).</summary>
        public void OpenHeld()
        {
            foreach (var r in held)
                state[r.Index].z = Open;
            held.Clear();
            Push();
        }

        /// <summary>Идущие кольца — во столько раз быстрее (пропуск отлёта).</summary>
        public void SpeedUp(float rate)
        {
            foreach (var r in rings)
                r.Rate = Mathf.Max(r.Rate, rate);
        }

        /// <summary>Доля пути кольца зоны 0..1 (1 — раскрыта или не идёт).</summary>
        public float Progress(int index)
        {
            foreach (var r in rings)
                if (r.Index == index)
                    return Mathf.Clamp01(r.Elapsed / Mathf.Max(0.01f, r.Duration));
            foreach (var r in held)
                if (r.Index == index)
                    return 0f;
            return 1f;
        }

        /// <summary>Состояние зон по номерам мира (0 — вне зон).</summary>
        private Vector4[] state = new Vector4[MaxZones];

        /// <summary>То, что уходит в шейдер: состояние зоны, стоящей в слоте.</summary>
        private readonly Vector4[] shaderZones = new Vector4[MaxZones];

        private readonly int[] window = new int[MaxZones];
        private RevealSlots slots;
        private CameraRig rig;
        private readonly List<Ring> rings = new List<Ring>();
        private WorldReveal reveal;
        private RevealConfig config;

        public WorldReveal Reveal => reveal;

        /// <summary>Идёт ли сейчас хоть одно кольцо.</summary>
        public bool Animating => rings.Count > 0;

        /// <summary>Текущий радиус кольца зоны (для автопрогона), м.</summary>
        public float RadiusOf(int index) => index >= 0 && index < state.Length ? state[index].z : Closed;

        /// <summary>Вид раскрытия текущего уровня (null — нет: всё раскрыто).</summary>
        public static WorldRevealView Current { get; private set; }

        private Dictionary<Column, int> columnZones;
        private List<RevealSpot> spots;

        /// <summary>
        /// Доля неровного верха в точке (как TerrainRevealScale в TerrainInput.hlsl): закрытая зона — 0, кольцо прошло —
        /// панч с перелётом до 1, пятно костра на высоте <paramref name="floorY"/> — 1. Для вида персонажей (TerrainRelief).
        /// </summary>
        public float ReliefScale(float x, float floorY, float z)
        {
            if (spots != null)
            {
                foreach (var spot in spots)
                {
                    var dx = x - spot.X;
                    var dz = z - spot.Z;
                    if (Mathf.Abs(floorY - spot.Y) <= (config.Bonfire?.HeightTolerance ?? 0.5f) && dx * dx + dz * dz < spot.Radius * spot.Radius)
                        return 1f;
                }
            }

            var index = columnZones != null && columnZones.TryGetValue(new Column(Mathf.FloorToInt(x), Mathf.FloorToInt(z)), out var i) ? i : 0;
            var zone = state[Mathf.Clamp(index, 0, state.Length - 1)];
            if (zone.z >= Open)
                return 1f;
            if (zone.z < 0f)
                return 0f;
            var px = x - zone.x;
            var pz = z - zone.y;
            var inside = zone.z - (Mathf.Sqrt(px * px + pz * pz) + RevealNoise(x, z) * config.EdgeNoise);
            return TopRelief.RevealScale(inside / Mathf.Max(zone.w, 0.01f), config.PunchDuration, config.PunchOvershoot);
        }

        /// <summary>
        /// Раскрашена ли точка сейчас (кольцо уже прошло или рядом костёр); y — верх пола. Карты без раскрытия — всегда да.
        /// </summary>
        public static bool IsPainted(Vector3 floor) => Current == null || Current.ReliefScale(floor.x, floor.y, floor.z) > 0f;

        /// <summary>Reveal.hlsl RevealNoise.</summary>
        private static float RevealNoise(float x, float z) =>
            Mathf.Sin(x * 1.3f + Mathf.Sin(z * 0.7f) * 2f) * 0.6f + Mathf.Sin(z * 2.9f - x * 1.7f) * 0.4f;

        public void Init(WorldReveal worldReveal, RevealConfig revealConfig, VoxelLevel level)
        {
            if (reveal != null)
                reveal.Revealed -= OnRevealed;
            reveal = worldReveal;
            config = revealConfig ?? new RevealConfig();
            slots = RevealSlots.Of(level);
            foreach (var problem in slots.Problems)
                Debug.LogWarning("Раскрытие: " + problem, this);
            state = new Vector4[Mathf.Max(MaxZones, reveal.Zones.Count + 1)];
            for (int i = 0; i < state.Length; i++)
                state[i] = new Vector4(0f, 0f, reveal.IsRevealed(i) ? Open : Closed, config.Speed);
            reveal.Revealed += OnRevealed;
            spots = RevealSpots.Bonfires(level, config.Bonfire);
            columnZones = RevealTriggers.IndexByColumn(level);
            Current = this;
            PushSpots(spots, config.Bonfire);
            PushLight(reveal.AllOpen ? null : config.Light);
            zoneMap = PushZoneMap(reveal.AllOpen ? null : RevealSlots.ByColumn(level), zoneMap);
            // Триггеры, сработавшие до загрузки (сундук открыт в старом сохранении), — без анимации.
            reveal.Check(false);
            Push();
        }

        private void OnDestroy()
        {
            if (Current == this)
                Current = null;
            if (zoneMap != null)
                Destroy(zoneMap);
            if (reveal != null)
                reveal.Revealed -= OnRevealed;
        }

        private void OnRevealed(int index, RevealZone zone, bool animate)
        {
            if (index <= 0 || index >= state.Length)
                return;
            var origin = reveal.Origin(zone);
            if (!animate || origin == null)
            {
                state[index].z = Open;
                return;
            }

            var ox = origin.Value.X + 0.5f;
            var oz = origin.Value.Z + 0.5f;
            var radius = WorldReveal.MaxRadius(zone, ox, oz) + config.EdgeWidth + config.EdgeNoise;
            var duration = config.DurationFor(radius);
            state[index] = new Vector4(ox, oz, Closed, radius / Mathf.Max(0.01f, duration));
            rings.RemoveAll(r => r.Index == index);
            var ring = new Ring { Index = index, Elapsed = -config.Delay, Duration = duration, Radius = radius, OriginX = ox, OriginZ = oz };
            if (Deferred)
            {
                // Отлёт камеры запустит кольцо сам (Release), зона до тех пор серая.
                held.RemoveAll(r => r.Index == index);
                held.Add(ring);
                RingHeld?.Invoke(index);
                return;
            }

            rings.Add(ring);
        }

        private void Update()
        {
            if (reveal == null)
                return;
            reveal.Check();
            // Кадры с фиксированным шагом (Time.captureDeltaTime: прогоны без фокуса окна, PlayModeStepper) — по шагу,
            // иначе реальное время, без замедления хитстопа.
            var dt = Time.captureDeltaTime > 0f ? Time.captureDeltaTime : Time.unscaledDeltaTime;
            for (int i = rings.Count - 1; i >= 0; i--)
            {
                var r = rings[i];
                r.Elapsed += dt * r.Rate;
                if (r.Elapsed < 0f)
                    continue;
                var t = Mathf.Clamp01(r.Elapsed / r.Duration);
                // Лёгкое замедление к краю: старт резкий, к границам зоны кольцо доползает.
                var eased = 1f - (1f - t) * (1f - t) * 0.35f - (1f - t) * 0.65f;
                state[r.Index].z = Mathf.Max(0.001f, eased * r.Radius);
                if (t >= 1f)
                {
                    state[r.Index].z = Open;
                    rings.RemoveAt(i);
                }
            }

            Push();
        }

        private void Push()
        {
            FillShaderZones();
            Shader.SetGlobalVectorArray(ZonesId, shaderZones);
            Shader.SetGlobalVector(EdgeId, new Vector4(config.EdgeWidth, config.EdgeIntensity, config.EdgeNoise, 0f));
            var color = ColorUtility.TryParseHtmlString(config.EdgeColor, out var c) ? c : Color.white;
            Shader.SetGlobalVector(EdgeColorId, new Vector4(color.r, color.g, color.b, 1f));
            Shader.SetGlobalVector(PunchId, new Vector4(config.PunchDuration, config.PunchOvershoot, 0f, 0f));
            PushBorder(config.Border);
        }

        /// <summary>
        /// Слоты шейдера из состояния зон. На карте до 63 зон слот = номер зоны; в мире — зоны окна вокруг точки взгляда
        /// камеры (<see cref="Focus"/>), свободный слот — закрыт (его столбцы далеко за кадром).
        /// </summary>
        private void FillShaderZones()
        {
            if (slots == null || slots.Identity)
            {
                System.Array.Copy(state, shaderZones, MaxZones);
                return;
            }

            var focus = Focus();
            slots.Window(focus.x, focus.y, window);
            shaderZones[0] = state[0];
            for (int s = 1; s < MaxZones; s++)
                shaderZones[s] = window[s] > 0 ? state[window[s]] : new Vector4(0f, 0f, Closed, config.Speed);
        }

        /// <summary>Точка взгляда камеры по горизонтали (x, z): кадр сцены (отлёт на раскрытие) или игрок.</summary>
        private Vector2 Focus()
        {
            if (rig == null)
                rig = FindFirstObjectByType<CameraRig>();
            Vector3 p;
            if (rig != null)
                p = rig.ShotActive ? rig.ShotLook : rig.FollowPoint;
            else if (Camera.main != null)
                p = Camera.main.transform.position;
            else
                p = Vector3.zero;
            return new Vector2(p.x, p.z);
        }

        /// <summary>Граница раскрытой зоны с закрытой (Reveal.json border) — глобальные шейдеров Terrain, Foliage, Grass.</summary>
        private static void PushBorder(RevealBorderConfig border)
        {
            border ??= new RevealBorderConfig();
            Shader.SetGlobalVector(BorderId, new Vector4(border.Width, border.Inset, border.Grain, border.GrainScale));
            Shader.SetGlobalVector(BorderPlantId, new Vector4(border.PlantWidth, border.PlantNoise, border.PlantMinHeight, 0f));
        }

        /// <summary>Свет закрытых зон (Reveal.json light); null или выключен — свет везде как есть.</summary>
        private static void PushLight(RevealLightConfig light)
        {
            var on = light != null && light.Enabled;
            light ??= new RevealLightConfig();
            var cold = SurfaceColor.ParseOrWhite(light.Cold);
            var warm = SurfaceColor.ParseOrWhite(light.Warm);
            Shader.SetGlobalVector(LightColdId, new Vector4(cold.R, cold.G, cold.B, light.Flatten));
            Shader.SetGlobalVector(LightWarmId, new Vector4(warm.R, warm.G, warm.B, light.Contrast));
            Shader.SetGlobalVector(LightLevelId, new Vector4(light.Mid, light.ShadowLift, on ? 1f : 0f, 0f));
            Shader.SetGlobalVector(LightSatId, new Vector4(light.ClosedSaturation, light.OpenSaturation, light.ClosedNeutral, 0f));
            // серость объектов закрытых зон: множитель (SurfaceColor уже в линейном пространстве)
            var tint = SurfaceColor.ParseOrWhite(light.ClosedObjectTint);
            Shader.SetGlobalVector(ObjectTintId, new Vector4(tint.R, tint.G, tint.B, 1f));
        }

        /// <summary>
        /// Карта зон по столбцам (R — номер / 255) для объектов без зоны в вершинах (серый реквизит, двери, сундуки на
        /// ColorsAction/Lit с _REVEAL_LIGHT). null — карты нет, всё считается раскрытым.
        /// </summary>
        private static Texture2D PushZoneMap(Dictionary<Column, int> zones, Texture2D reuse)
        {
            if (zones == null || zones.Count == 0)
            {
                Shader.SetGlobalVector(ZoneMapInfoId, Vector4.zero);
                return reuse;
            }

            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (var c in zones.Keys)
            {
                minX = Mathf.Min(minX, c.X);
                minZ = Mathf.Min(minZ, c.Z);
                maxX = Mathf.Max(maxX, c.X);
                maxZ = Mathf.Max(maxZ, c.Z);
            }

            // запас в клетку вокруг: вне карты — зона 0 (вне зон)
            minX--;
            minZ--;
            var w = maxX - minX + 2;
            var h = maxZ - minZ + 2;
            var tex = reuse != null && reuse.width == w && reuse.height == h
                ? reuse
                : new Texture2D(w, h, TextureFormat.R8, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var pixels = new byte[w * h];
            foreach (var kv in zones)
                pixels[(kv.Key.Z - minZ) * w + (kv.Key.X - minX)] = (byte)Mathf.Clamp(kv.Value, 0, 255);
            tex.SetPixelData(pixels, 0);
            tex.Apply(false);
            Shader.SetGlobalTexture(ZoneMapId, tex);
            Shader.SetGlobalVector(ZoneMapInfoId, new Vector4(minX, minZ, w, h));
            return tex;
        }

        /// <summary>Пятна вокруг костров (Reveal.json bonfire, <see cref="RevealSpots"/>) — раскрыты всегда.</summary>
        private static void PushSpots(List<RevealSpot> spots, RevealSpotConfig spot)
        {
            var data = new Vector4[RevealSpots.Max];
            var count = spots == null ? 0 : Mathf.Min(spots.Count, RevealSpots.Max);
            for (int i = 0; i < count; i++)
                data[i] = new Vector4(spots[i].X, spots[i].Y, spots[i].Z, spots[i].Radius);
            Shader.SetGlobalVectorArray(SpotsId, data);
            spot ??= new RevealSpotConfig();
            Shader.SetGlobalVector(SpotInfoId, new Vector4(count, spot.Noise, spot.NoiseScale, spot.HeightTolerance));
            Shader.SetGlobalVector(SpotPlantId, new Vector4(spot.PlantWidth, 0f, 0f, 0f));
        }

        /// <summary>
        /// Без зон (старые карты) и вне карты с раскрытием: всё раскрыто — шейдеры раскраски не должны видеть пустой
        /// массив (нули = закрыто).
        /// </summary>
        public static void PushAllOpen()
        {
            var open = new Vector4[MaxZones];
            for (int i = 0; i < MaxZones; i++)
                open[i] = new Vector4(0f, 0f, Open, 1f);
            Shader.SetGlobalVectorArray(ZonesId, open);
            Shader.SetGlobalVector(PunchId, new Vector4(0.45f, 2.4f, 0f, 0f));
            PushBorder(null);
            PushSpots(null, null);
            PushLight(null);
            Shader.SetGlobalVector(ZoneMapInfoId, Vector4.zero);
        }
    }
}
