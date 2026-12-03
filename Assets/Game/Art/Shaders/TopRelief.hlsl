// Неровный верх раскрытых блоков (Reveal.json edges.relief). Шум — тот же, что Logic TopRelief.Noise01 / NoiseGrad
// (совпадение по таблице проверяет TopReliefGpuCheck в редакторе). Затухание у границ приходит в вершинах (UV2.w,
// градиент — UV3.xy, VoxelMesher), высота — глобальная _TopRelief.x (м; 0 — рельефа нет, LevelBuilder).
#ifndef COLORSACTION_TOP_RELIEF_INCLUDED
#define COLORSACTION_TOP_RELIEF_INCLUDED

float4 _TopRelief; // x — высота рельефа, м

// Шум 0..1: три синусоиды с длиной волны 4, 3 и 2.2 м.
float TopReliefNoise(float2 p)
{
    float n = 0.45 * sin(1.21 * p.x + 1.0 * p.y)
            + 0.35 * sin(-0.9 * p.x + 1.88 * p.y + 1.7)
            + 0.2 * sin(2.3 * p.x + 1.7 * p.y + 0.6);
    return 0.5 + 0.5 * n;
}

// Градиент шума по x и z.
float2 TopReliefNoiseGrad(float2 p)
{
    float a = cos(1.21 * p.x + 1.0 * p.y);
    float b = cos(-0.9 * p.x + 1.88 * p.y + 1.7);
    float c = cos(2.3 * p.x + 1.7 * p.y + 0.6);
    return 0.5 * float2(0.45 * 1.21 * a - 0.35 * 0.9 * b + 0.2 * 2.3 * c,
                        0.45 * a + 0.35 * 1.88 * b + 0.2 * 1.7 * c);
}

#endif
