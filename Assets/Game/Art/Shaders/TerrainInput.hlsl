// Общие свойства шейдера ColorsAction/Terrain для всех проходов (один UnityPerMaterial — SRP Batcher).
// Имена _BaseMap/_BaseColor/_Cutoff — как у URP Lit: их читают проходы тени и глубины URP.
#ifndef COLORSACTION_TERRAIN_INPUT_INCLUDED
#define COLORSACTION_TERRAIN_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

CBUFFER_START(UnityPerMaterial)
float4 _BaseMap_ST;
half4 _BaseColor;
half _Cutoff;
half _Smoothness;
half _Metallic;
float _SurfaceTiling;
float _BlendWidth;
float _BlendNoise;
float _LipWidth;
float _EdgeGrain;      // мелкий шум кромки смешивания, м
float _EdgeGrainScale; // частота мелкого шума, 1/м
float4 _SurfaceMapInfo; // xy — клетка левого нижнего пикселя карты поверхностей, zw — размер карты в пикселях
// Потёртый грейбокс (Greybox.hlsl):
half4 _GreyFloorTint; // rgb — множитель тона пола
float4 _GreySeam;     // x — полуширина щели стыка (м), y — темнота щели, z — ширина фаска (м), w — яркость фаска
float4 _GreyWear;     // x — сила потёртостей, y — частота пятен (1/м), z — сила царапин, w — разброс тона блоков
float4 _GreyStreaks;  // x — сила подтёков, y — длина (м), z — частота столбиков (1/м), w — не используется
float _VoxelAO;       // сила запечённого AO вершин (цвет вершины, VoxelMesher)
float _VoxelAODirect; // какая доля AO ложится и на прямой свет (0 — только окружающий)
float4 _GreyChips;    // x — доля блоков со сколом, y — радиус (м), z — сила, w — не используется
float _FloorCutSection; // 1 — материал «крышки» разреза (FloorCutView): сечение толщи цветом тела блока, темнее
CBUFFER_END

// Вид слоёв верха (Surfaces.json "look", SurfaceArt.SetLookGlobals) — глобальные, индекс — номер слоя (0 — грейбокс):
// A: x — размер текстуры в м (0 — 1/_SurfaceTiling), y — слой варианта (0 — нет), z — флаги (1 — плитка с поворотом,
//    2 — стохастический тайлинг), w — крупный шум яркости;
// B: x — разброс оттенка (доля оборота), y — разброс яркости, z — размер пятен варианта (м), w — множитель яркости (0 — 1);
// C: rgb — оттенок верха (линейный множитель), w — насыщенность; D: rgb — оттенок клеток/пятен варианта (мох на камне);
// SideLook: слой на боках — rgb — оттенок × яркость, w — насыщенность (Surfaces.json sideTint/sideSaturation/sideBrightness).
#define SURFACE_LOOK_LAYERS 32
float4 _SurfaceLookA[SURFACE_LOOK_LAYERS];
float4 _SurfaceLookB[SURFACE_LOOK_LAYERS];
float4 _SurfaceLookC[SURFACE_LOOK_LAYERS];
float4 _SurfaceLookD[SURFACE_LOOK_LAYERS];
float4 _SurfaceSideLook[SURFACE_LOOK_LAYERS];
// Мох в швах верха (Surfaces.json look.moss): A — rgb цвет (линейный), w — доля (0 — нет);
// B: x — порог высоты (альфа), y — мягкость, z — размер пятен (м), w — сила.
float4 _SurfaceMossA[SURFACE_LOOK_LAYERS];
float4 _SurfaceMossB[SURFACE_LOOK_LAYERS];

TEXTURE2D_ARRAY(_SurfaceArray);
SAMPLER(sampler_SurfaceArray);
TEXTURE2D(_SurfaceMap);

// Раскрытие мира: зоны, кромка, панч — глобальные (WorldRevealView).
#include "Assets/Game/Art/Shaders/Reveal.hlsl"

#include "Assets/Game/Art/Shaders/TopRelief.hlsl"

// Доля раскрытия вершины для скоса и рельефа: панч кольца зоны (с перелётом, не больше 1.3), в пятне костра — 1.
float TerrainRevealScale(float3 positionOS, float4 terrain)
{
    float3 ws = TransformObjectToWorld(positionOS);
    float4 zone = RevealZone(terrain.w);
    float s = RevealPunch(RevealInside(zone, ws.xz) / max(zone.w, 0.01));
    s = RevealSpotInside(ws.xz, ws.y) > 0.0 ? 1.0 : s;
    return min(s, 1.3);
}

// Скос верхних рёбер (VoxelMesher.AddBevel): вершины меша лежат на кубе, UV2 xyz — сдвиг к форме скоса (объект).
// Неровный верх (VoxelMesher, сетка верха держащих клеток): UV2.w — затухание у границ, подъём — шум × высота.
// Закрытая зона — ни скоса, ни рельефа (куб), при раскрытии проступают с панчем, как трава; в пятне костра — всегда.
// s — доля раскрытия (для нормали рельефа, TerrainReliefNormalOS).
float3 TerrainBevelOS(float3 positionOS, float4 terrain, float4 bevel, out float s)
{
    s = 1.0;
    bool relief = bevel.w > 0.0 && _TopRelief.x > 0.0;
    [branch] if (terrain.w >= 0.0 && (any(bevel.xyz != 0.0) || relief))
        s = TerrainRevealScale(positionOS, terrain);
    float3 p = positionOS + bevel.xyz * s;
    [branch] if (relief)
    {
        // шум — по точке на кубе (как затухание, запечённое в вершине)
        float3 ws = TransformObjectToWorld(positionOS);
        p.y += _TopRelief.x * TopReliefNoise(ws.xz) * bevel.w * s;
    }
    return p;
}

float3 TerrainBevelOS(float3 positionOS, float4 terrain, float4 bevel)
{
    float s;
    return TerrainBevelOS(positionOS, terrain, bevel, s);
}

// Нормаль верха с рельефом: h = высота · s · шум · затухание, n = (−∂h/∂x, 1, −∂h/∂z). Только вершины сетки верха
// (затухание или его градиент не 0); у остальных — как есть.
float3 TerrainReliefNormalOS(float3 normalOS, float3 positionOS, float4 bevel, float2 fadeGrad, float s)
{
    [branch] if (_TopRelief.x <= 0.0 || (bevel.w <= 0.0 && all(fadeGrad == 0.0)))
        return normalOS;
    float2 p = TransformObjectToWorld(positionOS).xz;
    float2 g = _TopRelief.x * s * (bevel.w * TopReliefNoiseGrad(p) + TopReliefNoise(p) * fadeGrad);
    return normalize(float3(-g.x, 1.0, -g.y));
}

#endif
