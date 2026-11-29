// Россыпь (трава, цветы, камешки) — запечённые меши кусков (ScatterView). Меш в мировых координатах:
// uv1 — xyz: точка штуки (её низ), w: номер зоны раскрытия. Пока кольцо зоны не дошло до штуки — масштаб 0,
// дошло — вырастает с перелётом (RevealPunch) и коротко светится белым, как кромка мира.
// Свет — как у URP Lit, плюс изгиб мира и атмосферный туман. Тени не отбрасывает.
#ifndef COLORSACTION_SCATTER_FORWARD_INCLUDED
#define COLORSACTION_SCATTER_FORWARD_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Game/Art/Shaders/ScatterInput.hlsl"
#include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"
#include "Assets/Game/Art/Shaders/AtmosphereFog.hlsl"

struct ScatterAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 texcoord   : TEXCOORD0;
    float4 pivot      : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct ScatterVaryings
{
    float4 positionCS : SV_POSITION;
    float2 uv         : TEXCOORD0;
    float3 positionWS : TEXCOORD1;
    half3 normalWS    : TEXCOORD2;
    half3 sh          : TEXCOORD3;
    half glow         : TEXCOORD4;
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    half3 vertexLight : TEXCOORD5;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

// Масштаб штуки и её свечение по кольцу её зоны.
float ScatterReveal(float4 pivot, out float glow)
{
    float4 zone = RevealZone(pivot.w);
    float inside = RevealInside(zone, pivot.xz);
    glow = RevealGlow(zone, inside);
    return RevealPunch(inside / max(zone.w, 0.01));
}

ScatterVaryings ScatterVertex(ScatterAttributes input)
{
    ScatterVaryings o = (ScatterVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    float glow;
    float s = ScatterReveal(input.pivot, glow);
    float3 p = input.pivot.xyz + (input.positionOS.xyz - input.pivot.xyz) * s;
    p = CurvedWorldBendOS(p);
    VertexPositionInputs pos = GetVertexPositionInputs(p);
    o.positionCS = pos.positionCS;
    o.positionWS = pos.positionWS;
    half3 n = TransformObjectToWorldNormal(input.normalOS);
    o.normalWS = n;
    o.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    o.sh = SampleSH(n);
    o.glow = glow;
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    o.vertexLight = VertexLighting(pos.positionWS, n);
#endif
    return o;
}


void ScatterFragment(ScatterVaryings input, out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
    clip(albedo.a - _Cutoff);

    InputData inputData = (InputData)0;
    inputData.positionWS = input.positionWS;
    inputData.positionCS = input.positionCS;
    inputData.normalWS = NormalizeNormalPerPixel(input.normalWS);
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
    color.rgb += _RevealEdgeColor.rgb * (_RevealEdge.y * input.glow);
    color.rgb = ApplyAtmosphereFog(color.rgb, input.positionWS);
    color.a = 1;
    outColor = color;
#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
}

#endif
