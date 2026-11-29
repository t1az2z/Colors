// Forward-проход ColorsAction/Terrain: раскраска воксельного мира поверхностями (трава, земля, камень, песок).
//
// Данные меша (VoxelMesher):
//   uv0          — мировые метры грани (верх — xz, бок — x/z и y), для грейбокса и боков;
//   uv1 (float4) — x: слой верха своего блока (у бока — 0, если верх блока закрыт), y: слой боков,
//                  z: высота верхней кромки над этой вершиной, w: зона раскрытия мира (0 — вне зон, см. Reveal.hlsl).
// Слой 0 — грейбокс: _BaseMap × _BaseColor (серый мир или игровой цвет блока), слой k — кадр k−1 массива _SurfaceArray.
//
// Верх: пиксель смешивает 4 ближайшие клетки (свою — из вершины, соседей — из карты поверхностей этажа _SurfaceMap,
// см. SurfaceMap в логике). Сосед на другой высоте (обрыв) не смешивается (разница больше 0.35 м — больше шага сглаживания). Сетка смешивания чуть сдвинута шумом,
// а граница выбирается по высоте текстур (альфа) — получается неровная, «нарисованная» кромка. Если все 4 клетки
// одного слоя (почти везде) — одна выборка текстуры.
// Бок: текстура боков поверхности; у травы сверху бока — неровная травяная кромка (_LipWidth).
// Свет — как у URP Lit (UniversalFragmentPBR), плюс изгиб мира и атмосферный туман.
#ifndef COLORSACTION_TERRAIN_FORWARD_INCLUDED
#define COLORSACTION_TERRAIN_FORWARD_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Game/Art/Shaders/TerrainInput.hlsl"
#include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
#include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"

struct TerrainAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 texcoord   : TEXCOORD0;
    float4 terrain    : TEXCOORD1;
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
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

TerrainVaryings TerrainVertex(TerrainAttributes input)
{
    TerrainVaryings o = (TerrainVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    o.flatWS = TransformObjectToWorld(input.positionOS.xyz);
    float3 bentOS = CurvedWorldBendOS(input.positionOS.xyz);
    VertexPositionInputs pos = GetVertexPositionInputs(bentOS);
    o.positionCS = pos.positionCS;
    o.positionWS = pos.positionWS;
    half3 n = TransformObjectToWorldNormal(input.normalOS);
    o.normalWS = n;
    o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    o.terrain = input.terrain;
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

// Неровность сетки смешивания (дешёвые синусы вместо текстуры шума).
float2 BlendWarp(float2 p)
{
    float2 a = float2(sin(p.y * 1.7 + sin(p.x * 0.9) * 1.3), cos(p.x * 1.9 + sin(p.y * 1.1) * 1.4));
    float2 b = float2(sin(p.y * 4.3 + p.x * 0.7), cos(p.x * 3.9 - p.y * 0.6));
    return (a * 0.7 + b * 0.3) * _BlendNoise;
}

half4 TopAlbedo(float3 flatWS, float own, float2 uv, float2 dx, float2 dy, half4 grey)
{
    float2 ownCell = floor(flatWS.xz);
    float2 g = flatWS.xz - 0.5 + BlendWarp(flatWS.xz) + EdgeGrain(flatWS.xz);
    float2 c0 = floor(g);
    float2 f = g - c0;
    float l0 = NeighbourLayer(c0, ownCell, own, flatWS.y);
    float l1 = NeighbourLayer(c0 + float2(1, 0), ownCell, own, flatWS.y);
    float l2 = NeighbourLayer(c0 + float2(0, 1), ownCell, own, flatWS.y);
    float l3 = NeighbourLayer(c0 + float2(1, 1), ownCell, own, flatWS.y);

    half4 result = SampleLayer(l0, uv, dx, dy, grey);
    // Почти везде все 4 клетки одного слоя — одна выборка; на границе — смешивание по высоте текстур.
    UNITY_BRANCH
    if (l0 != l1 || l0 != l2 || l0 != l3)
    {
        half4 s1 = SampleLayer(l1, uv, dx, dy, grey);
        half4 s2 = SampleLayer(l2, uv, dx, dy, grey);
        half4 s3 = SampleLayer(l3, uv, dx, dy, grey);
        float4 w = float4((1 - f.x) * (1 - f.y), f.x * (1 - f.y), (1 - f.x) * f.y, f.x * f.y);
        // Где вес почти равный, побеждает «выпуклая» текстура (альфа — высота).
        float4 h = w * (0.4 + float4(result.a, s1.a, s2.a, s3.a));
        float top = max(max(h.x, h.y), max(h.z, h.w)) - _BlendWidth;
        float4 b = max(h - top, 0.0);
        b /= max(1e-4, b.x + b.y + b.z + b.w);
        result = result * b.x + s1 * b.y + s2 * b.z + s3 * b.w;
    }

    return result;
}

half4 SideAlbedo(float4 terrain, float y, float2 uv, float2 along, float2 dx, float2 dy, half4 grey)
{
    float lip = round(terrain.x);
    float side = round(terrain.y);
    half4 c = SampleLayer(side, uv, dx, dy, grey);
    float depth = terrain.z - y; // глубина под верхней кромкой
    UNITY_BRANCH
    if (lip > 0.5 && lip != side && depth < _LipWidth * 1.6)
    {
        half4 t = SampleLayer(lip, uv, dx, dy, grey);
        // рваный низ кромки: шум вдоль грани (uv — мировые метры)
        float edge = _LipWidth * (0.45 + t.a) + (GrainNoise(along * _EdgeGrainScale) - 0.5) * _EdgeGrain;
        c = lerp(c, t, saturate((edge - depth) / 0.025));
    }

    return c;
}

// ---------------------------------------------------------------------------- фрагмент

void TerrainFragment(TerrainVaryings input, out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    half3 normalWS = NormalizeNormalPerPixel(input.normalWS);
    half4 grey = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
    grey.a = 0.5;

    // Производные — до ветвлений (внутри ветки их нет).
    float2 topUV = input.flatWS.xz * _SurfaceTiling;
    float2 sideUV = input.uv * _SurfaceTiling;
    float2 tdx = ddx(topUV), tdy = ddy(topUV);
    float2 sdx = ddx(sideUV), sdy = ddy(sideUV);

    // Верх и бок считаются оба и выбираются по нормали: с [branch] между ними FXC падал (Lost connection with shader
    // compiler). Цена — лишняя выборка боковой текстуры на верхе и наоборот.
    half4 topAlbedo = TopAlbedo(input.flatWS, round(input.terrain.x), topUV, tdx, tdy, grey);
    half4 sideAlbedo = SideAlbedo(input.terrain, input.flatWS.y, sideUV, input.flatWS.xz + input.flatWS.zx, sdx, sdy, grey);
    half4 albedo = normalWS.y > 0.5 ? topAlbedo : sideAlbedo;
    // Раскрытие: вне кольца зоны — грейбокс, на границе — белая кромка.
    float4 zone = RevealZone(input.terrain.w);
    float inside = RevealInside(zone, input.flatWS.xz);
    albedo.rgb = lerp(grey.rgb, albedo.rgb, RevealAmount(inside));
    half3 glow = _RevealEdgeColor.rgb * (_RevealEdge.y * RevealGlow(zone, inside));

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
    surface.albedo = albedo.rgb;
    surface.metallic = _Metallic;
    surface.specular = half3(0, 0, 0);
    surface.smoothness = _Smoothness;
    surface.occlusion = 1;
    surface.alpha = 1;
    surface.normalTS = half3(0, 0, 1);

    half4 color = UniversalFragmentPBR(inputData, surface);
    color.rgb += glow;
    color.rgb = ApplyAtmosphereFog(color.rgb, input.positionWS);
    color.a = 1;
    outColor = color;
#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
}

#endif
