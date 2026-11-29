// Раскрытие мира (WorldReveal / WorldRevealView): у каждой зоны — кольцо от объекта-триггера.
// _RevealZones[i] (i — номер зоны из вершины, 0 — вне зон): xy — центр кольца (мир, xz), z — радиус сейчас, м
// (< 0 — зона закрыта, огромный — раскрыта целиком), w — скорость кольца, м/с (для панча россыпи).
// Общие для ColorsAction/Terrain и ColorsAction/Scatter — кромка и момент появления совпадают.
#ifndef COLORSACTION_REVEAL_INCLUDED
#define COLORSACTION_REVEAL_INCLUDED

#define REVEAL_MAX_ZONES 64

float4 _RevealZones[REVEAL_MAX_ZONES];
float4 _RevealEdge;      // x — ширина кромки (м), y — яркость, z — неровность кольца (м), w — не используется
float4 _RevealEdgeColor; // rgb — цвет кромки
float4 _RevealPunch;     // x — длительность панча (с), y — сила перелёта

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
