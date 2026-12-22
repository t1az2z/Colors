// Forward-проход ColorsAction/Terrain: раскраска воксельного мира поверхностями (трава, земля, камень, песок).
//
// Данные меша (VoxelMesher):
//   uv0          — мировые метры грани (верх — xz, бок — x/z и y), для грейбокса и боков;
//   uv1 (float4) — x: слой верха своего блока (у бока — 0, если верх блока закрыт), y: слой боков,
//                  z: высота верхней кромки над этой вершиной (у бока под закрытым верхом — верх стены), w: зона раскрытия мира (0 — вне зон, см. Reveal.hlsl).
// Карта этажа _SurfaceMap: R — слой верха, G — код высоты, B — есть блок, A — зона столбца + 128 у границы зон (TerrainReveal).
//   color.r      — запечённый AO угла (1 — открыт, 0 — зажат соседями), сила — _VoxelAO / _VoxelAODirect.
// Слой 0 — грейбокс: _BaseMap × _BaseColor (серый мир или игровой цвет блока), слой k — кадр k−1 массива _SurfaceArray.
//
// Верх: пиксель смешивает 4 ближайшие клетки (свою — из вершины, соседей — из карты поверхностей этажа _SurfaceMap,
// см. SurfaceMap в логике). Сосед на другой высоте (обрыв) не смешивается (разница больше 0.35 м — больше шага сглаживания). Сетка смешивания чуть сдвинута шумом,
// а граница выбирается по высоте текстур (альфа) — получается неровная, «нарисованная» кромка. Если все 4 клетки
// одного слоя (почти везде) — одна выборка текстуры.
// Вид верха (Surfaces.json "look", SampleTop): свой размер текстуры, плитка с поворотом, стохастика, вариант пятнами,
// разброс оттенка и яркости, крупный шум.
// Бок: текстура боков поверхности; у травы сверху бока — неровная травяная кромка (_LipWidth).
// Свет — как у URP Lit (UniversalFragmentPBR), плюс свет костров (GroundGlow.hlsl), изгиб мира и атмосферный туман.
#ifndef COLORSACTION_TERRAIN_FORWARD_INCLUDED
#define COLORSACTION_TERRAIN_FORWARD_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Game/Art/Shaders/TerrainInput.hlsl"
#include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
#include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"
#include "Assets/Game/Art/Shaders/GroundGlow.hlsl"
#include "Assets/Game/Art/Shaders/FloorCut.hlsl"
// визуальные пресеты F1 (карты нормалей) и F3 (пиксель-арт текстуры) — только с их ключевыми словами
#include "Assets/Game/Art/Shaders/VisualTerrain.hlsl"

struct TerrainAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 texcoord   : TEXCOORD0;
    float4 terrain    : TEXCOORD1;
    float4 bevel      : TEXCOORD2; // xyz — сдвиг скоса ребра, w — затухание рельефа верха (TerrainBevelOS)
    float2 reliefGrad : TEXCOORD3; // градиент затухания рельефа (TerrainReliefNormalOS)
    half4 color       : COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct TerrainVaryings
{
    float4 positionCS : SV_POSITION;
    float2 uv         : TEXCOORD0;
    float3 positionWS : TEXCOORD1; // изогнутая — для света, теней и тумана
    float3 flatWS     : TEXCOORD2; // плоская — для раскраски
    half3 normalWS    : TEXCOORD3;
    float4 terrain    : TEXCOORD4;
    half3 sh          : TEXCOORD5;
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    half3 vertexLight : TEXCOORD6;
#endif
    half ao           : TEXCOORD7;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

TerrainVaryings TerrainVertex(TerrainAttributes input)
{
    TerrainVaryings o = (TerrainVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    float3 cubeOS = input.positionOS.xyz;
    float reveal;
    input.positionOS.xyz = TerrainBevelOS(cubeOS, input.terrain, input.bevel, reveal);
    o.flatWS = TransformObjectToWorld(input.positionOS.xyz);
    float3 bentOS = CurvedWorldBendOS(input.positionOS.xyz);
    VertexPositionInputs pos = GetVertexPositionInputs(bentOS);
    o.positionCS = pos.positionCS;
    o.positionWS = pos.positionWS;
    half3 n = TransformObjectToWorldNormal(TerrainReliefNormalOS(input.normalOS, cubeOS, input.bevel, input.reliefGrad, reveal));
    o.normalWS = n;
    o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    o.terrain = input.terrain;
    o.ao = input.color.r;
    // Грани плоские — свет неба по нормали вершины точен для всей грани.
    o.sh = SampleSH(n);
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    o.vertexLight = VertexLighting(pos.positionWS, n);
#endif
    return o;
}

// ---------------------------------------------------------------------------- раскраска

// Без ветвления (FXC падал на вложенных [branch] с ранними return): кадр массива читается всегда,
// грейбокс подставляется выбором.
half4 SampleLayer(float layer, float2 uv, float2 dx, float2 dy, half4 grey)
{
    half4 c = SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceArray, sampler_SurfaceArray, uv, max(layer - 1.0, 0.0), dx, dy);
    return layer < 0.5 ? grey : c;
}

// Слой соседней клетки для смешивания: из карты этажа; пустой столбец или другая высота — свой слой.
float NeighbourLayer(float2 cell, float2 ownCell, float own, float ownHeight)
{
    float2 p = cell - _SurfaceMapInfo.xy;
    float inside = all(p >= 0.0) && all(p < _SurfaceMapInfo.zw) ? 1.0 : 0.0;
    half4 m = LOAD_TEXTURE2D(_SurfaceMap, int2(clamp(p, 0.0, _SurfaceMapInfo.zw - 1.0)));
    // Высота — четверти метра по модулю 256: разница по кругу.
    float d = (m.g * 255.0 - ownHeight * 4.0) / 256.0;
    d = (frac(d + 0.5) - 0.5) * 64.0;
    bool use = inside > 0.5 && m.b > 0.5 && abs(d) <= 0.35 && any(cell != ownCell);
    return use ? round(m.r * 255.0) : own;
}

// Value-шум 0..1 без текстуры: 4 хеша на точку.
float GrainHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float GrainNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(GrainHash(i), GrainHash(i + float2(1, 0)), f.x),
                lerp(GrainHash(i + float2(0, 1)), GrainHash(i + float2(1, 1)), f.x), f.y);
}

// Рваность кромки (трава на камне не ровной линией): сдвиг точки примерно на ±_EdgeGrain м, две октавы шума.
float2 EdgeGrain(float2 p)
{
    float2 q = p * _EdgeGrainScale;
    // две октавы: крупные языки и мелкая бахрома
    float2 n = float2(GrainNoise(q), GrainNoise(q + 31.7)) - 0.5;
    n += (float2(GrainNoise(q * 2.7 + 11.3), GrainNoise(q * 2.7 + 47.9)) - 0.5) * 0.5;
    return n * (1.6 * _EdgeGrain);
}

#include "Assets/Game/Art/Shaders/Greybox.hlsl"

// Неровность сетки смешивания (дешёвые синусы вместо текстуры шума).
float2 BlendWarp(float2 p)
{
    float2 a = float2(sin(p.y * 1.7 + sin(p.x * 0.9) * 1.3), cos(p.x * 1.9 + sin(p.y * 1.1) * 1.4));
    float2 b = float2(sin(p.y * 4.3 + p.x * 0.7), cos(p.x * 3.9 - p.y * 0.6));
    return (a * 0.7 + b * 0.3) * _BlendNoise;
}

// ---------------------------------------------------------------------------- вид верха (Surfaces.json "look")

// Хеш 2→2 без синусов (одинаков на телефоне и ПК).
float2 LookHash2(float2 p)
{
    float3 p3 = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}

// Поворот цвета вокруг серой оси (сдвиг оттенка без перевода в HSV).
half3 HueShift(half3 c, half angle)
{
    const half3 k = half3(0.57735, 0.57735, 0.57735);
    half ca = cos(angle);
    return c * ca + cross(k, c) * sin(angle) + k * dot(k, c) * (1.0 - ca);
}

// Оттенок и насыщенность слоя (Surfaces.json tint/saturation, sideTint/...): насыщенность вокруг яркости, затем
// множитель цвета. Не заданные глобальные (нули — до SurfaceArt) — без изменений.
float4 LookTint(float4 t)
{
    return t.r + t.g + t.b > 0.0 ? t : float4(1.0, 1.0, 1.0, 1.0);
}

half3 ApplyTint(half3 c, float3 tint, float saturation)
{
    half l = dot(c, half3(0.2126, 0.7152, 0.0722));
    return max(l + (c - l) * saturation, 0.0) * tint;
}

#ifdef _TERRAIN_STOCHASTIC
// Стохастический тайлинг: три выборки со случайными сдвигами по треугольной сетке, смешивание по весам вершин,
// усиленным высотой (альфа), чтобы не было мыла. Сетка — примерно 2 шестиугольника на текстуру.
half4 SampleStochastic(float slice, float2 uv, float2 dx, float2 dy)
{
    float2 skew = mul(float2x2(1.0, 0.0, -0.57735027, 1.15470054), uv * 3.4641016);
    float2 base = floor(skew);
    float3 t = float3(frac(skew), 0.0);
    t.z = 1.0 - t.x - t.y;
    float s = step(0.0, t.z);
    float s2 = 2.0 * s - 1.0;
    float3 w = float3(-t.z * s2, s - t.y * s2, s - t.x * s2);
    float2 v1 = base + float2(1.0 - s, 1.0 - s);
    float2 v2 = base + float2(1.0 - s, s);
    float2 v3 = base + float2(s, 1.0 - s);
#if defined(_VISUAL_PIXELTEX)
    // пиксели не смешиваются: одна выборка у ближайшей вершины
    float2 v = w.x >= w.y && w.x >= w.z ? v1 : (w.y >= w.z ? v2 : v3);
    return SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceArray, sampler_SurfaceArray, uv + LookHash2(v), slice, dx, dy);
#else
    half4 c1 = SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceArray, sampler_SurfaceArray, uv + LookHash2(v1), slice, dx, dy);
    half4 c2 = SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceArray, sampler_SurfaceArray, uv + LookHash2(v2), slice, dx, dy);
    half4 c3 = SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceArray, sampler_SurfaceArray, uv + LookHash2(v3), slice, dx, dy);
    float3 b = w * w * w * (0.25 + float3(c1.a, c2.a, c3.a));
    b /= b.x + b.y + b.z;
    return c1 * b.x + c2 * b.y + c3 * b.z;
#endif
}
#endif

// Выборка верха слоя с его видом: размер текстуры, плитка (случайная плита клетки, поворот на 90°), стохастика,
// вариант пятнами, разброс оттенка и яркости, крупный шум. xz — плоские мировые метры, dx/dy — их производные.
// Без вида (слой бока, грейбокс) — как раньше: одна выборка с общим тайлингом.
half4 SampleTop(float layer, float2 xz, float2 dx, float2 dy, half4 grey)
{
    int i = (int)min(layer, SURFACE_LOOK_LAYERS - 1.0);
    float4 la = _SurfaceLookA[i];
    float4 lb = _SurfaceLookB[i];
    float size = la.x > 0.0 ? la.x : 1.0 / _SurfaceTiling;
    float flags = la.z;
    bool plate = fmod(flags, 2.0) >= 1.0;
    float2 cell = floor(xz);
    float2 h = LookHash2(cell);
    // Пятна варианта и крупный шум — плавные, по мировым метрам.
    float spots = GrainNoise(xz / max(lb.z, 0.5));
    float macro = GrainNoise(xz * 0.07) * 0.65 + GrainNoise(xz * 0.19 + 7.3) * 0.35;

    // Обычная текстура: мировые uv.
    float2 uv = xz / size;
    float2 gx = dx / size, gy = dy / size;
    // Плитка: в клетке — случайная плита текстуры (size плит на сторону), повёрнутая на k·90°.
    float n = max(round(size), 1.0);
    float k = floor(h.x * 4.0);
    float cr = k == 0.0 ? 1.0 : (k == 2.0 ? -1.0 : 0.0);
    float sr = k == 1.0 ? 1.0 : (k == 3.0 ? -1.0 : 0.0);
    float2x2 rot = float2x2(cr, -sr, sr, cr);
    float2 slab = floor(LookHash2(cell + 17.0) * n);
    float2 plateUV = (mul(rot, xz - cell - 0.5) + 0.5 + slab) / n;
    uv = plate ? plateUV : uv;
    gx = plate ? mul(rot, dx) / n : gx;
    gy = plate ? mul(rot, dy) / n : gy;
    // Вариант у плитки — целой клеткой: доля клеток варианта растёт к центру пятна.
    float variant = la.y;
    float slice = max(layer - 1.0, 0.0);
    bool plateVariant = plate && variant > 0.5 && h.y < spots;
    slice = plateVariant ? variant - 1.0 : slice;
    // доля варианта в пикселе — для его оттенка (мох)
    float variantWeight = plateVariant ? 1.0 : 0.0;

    half4 c;
#ifdef _TERRAIN_STOCHASTIC
    UNITY_BRANCH
    if (flags >= 2.0)
        c = SampleStochastic(slice, uv, gx, gy);
    else
        c = SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceArray, sampler_SurfaceArray, uv, slice, gx, gy);
#else
    c = SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceArray, sampler_SurfaceArray, uv, slice, gx, gy);
#endif

    // Вариант у обычной текстуры — пятнами с неровной кромкой по высоте; вторая выборка только у кромки и внутри пятна.
    float edge = spots - 0.5;
    UNITY_BRANCH
    if (!plate && variant > 0.5 && edge > -0.25)
    {
        half4 v = SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceArray, sampler_SurfaceArray, uv, variant - 1.0, gx, gy);
        float t = saturate((edge + (v.a - c.a) * 0.3) / 0.06 + 0.5);
#if defined(_VISUAL_PIXELTEX)
        t = step(0.5, t);
#endif
        c = lerp(c, v, t);
        variantWeight = t;
    }

#if defined(_VISUAL_NORMALS)
    // Сам рельеф берётся один раз на пиксель — у победившего слоя (VisualTopSlope в конце TopAlbedo).
    g_visualPick.uv = float4(uv, layer < 0.5 ? -1.0 : slice, plate ? 0.0 : variantWeight);
    g_visualPick.look = float4(variant - 1.0, flags >= 2.0 ? 1.0 : 0.0, plate ? float2(cr, sr) : float2(1.0, 0.0));
    g_visualPick.grad = float4(gx, gy);
#endif

    // Оттенок и яркость: у плитки — своя на клетку, у сплошной — плавным шумом (~3 м), без шахматки.
    float2 jitter = plate ? LookHash2(cell + 41.0) : float2(GrainNoise(xz * 0.33 + 3.1), GrainNoise(xz * 0.33 + 19.7));
    c.rgb = HueShift(c.rgb, (jitter.x - 0.5) * 2.0 * lb.x * 6.2831853);
    c.rgb *= (1.0 + (jitter.y - 0.5) * 2.0 * lb.y + (macro - 0.5) * 2.0 * la.w) * (lb.w > 0.0 ? lb.w : 1.0);
    // Оттенок раскрытой поверхности (камень — тёплый, вариант — мох): раскрытое не должно быть похоже на грейбокс.
    float4 lc = LookTint(_SurfaceLookC[i]);
    float3 vt = LookTint(_SurfaceLookD[i]).rgb;
    c.rgb = ApplyTint(c.rgb, lerp(lc.rgb, vt, variantWeight), lc.w);

    // Мох в швах: низкие места по высоте текстуры (альфа), пятнами крупного шума; немного своей пестроты.
    float4 ma = _SurfaceMossA[i];
    UNITY_BRANCH
    if (ma.w > 0.0)
    {
        float4 mb = _SurfaceMossB[i];
        float seam = saturate((mb.x - c.a) / mb.y);
        float patches = GrainNoise(xz / mb.z) * 0.7 + GrainNoise(xz / mb.z * 2.7 + 5.1) * 0.3;
        float grow = saturate((patches - (1.0 - ma.w)) / 0.2);
        float speck = GrainNoise(xz * 9.0 + 2.3);
        float moss = seam * grow * mb.w * saturate(0.55 + speck);
        c.rgb = lerp(c.rgb, ma.rgb * (0.8 + 0.4 * speck), moss);
    }

    return layer < 0.5 ? grey : c;
}

half4 TopAlbedo(float3 flatWS, float own, float2 dx, float2 dy, half4 grey)
{
    float2 ownCell = floor(flatWS.xz);
    float2 g = flatWS.xz - 0.5 + BlendWarp(flatWS.xz) + EdgeGrain(flatWS.xz);
    float2 c0 = floor(g);
    float2 f = g - c0;
    float l0 = NeighbourLayer(c0, ownCell, own, flatWS.y);
    float l1 = NeighbourLayer(c0 + float2(1, 0), ownCell, own, flatWS.y);
    float l2 = NeighbourLayer(c0 + float2(0, 1), ownCell, own, flatWS.y);
    float l3 = NeighbourLayer(c0 + float2(1, 1), ownCell, own, flatWS.y);

#if defined(_VISUAL_PIXELTEX)
    // пиксели слоёв не смешиваются: слой ближайшей клетки, кромка рваная от EdgeGrain
    return SampleTop(f.x < 0.5 ? (f.y < 0.5 ? l0 : l2) : (f.y < 0.5 ? l1 : l3), flatWS.xz, dx, dy, grey);
#else
    half4 result = SampleTop(l0, flatWS.xz, dx, dy, grey);
    VISUAL_KEEP_PICK(n0)
    // Почти везде все 4 клетки одного слоя — одна выборка; на границе — смешивание по высоте текстур.
    UNITY_BRANCH
    if (l0 != l1 || l0 != l2 || l0 != l3)
    {
        half4 s1 = SampleTop(l1, flatWS.xz, dx, dy, grey);
        VISUAL_KEEP_PICK(n1)
        half4 s2 = SampleTop(l2, flatWS.xz, dx, dy, grey);
        VISUAL_KEEP_PICK(n2)
        half4 s3 = SampleTop(l3, flatWS.xz, dx, dy, grey);
        VISUAL_KEEP_PICK(n3)
        float4 w = float4((1 - f.x) * (1 - f.y), f.x * (1 - f.y), (1 - f.x) * f.y, f.x * f.y);
        // Где вес почти равный, побеждает «выпуклая» текстура (альфа — высота).
        float4 h = w * (0.4 + float4(result.a, s1.a, s2.a, s3.a));
        float top = max(max(h.x, h.y), max(h.z, h.w)) - _BlendWidth;
        float4 b = max(h - top, 0.0);
        b /= max(1e-4, b.x + b.y + b.z + b.w);
#if defined(_VISUAL_NORMALS)
        n0 = VisualPicked(n0, n1, n2, n3, b);
#endif
        result = result * b.x + s1 * b.y + s2 * b.z + s3 * b.w;
    }

#if defined(_VISUAL_NORMALS)
    g_visualTop = VisualTopSlope(n0);
#endif
    return result;
#endif
}

half4 SideAlbedo(float4 terrain, float y, float2 uv, float2 along, float2 dx, float2 dy, half4 grey)
{
    float lip = round(terrain.x);
    float side = round(terrain.y);
    half4 c = SampleLayer(side, uv, dx, dy, grey);
    float4 sl = LookTint(_SurfaceSideLook[(int)min(side, SURFACE_LOOK_LAYERS - 1.0)]);
    c.rgb = side > 0.5 ? ApplyTint(c.rgb, sl.rgb, sl.w) : c.rgb;
#if defined(_VISUAL_NORMALS)
    g_visualSide = VisualLayerSlope(side, uv, dx, dy);
#endif
    float depth = terrain.z - y; // глубина под верхней кромкой
    UNITY_BRANCH
    if (lip > 0.5 && lip != side && depth < _LipWidth * 1.6)
    {
        half4 t = SampleLayer(lip, uv, dx, dy, grey);
        // кромка — цвет верха: его оттенок и яркость
        int li = (int)min(lip, SURFACE_LOOK_LAYERS - 1.0);
        float4 lc = LookTint(_SurfaceLookC[li]);
        float lb = _SurfaceLookB[li].w;
        t.rgb = ApplyTint(t.rgb * (lb > 0.0 ? lb : 1.0), lc.rgb, lc.w);
        // рваный низ кромки: шум вдоль грани (uv — мировые метры)
        float edge = _LipWidth * (0.45 + t.a) + (GrainNoise(along * _EdgeGrainScale) - 0.5) * _EdgeGrain;
        c = lerp(c, t, saturate((edge - depth) / 0.025));
    }

    return c;
}

// ---------------------------------------------------------------------------- граница раскрытия

// Сколько раскрыто (0 — грейбокс, 1 — раскраска) в точке p верха или бока. Своя зона — из вершины (UV1.w).
// У столбцов рядом с границей зон (флаг в канале A карты этажа, SurfaceMap) — смешивание раскрытия 9 столбцов
// (своего и 8 соседей той же высоты; другая высота — стена, обрыв: граница по ребру) весами-«шатрами» радиуса
// _RevealBorder.x и порог _RevealBorder.y с шумом: краска сходит на нет рваной кромкой с пятнами внутри раскрытой
// зоны, закрытая остаётся серой. Раскрытие соседа — по его кольцу в этой же точке, поэтому анимация кольца и
// постоянная граница — одна формула, а когда раскрыты обе зоны, граница исчезает. Результат пригодится и шагам
// «свет закрытых зон» и «скосы рёбер раскрытых блоков».
float TerrainReveal(float2 p, float2 cellPos, float ownZone, float ownHeight)
{
    float amount = RevealAmount(RevealInside(RevealZone(ownZone), p));
    float2 ownCell = floor(cellPos);
    float2 q = ownCell - _SurfaceMapInfo.xy;
    bool inMap = all(q >= 0.0) && all(q < _SurfaceMapInfo.zw);
    half4 m0 = LOAD_TEXTURE2D(_SurfaceMap, int2(clamp(q, 0.0, _SurfaceMapInfo.zw - 1.0)));
    UNITY_BRANCH
    if (inMap && m0.a > 0.5 && _RevealBorder.x > 0.0)
    {
        float radius = _RevealBorder.x;
        float sum = 0.0;
        float wsum = 0.0;
        [unroll]
        for (int j = -1; j <= 1; j++)
        {
            [unroll]
            for (int i = -1; i <= 1; i++)
            {
                float2 cell = ownCell + float2(i, j);
                float2 d = abs(p - cell - 0.5);
                float w = saturate(1.0 - d.x / radius) * saturate(1.0 - d.y / radius);
                float2 c = cell - _SurfaceMapInfo.xy;
                bool inside = all(c >= 0.0) && all(c < _SurfaceMapInfo.zw);
                half4 m = LOAD_TEXTURE2D(_SurfaceMap, int2(clamp(c, 0.0, _SurfaceMapInfo.zw - 1.0)));
                float dh = (m.g * 255.0 - ownHeight * 4.0) / 256.0;
                dh = (frac(dh + 0.5) - 0.5) * 64.0;
                bool use = (i != 0 || j != 0) && inside && m.b > 0.5 && abs(dh) <= 0.35;
                float zone = fmod(round(m.a * 255.0), 128.0);
                float a = use ? RevealAmount(RevealInside(RevealZone(zone), p)) : amount;
                sum += w * a;
                wsum += w;
            }
        }

        float b = sum / max(wsum, 1e-4);
        // крупные языки + мелкие пятна
        float2 g = p * _RevealBorder.w;
        float n = (GrainNoise(g) - 0.5) + (GrainNoise(g * 2.3 + 17.1) - 0.5) * 0.6;
        float t = saturate((b - _RevealBorder.y + n * _RevealBorder.z) / 0.05 + 0.5);
        amount = b > 0.999 ? 1.0 : (b < 0.001 ? 0.0 : t);
    }

    return amount;
}

// ---------------------------------------------------------------------------- сечение среза перекрытий

// Цвет сечения: слой тела блока, размытый (мип _FloorCutStyle.x) — кирпич и плитка не повторяются рисунком, остаются
// цвет и крупные пятна материала; по нему мягкие пятна шума (сила y, размер z, м). Слоя нет — грейбокс.
half3 FloorCutSectionAlbedo(float layer, float3 flatWS, half3 normalWS, half3 grey)
{
    float3 an = abs(normalWS);
    float2 uv = (an.y > 0.5 ? flatWS.xz : an.x > an.z ? flatWS.zy : flatWS.xy) * _SurfaceTiling;
    half3 c = SAMPLE_TEXTURE2D_ARRAY_LOD(_SurfaceArray, sampler_SurfaceArray, uv, max(layer - 1.0, 0.0), _FloorCutStyle.x).rgb;
    c = layer < 0.5 ? grey : c;
    float n = FloorCutNoise(flatWS / max(_FloorCutStyle.z, 0.05)) * 0.65 + FloorCutNoise(flatWS / max(_FloorCutStyle.z * 0.35, 0.05)) * 0.35;
    return c * (1.0 + (n * 2.0 - 1.0) * _FloorCutStyle.y);
}

// Яркость сечения: _FloorCutCap.a у среза, к глубине темнее (_FloorCutStyle.w — доля за метр, не темнее половины).
half FloorCutSectionShade(float y)
{
    float depth = max(_FloorCut.x - y, 0.0);
    return _FloorCutCap.a * lerp(1.0, 0.5, saturate(depth * _FloorCutStyle.w));
}

// ---------------------------------------------------------------------------- фрагмент

void TerrainFragment(TerrainVaryings input, FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC, out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    half3 normalWS = NormalizeNormalPerPixel(input.normalWS);
    bool inner = false;
#ifdef _FLOOR_CUT
    // срез перекрытий (FloorCut.hlsl): выше среза у игрока скрыто; обратная грань видна только сквозь срез — это
    // сечение стены, как и крышка разреза (_FloorCutSection): материал тела блока, темнее (_FloorCutCap.a)
    FloorCutClip(input.flatWS - normalWS * FLOOR_CUT_INSET, input.positionCS.xy);
    bool back = !IS_FRONT_VFACE(frontFace, true, false);
    if (back)
        normalWS = -normalWS;
    inner = back || _FloorCutSection > 0.5;
#endif
    // Грейбокс: цвет мира × потёртости, стыки, сколы, подтёки (Greybox.hlsl); сетка _BaseMap больше не рисуется.
#if defined(_VISUAL_PIXELTEX)
    // F3: вся раскраска, граница раскрытия, тени и свет костров считаются в центре «пикселя» текстуры
    float texel = VisualTexel(input.flatWS);
    float3 snapped = VisualSnap(input.flatWS, normalWS, texel);
    float3 snapMove = snapped - input.flatWS;
    input.uv += (normalWS.y > 0.5 ? snapMove.xz : float2(snapMove.x + snapMove.z, snapMove.y)) * _BaseMap_ST.xy;
    input.positionWS += snapMove;
    input.flatWS = snapped;
    half4 grey = half4(VisualPixelGrey(_BaseColor.rgb, snapped, normalWS, input.terrain.z, texel), 0.5);
    float2 sideUV = input.uv * _SurfaceTiling;
    float2 tdx = float2(texel * 0.5, 0.0), tdy = float2(0.0, texel * 0.5);
    float2 sdx = tdx * _SurfaceTiling, sdy = tdy * _SurfaceTiling;
#else
    half4 grey = half4(GreyboxAlbedo(_BaseColor.rgb, input.flatWS, normalWS, input.terrain.z), 0.5);

    // Производные — до ветвлений (внутри ветки их нет).
    float2 sideUV = input.uv * _SurfaceTiling;
    float2 tdx = ddx(input.flatWS.xz), tdy = ddy(input.flatWS.xz);
    float2 sdx = ddx(sideUV), sdy = ddy(sideUV);
#endif
#if defined(_VISUAL_NORMALS)
    g_visualGrey = VisualGreySlope(input.flatWS, normalWS);
#endif

    // Верх и бок считаются оба и выбираются по нормали: с [branch] между ними FXC падал (Lost connection with shader
    // compiler). Цена — лишняя выборка боковой текстуры на верхе и наоборот.
    // Обход через [loop] собирается, но земля выходит на 1.4–2.6 мс дороже (22.12, RTX 4060 Laptop, 2560×1440) — не повторять.
    half4 topAlbedo = TopAlbedo(input.flatWS, round(input.terrain.x), tdx, tdy, grey);
    half4 sideAlbedo = SideAlbedo(input.terrain, input.flatWS.y, sideUV, input.flatWS.xz + input.flatWS.zx, sdx, sdy, grey);
    half4 albedo = normalWS.y > 0.5 ? topAlbedo : sideAlbedo;
    // Раскрытие: вне кольца зоны — грейбокс, на границе — белая кромка; у границы зон — рваная кромка (TerrainReveal).
    float4 zone = RevealZone(input.terrain.w);
    float inside = RevealInside(zone, input.flatWS.xz);
    bool isTop = normalWS.y > 0.5;
    float2 cellPos = input.flatWS.xz - (isTop ? float2(0.0, 0.0) : normalWS.xz * 0.02);
    float columnTop = isTop ? input.flatWS.y : input.terrain.z;
    float revealed = TerrainReveal(input.flatWS.xz, cellPos, input.terrain.w, columnTop);
    // пятно у костра — раскрыто всегда; с раскрытой зоной сливается (максимум), кромка кольца по нему не идёт
    float spot = RevealAmount(RevealSpotInside(input.flatWS.xz, columnTop));
    revealed = max(revealed, spot);
    albedo.rgb = lerp(grey.rgb, albedo.rgb, revealed);
#ifdef _FLOOR_CUT
    // сечение (обратные грани и крышка): тело блока (terrain.y) по мировым координатам грани, размыто и с пятнами
    // (FloorCutSectionAlbedo), без кромки верха; закрытая зона — грейбокс
    half3 secAlbedo = lerp(grey.rgb, FloorCutSectionAlbedo(round(input.terrain.y), input.flatWS, normalWS, grey.rgb), revealed);
#endif
    half3 glow = _RevealEdgeColor.rgb * (_RevealEdge.y * RevealGlow(zone, inside) * (1.0 - spot));
#ifdef _FLOOR_CUT
    half cutLine = FloorCutLine(input.flatWS - normalWS * FLOOR_CUT_INSET, normalWS);
    if (inner)
    {
        // сечение: без света, темнее и ещё темнее к глубине под срезом, с лёгким оттенком цвета разреза
        half3 sect = lerp(secAlbedo * FloorCutSectionShade(input.flatWS.y), _FloorCutCap.rgb, 0.2h);
        sect = lerp(sect, _FloorCutLine.rgb, cutLine);
        outColor = half4(ApplyAtmosphereFog(sect, input.positionWS), 1);
    #ifdef _WRITE_RENDERING_LAYERS
        outRenderingLayers = EncodeMeshRenderingLayer();
    #endif
        return;
    }
#endif

    InputData inputData = (InputData)0;
    inputData.positionWS = input.positionWS;
    inputData.positionCS = input.positionCS;
    inputData.normalWS = normalWS;
    inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
#if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
    inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
#else
    inputData.shadowCoord = float4(0, 0, 0, 0);
#endif
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    inputData.vertexLighting = input.vertexLight;
#endif
    inputData.bakedGI = input.sh;
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
    inputData.shadowMask = half4(1, 1, 1, 1);

    SurfaceData surface = (SurfaceData)0;
    // Запечённый AO: тень прижата к углу (по грани 1 м значение идёт линейно, квадрат собирает его у стыка;
    // кромка у сплошной стены — 1, глубже по грани быстро светлеет). На окружающий свет — целиком,
    // на прямой — долей _VoxelAODirect (днём светит почти одно солнце).
    half aoT = saturate((1.0h - input.ao) * 1.5h);
    half occ = 1.0h - _VoxelAO * aoT * aoT;
    albedo.rgb *= lerp(1.0h, occ, _VoxelAODirect);
#if defined(_VISUAL_NORMALS)
    // F1: наклон рельефа → нормаль, впадины темнее, камень с бликом
    float4 relief = lerp(g_visualGrey, isTop ? g_visualTop : g_visualSide, revealed);
    inputData.normalWS = VisualTerrainNormal(normalWS, relief.xy * _VisualNormal.x);
    albedo.rgb *= lerp(1.0, relief.z, _VisualNormal.w);
#endif
    surface.albedo = albedo.rgb;
    surface.metallic = _Metallic;
    surface.specular = half3(0, 0, 0);
    surface.smoothness = _Smoothness;
#if defined(_VISUAL_NORMALS)
    surface.smoothness = max(_Smoothness, relief.w * _VisualNormal.z);
#endif
    surface.occlusion = occ;
    surface.alpha = 1;
    surface.normalTS = half3(0, 0, 1);

    half4 color = UniversalFragmentPBR(inputData, surface);
    color.rgb += albedo.rgb * GroundGlow(input.flatWS, inputData.normalWS);
#if defined(_VISUAL_PIXELTEX)
    color.rgb = VisualSteps(color.rgb, albedo.rgb);
#endif
    // свет закрытых зон: холоднее и ровнее, раскрытых — теплее (той же долей раскрытия, что и краска)
    color.rgb = RevealLightGrade(color.rgb, albedo.rgb, revealed);
    color.rgb += glow;
#ifdef _FLOOR_CUT
    color.rgb = lerp(color.rgb, _FloorCutLine.rgb, cutLine);
#endif
    color.rgb = ApplyAtmosphereFog(color.rgb, input.positionWS);
    color.a = 1;
    outColor = color;
#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
}

#endif
