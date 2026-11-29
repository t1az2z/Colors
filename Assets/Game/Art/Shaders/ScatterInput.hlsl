// Свойства ColorsAction/Scatter для всех проходов (один UnityPerMaterial — SRP Batcher).
#ifndef COLORSACTION_SCATTER_INPUT_INCLUDED
#define COLORSACTION_SCATTER_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

CBUFFER_START(UnityPerMaterial)
float4 _BaseMap_ST;
half4 _BaseColor;
half _Cutoff;
half _Smoothness;
half _Metallic;
CBUFFER_END

#include "Assets/Game/Art/Shaders/Reveal.hlsl"

#endif
