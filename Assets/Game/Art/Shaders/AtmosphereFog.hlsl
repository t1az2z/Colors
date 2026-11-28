// Атмосферный туман (пресет — AtmospherePreset, параметры выставляет компонент Atmosphere перед рендером каждой камеры).
// Два слоя:
//   • по удалению от игрока по горизонтали — дальние куски карты растворяются в дымке (воздушная перспектива);
//   • по высоте — всё, что ниже базовой высоты, тонет в тумане (пропасти, низ уровня, вода у горизонта).
// Позиция — уже изогнутая (CurvedWorld.hlsl): изгиб опускает дальнюю часть мира, и туман по высоте сам густеет
// к горизонту. Насколько — регулирует _AtmoHeight.w (0 — считать по плоской высоте, 1 — по изогнутой).
// Цвет тумана можно подмешать из неба в направлении взгляда — край мира уходит в небо без шва. Небо — тот же градиент,
// что рисует SkyGradient (_AtmoSky*, ставит Atmosphere и меняет по часу суток): без кубмапы и пересчёта окружения.
// Непрозрачное покрывает полноэкранный проход (AtmosphereFog.shader + AtmosphereFogFeature), прозрачное
// (вода, частицы, следы) зовёт ApplyAtmosphereFog в своём шейдере — формула одна.
#ifndef COLORSACTION_ATMOSPHERE_FOG_INCLUDED
#define COLORSACTION_ATMOSPHERE_FOG_INCLUDED

#include "Assets/Game/Art/Shaders/CurvedWorld.hlsl"

float4 _AtmoCenter;      // xyz — центр тумана по удалению (игрок)
float4 _AtmoFogColor;    // rgb — цвет тумана по удалению, a — доля цвета неба
float4 _AtmoHeightColor; // rgb — цвет тумана по высоте, a — доля цвета неба
float4 _AtmoDistance;    // x — начало (м), y — полная плотность (м), z — максимум 0..1, w — степень кривой
float4 _AtmoHeight;      // x — высота, ниже которой туман, y — толщина до полной плотности (м), z — максимум, w — вклад изгиба
float4 _AtmoParams;      // x — включён (0/1), y — не используется, z — яркость неба, w — подъём взгляда для неба
float4 _AtmoSkyTop;      // rgb — верх неба, w — спад к верху
float4 _AtmoSkyHorizon;  // rgb — горизонт, w — сдвиг горизонта
float4 _AtmoSkyBottom;   // rgb — низ, w — спад к низу

// Цвет неба в направлении (как ColorsAction/SkyGradient без солнца и звёзд).
half3 AtmosphereSkyColor(float3 dir)
{
    float y = dir.y - _AtmoSkyHorizon.w;
    half up = pow(saturate(y), max(0.05, _AtmoSkyTop.w));
    half down = pow(saturate(-y), max(0.05, _AtmoSkyBottom.w));
    half3 c = lerp(_AtmoSkyHorizon.rgb, _AtmoSkyTop.rgb, up);
    return lerp(c, _AtmoSkyBottom.rgb, down);
}

// rgb — цвет тумана, a — плотность (0 — нет тумана).
half4 AtmosphereFog(float3 positionWS)
{
    if (_AtmoParams.x <= 0.0)
        return half4(0, 0, 0, 0);

    float dist = length(positionWS.xz - _AtmoCenter.xz);
    float d = saturate((dist - _AtmoDistance.x) / max(1e-3, _AtmoDistance.y - _AtmoDistance.x));
    d = pow(d, max(0.05, _AtmoDistance.w)) * _AtmoDistance.z;

    // Изгиб опустил точку на drop; вернуть часть обратно, если изгиб не должен влиять на туман.
    float r = max(0.0, length(positionWS.xz - _CurvedWorldCenter.xz) - _CurvedWorldParams.y);
    float drop = _CurvedWorldParams.x * r * r;
    float y = positionWS.y + drop * (1.0 - _AtmoHeight.w);
    float h = saturate((_AtmoHeight.x - y) / max(1e-3, _AtmoHeight.y));
    h = h * h * (3.0 - 2.0 * h) * _AtmoHeight.z;

    // Небо — в сторону взгляда, но не ниже горизонта (снизу у небесных кубмап обычно тёмная «земля»).
    // Без подмешивания неба расчёт пропускаем (ветвь по глобальным параметрам — одинаковая для всех пикселей).
    half3 sky = 0;
    if (_AtmoFogColor.a + _AtmoHeightColor.a > 0.0)
    {
        float3 view = positionWS - _WorldSpaceCameraPos;
        view.y = max(view.y, 0.0) + _AtmoParams.w * length(view.xz);
        view = normalize(view);
        sky = AtmosphereSkyColor(view) * _AtmoParams.z;
    }

    half3 cd = lerp(_AtmoFogColor.rgb, sky, _AtmoFogColor.a);
    half3 ch = lerp(_AtmoHeightColor.rgb, sky, _AtmoHeightColor.a);
    half a = 1.0 - (1.0 - d) * (1.0 - h);
    half3 c = (cd * d + ch * h) / max(1e-4, d + h);
    return half4(c, a);
}

half3 ApplyAtmosphereFog(half3 color, float3 positionWS)
{
    half4 fog = AtmosphereFog(positionWS);
    return lerp(color, fog.rgb, fog.a);
}

// Для шейдеров, у которых в пикселе нет мировой позиции (URP Lit/Unlit): восстанавливаем её из SV_POSITION —
// экранные координаты пикселя и его глубина. Позиция получается изогнутой, как на экране.
half3 ApplyAtmosphereFogCS(half3 color, float4 positionCS)
{
    if (_AtmoParams.x <= 0.0)
        return color;
    float depth = positionCS.z;
    #if !UNITY_REVERSED_Z
        depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
    #endif
    float3 positionWS = ComputeWorldSpacePosition(GetNormalizedScreenSpaceUV(positionCS), depth, UNITY_MATRIX_I_VP);
    return ApplyAtmosphereFog(color, positionWS);
}

#endif
