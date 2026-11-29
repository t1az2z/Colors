// Свойства ColorsAction/Foliage для всех проходов (один UnityPerMaterial — SRP Batcher).
#ifndef COLORSACTION_FOLIAGE_INPUT_INCLUDED
#define COLORSACTION_FOLIAGE_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

CBUFFER_START(UnityPerMaterial)
float4 _BaseMap_ST;
half4 _BaseColor;
half _Cutoff;
half _Smoothness;
half _Metallic;
half _RevealMode;   // 0 — скрыто до кольца, вырастает с панчем; 1 — видно серым, кольцо раскрашивает
float _Wind;        // ветер: смещение верхушки, м
float _WindHeight;  // высота над точкой штуки, на которой ветер достигает _Wind, м
float _WindFlutter; // мелкое дрожание листвы, м
CBUFFER_END

#include "Assets/Game/Art/Shaders/Reveal.hlsl"

// Цвет серого мира до раскрытия (режим 1) — глобальный, ставит LevelBuilder из материала мира (как грейбокс земли).
float4 _WorldGrey;

half3 FoliageGrey()
{
    return _WorldGrey.a > 0.0 ? (half3)_WorldGrey.rgb : half3(0.86, 0.86, 0.88);
}

// Порывы: общее направление, фаза от точки штуки — соседние качаются вразнобой.
float3 FoliageWind(float3 positionWS, float3 pivot)
{
    float h = max(positionWS.y - pivot.y, 0.0);
    float k = saturate(h / max(_WindHeight, 1e-3));
    float t = _Time.y;
    float phase = dot(pivot.xz, float2(0.37, 0.61));
    float gust = sin(t * 1.3 + phase) * 0.65 + sin(t * 2.9 + phase * 1.7) * 0.35;
    float2 dir = float2(0.86, 0.5);
    float3 sway = float3(dir.x, 0.0, dir.y) * (gust * _Wind * k * k);
    // дрожание отдельных листьев: фаза от самой вершины
    float f = sin(t * 7.0 + dot(positionWS, float3(3.1, 2.3, 2.7))) * _WindFlutter * k;
    return sway + float3(f, f * 0.5, -f);
}

// Масштаб штуки (режим 0) и сколько она раскрыта (режим 1) по кольцу её зоны; свечение кромки.
float FoliageReveal(float4 pivot, out float amount, out float glow)
{
    float4 zone = RevealZone(pivot.w);
    float inside = RevealInside(zone, pivot.xz);
    glow = RevealGlow(zone, inside);
    amount = RevealAmount(inside);
    return _RevealMode > 0.5 ? 1.0 : RevealPunch(inside / max(zone.w, 0.01));
}

// Точка вершины в мире после раскрытия и ветра (без изгиба мира).
float3 FoliagePosition(float3 positionOS, float4 pivot, out float amount, out float glow)
{
    float s = FoliageReveal(pivot, amount, glow);
    float3 p = pivot.xyz + (positionOS - pivot.xyz) * s;
    return p + FoliageWind(p, pivot.xyz);
}

#endif
