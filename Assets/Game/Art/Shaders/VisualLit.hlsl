// Визуальные пресеты в ColorsAction/Lit (персонажи, предметы, двери, сундуки): подключает генератор
// make_curved_urp_shaders.py перед LitForwardPass.hlsl. Вызов света URP подменяется макросом: сначала поверхность
// правится по пресету, затем считается обычный UniversalFragmentPBR. Без ключевых слов — URP как есть.
#ifndef COLORSACTION_VISUAL_LIT_INCLUDED
#define COLORSACTION_VISUAL_LIT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
#include "Assets/Game/Art/Shaders/VisualPreset.hlsl"

#if defined(_VISUAL_NORMALS) || defined(_VISUAL_PIXELTEX)

// Точка грани в метрах от центра предмета: у куба игрока и врагов развёртки нет. xy — координаты в плоскости грани,
// u и v — их оси в мире.
float2 VisualFace(float3 p, half3 normalWS, out float3 u, out float3 v)
{
    float3x3 m = (float3x3)GetObjectToWorldMatrix();
    float3 size = float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22));
    float3 q = TransformWorldToObject(CurvedWorldUnbendWS(p)) * size;
    float3 n = abs(TransformWorldToObjectDir(normalWS));
    float3 ax = m._m00_m10_m20 / size.x, ay = m._m01_m11_m21 / size.y, az = m._m02_m12_m22 / size.z;
    bool top = n.y > n.x && n.y > n.z, side = !top && n.x > n.z;
    u = side ? az : ax;
    v = top ? az : ay;
    return top ? q.xz : side ? q.zy : q.xy;
}

half4 VisualLitPBR(float2 uv, InputData i, SurfaceData s)
{
    float3 p = i.positionWS;
#if defined(_VISUAL_NORMALS)
    // рельеф: яркость своей текстуры + зерно бетона по граням (повтор на 2 м)
    float2 ux = ddx(uv), uy = ddy(uv);
    half h = VisualLuma(SampleAlbedoAlpha(uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).rgb);
    float2 dh = float2(VisualLuma(SampleAlbedoAlpha(uv + ux, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).rgb),
                       VisualLuma(SampleAlbedoAlpha(uv + uy, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).rgb)) - h;
    i.normalWS = VisualBump(i.normalWS, p, dh * _VisualNormal.y);
    float3 u, v;
    float2 face = VisualFace(p, i.normalWS, u, v) * 0.5;
    float4 g = VisualSlope(_SurfaceNormalGrey, face, ddx(face), ddy(face));
    i.normalWS = normalize(i.normalWS - (u * g.x + v * g.y) * _VisualNormal.x * 0.3);
    s.albedo *= lerp(1.0, g.z, _VisualNormal.w * 0.35);
    s.smoothness = max(s.smoothness, g.w * _VisualNormal.z);
    return UniversalFragmentPBR(i, s);
#else
    float texel = VisualTexel(p);
    if (_BaseMap_TexelSize.z > 8.5)
        s.albedo = VisualPixelSample(TEXTURE2D_ARGS(_BaseMap, sampler_PointRepeat), uv, _BaseMap_TexelSize.zw, p, texel).rgb * _BaseColor.rgb;
    // гладкий цвет без рисунка: пиксельная пестрота по граням
    float3 u, v;
    float2 cell = floor(VisualFace(p, i.normalWS, u, v) / texel);
    float speck = VisualHash(cell + 3.7) * 0.6 + VisualHash(floor(cell * 0.5) + 11.1) * 0.4;
    speck = floor(speck * 4.0) / 3.0 - 0.5;
    s.albedo *= 1.0 + speck * _VisualPixel.z;
    half4 c = UniversalFragmentPBR(i, s);
    c.rgb = VisualSteps(c.rgb, s.albedo);
    return c;
#endif
}

#define UniversalFragmentPBR(inputData, surfaceData) VisualLitPBR(input.uv, inputData, surfaceData)

#endif
#endif
