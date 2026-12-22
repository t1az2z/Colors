// Густая трава (GrassField, ColorsAction/Grass): пучки рисуются через Graphics.RenderMeshIndirect, данные пучка —
// в _GrassInstances[SV_InstanceID] (точка корня, поворот, высота, ширина, зона раскрытия (< 0 — всегда видна), случайное число,
// граница с другой зоной — у неё трава реже и ниже, пока та закрыта).
// Меш пучка (GrassField.BuildClumpMesh): позиция — в долях (xz — смещение травинки от центра пучка при ширине 1,
// y — доля высоты 0..1), uv0: x — сторона травинки 0..1, y — доля высоты; uv1.xy — наклон травинки наружу (доля высоты),
// uv1.z — номер травинки (для дрожания), uv1.w — высота травинки относительно пучка.
// Изгиб травинки — одним вектором B (доля высоты): наклон + ветер + расступание; кончик уходит на B·высота,
// вершина на доле t — на B·t², по вертикали травинка укорачивается, чтобы длина почти не менялась.
#ifndef COLORSACTION_GRASS_INPUT_INCLUDED
#define COLORSACTION_GRASS_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

#define GRASS_MAX_PUSHERS 32

CBUFFER_START(UnityPerMaterial)
half4 _GrassRoot;     // rgb — цвет у корня
half4 _GrassTip;      // rgb — цвет кончика
half4 _GrassDry;      // rgb — сухой кончик, a — доля сухих пучков
float4 _GrassWind;    // x — смещение порывом (доля высоты на 1 м), y — скорость волн, м/с, z — длина волны, м, w — дрожание, м
float4 _GrassWindDir; // xy — направление ветра (xz), z — разброс высоты травинки (доля)
float4 _GrassPush;    // x — сила, y — высота отсечки, м, z — число толкателей, w — разброс цвета
half _Smoothness;
CBUFFER_END

// Трава по локациям (Grass.json regions, ставит FoliagePalette.ApplyRegions): локация n — [3(n − 1)] корень (a = 1 — задана),
// + 1 кончик, + 2 сухой кончик (a — доля).
#include "Assets/Game/Art/Shaders/RegionMap.hlsl"
float4 _GrassRegions[45];

float4 _GrassPushers[GRASS_MAX_PUSHERS]; // xyz — точка (низ), w — радиус
float4 _GrassPusherForce[GRASS_MAX_PUSHERS]; // x — сила 0..1 (след слабее)

#include "Assets/Game/Art/Shaders/Reveal.hlsl"
#include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
#include "Assets/Game/Art/Shaders/FloorCut.hlsl"

// Цвета травы под точкой корня: свои у локации, иначе — материала.
void GrassColors(float3 root, out half3 low, out half3 tip, out half4 dry)
{
    low = _GrassRoot.rgb;
    tip = _GrassTip.rgb;
    dry = _GrassDry;
    int slot = (int)RegionSlot(root);
    if (slot > 0 && slot <= 15 && _GrassRegions[(slot - 1) * 3].a > 0.5)
    {
        int i = (slot - 1) * 3;
        low = (half3)_GrassRegions[i].rgb;
        tip = (half3)_GrassRegions[i + 1].rgb;
        dry = (half4)_GrassRegions[i + 2];
    }
}

struct GrassInstance
{
    float3 position;
    float yaw;   // радианы
    float height;
    float width;
    float zone;
    float seed;
    float2 border; // граница с другой зоной (RevealBorders): x — её номер + 1 (0 — нет), y — расстояние, м
};

StructuredBuffer<GrassInstance> _GrassInstances;

struct GrassAttributes
{
    float3 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
    float4 blade      : TEXCOORD1;
    uint instanceID   : SV_InstanceID;
};

// Куда наклонить кончик ветром: бегущие по полю волны + порыв, доля высоты.
float2 GrassWindBend(float3 root, float height)
{
    float2 dir = _GrassWindDir.xy;
    float wave = max(_GrassWind.z, 0.1);
    float phase = dot(root.xz, dir) / wave * 6.2831853 - _Time.y * _GrassWind.y / wave * 6.2831853;
    float w = sin(phase) * 0.5 + 0.5;
    float gust = sin(_Time.y * 0.71 + root.x * 0.05) * 0.5 + 0.5;
    float k = (0.25 + 0.75 * w) * (0.6 + 0.4 * gust);
    // смещение порывом задано в метрах — у высокой травы доля меньше, но кончик уходит дальше
    return dir * (_GrassWind.x * k / max(height, 0.05) * saturate(height / 0.3));
}

// Расступание: от каждого толкателя в радиусе — от него, сильнее у центра; доля высоты, не больше 1.
float2 GrassPushBend(float3 root, float yaw)
{
    float2 sum = float2(0.0, 0.0);
    int count = (int)_GrassPush.z;
    for (int i = 0; i < GRASS_MAX_PUSHERS; i++)
    {
        if (i >= count)
            break;
        float4 p = _GrassPushers[i];
        float2 v = root.xz - p.xz;
        float d = length(v);
        float f = saturate(1.0 - d / max(p.w, 0.01));
        if (f <= 0.0)
            continue;
        float dy = abs(root.y - p.y);
        float gate = 1.0 - saturate((dy - 0.15) / max(_GrassPush.y, 0.01));
        float2 dir = d > 1e-3 ? v / d : float2(cos(yaw), sin(yaw));
        sum += dir * (f * f * (3.0 - 2.0 * f)) * gate * _GrassPusherForce[i].x;
    }
    float len = length(sum);
    return len > 1.0 ? sum / len : sum;
}

// Вершина пучка в плоском мире. out t — доля высоты, glow — кромка раскрытия, tint — разброс цвета 0..1, dry — сухой.
float3 GrassVertex(GrassAttributes input, out float3 normalWS, out float t, out float glow, out float seed)
{
    GrassInstance g = _GrassInstances[input.instanceID];
    seed = g.seed;

    // зона < 0 — трава вне раскрытия мира (островок под точкой подсказки, GrassPatch): видна всегда
    float grow = 1.0;
    glow = 0.0;
    if (g.zone >= 0.0)
    {
        float4 zone = RevealZone(g.zone);
        float inside = RevealInside(zone, g.position.xz);
        glow = RevealGlow(zone, inside);
        grow = RevealPunch(inside / max(zone.w, 0.01));
        // у границы с ещё закрытой зоной — реже и ниже
        grow *= RevealBorderScale(RevealBorderFade(g.border, g.position.xz), frac(g.seed * 91.7 + 0.37));
        // пятно у костра: трава есть всегда, к кромке реже и ниже
        float spot = RevealSpotFade(g.position.xz, g.position.y);
        grow = max(grow, RevealBorderScale(spot, frac(g.seed * 91.7 + 0.37)));
        glow *= 1.0 - spot;
    }
    // срез перекрытий: у края выреза трава ниже, чтобы не нависала над ним (FloorCut.hlsl)
    grow *= FloorCutGrassScale(g.position);

    // своя высота у каждой травинки каждого пучка: случайное число от пучка и номера травинки
    float bladeRnd = frac(sin(g.seed * 173.31 + input.blade.z * 37.719) * 43758.5453) * 2.0 - 1.0;
    float height = g.height * input.blade.w * (1.0 + bladeRnd * _GrassWindDir.z) * grow;
    float width = g.width * grow;
    t = input.uv.y;

    float s, c;
    sincos(g.yaw, s, c);
    float2 off = input.positionOS.xz * width;
    off = float2(off.x * c - off.y * s, off.x * s + off.y * c);
    float2 lean = input.blade.xy;
    lean = float2(lean.x * c - lean.y * s, lean.x * s + lean.y * c);

    float2 bend = lean + GrassWindBend(g.position, g.height) * 1.0 + GrassPushBend(g.position, g.yaw) * _GrassPush.x;
    // дрожание отдельной травинки
    float flutter = sin(_Time.y * 6.3 + g.seed * 40.0 + input.blade.z * 2.1) * _GrassWind.w / max(g.height, 0.05);
    bend += float2(flutter, -flutter * 0.6);
    float b = min(length(bend), 1.2);
    float2 bendDir = b > 1e-4 ? bend / length(bend) : float2(0.0, 0.0);
    // кончик — не дальше длины травинки: по вертикали укорачиваем
    float horiz = b / sqrt(1.0 + b * b);
    float vert = 1.0 / sqrt(1.0 + b * b);

    float3 p;
    p.xz = g.position.xz + off + bendDir * (horiz * height * t * t);
    p.y = g.position.y + height * t * lerp(1.0, vert, t);

    float3 n = input.normalOS;
    n = float3(n.x * c - n.z * s, n.y, n.x * s + n.z * c);
    normalWS = n;
    return p;
}

#endif
