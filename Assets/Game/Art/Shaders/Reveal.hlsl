// Раскрытие мира (WorldReveal / WorldRevealView): у каждой зоны — кольцо от объекта-триггера.
// _RevealZones[i] (i — номер зоны из вершины, 0 — вне зон): xy — центр кольца (мир, xz), z — радиус сейчас, м
// (< 0 — зона закрыта, огромный — раскрыта целиком), w — скорость кольца, м/с (для панча россыпи).
// Общие для ColorsAction/Terrain, /Foliage и /Grass — кромка и момент появления совпадают.
// Граница раскрытой зоны с закрытой у мира — TerrainReveal (TerrainForwardPass.hlsl, по карте этажа), у растений —
// RevealBorderFade/RevealBorderScale (расстояние до границы считает логика, RevealBorders).
#ifndef COLORSACTION_REVEAL_INCLUDED
#define COLORSACTION_REVEAL_INCLUDED

#define REVEAL_MAX_ZONES 64

float4 _RevealZones[REVEAL_MAX_ZONES];
float4 _RevealEdge;      // x — ширина кромки (м), y — яркость, z — неровность кольца (м), w — не используется
float4 _RevealEdgeColor; // rgb — цвет кромки
float4 _RevealPunch;     // x — длительность панча (с), y — сила перелёта
// Постоянная граница раскрытой зоны с закрытой (Reveal.json "border"):
float4 _RevealBorder;      // x — радиус смешивания соседних столбцов (м), y — порог краски, z — рваность, w — частота шума (1/м)
float4 _RevealBorderPlant; // x — растения полные дальше этого расстояния от границы (м), y — неровность (м), z — высота у границы
// Всегда раскрытые пятна вокруг костров (Reveal.json "bonfire", логика RevealSpots): xyz — центр (y — верх пола), w — радиус, м.
#define REVEAL_MAX_SPOTS 16
float4 _RevealSpots[REVEAL_MAX_SPOTS];
float4 _RevealSpotInfo; // x — число пятен, y — рваность кромки (м), z — частота шума (1/м), w — допуск по высоте (м)
float4 _RevealSpotPlant; // x — растения в пятне полные дальше этого расстояния от его кромки (м)
// Свет закрытых зон (Reveal.json "light"): источник один, меняется только «обработка» освещённого цвета по доле раскрытия.
float4 _RevealLightCold; // rgb — тон закрытых зон (множитель), w — выравнивание света и тени (0..1)
float4 _RevealLightWarm; // rgb — тон раскрытых зон, w — сила света раскрытых тем, где выше середины (контраст), 0 — как есть
float4 _RevealLightSat;   // x — насыщенность закрытых зон (множитель), y — раскрытых, z — нейтральный свет закрытых (0..1)
float4 _RevealObjectTint;  // rgb — множитель цвета объектов окружения в закрытых зонах (реквизит, двери, мост; не земля)
float4 _RevealLightLevel; // x — средний уровень освещения (освещённый/альбедо), к нему тянет выравнивание; y — бледность теней; z — 1 — включено
// Карта зон по столбцам (для объектов без зоны в вершинах: серый реквизит, двери, сундуки на ColorsAction/Lit):
TEXTURE2D(_RevealZoneMap); // R — номер зоны / 255
float4 _RevealZoneMapInfo; // xy — столбец левого нижнего пикселя, zw — размер (0 — карты нет: всё раскрыто)

float4 RevealZone(float zone)
{
    return _RevealZones[clamp((int)round(zone), 0, REVEAL_MAX_ZONES - 1)];
}

// Неровность кольца: дешёвые синусы по миру, одни и те же для мира и россыпи.
float RevealNoise(float2 p)
{
    return sin(p.x * 1.3 + sin(p.y * 0.7) * 2.0) * 0.6 + sin(p.y * 2.9 - p.x * 1.7) * 0.4;
}

// Насколько точка внутри кольца, м (> 0 — раскрыта).
float RevealInside(float4 zone, float2 p)
{
    float d = distance(p, zone.xy) + RevealNoise(p) * _RevealEdge.z;
    return zone.z - d;
}

// Насколько точка внутри ближайшего пятна костра, м (> 0 — раскрыта; пятен нет — очень мало). h — высота верха
// столбца: пятно только на верхах высоты костра, стены и обрывы рядом не красит. Кромка рваная: крупные языки
// и мелкие пятна, как у границы зон.
float RevealSpotInside(float2 p, float h)
{
    float best = -1e5;
    int count = (int)_RevealSpotInfo.x;
    float2 g = p * _RevealSpotInfo.z;
    float n = RevealNoise(g) * 0.65 + RevealNoise(g * 2.3 + 17.1) * 0.35;
    for (int i = 0; i < REVEAL_MAX_SPOTS; i++)
    {
        if (i >= count)
            break;
        float4 s = _RevealSpots[i];
        float inside = s.w - distance(p, s.xz) + n * _RevealSpotInfo.y;
        best = abs(h - s.y) <= _RevealSpotInfo.w ? max(best, inside) : best;
    }

    return best;
}

// Сколько раскрыто: 0 — серое, 1 — раскрашено; край чуть сглажен.
float RevealAmount(float inside)
{
    return saturate(inside / 0.06 + 0.5);
}

// Белая кромка у границы кольца (только пока кольцо идёт).
float RevealGlow(float4 zone, float inside)
{
    if (zone.z <= 0.0 || zone.z > 9999.0)
        return 0.0;
    float g = saturate(1.0 - abs(inside) / max(_RevealEdge.x, 1e-3));
    // Внутри кольца кромка мягко гаснет, снаружи обрывается резче — «фронт» читается.
    g *= inside > 0.0 ? 1.0 : g;
    return g * g;
}

// Растения у границы с ещё закрытой зоной (трава, россыпь): 0..1 — насколько полные. border — из логики
// (RevealBorders): x — номер той зоны + 1 (0 — границы нет), y — расстояние до неё, м. Когда та зона раскрыта
// (кольцо дошло до точки) — 1: граница исчезает.
float RevealBorderFade(float2 border, float2 p)
{
    if (border.x < 0.5)
        return 1.0;
    float other = RevealAmount(RevealInside(RevealZone(border.x - 1.0), p));
    float d = border.y + RevealNoise(p * 1.9 + 3.7) * _RevealBorderPlant.y;
    float f = saturate(d / max(_RevealBorderPlant.x, 0.01));
    return max(f, other);
}

// Масштаб растения у границы: редеют (часть исчезает целиком по случайному числу 0..1) и ниже к границе.
float RevealBorderScale(float fade, float rnd)
{
    float keep = fade * fade * (3.0 - 2.0 * fade);
    return rnd < keep ? lerp(saturate(_RevealBorderPlant.z), 1.0, fade) : 0.0;
}

// Пятно костра для объекта (реквизит, двери): верх пола под пятном не ниже объекта на допуск, выше — до 3 м.
float RevealSpotInsideObject(float2 p, float y)
{
    float best = -1e5;
    int count = (int)_RevealSpotInfo.x;
    for (int i = 0; i < REVEAL_MAX_SPOTS; i++)
    {
        if (i >= count)
            break;
        float4 s = _RevealSpots[i];
        float inside = s.w - distance(p, s.xz);
        best = (y >= s.y - _RevealSpotInfo.w && y <= s.y + 3.0) ? max(best, inside) : best;
    }

    return best;
}

// Номер зоны столбца точки по карте зон (0 — вне зон или карты нет).
float RevealZoneAtColumn(float2 xz)
{
    float2 q = floor(xz) - _RevealZoneMapInfo.xy;
    float zone = 0.0;
    if (_RevealZoneMapInfo.z > 0.0 && all(q >= 0.0) && all(q < _RevealZoneMapInfo.zw))
        zone = round(LOAD_TEXTURE2D(_RevealZoneMap, int2(q)).r * 255.0);
    return zone;
}

// Раскрытие точки объекта по карте зон столбцов и пятнам костров (1 — карты нет).
float RevealAtPoint(float3 p)
{
    if (_RevealZoneMapInfo.z <= 0.0)
        return 1.0;
    float amount = RevealAmount(RevealInside(RevealZone(RevealZoneAtColumn(p.xz)), p.xz));
    return max(amount, RevealAmount(RevealSpotInsideObject(p.xz, p.y)));
}

// То же с кромкой кольца (glow 0..1, пока кольцо идёт через точку) для объектов, которые раскрашиваются (_REVEAL_PAINT).
// objectZone > 0 — весь объект в этой зоне (мост: одна зона на все детали), иначе зона столбца по карте.
float RevealAtPointGlow(float3 p, float objectZone, out float glow)
{
    glow = 0.0;
    if (_RevealZoneMapInfo.z <= 0.0)
        return 1.0;
    float index = objectZone > 0.5 ? round(objectZone) : RevealZoneAtColumn(p.xz);
    float4 zone = RevealZone(index);
    float inside = RevealInside(zone, p.xz);
    float spot = RevealAmount(RevealSpotInsideObject(p.xz, p.y));
    glow = RevealGlow(zone, inside) * (1.0 - spot);
    return max(RevealAmount(inside), spot);
}

// Свет по доле раскрытия: в закрытом — холоднее и ровнее (свет и тень тянутся к среднему уровню, тени бледнее),
// в раскрытом — тёплый тон и обычный контраст. color — освещённый цвет, albedo — цвет поверхности до света.
half3 RevealLightGrade(half3 color, half3 albedo, float revealed)
{
    if (_RevealLightLevel.z < 0.5)
        return color;
    float closed = 1.0 - saturate(revealed);
    float la = max(dot(albedo, half3(0.2126, 0.7152, 0.0722)), 0.02);
    float lc = dot(color, half3(0.2126, 0.7152, 0.0722));
    float k = lc / la;
    // закрытое: свет задаёт только яркость, оттенок — от поверхности: утро, закат и ночь не перекрашивают серый мир
    // и объекты в нём (у плоского цвета объекта оттенок света заметнее, чем у текстуры земли)
    color = lerp(color, albedo * k, _RevealLightSat.z * closed);
    float mid = _RevealLightLevel.x;
    float kf = lerp(k, mid, _RevealLightCold.w * closed);
    kf = kf < mid ? lerp(kf, mid, _RevealLightLevel.y * closed) : kf;
    // раскрытое: свет выше середины чуть сильнее (контрастнее тени), только где раскрыто
    kf = kf > mid ? kf + (kf - mid) * _RevealLightWarm.w * (1.0 - closed) : kf;
    color *= kf / max(k, 1e-3);
    color *= lerp(_RevealLightWarm.rgb, _RevealLightCold.rgb, closed);
    // насыщенность: в закрытом бледнее, в раскрытом чуть ярче (по той же доле раскрытия)
    half grey = dot(color, half3(0.2126, 0.7152, 0.0722));
    return max(lerp(grey.xxx, color, lerp(_RevealLightSat.y, _RevealLightSat.x, closed)), 0.0);
}

// Объекты окружения (не земля): в закрытом — серее, под тон закрытого мира (Reveal.json light.closedObjectTint).
half3 RevealObjectTint(half3 color, float revealed)
{
    if (_RevealLightLevel.z < 0.5)
        return color;
    return color * lerp(half3(1.0, 1.0, 1.0), (half3)_RevealObjectTint.rgb, 1.0 - saturate(revealed));
}

// Растения в пятне костра: 0..1 — насколько полные (редеют и ниже к кромке пятна, как у границы зон).
float RevealSpotFade(float2 p, float h)
{
    return saturate(RevealSpotInside(p, h) / max(_RevealSpotPlant.x, 0.01));
}

// Масштаб появляющейся россыпи: 0 до кольца, затем рост с перелётом (easeOutBack) и 1.
float RevealPunch(float secondsSincePassed)
{
    if (secondsSincePassed <= 0.0)
        return 0.0;
    float u = saturate(secondsSincePassed / max(_RevealPunch.x, 1e-3)) - 1.0;
    float c1 = _RevealPunch.y;
    float c3 = c1 + 1.0;
    return 1.0 + c3 * u * u * u + c1 * u * u;
}

#endif
