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
CBUFFER_END

// Вид слоёв верха (Surfaces.json "look", SurfaceArt.SetLookGlobals) — глобальные, индекс — номер слоя (0 — грейбокс):
// A: x — размер текстуры в м (0 — 1/_SurfaceTiling), y — слой варианта (0 — нет), z — флаги (1 — плитка с поворотом,
//    2 — стохастический тайлинг), w — крупный шум яркости;
// B: x — разброс оттенка (доля оборота), y — разброс яркости, z — размер пятен варианта (м), w — множитель яркости (0 — 1).
#define SURFACE_LOOK_LAYERS 32
float4 _SurfaceLookA[SURFACE_LOOK_LAYERS];
float4 _SurfaceLookB[SURFACE_LOOK_LAYERS];

TEXTURE2D_ARRAY(_SurfaceArray);
SAMPLER(sampler_SurfaceArray);
TEXTURE2D(_SurfaceMap);

// Раскрытие мира: зоны, кромка, панч — глобальные (WorldRevealView).
#include "Assets/Game/Art/Shaders/Reveal.hlsl"

#endif
