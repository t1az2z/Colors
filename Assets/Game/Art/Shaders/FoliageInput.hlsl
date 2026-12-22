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
half _Recolor;      // палитра листвы: 0 — нет, 1 — листва кита (свет — яркость текстуры), 2 — кит замка (R — свет, G — сдвиг), 3 — как 1, но только палитрой локации (хвоя)
half _RecolorGain;  // яркость листа после перекраски (средний свет текстуры → 1)
CBUFFER_END

#include "Assets/Game/Art/Shaders/Reveal.hlsl"

// Цвет серого мира до раскрытия (режим 1) — глобальный, ставит LevelBuilder из материала мира (как грейбокс земли).
float4 _WorldGrey;

half3 FoliageGrey()
{
    return _WorldGrey.a > 0.0 ? (half3)_WorldGrey.rgb : half3(0.86, 0.86, 0.88);
}

// Палитра листвы (Configs/Foliage.json, ставит FoliagePalette): три цвета в линейном пространстве;
// _LeafPaletteParams: x — задана, y — красить и листву кита, z — разброс оттенка между штуками.
float4 _LeafPalette0;
float4 _LeafPalette1;
float4 _LeafPalette2;
float4 _LeafPaletteParams;

// Палитры локаций мира (Foliage.json regions, ставит FoliagePalette.ApplyRegions): карта сверху «столбец → номер
// палитры» (R8, клетка = тексель; 0 — общая палитра) и цвета: палитра n — _LeafPalettes[3(n − 1) .. 3(n − 1) + 2].
// _LeafRegionParams: xy — клетка (x, z) угла карты, zw — 1 / ширина, 1 / глубина; z = 0 — карты нет.
TEXTURE2D(_LeafRegionMap);
SAMPLER(sampler_LeafRegionMap);
float4 _LeafRegionParams;
float4 _LeafPalettes[45];

// Номер палитры локации под точкой штуки (0 — общая).
float FoliageRegionSlot(float3 pivot)
{
    if (_LeafRegionParams.z <= 0.0)
        return 0.0;
    float2 uv = (floor(pivot.xz) - _LeafRegionParams.xy + 0.5) * _LeafRegionParams.zw;
    return round(SAMPLE_TEXTURE2D_LOD(_LeafRegionMap, sampler_LeafRegionMap, uv, 0).r * 255.0);
}

// Оттенок штуки по её точке: соседние деревья и кусты разного цвета.
float FoliageHash(float3 pivot)
{
    return frac(sin(dot(pivot, float3(12.9898, 78.233, 37.719))) * 43758.5453);
}

// Красить ли этот материал палитрой: кит замка — всегда (без конфига — осень по умолчанию), листва кита — если включено.
bool FoliageRecolors(float slot)
{
    if (_Recolor > 2.5 && slot < 0.5)
        return false;
    return (_Recolor > 1.5 && _Recolor < 2.5) || (_Recolor > 0.5 && _LeafPaletteParams.x > 0.5 && _LeafPaletteParams.y > 0.5);
}

// Цвет листа: позиция на палитре = оттенок штуки + сдвиг листа (G у кита замка), туда-обратно по трём цветам;
// свет — из текстуры, усиление _RecolorGain.
// slot — палитра локации (FoliageRegionSlot), 0 — общая.
half3 FoliageLeafColor(half4 tex, float hash, float slot)
{
    bool set = _LeafPaletteParams.x > 0.5;
    half3 c0 = set ? (half3)_LeafPalette0.rgb : half3(0.36, 0.03, 0.02);
    half3 c1 = set ? (half3)_LeafPalette1.rgb : half3(0.69, 0.12, 0.01);
    half3 c2 = set ? (half3)_LeafPalette2.rgb : half3(0.76, 0.40, 0.02);
    int s = (int)(slot + 0.5); // slot приходит интерполированным (4.9999): без округления — палитра соседней локации
    if (s > 0 && s <= 15)
    {
        int i = (s - 1) * 3;
        c0 = (half3)_LeafPalettes[i].rgb;
        c1 = (half3)_LeafPalettes[i + 1].rgb;
        c2 = (half3)_LeafPalettes[i + 2].rgb;
    }
    float spread = set ? _LeafPaletteParams.z : 1.0;
    bool castle = _Recolor > 1.5 && _Recolor < 2.5;
    half shade = castle ? tex.r : dot(tex.rgb, half3(0.299, 0.587, 0.114));
    float x = hash * spread + (castle ? tex.g : 0.0) * 0.75;
    half t = 1.0 - abs(frac(x) * 2.0 - 1.0);
    half3 c = t < 0.5 ? lerp(c0, c1, t * 2.0) : lerp(c1, c2, t * 2.0 - 1.0);
    return c * shade * _RecolorGain;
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
// border (UV2) — граница с другой зоной (RevealBorders): у ещё закрытой зоны россыпь реже и меньше; у реквизита — нули.
float FoliageReveal(float4 pivot, float2 border, out float amount, out float glow)
{
    float4 zone = RevealZone(pivot.w);
    float inside = RevealInside(zone, pivot.xz);
    glow = RevealGlow(zone, inside);
    amount = RevealAmount(inside);
    float rnd = frac(FoliageHash(pivot.xyz) * 7.31 + 0.13);
    float thin = RevealBorderScale(RevealBorderFade(border, pivot.xz), rnd);
    // пятно у костра — раскрыто всегда (россыпь к кромке реже и меньше, реквизит — раскрашен)
    float spot = RevealSpotFade(pivot.xz, pivot.y);
    amount = max(amount, RevealAmount(RevealSpotInside(pivot.xz, pivot.y)));
    glow *= 1.0 - spot;
    return _RevealMode > 0.5 ? 1.0 : max(RevealPunch(inside / max(zone.w, 0.01)) * thin, RevealBorderScale(spot, rnd));
}

// Точка вершины в мире после раскрытия и ветра (без изгиба мира).
float3 FoliagePosition(float3 positionOS, float4 pivot, float2 border, out float amount, out float glow)
{
    float s = FoliageReveal(pivot, border, amount, glow);
    float3 p = pivot.xyz + (positionOS - pivot.xyz) * s;
    return p + FoliageWind(p, pivot.xyz);
}

#endif
