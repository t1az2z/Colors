// Нормаль в снимок глубины и нормалей URP (проходы DepthNormals листвы и травы) — как DepthNormalsPass.hlsl.
#ifndef COLORSACTION_DEPTH_NORMAL_OUTPUT_INCLUDED
#define COLORSACTION_DEPTH_NORMAL_OUTPUT_INCLUDED

half4 PackDepthNormal(float3 normalWS)
{
#if defined(_GBUFFER_NORMALS_OCT)
    float2 oct = saturate(PackNormalOctQuadEncode(normalWS) * 0.5 + 0.5);
    return half4(PackFloat2To888(oct), 0.0);
#else
    return half4(normalWS, 0.0);
#endif
}

#endif
