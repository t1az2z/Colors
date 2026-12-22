// Визуальные пресеты на земле (ColorsAction/Terrain): F1 — рельеф из карт нормалей, F3 — пиксельные текстуры.
// Подключает TerrainForwardPass.hlsl; функции пресетов — VisualPreset.hlsl. Без ключевых слов — пусто.
#ifndef COLORSACTION_VISUAL_TERRAIN_INCLUDED
#define COLORSACTION_VISUAL_TERRAIN_INCLUDED

#include "Assets/Game/Art/Shaders/VisualPreset.hlsl"

#if defined(_VISUAL_NORMALS)

// Откуда брать рельеф верха: запоминает SampleTop. uv: xy, z — кадр (-1 — серый мир), w — доля варианта;
// look: x — кадр варианта, y — стохастический тайлинг, zw — cos и sin поворота плиты; grad — производные uv.
struct VisualPick
{
    float4 uv, look, grad;
};

// Последняя выборка SampleTop; итог верха и бока, серый мир: xy — наклон, z — впадины, w — блеск.
static VisualPick g_visualPick;
static float4 g_visualTop;
static float4 g_visualSide;
static float4 g_visualGrey;

#define VISUAL_KEEP_PICK(name) VisualPick name = g_visualPick;

float2 LookHash2(float2 p);

float4 VisualLayerSlope(float layer, float2 uv, float2 dx, float2 dy)
{
    float4 s = VisualSlope(max(layer - 1.0, 0.0), uv, dx, dy);
    return layer < 0.5 ? g_visualGrey : s;
}

// Слой с наибольшим весом.
VisualPick VisualPicked(VisualPick a, VisualPick b, VisualPick c, VisualPick d, float4 w)
{
    float m = max(max(w.x, w.y), max(w.z, w.w));
    float4 k = w.x >= m ? float4(1, 0, 0, 0) : (w.y >= m ? float4(0, 1, 0, 0) : (w.z >= m ? float4(0, 0, 1, 0) : float4(0, 0, 0, 1)));
    VisualPick r;
    r.uv = a.uv * k.x + b.uv * k.y + c.uv * k.z + d.uv * k.w;
    r.look = a.look * k.x + b.look * k.y + c.look * k.z + d.look * k.w;
    r.grad = a.grad * k.x + b.grad * k.y + c.grad * k.z + d.grad * k.w;
    return r;
}

// Рельеф верха с теми же сдвигами стохастического тайлинга, что у цвета (SampleStochastic), и пятнами варианта.
float4 VisualTopSlope(VisualPick p)
{
    float2 uv = p.uv.xy, dx = p.grad.xy, dy = p.grad.zw;
    float slice = max(p.uv.z, 0.0);
    float3 w = float3(1, 0, 0);
    float2 o1 = 0, o2 = 0, o3 = 0;
#ifdef _TERRAIN_STOCHASTIC
    float2 skew = mul(float2x2(1.0, 0.0, -0.57735027, 1.15470054), uv * 3.4641016);
    float2 base = floor(skew);
    float3 t = float3(frac(skew), 0.0);
    t.z = 1.0 - t.x - t.y;
    float k = step(0.0, t.z);
    float k2 = 2.0 * k - 1.0;
    float3 v = float3(-t.z * k2, k - t.y * k2, k - t.x * k2);
    v = v * v * v;
    bool on = p.look.y > 0.5;
    w = on ? v / (v.x + v.y + v.z) : w;
    o1 = on ? LookHash2(base + float2(1.0 - k, 1.0 - k)) : 0.0;
    o2 = on ? LookHash2(base + float2(1.0 - k, k)) : 0.0;
    o3 = on ? LookHash2(base + float2(k, 1.0 - k)) : 0.0;
#endif
    float4 s = VisualSlope(slice, uv + o1, dx, dy) * w.x
             + VisualSlope(slice, uv + o2, dx, dy) * w.y
             + VisualSlope(slice, uv + o3, dx, dy) * w.z;
    s = lerp(s, VisualSlope(max(p.look.x, 0.0), uv, dx, dy), p.uv.w);
    s.xy = mul(s.xy, float2x2(p.look.z, -p.look.w, p.look.w, p.look.z)); // плита повёрнута — рельеф тоже
    return p.uv.z < -0.5 ? g_visualGrey : s;
}

// Координаты грани в метрах: верх — xz, бок — вдоль стены и y.
float2 VisualFace(float3 p, float3 n)
{
    float3 an = abs(n);
    return n.y > 0.5 ? p.xz : float2(an.x >= an.z ? p.z : p.x, p.y);
}

// Серый мир: зерно бетона и скруглённые края блоков 1×1.
float4 VisualGreySlope(float3 p, float3 n)
{
    float2 q = VisualFace(p, n);
    float2 dx = ddx(q), dy = ddy(q);
    float4 s = VisualSlope(_SurfaceNormalGrey, q * 0.5, dx * 0.5, dy * 0.5);
    s = float4(s.xy * 0.45, lerp(1.0, s.z, 0.35), s.w); // мир без краски остаётся чистым
    const float width = 0.07;
    float2 f = frac(q);
    float fade = saturate(width * 2.0 / max(max(length(dx), length(dy)), 1e-5));
    s.xy += (saturate(1.0 - f / width) - saturate(1.0 - (1.0 - f) / width)) * 0.9 * fade;
    return s;
}

half3 VisualTerrainNormal(half3 n, float2 slope)
{
    float3 an = abs(n);
    float3 d = n.y > 0.5 ? float3(slope.x, 0.0, slope.y)
        : (an.x >= an.z ? float3(0.0, slope.y, slope.x) : float3(slope.x, slope.y, 0.0));
    return normalize(n - d);
}

#else
#define VISUAL_KEEP_PICK(name)
#endif

#if defined(_VISUAL_PIXELTEX)

// Дальше по TerrainForwardPass.hlsl кадры поверхностей берутся из пиксельного массива.
#define _SurfaceArray _SurfacePixelArray
#define sampler_SurfaceArray sampler_SurfacePixelArray

float VisualGrain(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(VisualHash(i), VisualHash(i + float2(1, 0)), f.x),
                lerp(VisualHash(i + float2(0, 1)), VisualHash(i + float2(1, 1)), f.x), f.y);
}

// Серый мир пикселями: шов в один пиксель с двух сторон блока, светлая кромка, крупа и пятна ступенями, подтёки на стенах.
half3 VisualPixelGrey(half3 base, float3 p, float3 n, float wallTop, float texel)
{
    float3 an = abs(n);
    bool top = n.y > 0.5;
    float2 q = top ? p.xz : float2(an.x >= an.z ? p.z : p.x, p.y);
    float3 block = floor(p - n * 0.01);
    float2 shift = top ? 0.0 : (an.x >= an.z ? 37.0 : 71.0);
    half3 c = base * (top ? _GreyFloorTint.rgb : half3(1, 1, 1));
    float tone = (VisualHash(block.xz + block.y * 7.31) - 0.5) * 0.08;
    float stain = VisualGrain((q + shift) * 1.1) * 0.6 + VisualGrain((q + shift) * 3.3) * 0.4;
    float dither = VisualHash(floor(q / texel) + shift);
    tone -= floor(saturate((stain - 0.42) * 2.6 + (dither - 0.5) * 0.35) * 3.0) / 3.0 * 0.17;
    tone += dither > 0.94 ? 0.07 : (dither < 0.05 ? -0.09 : 0.0);
    // подтёки от верха стены
    float depth = wallTop - p.y;
    float column = VisualHash(float2(floor(q.x / texel), 5.3));
    tone -= !top && depth >= 0.0 && depth < column * column * 1.6 ? 0.1 : 0.0;
    float2 f = frac(q);
    bool seam = f.x < texel || f.y < texel;
    bool rim = f.x > 1.0 - texel || f.y > 1.0 - texel;
    tone += seam ? -0.26 : (rim ? 0.09 : 0.0);
    return c * (1.0 + tone);
}

#endif

#endif
