// Листва, россыпь и реквизит (трава, цветы, камешки, кусты, деревья, камни) — запечённые меши кусков
// (ScatterView, PropArtView). Меш в мировых координатах: uv1 — xyz: точка штуки (её низ), w: номер зоны раскрытия;
// uv2 — граница с другой зоной (x — её номер + 1, 0 — нет; y — расстояние, м): россыпь у неё реже и меньше.
// Режим 0 (_RevealMode): пока кольцо зоны не дошло до штуки — масштаб 0, дошло — вырастает с перелётом (RevealPunch).
// Режим 1: штука видна серой (_WorldGrey), кольцо её раскрашивает (ствол, камни). В обоих — короткое белое свечение.
// Ветер — в вершинах (FoliageWind). Свет — как у URP Lit, плюс изгиб мира и атмосферный туман.
#ifndef COLORSACTION_FOLIAGE_FORWARD_INCLUDED
#define COLORSACTION_FOLIAGE_FORWARD_INCLUDED

#include "Assets/Game/Art/Shaders/FoliageInput.hlsl"
// листья (материалы с вырезом) — четверть SSAO, кора и камни — полное
#define SOFT_OCCLUSION_STRENGTH (_Cutoff > 0.01 ? half(0.25) : half(1.0))
#include "Assets/Game/Art/Shaders/SoftOcclusion.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
#include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"
#include "Assets/Game/Art/Shaders/GroundGlow.hlsl"
#include "Assets/Game/Art/Shaders/FloorCut.hlsl"
#include "Assets/Game/Art/Shaders/VisualPreset.hlsl"

struct FoliageAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 texcoord   : TEXCOORD0;
    float4 pivot      : TEXCOORD1;
    float2 border     : TEXCOORD2;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct FoliageVaryings
{
    float4 positionCS : SV_POSITION;
    float2 uv         : TEXCOORD0;
    float3 positionWS : TEXCOORD1;
    half3 normalWS    : TEXCOORD2;
    half3 sh          : TEXCOORD3;
    half4 reveal      : TEXCOORD4; // x — свечение, y — раскрыто (режим 1), z — оттенок штуки для палитры листвы, w — палитра локации
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    half3 vertexLight : TEXCOORD5;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

FoliageVaryings FoliageVertex(FoliageAttributes input)
{
    FoliageVaryings o = (FoliageVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    float amount, glow;
    float3 p = FoliagePosition(input.positionOS.xyz, input.pivot, input.border, amount, glow);
    p = CurvedWorldBendOS(p);
    VertexPositionInputs pos = GetVertexPositionInputs(p);
    o.positionCS = pos.positionCS;
    o.positionWS = pos.positionWS;
    half3 n = TransformObjectToWorldNormal(input.normalOS);
    o.normalWS = n;
    o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    o.sh = SampleSH(n);
    o.reveal = half4(glow, amount, FoliageHash(input.pivot.xyz), FoliageRegionSlot(input.pivot.xyz));
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    o.vertexLight = VertexLighting(pos.positionWS, n);
#endif
    return o;
}


void FoliageFragment(FoliageVaryings input, FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC, out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
#ifdef _FLOOR_CUT
    FloorCutClip(CurvedWorldUnbendWS(input.positionWS), input.positionCS.xy);
#endif

#if defined(_VISUAL_PIXELTEX)
    // F3: текстура крупными пикселями
    float2 texSize;
    _BaseMap.GetDimensions(texSize.x, texSize.y);
    half4 tex = VisualPixelSample(TEXTURE2D_ARGS(_BaseMap, sampler_PointRepeat), input.uv, texSize,
        input.positionWS, VisualTexel(input.positionWS));
    // вырез листа — по обычной текстуре: он обязан совпасть с проходом DepthNormals (проверка глубины — Equal)
    tex.a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
#else
    half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
#endif
    half4 albedo = tex * _BaseColor;
    clip(albedo.a - _Cutoff);
    if (FoliageRecolors(input.reveal.w))
        albedo.rgb = FoliageLeafColor(tex, input.reveal.z, input.reveal.w);
    if (_RevealMode > 0.5)
        albedo.rgb = lerp(FoliageGrey(), albedo.rgb, input.reveal.y);

    InputData inputData = (InputData)0;
    inputData.positionWS = input.positionWS;
    inputData.positionCS = input.positionCS;
    // двусторонняя листва: изнанка освещается своей нормалью
    inputData.normalWS = NormalizeNormalPerPixel(IS_FRONT_VFACE(frontFace, input.normalWS, -input.normalWS));
#if defined(_VISUAL_NORMALS)
    // F1: рельеф из яркости текстуры (кора, камень, кладка; у листвы слабее)
    float2 uvx = ddx(input.uv), uvy = ddy(input.uv);
    float2 lift = float2(VisualLuma(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv + uvx).rgb),
                         VisualLuma(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv + uvy).rgb)) - VisualLuma(tex.rgb);
    inputData.normalWS = VisualBump(inputData.normalWS, input.positionWS, lift * _VisualNormal.y * (_Cutoff > 0.01 ? 0.4 : 1.0));
#endif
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
    surface.smoothness = _Smoothness;
    surface.occlusion = 1;
    surface.alpha = 1;
    surface.normalTS = half3(0, 0, 1);

    half4 color = UniversalFragmentPBR(inputData, surface);
    // свет костров — как у земли под листвой
    color.rgb += albedo.rgb * GroundGlow(CurvedWorldUnbendWS(input.positionWS), inputData.normalWS);
#if defined(_VISUAL_PIXELTEX)
    color.rgb = VisualSteps(color.rgb, albedo.rgb);
#endif
    // свет закрытых зон (Reveal.hlsl): холоднее и ровнее до раскрытия
    color.rgb = RevealLightGrade(color.rgb, albedo.rgb, input.reveal.y);
    // серый реквизит (режим 1) в закрытом — под тон закрытого мира
    if (_RevealMode > 0.5)
        color.rgb = RevealObjectTint(color.rgb, input.reveal.y);
    color.rgb += _RevealEdgeColor.rgb * (_RevealEdge.y * input.reveal.x);
    color.rgb = ApplyAtmosphereFog(color.rgb, input.positionWS);
    color.a = 1;
    outColor = color;
#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
}

#endif
