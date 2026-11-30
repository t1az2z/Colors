// Потёртый грейбокс ColorsAction/Terrain (слой 0 — нераскрытый или некрашеный блок), вайб «тестовых панелей».
// Всё процедурно по мировым координатам, без текстур:
//   пол темнее стен (_GreyFloorTint) и разброс тона блоков; стыки между блоками 1×1 — тёмная щель и светлый фаск;
//   потёртости пятнами (+ царапины на полу); подтёки на стенах — только от верха стены (UV1.z бока, см. VoxelMesher);
//   сколы на верхнем (внешнем) ребре стены у части блоков.
// Цена: ~5 value-шумов на пиксель; без _TERRAIN_STOCHASTIC (телефон) — вторая октава потёртостей и царапины выключены.
// Нужны GrainHash/GrainNoise (TerrainForwardPass.hlsl) — подключать после них.
#ifndef COLORSACTION_GREYBOX_INCLUDED
#define COLORSACTION_GREYBOX_INCLUDED

#if defined(_TERRAIN_STOCHASTIC)
#define GREYBOX_DETAIL 1
#endif

float GreyHash3(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}

// base — цвет грейбокса; pos — плоская мировая точка; n — нормаль; wallTop — UV1.z (у бока — высота верха стены).
half3 GreyboxAlbedo(half3 base, float3 pos, half3 n, float wallTop)
{
    float3 an = abs(n);
    float top = n.y > 0.5 ? 1.0 : 0.0;
    float sideX = an.x >= an.z ? 1.0 : 0.0;
    // Координаты грани в метрах: верх — xz, бок — (вдоль стены, y).
    float along = sideX > 0.5 ? pos.z : pos.x;
    float2 q = top > 0.5 ? pos.xz : float2(along, pos.y);
    float2 fw = max(fwidth(q), 1e-5);
    float fwm = max(fw.x, fw.y);
    float3 block = floor(pos - n * 0.01);
    float3 local = pos - block;
    float blockHash = GreyHash3(block);
    // У разных граней — разный рисунок шума.
    float2 qn = q + (top > 0.5 ? 0.0 : (sideX > 0.5 ? 37.1 : 71.3));

    // --- тон: пол темнее и холоднее, лёгкий разброс по блокам
    half3 c = base * lerp(half3(1, 1, 1), _GreyFloorTint.rgb, top);
    c *= 1.0 + (blockHash - 0.5) * _GreyWear.w;

    // --- потёртости: мягкие пятна
    float s = GrainNoise(qn * _GreyWear.y);
#ifdef GREYBOX_DETAIL
    s = s * 0.65 + GrainNoise(qn * (_GreyWear.y * 2.7) + 5.1) * 0.35;
#endif
    float scuff = smoothstep(0.42, 0.78, s);
    c *= 1.0 - scuff * _GreyWear.x * (0.6 + 0.4 * top);

#ifdef GREYBOX_DETAIL
    // --- царапины на полу: тонкие светлые штрихи под случайным углом клетки, гуще в потёртых местах
    float a = blockHash * 6.2832;
    float2 r = float2(dot(q, float2(cos(a), sin(a))), dot(q, float2(-sin(a), cos(a))));
    float stroke = GrainNoise(float2(r.x * 1.3, r.y * 34.0) + blockHash * 40.0);
    float scratch = smoothstep(0.86, 0.93, stroke) * saturate(scuff * 1.5 + 0.2) * top;
    scratch *= saturate(0.06 / (fwm * 34.0)); // вдали штрихи тоньше пикселя — гасим, чтобы не рябило
    c = lerp(c, c * 1.12, scratch * _GreyWear.z);
#endif

    // --- подтёки: от верха стены вниз, столбики разной длины и ширины, к концу сужаются
    float depth = wallTop - pos.y;
    float sa = along * _GreyStreaks.z;
    sa += (GrainNoise(float2(sa * 0.5, pos.y * 1.7)) - 0.5) * 0.35;
    float col = floor(sa);
    float h1 = GrainHash(float2(col, 7.13));
    float h2 = GrainHash(float2(col, 3.71));
    float len = _GreyStreaks.y * (0.25 + 0.75 * h2);
    float run = saturate(depth / len);
    float width = (0.08 + 0.2 * h1) * (1.0 - 0.7 * run);
    float profile = saturate(1.0 - abs(frac(sa) - 0.5) / max(width, 1e-3));
    float streak = profile * (1.0 - run) * step(0.55, h1) * step(0.0, depth);
    float underTop = saturate(1.0 - depth / 0.35) * step(0.0, depth) * 0.45; // грязная полоса прямо под кромкой
    c *= 1.0 - _GreyStreaks.x * max(streak, underTop) * (1.0 - top);

    // --- стыки: тёмная щель по краю клетки и светлый фаск рядом (вдали щель гаснет до среднего тона)
    float2 e2 = min(frac(q), 1.0 - frac(q));
    float e = min(e2.x, e2.y); // расстояние до стыка, м
    float w = _GreySeam.x;
    float groove = saturate((w - e) / fwm + 0.5) * saturate(w * 2.0 / fwm);
    // Верхний край бока у верха стены — внешнее ребро, щели там нет, только фаск.
    float outerTop = (1.0 - top) * step(abs(frac(pos.y + 0.5) - 0.5), 0.02) * step(abs(wallTop - pos.y), 0.05);
    groove *= 1.0 - outerTop;
    float bevel = saturate(1.0 - (e - w) / max(_GreySeam.z, 1e-3)) * (1.0 - groove) * saturate(_GreySeam.z * 3.0 / fwm);
    c *= 1.0 - groove * _GreySeam.y;
    c *= 1.0 + bevel * _GreySeam.w * (0.5 + 0.5 * top);

    // --- сколы: у части блоков — отбитая кромка на верхнем ребре стены (светлее и шершавее, с тёмной кромкой).
    // Только там, где ребро точно внешнее: верх бока у верха стены. Внутренние стыки и верх не знают, открыто ли
    // ребро, — скол там читается как пятно посреди плиток.
    float3 hc = float3(GreyHash3(block + 13.7), GreyHash3(block + 29.3), GreyHash3(block + 51.9));
    float wallEdge = step(abs(wallTop - (block.y + 1.0)), 0.05) * (1.0 - top);
    float chipOn = step(hc.x, _GreyChips.x) * wallEdge;
    float slide = lerp(0.12, 0.88, hc.z);
    slide = hc.y < 0.3 ? 0.0 : (hc.y > 0.85 ? 1.0 : slide); // часть сколов — прямо в углу
    float2 centre2 = float2(slide, 1.0);
    float2 local2 = float2(frac(along), local.y);
    float radius = _GreyChips.y * (0.55 + 0.9 * frac(hc.x * 13.0));
    float d = length(local2 - centre2) + (GrainNoise(qn * 13.0 + hc.z * 50.0) - 0.5) * radius * 0.7;
    float inside = saturate((radius - d) / fwm + 0.5) * chipOn;
    float rim = saturate(1.0 - abs(d - radius) / (0.012 + fwm)) * chipOn;
    float grit = GrainNoise(qn * 31.0);
    c = lerp(c, c * (0.97 + 0.22 * grit), inside * _GreyChips.z);
    c *= 1.0 - rim * 0.5 * _GreyChips.z;

    return c;
}

#endif
