// Визуальные пресеты F1 и F3 (Rendering/VisualPresets.cs, Configs/VisualPresets.json) — общие функции шейдеров мира.
//   _VISUAL_NORMALS  (F1) — карты нормалей: земля — массив _SurfaceNormalArray, реквизит и персонажи — рельеф из
//                           яркости своей текстуры (VisualBump) или бетонного кадра по UV;
//   _VISUAL_PIXELTEX (F3) — пиксель-арт текстуры в 3D: точка мира и UV прижимаются к сетке «пикселей», цвет один на
//                           пиксель; земля берёт кадры из _SurfacePixelArray.
// Пресет 2 (пикселизация кадра) — PixelArt.shader, здесь его нет. Без ключевых слов файл ничего не меняет.
// Текстуры — Tools/Art/make_visual_presets.py.
#ifndef COLORSACTION_VISUAL_PRESET_INCLUDED
#define COLORSACTION_VISUAL_PRESET_INCLUDED

#define VISUAL_SLOPE_RANGE 2.0

float4 _VisualNormal; // x — сила рельефа земли, y — рельеф предметов (м), z — сила блеска, w — затенение впадин
float4 _VisualPixel;  // x — пикселей на метр, y — ступеней света (0 — плавный), z — пестрота гладких предметов, w — светлая кромка

#if defined(_VISUAL_NORMALS)

TEXTURE2D_ARRAY(_SurfaceNormalArray);
SAMPLER(sampler_SurfaceNormalArray);
float _SurfaceNormalGrey; // номер кадра бетона серого мира

// Кадр карты: xy — наклон по осям u и v, z — затенение впадин, w — блеск.
float4 VisualDecode(float4 t)
{
    return float4((t.xy * 2.0 - 1.0) * VISUAL_SLOPE_RANGE, t.zw);
}

float4 VisualSlope(float slice, float2 uv, float2 dx, float2 dy)
{
    return VisualDecode(SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceNormalArray, sampler_SurfaceNormalArray, uv, slice, dx, dy));
}

// Рельеф по экранным производным (Mikkelsen, без касательных меша): dh — прирост высоты (м) на соседний пиксель.
half3 VisualBump(half3 n, float3 positionWS, float2 dh)
{
    float3 px = ddx(positionWS), py = ddy(positionWS);
    float3 r1 = cross(py, n), r2 = cross(n, px);
    float det = dot(px, r1);
    float3 grad = sign(det) * (dh.x * r1 + dh.y * r2);
    return normalize(abs(det) * n - grad + n * 1e-9);
}

half VisualLuma(half3 c)
{
    return dot(c, half3(0.3, 0.59, 0.11));
}

#endif

#if defined(_VISUAL_PIXELTEX)

TEXTURE2D_ARRAY(_SurfacePixelArray);
SAMPLER(sampler_SurfacePixelArray);

float VisualHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

// Сторона пикселя текстуры в метрах: вдали, где он мельче ~1.3 пикселя экрана, — вдвое, вчетверо крупнее (без ряби).
float VisualTexel(float3 p)
{
    float screen = sqrt(length(cross(ddx(p), ddy(p))));
    float base = 1.0 / max(_VisualPixel.x, 1.0);
    return base * exp2(max(ceil(log2(max(screen * 1.3 / base, 1e-4))), 0.0));
}

// Точка грани, прижатая к центру пикселя; вдоль нормали не двигается.
float3 VisualSnap(float3 p, float3 n, float texel)
{
    float3 an = abs(n);
    float3 along = an.y > 0.5 ? float3(1, 0, 1) : (an.x > an.z ? float3(0, 1, 1) : float3(1, 1, 0));
    return lerp(p, (floor(p / texel) + 0.5) * texel, along);
}

// Сколько UV приходится на метр поверхности (одно на треугольник).
float VisualUVPerMetre(float2 uv, float3 p)
{
    float2 ux = ddx(uv), uy = ddy(uv);
    return sqrt(abs(ux.x * uy.y - ux.y * uy.x) / max(length(cross(ddx(p), ddy(p))), 1e-10));
}

// Текстура предмета пикселями размера texel: подходящий мип без сглаживания.
half4 VisualPixelSample(TEXTURE2D_PARAM(tex, smp), float2 uv, float2 size, float3 p, float texel)
{
    float lod = log2(max(max(size.x, size.y) * VisualUVPerMetre(uv, p) * texel, 1e-4));
    lod = clamp(floor(lod + 0.5), 0.0, max(log2(max(size.x, size.y)) - 2.0, 0.0));
    return SAMPLE_TEXTURE2D_LOD(tex, smp, uv, lod);
}

// Свет ступенями: цвет поверхности остаётся, яркость освещения — по _VisualPixel.y ступеней на удвоение.
half3 VisualSteps(half3 lit, half3 albedo)
{
    if (_VisualPixel.y < 0.5)
        return lit;
    float a = dot(albedo, half3(0.3, 0.59, 0.11)) + 1e-3;
    float l = max(dot(lit, half3(0.3, 0.59, 0.11)) / a, 1e-3);
    float x = log2(l) * _VisualPixel.y;
    // переход между ступенями не мгновенный: шум затенения на границе рисовал штрихи
    float q = exp2((floor(x) + smoothstep(0.25, 0.75, frac(x))) / _VisualPixel.y);
    return lit * (q / l);
}

#endif

#endif
