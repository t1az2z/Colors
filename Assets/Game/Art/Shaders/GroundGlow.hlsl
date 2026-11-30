// Тёплый свет на земле от костров (GroundGlow в C#): считается прямо в шейдере мира (ColorsAction/Terrain, Foliage),
// вместо прозрачного квада на полу. Пятно круглое по мировым метрам, без текстуры: к краю плавно уходит в ноль, в центре —
// ровная вершина; не зависит от зума, глубины и изгиба мира (считается по плоской позиции пикселя).
// Дёшево для мобильного веба: до GROUND_GLOW_MAX источников (ближайшие к игроку), цикл обрывается на их числе.
// _GroundGlowPos[i]:   xyz — центр (плоский мир, у пола), w — 1 / радиус²
// _GroundGlowColor[i]: rgb — цвет × яркость (со своим мерцанием)
// _GroundGlowParams:   x — сколько источников (0 — свечения нет, массивы по умолчанию нулевые)
#ifndef COLORSACTION_GROUND_GLOW_INCLUDED
#define COLORSACTION_GROUND_GLOW_INCLUDED

#define GROUND_GLOW_MAX 4

float4 _GroundGlowPos[GROUND_GLOW_MAX];
float4 _GroundGlowColor[GROUND_GLOW_MAX];
float4 _GroundGlowParams;

// Свет костров в точке (плоский мир) с нормалью: множитель для альбедо, складывается с остальным светом.
half3 GroundGlow(float3 flatWS, half3 normalWS)
{
    half3 sum = half3(0.0, 0.0, 0.0);
    int count = (int)_GroundGlowParams.x;
    for (int i = 0; i < GROUND_GLOW_MAX; i++)
    {
        if (i >= count)
            break;
        float3 d = flatWS - _GroundGlowPos[i].xyz;
        // По высоте спадает быстрее: этаж выше или ниже костра почти не светится.
        float3 q = float3(d.x, d.y * 1.6, d.z);
        float k = saturate(1.0 - dot(q, q) * _GroundGlowPos[i].w);
        // k² — гладко и в центре, и у края: ни дыры, ни ступеней.
        float fall = k * k;
        // Свет идёт от пламени (чуть выше пола): грани, повёрнутые от костра, темнее.
        float3 l = float3(-d.x, 0.6 - d.y, -d.z);
        half facing = saturate(dot(normalWS, (half3)normalize(l)) * 0.7h + 0.3h);
        sum += (half3)_GroundGlowColor[i].rgb * (half)(fall * facing);
    }
    return sum;
}

#endif
