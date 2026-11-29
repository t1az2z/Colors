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
float4 _SurfaceMapInfo; // xy — клетка левого нижнего пикселя карты поверхностей, zw — размер карты в пикселях
CBUFFER_END

TEXTURE2D_ARRAY(_SurfaceArray);
SAMPLER(sampler_SurfaceArray);
TEXTURE2D(_SurfaceMap);

// Глобальный: доля серого мира поверх раскраски (0 — раскрашено, 1 — грейбокс). Задел под раскрытие мира;
// сейчас никто не выставляет, глобальный параметр без значения = 0.
float _ArtGreyAmount;

#endif
