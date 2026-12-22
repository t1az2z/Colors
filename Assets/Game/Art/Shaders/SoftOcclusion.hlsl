// Ослабленное SSAO для листвы и травы: листья и травинки перекрывают друг друга, и полное затенение красит их в чёрное.
// Подключать ДО Lighting.hlsl; перед подключением объявить SOFT_OCCLUSION_STRENGTH — долю SSAO (0 — нет, 1 — как у всех).
#ifndef COLORSACTION_SOFT_OCCLUSION_INCLUDED
#define COLORSACTION_SOFT_OCCLUSION_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/AmbientOcclusion.hlsl"

AmbientOcclusionFactor SoftAmbientOcclusionFactor(float2 normalizedScreenSpaceUV, half occlusion)
{
    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(normalizedScreenSpaceUV);
    half strength = SOFT_OCCLUSION_STRENGTH;
    ao.directAmbientOcclusion = lerp(half(1.0), ao.directAmbientOcclusion, strength);
    ao.indirectAmbientOcclusion = min(lerp(half(1.0), ao.indirectAmbientOcclusion, strength), occlusion);
    return ao;
}

AmbientOcclusionFactor SoftAmbientOcclusionFactor(InputData inputData, SurfaceData surfaceData)
{
    return SoftAmbientOcclusionFactor(inputData.normalizedScreenSpaceUV, surfaceData.occlusion);
}

// UniversalFragmentPBR берёт затенение через эту функцию
#define CreateAmbientOcclusionFactor SoftAmbientOcclusionFactor

#endif
